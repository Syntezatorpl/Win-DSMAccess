using System.Globalization;
using System.Text.Json;

namespace DsmAccess.Core.Updates;

/// <summary>Which releases the update check offers.</summary>
public enum UpdateChannel
{
    /// <summary>Releases only: never a GitHub pre-release or a version with a pre-release part.</summary>
    Stable,

    /// <summary>Releases and pre-releases (betas), whichever version is newer.</summary>
    Beta,
}

/// <summary>How this copy of the program was installed, which decides the file it is updated from.</summary>
public enum PackageKind
{
    /// <summary>Installed by Setup (<c>Win-DSMAccess_&lt;version&gt;_x64_setup.exe</c>): updated by running the new Setup silently.</summary>
    Installer,

    /// <summary>Extracted from the ZIP package: updated by replacing the files of its folder with those of the new ZIP package.</summary>
    Portable,
}

/// <summary>One file attached to a release.</summary>
/// <param name="Sha256">The SHA-256 digest GitHub gives for the file, as 64 lowercase hexadecimal digits; null when GitHub gives none.</param>
public sealed record ReleaseAsset(string Name, long Size, Uri DownloadUrl, string? Sha256);

/// <summary>One release of the program on GitHub.</summary>
public sealed record ReleaseInfo(
    string Tag,
    ReleaseVersion Version,
    string Name,
    bool Prerelease,
    DateTimeOffset? PublishedAt,
    string Body,
    Uri? PageUrl,
    IReadOnlyList<ReleaseAsset> Assets)
{
    /// <summary>The file this release is installed from for <paramref name="kind"/>, or null when the release does not have it.</summary>
    public ReleaseAsset? AssetFor(PackageKind kind)
    {
        var name = ReleaseFeed.AssetName(Version, kind);
        return Assets.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>The releases of the program as the GitHub API lists them, and the choice of the release to offer.</summary>
public static class ReleaseFeed
{
    /// <summary>
    /// The names of the release files (BUILD.md, "Release package" and "Installer"): <c>Win-DSMAccess_1.2.0_x64.zip</c> and
    /// <c>Win-DSMAccess_1.2.0_x64_setup.exe</c>, with the version as in the tag.
    /// </summary>
    public static string AssetName(ReleaseVersion version, PackageKind kind) =>
        kind == PackageKind.Installer ? $"Win-DSMAccess_{version}_x64_setup.exe" : $"Win-DSMAccess_{version}_x64.zip";

    /// <summary>
    /// The releases of the answer of <c>GET /repos/{owner}/{repo}/releases</c>. Drafts and releases whose tag is not a version are left out;
    /// so is an asset without a name, a size or an address. Throws <see cref="UpdateException"/> (<see cref="UpdateProblem.InvalidResponse"/>)
    /// when the answer is not a JSON array.
    /// </summary>
    public static IReadOnlyList<ReleaseInfo> Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new UpdateException(UpdateProblem.InvalidResponse);
            }

            var releases = new List<ReleaseInfo>();
            foreach (var element in document.RootElement.EnumerateArray())
            {
                if (ParseRelease(element) is { } release)
                {
                    releases.Add(release);
                }
            }

            return releases;
        }
        catch (JsonException ex)
        {
            throw new UpdateException(UpdateProblem.InvalidResponse, inner: ex);
        }
    }

    /// <summary>Whether <paramref name="channel"/> offers <paramref name="release"/>.</summary>
    public static bool Offers(UpdateChannel channel, ReleaseInfo release) =>
        channel == UpdateChannel.Beta || (!release.Prerelease && release.Version.IsStable);

    /// <summary>The newest release the channel offers that is newer than <paramref name="installed"/>, or null. A channel never offers an older version.</summary>
    public static ReleaseInfo? Newest(IEnumerable<ReleaseInfo> releases, UpdateChannel channel, ReleaseVersion installed) =>
        releases.Where(r => Offers(channel, r) && r.Version > installed).MaxBy(r => r.Version);

    /// <summary>The releases the channel offers after <paramref name="installed"/> up to <paramref name="target"/>, newest first.</summary>
    public static IReadOnlyList<ReleaseInfo> Between(IEnumerable<ReleaseInfo> releases, UpdateChannel channel, ReleaseVersion installed, ReleaseVersion target) =>
        [.. releases.Where(r => Offers(channel, r) && r.Version > installed && r.Version <= target).OrderByDescending(r => r.Version)];

    /// <summary>"sha256:&lt;64 hex digits&gt;" as GitHub writes the digest of an asset, in lowercase; null for anything else.</summary>
    public static string? Sha256FromDigest(string? digest)
    {
        const string Prefix = "sha256:";
        if (digest is null || !digest.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var hex = digest[Prefix.Length..];
        return hex.Length == 64 && hex.All(char.IsAsciiHexDigit) ? hex.ToLowerInvariant() : null;
    }

    private static ReleaseInfo? ParseRelease(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object
            || FlagOf(element, "draft")
            || TextOf(element, "tag_name") is not { } tag
            || ReleaseVersion.Parse(tag) is not { } version)
        {
            return null;
        }

        var assets = new List<ReleaseAsset>();
        if (element.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in list.EnumerateArray())
            {
                if (asset.ValueKind == JsonValueKind.Object
                    && TextOf(asset, "name") is { Length: > 0 } name
                    && asset.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out var bytes) && bytes >= 0
                    && Url(asset, "browser_download_url") is { } url)
                {
                    assets.Add(new ReleaseAsset(name, bytes, url, Sha256FromDigest(TextOf(asset, "digest"))));
                }
            }
        }

        DateTimeOffset? published = DateTimeOffset.TryParse(TextOf(element, "published_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
            ? date
            : null;
        return new ReleaseInfo(
            tag,
            version,
            TextOf(element, "name") is { Length: > 0 } title ? title : tag,
            FlagOf(element, "prerelease"),
            published,
            TextOf(element, "body") ?? string.Empty,
            Url(element, "html_url"),
            assets);
    }

    private static string? TextOf(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool FlagOf(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static Uri? Url(JsonElement element, string name) =>
        Uri.TryCreate(TextOf(element, name), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? uri : null;
}
