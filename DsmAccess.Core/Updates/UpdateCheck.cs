using System.Globalization;

namespace DsmAccess.Core.Updates;

/// <summary>A newer release than the installed version, with everything that changed since the installed version.</summary>
/// <param name="Changes">The sections of CHANGELOG.md after the installed version, newest first; when the file has none, the descriptions of the releases.</param>
public sealed record UpdateOffer(ReleaseInfo Release, ReleaseVersion Installed, UpdateChannel Channel, IReadOnlyList<ChangelogSection> Changes);

/// <summary>The answer of one check: an offer, or null when the installed version is the newest the channel offers.</summary>
public sealed record UpdateCheckResult(ReleaseVersion Installed, UpdateChannel Channel, UpdateOffer? Offer);

/// <summary>Checks GitHub for a newer release of the program on a channel.</summary>
public static class UpdateCheck
{
    /// <summary>
    /// Reads the releases, chooses the newest one the channel offers after <paramref name="installed"/> and collects the changes since
    /// <paramref name="installed"/>: from CHANGELOG.md in the tag of that release, otherwise from the descriptions of the releases in
    /// between. Failures are <see cref="UpdateException"/>; a missing or unreadable CHANGELOG.md is not a failure.
    /// </summary>
    public static async Task<UpdateCheckResult> RunAsync(UpdateSource source, ReleaseVersion installed, UpdateChannel channel, CancellationToken cancellationToken)
    {
        var releases = await source.GetReleasesAsync(cancellationToken).ConfigureAwait(false);
        if (ReleaseFeed.Newest(releases, channel, installed) is not { } newest)
        {
            return new UpdateCheckResult(installed, channel, null);
        }

        IReadOnlyList<ChangelogSection> changes = [];
        if (await source.GetChangelogAsync(newest.Tag, cancellationToken).ConfigureAwait(false) is { } markdown)
        {
            changes = Changelog.Between(Changelog.Parse(markdown), channel, installed, newest.Version);
        }

        if (changes.Count == 0)
        {
            changes = FromReleases(releases, channel, installed, newest.Version);
        }

        return new UpdateCheckResult(installed, channel, new UpdateOffer(newest, installed, channel, changes));
    }

    /// <summary>The descriptions of the releases after <paramref name="installed"/> up to <paramref name="target"/>, newest first.</summary>
    public static IReadOnlyList<ChangelogSection> FromReleases(IEnumerable<ReleaseInfo> releases, UpdateChannel channel, ReleaseVersion installed, ReleaseVersion target) =>
        [.. ReleaseFeed.Between(releases, channel, installed, target)
            .Select(r => new ChangelogSection(r.Version, r.PublishedAt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Changelog.ToPlainText(r.Body)))
            .Where(s => s.Text.Length > 0)];
}
