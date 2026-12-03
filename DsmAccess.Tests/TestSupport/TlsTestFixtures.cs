using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Tls;
using Org.BouncyCastle.Tls.Crypto;
using Org.BouncyCastle.Tls.Crypto.Impl.BC;
using CertificateRequest = System.Security.Cryptography.X509Certificates.CertificateRequest;

namespace DsmAccess.Tests.TestSupport;

/// <summary>
/// Disposable test certificates. They are never added to any certificate store (no SslStreamCertificateContext with intermediates,
/// see <see cref="TlsTestServer"/>): every chain built from them ends at an untrusted root, so the tests see the same verdict on every
/// machine and the user's stores are never touched.
/// </summary>
internal static class TestCertificates
{
    public const string ServerAuth = "1.3.6.1.5.5.7.3.1";
    public const string ClientAuth = "1.3.6.1.5.5.7.3.2";

    /// <param name="ips">IP SAN entries; with neither <paramref name="ips"/> nor <paramref name="dnsNames"/> the SAN is 127.0.0.1.</param>
    /// <param name="usages">Extended key usage OIDs; null leaves the extension out (any usage).</param>
    /// <param name="noSan">True: no SAN extension at all (the subject CN is the only name).</param>
    /// <param name="issuer">Signs the certificate with this certificate's key, without the CA check of <see cref="CertificateRequest.Create(X509Certificate2, DateTimeOffset, DateTimeOffset, byte[])"/>.</param>
    public static X509Certificate2 Create(
        string subject = "CN=127.0.0.1",
        IPAddress[]? ips = null,
        string[]? dnsNames = null,
        string[]? usages = null,
        bool certificateAuthority = false,
        bool noSan = false,
        X509Certificate2? issuer = null)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        if (!noSan)
        {
            var san = new SubjectAlternativeNameBuilder();
            foreach (var ip in ips ?? (dnsNames is null ? [IPAddress.Loopback] : []))
            {
                san.AddIpAddress(ip);
            }

            foreach (var name in dnsNames ?? [])
            {
                san.AddDnsName(name);
            }

            request.CertificateExtensions.Add(san.Build());
        }

        if (usages is not null)
        {
            var oids = new OidCollection();
            foreach (var usage in usages)
            {
                oids.Add(new Oid(usage));
            }

            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(oids, critical: false));
        }

        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority, false, 0, critical: true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));
        var notBefore = DateTimeOffset.UtcNow.AddDays(-1);
        var notAfter = DateTimeOffset.UtcNow.AddDays(30);

        X509Certificate2 created;
        if (issuer is null)
        {
            created = request.CreateSelfSigned(notBefore, notAfter);
        }
        else
        {
            request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(issuer, true, false));
            using var issuerKey = issuer.GetRSAPrivateKey()!;
            var serial = RandomNumberGenerator.GetBytes(12);
            serial[0] &= 0x7F;
            using var unsigned = request.Create(issuer.SubjectName, X509SignatureGenerator.CreateForRSA(issuerKey, RSASignaturePadding.Pkcs1), notBefore, notAfter, serial);
            created = unsigned.CopyWithPrivateKey(key);
        }

        using (created)
        {
            // Reloaded from PFX so SChannel (the server side of the tests) can use the key; Exportable for the BouncyCastle server.
            return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.Exportable);
        }
    }
}

/// <summary>Polls a condition (for effects that happen on other threads, such as a socket being closed).</summary>
internal static class Eventually
{
    public static async Task<bool> TrueAsync(Func<bool> condition, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > timeout)
            {
                return false;
            }

            await Task.Delay(20);
        }

        return true;
    }
}

/// <summary>
/// Loopback TLS server (SChannel, so TLS 1.2 on Windows 10) with scripted misbehaviour. It counts accepted connections and the
/// connections the client closed, which is how the tests observe that an abandoned client really released its socket.
/// </summary>
internal sealed class TlsTestServer : IDisposable
{
    public enum Behavior
    {
        /// <summary>Handshake, read the request head, answer with <c>Respond</c>, close.</summary>
        Respond,

        /// <summary>Accept TCP, read the ClientHello and never answer it.</summary>
        NoServerHello,

        /// <summary>Complete the handshake, then never read again (the client's writes stall once the socket buffers are full).</summary>
        NeverReadAfterHandshake,

        /// <summary>Complete the handshake, read the request head, never answer (the client's response read stalls).</summary>
        NeverRespond,
    }

    private readonly TcpListener _listener;
    private readonly SslStreamCertificateContext? _context;
    private readonly Behavior _behavior;
    private readonly Func<string, string> _respond;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<TcpClient> _clients = [];
    private readonly List<string> _requests = [];
    private int _connections;
    private int _closedByClient;
    private int _handshakes;

    /// <remarks>
    /// Deliberately no intermediates: on Windows, <see cref="SslStreamCertificateContext.Create(X509Certificate2, X509Certificate2Collection?, bool, SslCertificateTrust?)"/>
    /// adds intermediates the OS cannot chain to the user's "Intermediate Certification Authorities" store (CurrentUser\CA) so that
    /// SChannel can send them. Test certificates must never reach a user store; a chain is served by <see cref="BcTlsTestServer"/>
    /// from memory instead.
    /// </remarks>
    public TlsTestServer(
        X509Certificate2? certificate,
        Behavior behavior = Behavior.Respond,
        IPAddress? address = null,
        Func<string, string>? respond = null)
    {
        _behavior = behavior;
        _context = certificate is null ? null : SslStreamCertificateContext.Create(certificate, additionalCertificates: null, offline: true);
        _respond = respond ?? (_ =>
        {
            const string Body = """{"success":true,"data":{"SYNO.API.Auth":{"path":"entry.cgi","minVersion":1,"maxVersion":7}}}""";
            return $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Body.Length}\r\nConnection: close\r\n\r\n{Body}";
        });
        _listener = new TcpListener(address ?? IPAddress.Loopback, 0);
        _listener.Start();
        _ = Task.Run(AcceptLoopAsync);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public int Connections => Volatile.Read(ref _connections);

    /// <summary>Connections whose client side closed (end of stream or reset) while the server was still waiting on them.</summary>
    public int ClosedByClient => Volatile.Read(ref _closedByClient);

    public int Handshakes => Volatile.Read(ref _handshakes);

    public IReadOnlyList<string> Requests
    {
        get
        {
            lock (_requests)
            {
                return _requests.ToList();
            }
        }
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token);
            }
            catch (Exception)
            {
                return;
            }

            lock (_clients)
            {
                _clients.Add(client);
            }

            Interlocked.Increment(ref _connections);
            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            var network = client.GetStream();
            if (_behavior == Behavior.NoServerHello)
            {
                await DrainUntilClosedAsync(network);
                return;
            }

            await using var ssl = new SslStream(network, leaveInnerStreamOpen: true);
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificateContext = _context }, _cts.Token);
            Interlocked.Increment(ref _handshakes);
            if (_behavior == Behavior.NeverReadAfterHandshake)
            {
                await Task.Delay(Timeout.Infinite, _cts.Token);
                return;
            }

            var head = await ReadHeadAsync(ssl);
            if (head is null)
            {
                return;
            }

            lock (_requests)
            {
                _requests.Add(head);
            }

            if (_behavior == Behavior.NeverRespond)
            {
                await DrainUntilClosedAsync(ssl);
                return;
            }

            await ssl.WriteAsync(Encoding.ASCII.GetBytes(_respond(head)), _cts.Token);
            await ssl.FlushAsync(_cts.Token);
        }
        catch (Exception)
        {
            // Refused handshakes and aborted clients end here.
        }
        finally
        {
            client.Dispose();
        }
    }

    private static async Task<string?> ReadHeadAsync(Stream stream)
    {
        var buffer = new byte[4096];
        var text = new StringBuilder();
        while (!text.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
        {
            var read = await stream.ReadAsync(buffer);
            if (read == 0)
            {
                return null;
            }

            text.Append(Encoding.ASCII.GetString(buffer, 0, read));
        }

        return text.ToString();
    }

    private async Task DrainUntilClosedAsync(Stream stream)
    {
        var buffer = new byte[4096];
        try
        {
            while (await stream.ReadAsync(buffer, _cts.Token) > 0)
            {
            }
        }
        catch (Exception) when (!_cts.IsCancellationRequested)
        {
            // A reset counts as closed as well.
        }

        if (!_cts.IsCancellationRequested)
        {
            Interlocked.Increment(ref _closedByClient);
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
        lock (_clients)
        {
            foreach (var client in _clients)
            {
                client.Dispose();
            }
        }
    }
}

/// <summary>
/// Loopback server that accepts TLS 1.3 only (BouncyCastle), like a DSM set to "TLS 1.3 only". Windows 10's SChannel client cannot
/// connect to it (alert protocol_version); Windows 11's can. Blocking I/O on dedicated threads is fine for a test fixture.
/// </summary>
internal sealed class Tls13OnlyServer(X509Certificate2 certificate, Func<string, string>? respond = null)
    : BcTlsTestServer(certificate, respond, chain: null, allowTls12: false);

/// <summary>
/// Loopback BouncyCastle TLS server. It sends the certificate chain it is given straight from memory (leaf first), so a test can
/// serve intermediates without any certificate store: SChannel can only send intermediates it finds in a store, and .NET puts them
/// into CurrentUser\CA for that (see <see cref="TlsTestServer"/>). With <c>allowTls12</c> it also speaks TLS 1.2, which every
/// Windows SChannel client can use.
/// </summary>
internal class BcTlsTestServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly byte[][] _chain;
    private readonly AsymmetricKeyParameter _key;
    private readonly bool _allowTls12;
    private readonly Func<string, string> _respond;
    private readonly List<TcpClient> _clients = [];
    private readonly List<string> _requests = [];
    private volatile bool _stopped;
    private int _handshakes;
    private int _failedHandshakes;

    /// <param name="certificate">The leaf, with its private key.</param>
    /// <param name="chain">Certificates sent after the leaf, in order (intermediates, optionally the root); null sends the leaf only.</param>
    public BcTlsTestServer(X509Certificate2 certificate, Func<string, string>? respond = null, IReadOnlyList<X509Certificate2>? chain = null, bool allowTls12 = false)
    {
        _chain = [certificate.RawData, .. (chain ?? []).Select(c => c.RawData)];
        using var rsa = certificate.GetRSAPrivateKey()!;
        _key = PrivateKeyFactory.CreateKey(rsa.ExportPkcs8PrivateKey());
        _allowTls12 = allowTls12;
        _respond = respond ?? (_ =>
        {
            const string Body = """{"success":true,"data":{"SYNO.API.Auth":{"path":"entry.cgi","minVersion":1,"maxVersion":7}}}""";
            return $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Body.Length}\r\nConnection: close\r\n\r\n{Body}";
        });
        _listener.Start();
        new Thread(AcceptLoop) { IsBackground = true, Name = "BouncyCastle TLS test server" }.Start();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public int Handshakes => Volatile.Read(ref _handshakes);

    public int FailedHandshakes => Volatile.Read(ref _failedHandshakes);

    public IReadOnlyList<string> Requests
    {
        get
        {
            lock (_requests)
            {
                return _requests.ToList();
            }
        }
    }

    private void AcceptLoop()
    {
        while (!_stopped)
        {
            TcpClient client;
            try
            {
                client = _listener.AcceptTcpClient();
            }
            catch (Exception)
            {
                return;
            }

            lock (_clients)
            {
                _clients.Add(client);
            }

            new Thread(() => Serve(client)) { IsBackground = true }.Start();
        }
    }

    private void Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                var crypto = new BcTlsCrypto(new SecureRandom());
                var protocol = new TlsServerProtocol(client.GetStream());
                protocol.Accept(new Server(crypto, _chain, _key, _allowTls12));
                Interlocked.Increment(ref _handshakes);
                var buffer = new byte[4096];
                var text = new StringBuilder();
                while (!text.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                {
                    var read = protocol.Stream.Read(buffer, 0, buffer.Length);
                    if (read == 0)
                    {
                        return;
                    }

                    text.Append(Encoding.ASCII.GetString(buffer, 0, read));
                }

                lock (_requests)
                {
                    _requests.Add(text.ToString());
                }

                var answer = Encoding.ASCII.GetBytes(_respond(text.ToString()));
                protocol.Stream.Write(answer, 0, answer.Length);
                protocol.Close();
            }
            catch (Exception)
            {
                Interlocked.Increment(ref _failedHandshakes);
            }
        }
    }

    public void Dispose()
    {
        _stopped = true;
        _listener.Stop();
        lock (_clients)
        {
            foreach (var client in _clients)
            {
                client.Dispose();
            }
        }
    }

    private sealed class Server(BcTlsCrypto crypto, byte[][] chain, AsymmetricKeyParameter key, bool allowTls12) : DefaultTlsServer(crypto)
    {
        protected override ProtocolVersion[] GetSupportedVersions() =>
            allowTls12 ? ProtocolVersion.TLSv13.DownTo(ProtocolVersion.TLSv12) : ProtocolVersion.TLSv13.Only();

        public override TlsCredentials GetCredentials()
        {
            var certificates = chain.Select(c => crypto.CreateCertificate(c)).ToArray();
            var tls13 = TlsUtilities.IsTlsV13(m_context);
            var certificate = tls13
                ? new Certificate([], certificates.Select(c => new CertificateEntry(c, null)).ToArray())
                : new Certificate(certificates);
            var signature = tls13
                ? SignatureAndHashAlgorithm.rsa_pss_rsae_sha256
                : new SignatureAndHashAlgorithm(Org.BouncyCastle.Tls.HashAlgorithm.sha256, Org.BouncyCastle.Tls.SignatureAlgorithm.rsa);
            return new BcDefaultTlsCredentialedSigner(new TlsCryptoParameters(m_context), crypto, key, certificate, signature);
        }
    }
}
