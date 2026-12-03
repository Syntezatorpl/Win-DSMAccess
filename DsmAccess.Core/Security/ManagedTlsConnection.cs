using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Tls;
using Org.BouncyCastle.Tls.Crypto;
using Org.BouncyCastle.Tls.Crypto.Impl.BC;

namespace DsmAccess.Core.Security;

/// <summary>Why the managed TLS path refused to run.</summary>
public enum ManagedTlsUnavailableReason
{
    /// <summary>
    /// The system path would reach this address through a proxy. The managed client does not tunnel through proxies; connecting directly
    /// would bypass the user's network policy and TLS with the proxy would be TLS with the wrong peer, so the request is refused.
    /// </summary>
    ProxyNotSupported,
}

/// <summary>The managed TLS path cannot serve this request; nothing was sent.</summary>
public sealed class ManagedTlsUnavailableException : HttpRequestException
{
    public ManagedTlsUnavailableException(ManagedTlsUnavailableReason reason, string message)
        : base(message)
    {
        Reason = reason;
    }

    public ManagedTlsUnavailableReason Reason { get; }

    public static ManagedTlsUnavailableException? Find(Exception? error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current is ManagedTlsUnavailableException found)
            {
                return found;
            }
        }

        return null;
    }
}

/// <summary>Proxy decision shared by both TLS paths: the managed path only runs where the system path would connect directly.</summary>
internal static class ProxyRouting
{
    /// <summary>True when <paramref name="proxy"/> would carry a request to <paramref name="target"/> (or its decision cannot be read).</summary>
    public static bool Applies(IWebProxy? proxy, Uri target)
    {
        if (proxy is null)
        {
            return false;
        }

        try
        {
            if (proxy.IsBypassed(target))
            {
                return false;
            }

            var via = proxy.GetProxy(target);
            return via is not null && via != target;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException or IOException or PlatformNotSupportedException)
        {
            return true; // unknown routing: refuse rather than guess (fail closed)
        }
    }
}

/// <summary>
/// Live managed TLS connections of one owner (a handler or a terminal socket). Disposing the owner calls <see cref="AbortAll"/>, which
/// cancels every pending TCP connect and handshake and closes every socket, so no connection outlives its owner. The counters are the
/// measurements used by the tests: connections, transport reads/writes in flight and certificate objects not yet disposed.
/// </summary>
internal sealed class ManagedTlsConnectionSet
{
    private readonly object _lock = new();
    private readonly HashSet<ManagedTlsStream> _live = [];
    private readonly CancellationTokenSource _closing = new();
    private int _pendingTransportOperations;
    private int _liveCertificates;

    public int OpenConnections
    {
        get
        {
            lock (_lock)
            {
                return _live.Count;
            }
        }
    }

    public int PendingTransportOperations => Volatile.Read(ref _pendingTransportOperations);

    public int LiveCertificates => Volatile.Read(ref _liveCertificates);

    /// <summary>Cancelled by <see cref="AbortAll"/>; linked into every connect and handshake of this owner.</summary>
    public CancellationToken Closing => _closing.Token;

    internal bool TryAdd(ManagedTlsStream stream)
    {
        lock (_lock)
        {
            return !_closing.IsCancellationRequested && _live.Add(stream);
        }
    }

    internal void Remove(ManagedTlsStream stream)
    {
        lock (_lock)
        {
            _live.Remove(stream);
        }
    }

    internal void TransportOperationStarted() => Interlocked.Increment(ref _pendingTransportOperations);

    internal void TransportOperationEnded() => Interlocked.Decrement(ref _pendingTransportOperations);

    internal void CertificateCreated() => Interlocked.Increment(ref _liveCertificates);

    internal void CertificateDisposed() => Interlocked.Decrement(ref _liveCertificates);

    public void AbortAll()
    {
        ManagedTlsStream[] all;
        lock (_lock)
        {
            if (!_closing.IsCancellationRequested)
            {
                _closing.Cancel();
            }

            all = [.. _live];
        }

        foreach (var stream in all)
        {
            stream.Abort();
        }
    }
}

/// <summary>Host name forms used by the managed path: no IPv6 brackets, no trailing dot, IDN converted to A-labels.</summary>
internal static class HostNames
{
    public static string WithoutBrackets(string host) =>
        host.Length > 1 && host[0] == '[' && host[^1] == ']' ? host[1..^1] : host;

    public static IPAddress? AsAddress(string host) =>
        IPAddress.TryParse(WithoutBrackets(host), out var address) ? address : null;

    /// <summary>The ASCII (A-label) form of a DNS name without the trailing dot, or null when it is not a valid name.</summary>
    public static string? ToAscii(string host)
    {
        var name = host.EndsWith('.') ? host[..^1] : host;
        if (name.Length == 0)
        {
            return null;
        }

        try
        {
            return new IdnMapping().GetAscii(name).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>
/// The managed (BouncyCastle) TLS 1.2/1.3 client connection, shared by the HTTP fallback and the terminal WebSocket fallback.
/// BouncyCastle runs in its non-blocking mode: it only encrypts and decrypts buffers, and every byte on the wire moves through an
/// asynchronous socket read or write that receives the caller's cancellation token. No thread is ever parked in a blocking read, so a
/// silent server costs a pending socket operation, not a thread-pool thread, and cancellation or disposal really stops the I/O.
/// </summary>
internal static class ManagedTlsConnector
{
    /// <summary>Upper bound for TCP connect plus TLS handshake, independent of the caller (requests may detach from connection attempts).</summary>
    public static readonly TimeSpan DefaultHandshakeTimeout = TimeSpan.FromSeconds(20);

    /// <param name="host">The peer actually contacted; it is the name checked in the certificate and the host the policy is asked about.</param>
    /// <param name="openTransport">Test seam replacing the TCP connect; null connects a socket to <paramref name="host"/>:<paramref name="port"/>.</param>
    /// <exception cref="CertificateRejectedException">The certificate of this handshake was refused (carries the verdict).</exception>
    /// <exception cref="AuthenticationException">The TLS handshake failed for a protocol reason.</exception>
    /// <exception cref="IOException">The transport failed, closed or did not complete the handshake in time.</exception>
    public static async ValueTask<Stream> ConnectAsync(
        string host,
        int port,
        ServerTrustPolicy? policy,
        ManagedTlsConnectionSet connections,
        Func<CancellationToken, ValueTask<Stream>>? openTransport,
        TimeSpan handshakeTimeout,
        CancellationToken cancellationToken)
    {
        var peer = HostNames.WithoutBrackets(host);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, connections.Closing);
        deadline.CancelAfter(handshakeTimeout);
        Stream? transport = null;
        ManagedTlsStream? stream = null;
        try
        {
            transport = openTransport is null
                ? await OpenSocketAsync(peer, port, deadline.Token).ConfigureAwait(false)
                : await openTransport(deadline.Token).ConfigureAwait(false);
            stream = new ManagedTlsStream(transport, connections);
            transport = null; // owned by the stream from here on
            await stream.HandshakeAsync(peer, port, policy, deadline.Token).ConfigureAwait(false);
            return stream;
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            stream?.Abort();
            transport?.Dispose();
            var reason = connections.Closing.IsCancellationRequested
                ? "the connection was closed by its owner"
                : string.Create(CultureInfo.InvariantCulture, $"it did not complete within {handshakeTimeout.TotalSeconds:0.#} s");
            throw new IOException($"The managed TLS connection to {peer}:{port} failed: {reason}.", new TimeoutException(reason, ex));
        }
        catch
        {
            stream?.Abort();
            transport?.Dispose();
            throw;
        }
    }

    private static async ValueTask<Stream> OpenSocketAsync(string host, int port, CancellationToken cancellationToken)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true }; // dual mode: IPv4 and IPv6 peers
        try
        {
            if (HostNames.AsAddress(host) is { } address)
            {
                await socket.ConnectAsync(new IPEndPoint(address, port), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await socket.ConnectAsync(new DnsEndPoint(host, port), cancellationToken).ConfigureAwait(false);
            }

            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

/// <summary>
/// One managed TLS connection. Protocol state is touched only under <c>_state</c> (short, CPU-only sections, never across an await);
/// reads and writes are serialized separately by <c>_readGate</c> / <c>_writeGate</c>, and output records leave in the order they were
/// produced because every drain runs under <c>_writeGate</c>. Any cancellation, transport error or TLS error aborts the connection:
/// a half-written record cannot be resumed and HttpClient discards such a connection anyway.
/// </summary>
internal sealed class ManagedTlsStream : Stream
{
    private const int MaxPlaintextFragment = 16 * 1024;

    private readonly Stream _transport;
    private readonly ManagedTlsConnectionSet _owner;
    private readonly TlsClientProtocol _protocol = new(); // no stream: non-blocking mode
    private readonly object _state = new();
    private readonly SemaphoreSlim _readGate = new(1, 1);
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly byte[] _receiveBuffer = new byte[MaxPlaintextFragment + 1024];
    private int _aborted;
    private bool _endOfStream;

    internal ManagedTlsStream(Stream transport, ManagedTlsConnectionSet owner)
    {
        _transport = transport;
        _owner = owner;
        if (!owner.TryAdd(this))
        {
            _aborted = 1;
            transport.Dispose();
            throw new OperationCanceledException("The owner of the managed TLS connection was closed.");
        }
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    private bool IsAborted => Volatile.Read(ref _aborted) != 0;

    internal async Task HandshakeAsync(string host, int port, ServerTrustPolicy? policy, CancellationToken cancellationToken)
    {
        var check = new ServerCertificateCheck(host, port, policy, _owner);
        var client = new ManagedTlsClient(new BcTlsCrypto(new SecureRandom()), host, check);
        try
        {
            lock (_state)
            {
                _protocol.Connect(client); // queues the ClientHello
            }

            while (true)
            {
                await DrainOutputAsync(cancellationToken).ConfigureAwait(false); // nobody else uses the stream yet
                if (client.HandshakeComplete)
                {
                    return;
                }

                var received = await ReceiveAsync(cancellationToken).ConfigureAwait(false);
                if (received == 0)
                {
                    throw new IOException($"{host}:{port} closed the connection during the TLS handshake.");
                }

                lock (_state)
                {
                    ThrowIfAborted();
                    _protocol.OfferInput(_receiveBuffer, 0, received); // runs the certificate check synchronously
                }
            }
        }
        catch (TlsException ex)
        {
            // The certificate verdict of this very handshake (never a shared slot), otherwise a protocol failure.
            await TrySendAlertAsync(cancellationToken).ConfigureAwait(false);
            Abort();
            if (check.Rejection is { } rejection)
            {
                throw new CertificateRejectedException(rejection, ex);
            }

            throw new AuthenticationException($"The managed TLS handshake failed: {ex.Message}", ex);
        }
        catch
        {
            Abort();
            throw;
        }
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ThrowIfAborted();
        await _readGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            while (true)
            {
                lock (_state)
                {
                    ThrowIfAborted();
                    var available = _protocol.ApplicationDataAvailable;
                    if (available > 0)
                    {
                        return buffer.IsEmpty ? 0 : ReadInputLocked(buffer, Math.Min(buffer.Length, available));
                    }

                    if (_endOfStream || _protocol.IsClosed)
                    {
                        return 0;
                    }
                }

                var received = await ReceiveAsync(cancellationToken).ConfigureAwait(false);
                bool hasOutput;
                lock (_state)
                {
                    ThrowIfAborted();
                    if (received == 0)
                    {
                        _endOfStream = true;
                        CloseInputLocked();
                        continue;
                    }

                    _protocol.OfferInput(_receiveBuffer, 0, received);
                    hasOutput = _protocol.GetAvailableOutputBytes() > 0; // alerts, key updates
                }

                if (hasOutput)
                {
                    await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        await DrainOutputAsync(cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        _writeGate.Release();
                    }
                }
            }
        }
        catch (Exception ex)
        {
            throw Fail(ex);
        }
        finally
        {
            _readGate.Release();
        }
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ThrowIfAborted();
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var remaining = buffer;
            while (!remaining.IsEmpty)
            {
                var chunk = remaining[..Math.Min(MaxPlaintextFragment, remaining.Length)];
                lock (_state)
                {
                    ThrowIfAborted();
                    WriteApplicationDataLocked(chunk);
                }

                await DrainOutputAsync(cancellationToken).ConfigureAwait(false);
                remaining = remaining[chunk.Length..];
            }
        }
        catch (Exception ex)
        {
            throw Fail(ex);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    // Synchronous callers (HttpClient.Send) block their own thread on the asynchronous operation; no extra worker is used.
    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Flush()
    {
        // Every write is drained to the socket before it completes.
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    /// <summary>
    /// Closes the socket at once, which ends every pending read and write. Like SslStream.Dispose, no close_notify is sent: sending one
    /// could block on a peer that stopped reading, and HTTP requests are length-delimited anyway.
    /// </summary>
    internal void Abort()
    {
        if (Interlocked.Exchange(ref _aborted, 1) != 0)
        {
            return;
        }

        try
        {
            _transport.Dispose();
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            // Already gone.
        }

        _owner.Remove(this);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Abort();
        }

        base.Dispose(disposing);
    }

    public override ValueTask DisposeAsync()
    {
        Abort();
        return base.DisposeAsync();
    }

    private Exception Fail(Exception ex)
    {
        Abort();
        return ex switch
        {
            OperationCanceledException => ex,
            IOException => ex, // BouncyCastle's TlsException is an IOException as well
            _ => new IOException("The managed TLS connection was aborted.", ex),
        };
    }

    private void ThrowIfAborted()
    {
        if (IsAborted)
        {
            throw new IOException("The managed TLS connection is closed.");
        }
    }

    private async ValueTask<int> ReceiveAsync(CancellationToken cancellationToken)
    {
        _owner.TransportOperationStarted();
        try
        {
            return await _transport.ReadAsync(_receiveBuffer, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _owner.TransportOperationEnded();
        }
    }

    /// <summary>Sends everything BouncyCastle has queued. The caller holds <c>_writeGate</c> (or is the handshake).</summary>
    private async ValueTask DrainOutputAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            byte[] rented;
            int count;
            lock (_state)
            {
                ThrowIfAborted();
                count = _protocol.GetAvailableOutputBytes();
                if (count == 0)
                {
                    return;
                }

                rented = ArrayPool<byte>.Shared.Rent(count);
                count = _protocol.ReadOutput(rented, 0, count);
            }

            _owner.TransportOperationStarted();
            try
            {
                await _transport.WriteAsync(rented.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _owner.TransportOperationEnded();
                ArrayPool<byte>.Shared.Return(rented); // ciphertext only
            }
        }
    }

    /// <summary>Best effort: the fatal alert of a failed handshake, bounded to one second and never after cancellation.</summary>
    private async ValueTask TrySendAlertAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested || IsAborted)
        {
            return;
        }

        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(1));
            await DrainOutputAsync(limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // The connection is aborted right after.
        }
    }

    private int ReadInputLocked(Memory<byte> buffer, int count)
    {
        if (MemoryMarshal.TryGetArray<byte>(buffer, out var segment))
        {
            return _protocol.ReadInput(segment.Array!, segment.Offset, count);
        }

        var temporary = ArrayPool<byte>.Shared.Rent(count);
        try
        {
            var read = _protocol.ReadInput(temporary, 0, count);
            temporary.AsSpan(0, read).CopyTo(buffer.Span);
            return read;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(temporary, clearArray: true); // plaintext
        }
    }

    private void WriteApplicationDataLocked(ReadOnlyMemory<byte> chunk)
    {
        if (MemoryMarshal.TryGetArray(chunk, out var segment))
        {
            _protocol.WriteApplicationData(segment.Array!, segment.Offset, segment.Count);
            return;
        }

        var temporary = ArrayPool<byte>.Shared.Rent(chunk.Length);
        try
        {
            chunk.Span.CopyTo(temporary);
            _protocol.WriteApplicationData(temporary, 0, chunk.Length);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(temporary, clearArray: true); // plaintext
        }
    }

    /// <summary>
    /// End of the TCP stream. A peer that closes without close_notify after complete records is treated as end of stream, as SslStream
    /// (the system path) does; HTTP framing (Content-Length, chunked) still detects a truncated body. A partial record is an error.
    /// </summary>
    private void CloseInputLocked()
    {
        try
        {
            _protocol.CloseInput();
        }
        catch (TlsNoCloseNotifyException)
        {
            // See above.
        }
    }

    /// <summary>TLS client offering TLS 1.3 and 1.2, with SNI (A-label form) for host names and none for IP literals.</summary>
    private sealed class ManagedTlsClient(TlsCrypto crypto, string host, ServerCertificateCheck check) : DefaultTlsClient(crypto)
    {
        public bool HandshakeComplete { get; private set; }

        protected override ProtocolVersion[] GetSupportedVersions() => ProtocolVersion.TLSv13.DownTo(ProtocolVersion.TLSv12);

        protected override IList<ServerName>? GetSniServerNames()
        {
            if (HostNames.AsAddress(host) is not null || HostNames.ToAscii(host) is not { } name)
            {
                return null;
            }

            return [new ServerName(NameType.host_name, System.Text.Encoding.ASCII.GetBytes(name))];
        }

        public override TlsAuthentication GetAuthentication() => check;

        public override void NotifyHandshakeComplete()
        {
            base.NotifyHandshakeComplete();
            HandshakeComplete = true;
        }
    }

    /// <summary>One instance per handshake; <see cref="Rejection"/> records why that handshake refused the certificate.</summary>
    private sealed class ServerCertificateCheck(string host, int port, ServerTrustPolicy? policy, ManagedTlsConnectionSet owner) : TlsAuthentication
    {
        public CertificateRejection? Rejection { get; private set; }

        public TlsCredentials? GetClientCredentials(Org.BouncyCastle.Tls.CertificateRequest certificateRequest) => null;

        public void NotifyServerCertificate(TlsServerCertificate serverCertificate)
        {
            var presented = serverCertificate.Certificate;
            var chain = new List<byte[]>(presented.Length);
            for (var i = 0; i < presented.Length; i++)
            {
                chain.Add(presented.GetCertificateAt(i).GetEncoded());
            }

            Rejection = ManagedTlsCertificateValidator.Validate(policy, host, port, chain, owner);
            if (Rejection is not null)
            {
                throw new TlsFatalAlert(AlertDescription.bad_certificate);
            }
        }
    }
}

/// <summary>
/// Certificate check of the managed path, aligned with what SslStream does for the system path:
/// chain built for the <b>server authentication</b> purpose (a leaf valid only for client authentication is <c>NotValidForUsage</c>,
/// i.e. <see cref="CertificateProblems.InvalidChain"/>, never excusable), presented intermediates as extra store, system roots only,
/// no revocation check (the system path's default, <c>X509RevocationMode.NoCheck</c>), RFC 6125 name check, then the shared
/// <see cref="TlsPeerValidator"/>. Every certificate object created here, including the chain elements, is disposed before returning.
/// </summary>
internal static class ManagedTlsCertificateValidator
{
    public const string ServerAuthenticationOid = "1.3.6.1.5.5.7.3.1";

    /// <summary>Bound for fetching missing intermediates (AIA), which SChannel does as well; revocation is not fetched at all.</summary>
    public static readonly TimeSpan UrlRetrievalTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Null when the certificate is accepted for this peer, otherwise the rejection of this handshake.</summary>
    public static CertificateRejection? Validate(
        ServerTrustPolicy? policy, string host, int port, IReadOnlyList<byte[]> derChain, ManagedTlsConnectionSet? owner = null)
    {
        if (derChain.Count == 0)
        {
            return new CertificateRejection(host, port, CertificateProblems.Missing, null, CanBeApproved: false);
        }

        var certificates = new List<X509Certificate2>(derChain.Count);
        using var chain = new X509Chain();
        try
        {
            foreach (var der in derChain)
            {
                certificates.Add(X509CertificateLoader.LoadCertificate(der));
                owner?.CertificateCreated();
            }

            ConfigureServerAuthentication(chain.ChainPolicy, certificates.Skip(1));
            var leaf = certificates[0];
            var errors = SslPolicyErrors.None;
            if (!chain.Build(leaf))
            {
                errors |= SslPolicyErrors.RemoteCertificateChainErrors;
            }

            if (!CertificateHostName.Matches(leaf, host))
            {
                errors |= SslPolicyErrors.RemoteCertificateNameMismatch;
            }

            TlsPeerValidator.Validate(policy, host, port, leaf, chain, errors);
            return null;
        }
        catch (CertificateRejectedException rejected)
        {
            return rejected.Rejection;
        }
        catch (CryptographicException)
        {
            // Undecodable certificate: refused, never offered to the user.
            return new CertificateRejection(host, port, CertificateProblems.InvalidChain, null, CanBeApproved: false);
        }
        finally
        {
            foreach (var element in chain.ChainElements)
            {
                element.Certificate.Dispose(); // X509Chain.Dispose does not dispose these
            }

            foreach (var certificate in certificates)
            {
                certificate.Dispose();
                owner?.CertificateDisposed();
            }
        }
    }

    public static void ConfigureServerAuthentication(X509ChainPolicy policy, IEnumerable<X509Certificate2> intermediates)
    {
        policy.ApplicationPolicy.Add(new Oid(ServerAuthenticationOid));
        policy.RevocationMode = X509RevocationMode.NoCheck;
        policy.RevocationFlag = X509RevocationFlag.ExcludeRoot;
        policy.VerificationFlags = X509VerificationFlags.NoFlag;
        policy.TrustMode = X509ChainTrustMode.System;
        policy.UrlRetrievalTimeout = UrlRetrievalTimeout;
        foreach (var intermediate in intermediates)
        {
            policy.ExtraStore.Add(intermediate);
        }
    }
}
