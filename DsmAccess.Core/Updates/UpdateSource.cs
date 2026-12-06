using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace DsmAccess.Core.Updates;

/// <summary>
/// Where the program looks for its releases. Normally the GitHub repository of the program. The environment variable
/// <see cref="EnvironmentVariable"/> can turn the check off ("off"), which the tests that start the real program use, or point it to a server on
/// this computer (http://127.0.0.1:&lt;port&gt;/ or http://localhost:&lt;port&gt;/) that answers like the GitHub API, to try an update without
/// publishing a release. Any other value turns the check off: the program never downloads anything from an address it was given that way.
/// </summary>
public sealed class UpdateEndpoint
{
    public const string EnvironmentVariable = "DSMACCESS_UPDATE_SOURCE";

    /// <summary>The repository of the program in the GitHub API.</summary>
    public static readonly UpdateEndpoint GitHub = new(
        new Uri("https://api.github.com/repos/Syntezatorpl/Win-DSMAccess/"),
        "https://github.com/Syntezatorpl/Win-DSMAccess/releases/download/",
        "https://github.com/Syntezatorpl/Win-DSMAccess/releases/");

    private UpdateEndpoint(Uri apiBase, string downloadPrefix, string pagePrefix)
    {
        ApiBase = apiBase;
        DownloadPrefix = downloadPrefix;
        PagePrefix = pagePrefix;
    }

    /// <summary>The base of the API requests; it ends with "/".</summary>
    public Uri ApiBase { get; }

    /// <summary>Every release file is downloaded from an address that starts with this text.</summary>
    public string DownloadPrefix { get; }

    /// <summary>The page of a release, which the program opens in the browser, has an address that starts with this text.</summary>
    public string PagePrefix { get; }

    /// <summary>True when <paramref name="url"/> is the page of a release of this endpoint.</summary>
    public bool AllowsPage(Uri url) => url.AbsoluteUri.StartsWith(PagePrefix, StringComparison.Ordinal);

    public bool IsGitHub => ReferenceEquals(this, GitHub);

    public Uri ReleasesUrl => new(ApiBase, "releases?per_page=50");

    /// <summary>CHANGELOG.md as it is in the tag of a release.</summary>
    public Uri ChangelogUrl(string tag) => new(ApiBase, "contents/CHANGELOG.md?ref=" + Uri.EscapeDataString(tag));

    /// <summary>True when <paramref name="url"/> may be downloaded: an address of the releases of this endpoint.</summary>
    public bool Allows(Uri url) =>
        url.AbsoluteUri.StartsWith(DownloadPrefix, StringComparison.Ordinal) && !url.AbsoluteUri.Contains("/../", StringComparison.Ordinal);

    /// <summary>The endpoint chosen by the value of <see cref="EnvironmentVariable"/>: GitHub when it is not set, null when updates are off.</summary>
    public static UpdateEndpoint? FromEnvironmentValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return GitHub;
        }

        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttp
            || !(uri.IsLoopback && (uri.Host == "127.0.0.1" || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)))
            || uri.Port <= 0
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return null; // "off" and anything that is not a local test server
        }

        var root = uri.GetLeftPart(UriPartial.Path);
        if (!root.EndsWith('/'))
        {
            root += "/";
        }

        return new UpdateEndpoint(new Uri(root), root, root);
    }

    public static UpdateEndpoint? FromEnvironment() => FromEnvironmentValue(Environment.GetEnvironmentVariable(EnvironmentVariable));
}

/// <summary>
/// The requests of the update check and the download of a release file. Nothing is sent but the program's name and version (User-Agent,
/// which the GitHub API requires): no account, no token, no identifier of the computer.
/// </summary>
public sealed class UpdateSource
{
    /// <summary>The list of releases is a few hundred kilobytes at most; a larger answer is refused.</summary>
    public const int MaxListBytes = 4 * 1024 * 1024;

    public const int MaxChangelogBytes = 1024 * 1024;

    /// <summary>The ZIP package is about 4 MB and the installer about the same; a file larger than this is refused.</summary>
    public const long MaxPackageBytes = 512L * 1024 * 1024;

    private readonly HttpClient _http;
    private readonly TimeSpan _requestTimeout;
    private readonly TimeSpan _stallTimeout;

    /// <param name="http">A client that follows redirects (the files are served from another host) and has no overall timeout.</param>
    public UpdateSource(HttpClient http, UpdateEndpoint endpoint, TimeSpan? requestTimeout = null, TimeSpan? stallTimeout = null)
    {
        _http = http;
        Endpoint = endpoint;
        _requestTimeout = requestTimeout ?? TimeSpan.FromSeconds(30);
        _stallTimeout = stallTimeout ?? TimeSpan.FromSeconds(60);
    }

    public UpdateEndpoint Endpoint { get; }

    /// <summary>The client the program uses for these requests: system proxy, decompression, redirects, the program's User-Agent.</summary>
    public static HttpClient CreateHttpClient(string userAgentVersion)
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
        };
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DSMAccess-for-Windows", userAgentVersion));
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return client;
    }

    /// <summary>The releases of the program, newest first as GitHub lists them.</summary>
    public async Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(CancellationToken cancellationToken)
    {
        var json = await GetTextAsync(Endpoint.ReleasesUrl, "application/vnd.github+json", MaxListBytes, cancellationToken).ConfigureAwait(false);
        return ReleaseFeed.Parse(json);
    }

    /// <summary>CHANGELOG.md in the tag of the release, or null when the tag has none or it cannot be read: the changes are then taken from the releases.</summary>
    public async Task<string?> GetChangelogAsync(string tag, CancellationToken cancellationToken)
    {
        try
        {
            return await GetTextAsync(Endpoint.ChangelogUrl(tag), "application/vnd.github.raw+json", MaxChangelogBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (UpdateException)
        {
            return null;
        }
    }

    /// <summary>
    /// Downloads <paramref name="asset"/> into <paramref name="destination"/>, which must not exist. The file is written as
    /// "&lt;destination&gt;.partial" and gets its name only after its size and SHA-256 equal what GitHub gives; otherwise, and on
    /// cancellation, the partial file is deleted. <paramref name="progress"/> receives the number of bytes received so far.
    /// </summary>
    public async Task DownloadAsync(ReleaseAsset asset, string destination, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        if (!Endpoint.Allows(asset.DownloadUrl))
        {
            throw new UpdateException(UpdateProblem.UnexpectedAddress);
        }

        if (asset.Sha256 is not { } expected)
        {
            throw new UpdateException(UpdateProblem.NoDigest);
        }

        if (asset.Size <= 0 || asset.Size > MaxPackageBytes)
        {
            throw new UpdateException(UpdateProblem.TooLarge);
        }

        var partial = destination + ".partial";
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            stall.CancelAfter(_requestTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, asset.DownloadUrl);
            request.Headers.Accept.ParseAdd("application/octet-stream");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
            ThrowForStatus(response);
            if (response.Content.Headers.ContentLength is { } length && length != asset.Size)
            {
                throw new UpdateException(UpdateProblem.SizeMismatch);
            }

            await using var body = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long received = 0;
            await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                var buffer = new byte[81920];
                while (true)
                {
                    stall.CancelAfter(_stallTimeout);
                    var read = await body.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    received += read;
                    if (received > asset.Size)
                    {
                        throw new UpdateException(UpdateProblem.SizeMismatch);
                    }

                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), stall.Token).ConfigureAwait(false);
                    progress?.Report(received);
                }

                await file.FlushAsync(stall.Token).ConfigureAwait(false);
            }

            if (received != asset.Size)
            {
                throw new UpdateException(UpdateProblem.SizeMismatch);
            }

            if (!Convert.ToHexStringLower(hash.GetHashAndReset()).Equals(expected, StringComparison.Ordinal))
            {
                throw new UpdateException(UpdateProblem.HashMismatch);
            }

            File.Move(partial, destination);
        }
        catch (Exception ex)
        {
            TryDelete(partial);
            throw Translate(ex, cancellationToken);
        }
    }

    /// <summary>The SHA-256 of a file on this computer, as 64 lowercase hexadecimal digits.</summary>
    public static string Sha256Of(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private async Task<string> GetTextAsync(Uri url, string accept, int maxBytes, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_requestTimeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd(accept);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            ThrowForStatus(response);
            if (response.Content.Headers.ContentLength > maxBytes)
            {
                throw new UpdateException(UpdateProblem.TooLarge);
            }

            await using var body = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var memory = new MemoryStream();
            var buffer = new byte[16384];
            while (true)
            {
                var read = await body.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                if (memory.Length + read > maxBytes)
                {
                    throw new UpdateException(UpdateProblem.TooLarge);
                }

                memory.Write(buffer, 0, read);
            }

            return Encoding.UTF8.GetString(memory.GetBuffer(), 0, (int)memory.Length);
        }
        catch (Exception ex)
        {
            throw Translate(ex, cancellationToken);
        }
    }

    private static void ThrowForStatus(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var status = (int)response.StatusCode;
        var exhausted = response.Headers.TryGetValues("x-ratelimit-remaining", out var remaining) && remaining.FirstOrDefault() == "0";
        if (status == 429 || (status == 403 && exhausted))
        {
            throw new UpdateException(UpdateProblem.RateLimited, status);
        }

        throw new UpdateException(UpdateProblem.HttpStatus, status);
    }

    /// <summary>The caller's cancellation stays a cancellation; everything else becomes an <see cref="UpdateException"/>.</summary>
    private static Exception Translate(Exception ex, CancellationToken cancellationToken) => ex switch
    {
        UpdateException => ex,
        OperationCanceledException when cancellationToken.IsCancellationRequested => new OperationCanceledException(cancellationToken),
        OperationCanceledException => new UpdateException(UpdateProblem.Timeout, inner: ex),
        HttpRequestException or HttpIOException => new UpdateException(UpdateProblem.Network, inner: ex),
        IOException when ex.InnerException is System.Net.Sockets.SocketException => new UpdateException(UpdateProblem.Network, inner: ex),
        IOException or UnauthorizedAccessException => new UpdateException(UpdateProblem.LocalFile, inner: ex),
        _ => ex,
    };

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
