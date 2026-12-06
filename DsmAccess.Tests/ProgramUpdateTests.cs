using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using DsmAccess.Core.Common;
using DsmAccess.Core.Updates;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>Versions of the program: Semantic Versioning order, so a beta comes before its release and no channel offers an older version.</summary>
public sealed class ReleaseVersionTests
{
    [Theory]
    [InlineData("1.0.0", "1.0.0")]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.1.0-beta.1", "1.1.0-beta.1")]
    [InlineData("1.0.0+f74bab102e37cd6daf94702735f3b5b7a671a5bc", "1.0.0")]
    [InlineData("1.1.0-beta.2+abc.1", "1.1.0-beta.2")]
    public void Parse_reads_tags_and_informational_versions(string text, string expected) =>
        Assert.Equal(expected, ReleaseVersion.Parse(text)!.ToString());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.0")]
    [InlineData("1.0.0.0")]
    [InlineData("01.0.0")]
    [InlineData("1.0.0-")]
    [InlineData("1.0.0-beta..1")]
    [InlineData("1.0.0-beta.01")]
    [InlineData("1.0.0+")]
    [InlineData("nightly")]
    [InlineData("v")]
    public void Parse_refuses_what_is_not_a_version(string? text) => Assert.Null(ReleaseVersion.Parse(text));

    [Fact]
    public void Versions_are_ordered_as_semantic_versioning_orders_them()
    {
        string[] ordered =
        [
            "1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta", "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0-rc.1", "1.0.0", "1.0.1",
            "1.1.0-beta.1", "1.1.0", "1.10.0", "2.0.0",
        ];

        for (var i = 1; i < ordered.Length; i++)
        {
            var lower = ReleaseVersion.Parse(ordered[i - 1])!;
            var higher = ReleaseVersion.Parse(ordered[i])!;
            Assert.True(lower < higher, $"{lower} < {higher}");
            Assert.True(higher > lower, $"{higher} > {lower}");
        }

        Assert.Equal(ReleaseVersion.Parse("1.0.0+a"), ReleaseVersion.Parse("1.0.0+b"));
        Assert.True(ReleaseVersion.Parse("1.0.0")!.IsStable);
        Assert.False(ReleaseVersion.Parse("1.0.0-beta.1")!.IsStable);
    }

    [Fact]
    public void The_program_knows_its_version_from_Directory_Build_props()
    {
        var props = File.ReadAllText(Path.Combine(TextCalls.RepositoryRoot(), "Directory.Build.props"));
        var start = props.IndexOf("<Version>", StringComparison.Ordinal) + "<Version>".Length;
        var expected = props[start..props.IndexOf("</Version>", start, StringComparison.Ordinal)];

        Assert.Equal(ReleaseVersion.Parse(expected), AppUpdates.ReadVersion(typeof(AppUpdates).Assembly));
        Assert.Equal(ReleaseVersion.Parse(expected), AppUpdates.InstalledVersion);
    }
}

/// <summary>The list of releases of the GitHub API and the choice of the release a channel offers.</summary>
public sealed class ReleaseFeedTests
{
    internal const string ZipDigest = "1111111111111111111111111111111111111111111111111111111111111111";
    internal const string SetupDigest = "2222222222222222222222222222222222222222222222222222222222222222";

    internal static string Release(string tag, bool prerelease = false, bool draft = false, string body = "", bool digests = true, string? published = "2026-12-20T10:00:00Z")
    {
        var version = tag.TrimStart('v');
        var page = $"https://github.com/Syntezatorpl/Win-DSMAccess/releases/tag/{tag}";
        var download = $"https://github.com/Syntezatorpl/Win-DSMAccess/releases/download/{tag}/";
        var zip = new Dictionary<string, object?>
        {
            ["name"] = $"Win-DSMAccess_{version}_x64.zip",
            ["size"] = 4,
            ["browser_download_url"] = download + $"Win-DSMAccess_{version}_x64.zip",
            ["digest"] = digests ? "sha256:" + ZipDigest.ToUpperInvariant() : null,
        };
        var setup = new Dictionary<string, object?>
        {
            ["name"] = $"Win-DSMAccess_{version}_x64_setup.exe",
            ["size"] = 5,
            ["browser_download_url"] = download + $"Win-DSMAccess_{version}_x64_setup.exe",
            ["digest"] = digests ? "sha256:" + SetupDigest : null,
        };
        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["tag_name"] = tag,
            ["name"] = "DSM Access for Windows " + version,
            ["draft"] = draft,
            ["prerelease"] = prerelease,
            ["published_at"] = published,
            ["body"] = body,
            ["html_url"] = page,
            ["assets"] = new[] { zip, setup },
        });
    }

    internal static string List(params string[] releases) => "[" + string.Join(",", releases) + "]";

    [Fact]
    public void Parse_keeps_releases_with_a_version_tag_and_their_files()
    {
        var releases = ReleaseFeed.Parse(List(
            Release("v1.2.0-beta.1", prerelease: true),
            Release("v1.1.0", body: "Notes"),
            Release("v2.0.0", draft: true),
            Release("nightly"),
            Release("v1.0.0", digests: false, published: null)));

        Assert.Equal(["1.2.0-beta.1", "1.1.0", "1.0.0"], releases.Select(r => r.Version.ToString()));
        var stable = releases[1];
        Assert.False(stable.Prerelease);
        Assert.Equal("Notes", stable.Body);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero), stable.PublishedAt);
        Assert.Equal(ZipDigest, stable.AssetFor(PackageKind.Portable)!.Sha256);
        Assert.Equal(SetupDigest, stable.AssetFor(PackageKind.Installer)!.Sha256);
        Assert.Equal(5, stable.AssetFor(PackageKind.Installer)!.Size);
        Assert.Null(releases[2].AssetFor(PackageKind.Portable)!.Sha256);
        Assert.Null(releases[2].PublishedAt);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("{\"message\":\"Not Found\"}")]
    public void Parse_refuses_an_answer_that_is_not_a_list(string json) =>
        Assert.Equal(UpdateProblem.InvalidResponse, Assert.Throws<UpdateException>(() => ReleaseFeed.Parse(json)).Problem);

    [Fact]
    public void The_stable_channel_never_offers_a_beta_and_no_channel_offers_an_older_version()
    {
        var releases = ReleaseFeed.Parse(List(
            Release("v1.2.0-beta.1", prerelease: true),
            Release("v1.1.5-rc.1"),
            Release("v1.1.2", prerelease: true),
            Release("v1.1.0"),
            Release("v1.0.0")));
        var installed = ReleaseVersion.Parse("1.0.0")!;

        Assert.Equal("1.1.0", ReleaseFeed.Newest(releases, UpdateChannel.Stable, installed)!.Version.ToString());
        Assert.Equal("1.2.0-beta.1", ReleaseFeed.Newest(releases, UpdateChannel.Beta, installed)!.Version.ToString());
        Assert.Null(ReleaseFeed.Newest(releases, UpdateChannel.Stable, ReleaseVersion.Parse("1.1.0")!));
        Assert.Null(ReleaseFeed.Newest(releases, UpdateChannel.Beta, ReleaseVersion.Parse("1.2.0")!));

        // A beta user on the stable channel gets the release of the same version, never anything older.
        Assert.Equal("1.1.0", ReleaseFeed.Newest(releases, UpdateChannel.Stable, ReleaseVersion.Parse("1.1.0-beta.3")!)!.Version.ToString());
        Assert.Null(ReleaseFeed.Newest(releases, UpdateChannel.Stable, ReleaseVersion.Parse("1.2.0-beta.1")!));

        Assert.Equal(["1.2.0-beta.1", "1.1.5-rc.1", "1.1.2", "1.1.0"],
            ReleaseFeed.Between(releases, UpdateChannel.Beta, installed, ReleaseVersion.Parse("1.2.0-beta.1")!).Select(r => r.Version.ToString()));
        Assert.Equal(["1.1.0"], ReleaseFeed.Between(releases, UpdateChannel.Stable, installed, ReleaseVersion.Parse("1.1.0")!).Select(r => r.Version.ToString()));
    }

    [Fact]
    public void The_release_files_have_the_names_of_the_release_checklist()
    {
        var version = ReleaseVersion.Parse("1.1.0-beta.1")!;

        Assert.Equal("Win-DSMAccess_1.1.0-beta.1_x64.zip", ReleaseFeed.AssetName(version, PackageKind.Portable));
        Assert.Equal("Win-DSMAccess_1.1.0-beta.1_x64_setup.exe", ReleaseFeed.AssetName(version, PackageKind.Installer));
        Assert.Equal("Win-DSMAccess_1.0.0_x64.zip", ReleaseFeed.AssetName(ReleaseVersion.Parse("v1.0.0")!, PackageKind.Portable));
    }

    [Theory]
    [InlineData("sha256:2D1229CE2C0C616CC2D42226B24FA1EE5BF5B2CE518B11A678F28FC1FF76CB6E", "2d1229ce2c0c616cc2d42226b24fa1ee5bf5b2ce518b11a678f28fc1ff76cb6e")]
    [InlineData("sha1:2D1229CE2C0C616CC2D42226B24FA1EE5BF5B2C", null)]
    [InlineData("sha256:XYZ", null)]
    [InlineData(null, null)]
    public void The_digest_of_a_file_is_read_only_as_sha256(string? digest, string? expected) => Assert.Equal(expected, ReleaseFeed.Sha256FromDigest(digest));
}

/// <summary>CHANGELOG.md as the update window shows it: the versions after the installed one, as plain text.</summary>
public sealed class ChangelogTests
{
    [Fact]
    public void The_changelog_of_the_repository_reads_as_plain_text_without_the_unreleased_section()
    {
        var markdown = File.ReadAllText(Path.Combine(TextCalls.RepositoryRoot(), "CHANGELOG.md"));
        var sections = Changelog.Parse(markdown);

        var first = sections.Single(s => s.Version.ToString() == "1.0.0");
        Assert.Equal("2026-12-04", first.Date);
        Assert.StartsWith("The first public release: a Windows port of DSM Access 1.4 for macOS by Mathieu Martin", first.Text, StringComparison.Ordinal);
        Assert.Contains("\r\n- Sign-in with an address on the local network", first.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(first.Text.Split("\r\n"), line => line.StartsWith("  ", StringComparison.Ordinal));
        Assert.DoesNotContain("Unreleased", string.Concat(sections.Select(s => s.Text)), StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_versions_after_the_installed_one_up_to_the_offered_one_are_shown_newest_first()
    {
        const string Markdown = """
            # Changelog

            ## Unreleased

            - Not yet.

            ## 1.2.0 (2026-12-30)

            - Two.

            ## 1.2.0-beta.1 (2026-12-20)

            - Beta.

            ## 1.1.0 (2026-12-10)

            - One.

            ## 1.0.0 (2026-12-04)

            - First.
            """;
        var sections = Changelog.Parse(Markdown);
        var installed = ReleaseVersion.Parse("1.0.0")!;

        Assert.Equal(["1.2.0", "1.1.0"], Changelog.Between(sections, UpdateChannel.Stable, installed, ReleaseVersion.Parse("1.2.0")!).Select(s => s.Version.ToString()));
        Assert.Equal(["1.2.0", "1.2.0-beta.1", "1.1.0"], Changelog.Between(sections, UpdateChannel.Beta, installed, ReleaseVersion.Parse("1.2.0")!).Select(s => s.Version.ToString()));
        Assert.Equal(["1.2.0-beta.1", "1.1.0"], Changelog.Between(sections, UpdateChannel.Beta, installed, ReleaseVersion.Parse("1.2.0-beta.1")!).Select(s => s.Version.ToString()));
        Assert.Empty(Changelog.Between(sections, UpdateChannel.Stable, ReleaseVersion.Parse("1.2.0")!, ReleaseVersion.Parse("1.2.0")!));
    }

    [Fact]
    public void Markdown_marks_are_dropped_and_wrapped_lines_joined()
    {
        const string Markdown = "Intro line\ncontinues **here**.\n\n## Download\n\n- An item with `code` and a [link](https://example.invalid/x)\n  that wraps.\n* Second item <https://example.invalid/y>\n\n```\nGet-FileHash x\n```\n";

        var text = Changelog.ToPlainText(Markdown);

        Assert.Equal(
            "Intro line continues here.\r\n\r\nDownload\r\n\r\n- An item with code and a link that wraps.\r\n- Second item https://example.invalid/y\r\n\r\nGet-FileHash x",
            text);
    }
}

/// <summary>The requests of the update check and the download of a release file, against a stub of the GitHub API.</summary>
public sealed class UpdateSourceTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private static UpdateSource Source(StubHandler handler) =>
        new(new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan }, UpdateEndpoint.GitHub, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));

    private static HttpResponseMessage Text(string text, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(text, Encoding.UTF8) };

    private static HttpResponseMessage Bytes(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    private static ReleaseAsset Asset(byte[] content, string? sha256 = "", long? size = null, string url = "https://github.com/Syntezatorpl/Win-DSMAccess/releases/download/v1.1.0/Win-DSMAccess_1.1.0_x64.zip") =>
        new("Win-DSMAccess_1.1.0_x64.zip", size ?? content.Length, new Uri(url), sha256 == string.Empty ? Convert.ToHexStringLower(SHA256.HashData(content)) : sha256);

    [Fact]
    public async Task The_check_asks_the_repository_of_the_program_and_sends_no_identity()
    {
        var handler = new StubHandler(_ => Text(ReleaseFeedTests.List(ReleaseFeedTests.Release("v1.0.0"))));
        var client = UpdateSource.CreateHttpClient("1.0.0");
        var source = new UpdateSource(new HttpClient(handler), UpdateEndpoint.GitHub);

        var releases = await source.GetReleasesAsync(CancellationToken.None);

        Assert.Single(releases);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://api.github.com/repos/Syntezatorpl/Win-DSMAccess/releases?per_page=50", request.RequestUri!.AbsoluteUri);
        Assert.Null(request.Headers.Authorization);
        Assert.Equal("DSMAccess-for-Windows/1.0.0", client.DefaultRequestHeaders.UserAgent.ToString());
        client.Dispose();
    }

    [Fact]
    public async Task Refusals_of_GitHub_become_problems_the_window_can_name()
    {
        var limited = new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("{}") };
        limited.Headers.Add("x-ratelimit-remaining", "0");
        Assert.Equal(UpdateProblem.RateLimited, (await Assert.ThrowsAsync<UpdateException>(() => Source(new StubHandler(_ => limited)).GetReleasesAsync(CancellationToken.None))).Problem);

        var error = await Assert.ThrowsAsync<UpdateException>(() => Source(new StubHandler(_ => Text("{}", HttpStatusCode.BadGateway))).GetReleasesAsync(CancellationToken.None));
        Assert.Equal((UpdateProblem.HttpStatus, 502), (error.Problem, error.HttpStatus));

        Assert.Equal(UpdateProblem.InvalidResponse, (await Assert.ThrowsAsync<UpdateException>(() => Source(new StubHandler(_ => Text("<html>"))).GetReleasesAsync(CancellationToken.None))).Problem);
        Assert.Equal(UpdateProblem.Network, (await Assert.ThrowsAsync<UpdateException>(() => Source(new StubHandler(_ => throw new HttpRequestException("refused"))).GetReleasesAsync(CancellationToken.None))).Problem);
        Assert.Equal(UpdateProblem.TooLarge, (await Assert.ThrowsAsync<UpdateException>(() => Source(new StubHandler(_ => Bytes(new byte[UpdateSource.MaxListBytes + 1]))).GetReleasesAsync(CancellationToken.None))).Problem);
    }

    [Fact]
    public async Task The_changelog_is_read_from_the_tag_and_its_absence_is_not_a_failure()
    {
        var handler = new StubHandler(r => r.RequestUri!.Query.Contains("v1.1.0", StringComparison.Ordinal) ? Text("## 1.1.0\n- One.") : Text("{}", HttpStatusCode.NotFound));
        var source = Source(handler);

        Assert.Equal("## 1.1.0\n- One.", await source.GetChangelogAsync("v1.1.0", CancellationToken.None));
        Assert.Null(await source.GetChangelogAsync("v9.9.9", CancellationToken.None));
        Assert.Equal("https://api.github.com/repos/Syntezatorpl/Win-DSMAccess/contents/CHANGELOG.md?ref=v1.1.0", handler.Requests[0].RequestUri!.AbsoluteUri);
        Assert.Contains("application/vnd.github.raw+json", handler.Requests[0].Headers.Accept.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_download_gets_its_name_only_with_the_size_and_SHA_256_GitHub_gives()
    {
        var folder = TestPaths.NewTempDirectory();
        var content = Encoding.ASCII.GetBytes("package");
        var reported = new List<long>();
        var destination = Path.Combine(folder, "ok.zip");

        await Source(new StubHandler(_ => Bytes(content))).DownloadAsync(Asset(content), destination, new SyncProgress(reported.Add), CancellationToken.None);

        Assert.Equal(content, File.ReadAllBytes(destination));
        Assert.Equal(content.Length, reported[^1]);
        Assert.Equal(["ok.zip"], Directory.GetFiles(folder).Select(Path.GetFileName));
    }

    [Fact]
    public async Task A_download_that_does_not_match_is_deleted()
    {
        var folder = TestPaths.NewTempDirectory();
        var content = Encoding.ASCII.GetBytes("package");
        var destination = Path.Combine(folder, "bad.zip");

        async Task<UpdateProblem> Problem(ReleaseAsset asset, byte[] served) =>
            (await Assert.ThrowsAsync<UpdateException>(() => Source(new StubHandler(_ => Bytes(served))).DownloadAsync(asset, destination, null, CancellationToken.None))).Problem;

        Assert.Equal(UpdateProblem.HashMismatch, await Problem(Asset(content, sha256: new string('0', 64)), content));
        Assert.Equal(UpdateProblem.SizeMismatch, await Problem(Asset(content, size: content.Length + 1), content));
        Assert.Equal(UpdateProblem.NoDigest, await Problem(Asset(content, sha256: null), content));
        Assert.Equal(UpdateProblem.UnexpectedAddress, await Problem(Asset(content, url: "https://example.invalid/Win-DSMAccess_1.1.0_x64.zip"), content));
        Assert.Equal(UpdateProblem.UnexpectedAddress, await Problem(Asset(content, url: "https://github.com/someone/else/releases/download/v1/x.zip"), content));
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task A_cancelled_download_stays_a_cancellation_and_leaves_no_file()
    {
        var folder = TestPaths.NewTempDirectory();
        var content = Encoding.ASCII.GetBytes("package");
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Source(new StubHandler(_ => Bytes(content))).DownloadAsync(Asset(content), Path.Combine(folder, "c.zip"), null, cancelled.Token));
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task The_check_offers_the_newest_release_with_the_changes_since_the_installed_version()
    {
        var list = ReleaseFeedTests.List(ReleaseFeedTests.Release("v1.2.0", body: "## What's new\n\n- Two."), ReleaseFeedTests.Release("v1.1.0", body: "- One."), ReleaseFeedTests.Release("v1.0.0", body: "- First."));
        var withChangelog = new StubHandler(r => r.RequestUri!.AbsolutePath.EndsWith("/releases", StringComparison.Ordinal)
            ? Text(list)
            : Text("# Changelog\n\n## 1.2.0 (2026-12-30)\n\n- Two from the changelog.\n\n## 1.1.0 (2026-12-10)\n\n- One from the changelog.\n\n## 1.0.0\n\n- First."));

        var result = await UpdateCheck.RunAsync(Source(withChangelog), ReleaseVersion.Parse("1.0.0")!, UpdateChannel.Stable, CancellationToken.None);

        Assert.Equal("1.2.0", result.Offer!.Release.Version.ToString());
        Assert.Equal(["1.2.0", "1.1.0"], result.Offer.Changes.Select(c => c.Version.ToString()));
        Assert.Equal("- Two from the changelog.", result.Offer.Changes[0].Text);

        var withoutChangelog = new StubHandler(r => r.RequestUri!.AbsolutePath.EndsWith("/releases", StringComparison.Ordinal) ? Text(list) : Text("{}", HttpStatusCode.NotFound));
        var fallback = await UpdateCheck.RunAsync(Source(withoutChangelog), ReleaseVersion.Parse("1.0.0")!, UpdateChannel.Stable, CancellationToken.None);
        Assert.Equal(["What's new\r\n\r\n- Two.", "- One."], fallback.Offer!.Changes.Select(c => c.Text));
        Assert.Equal("2026-12-20", fallback.Offer.Changes[0].Date);

        var newest = await UpdateCheck.RunAsync(Source(withChangelog), ReleaseVersion.Parse("1.2.0")!, UpdateChannel.Stable, CancellationToken.None);
        Assert.Null(newest.Offer);
        Assert.Single(withChangelog.Requests, r => r.RequestUri!.AbsolutePath.EndsWith("/CHANGELOG.md", StringComparison.Ordinal)); // nothing newer: no changelog read
    }

    [Theory]
    [InlineData(null, true, false)]
    [InlineData("", true, false)]
    [InlineData("off", false, false)]
    [InlineData("http://127.0.0.1:8123/", false, true)]
    [InlineData("http://localhost:8123", false, true)]
    [InlineData("http://example.com:8123/", false, false)]
    [InlineData("https://127.0.0.1:8123/", false, false)]
    [InlineData("http://192.168.1.10:8123/", false, false)]
    [InlineData("file:///C:/releases/", false, false)]
    public void Only_GitHub_or_a_test_server_on_this_computer_can_be_the_source(string? value, bool gitHub, bool local)
    {
        var endpoint = UpdateEndpoint.FromEnvironmentValue(value);

        Assert.Equal(gitHub, endpoint?.IsGitHub == true);
        Assert.Equal(local, endpoint is { IsGitHub: false });
        if (local)
        {
            Assert.EndsWith(":8123/releases?per_page=50", endpoint!.ReleasesUrl.AbsoluteUri, StringComparison.Ordinal);
            Assert.True(endpoint.Allows(new Uri(endpoint.ApiBase, "download/x.zip")));
            Assert.False(endpoint.Allows(new Uri("https://github.com/Syntezatorpl/Win-DSMAccess/releases/download/v1.0.0/x.zip")));
        }
    }

    /// <summary>Reports at once on the calling thread (Progress&lt;T&gt; would post to the thread pool).</summary>
    private sealed class SyncProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}

/// <summary>The ZIP package of a release and its installation over a copy extracted from a ZIP package.</summary>
public sealed class PortablePackageTests
{
    private static string Zip(string folder, params (string Name, string Content)[] entries)
    {
        var path = Path.Combine(folder, "package-" + Guid.NewGuid().ToString("N") + ".zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(content);
        }

        return path;
    }

    [Fact]
    public void A_package_is_extracted_when_it_holds_the_program_and_nothing_outside_its_folder()
    {
        var folder = TestPaths.NewTempDirectory();
        var zip = Zip(folder, ("dsm-access.exe", "exe"), ("dsm-access.dll", "dll"), ("docs/readme.txt", "doc"));
        var target = Path.Combine(folder, "out");

        PortablePackage.Extract(zip, target);

        Assert.Equal("exe", File.ReadAllText(Path.Combine(target, "dsm-access.exe")));
        Assert.Equal("doc", File.ReadAllText(Path.Combine(target, "docs", "readme.txt")));
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("sub/../../evil.txt")]
    [InlineData("/evil.txt")]
    [InlineData("C:/evil.txt")]
    [InlineData("con:stream")]
    [InlineData("name?.txt")]
    [InlineData("trailing.")]
    public void A_package_with_an_entry_outside_its_folder_or_an_impossible_name_is_refused(string entry)
    {
        var folder = TestPaths.NewTempDirectory();
        var zip = Zip(folder, ("dsm-access.exe", "exe"), (entry, "x"));

        Assert.Equal(UpdateProblem.InvalidPackage, Assert.Throws<UpdateException>(() => PortablePackage.Extract(zip, Path.Combine(folder, "out"))).Problem);
        Assert.False(File.Exists(Path.Combine(folder, "evil.txt")));
    }

    [Fact]
    public void A_package_without_the_program_or_that_is_not_a_ZIP_file_is_refused()
    {
        var folder = TestPaths.NewTempDirectory();
        var withoutProgram = Zip(folder, ("other.exe", "x"));
        var notZip = Path.Combine(folder, "not.zip");
        File.WriteAllText(notZip, "not a zip file");

        Assert.Equal(UpdateProblem.InvalidPackage, Assert.Throws<UpdateException>(() => PortablePackage.Extract(withoutProgram, Path.Combine(folder, "a"))).Problem);
        Assert.Equal(UpdateProblem.InvalidPackage, Assert.Throws<UpdateException>(() => PortablePackage.Extract(notZip, Path.Combine(folder, "b"))).Problem);
    }

    [Fact]
    public void Installing_replaces_the_files_of_the_package_and_keeps_every_other_file()
    {
        var folder = TestPaths.NewTempDirectory();
        var app = Directory.CreateDirectory(Path.Combine(folder, "app")).FullName;
        File.WriteAllText(Path.Combine(app, "dsm-access.exe"), "old exe");
        File.WriteAllText(Path.Combine(app, "dsm-access.dll"), "old dll");
        Directory.CreateDirectory(Path.Combine(app, "Languages"));
        File.WriteAllText(Path.Combine(app, "Languages", "de.ini"), "user translation");
        var package = Directory.CreateDirectory(Path.Combine(folder, "package")).FullName;
        File.WriteAllText(Path.Combine(package, "dsm-access.exe"), "new exe");
        File.WriteAllText(Path.Combine(package, "dsm-access.dll"), "new dll");
        File.WriteAllText(Path.Combine(package, "new.dll"), "added");
        var backup = Path.Combine(app, PortablePackage.BackupPrefix + "test");

        var installed = PortablePackage.Install(package, app, backup, out var failed);

        Assert.Null(failed);
        Assert.Equal(["dsm-access.dll", "dsm-access.exe", "new.dll"], installed);
        Assert.Equal("new exe", File.ReadAllText(Path.Combine(app, "dsm-access.exe")));
        Assert.Equal("added", File.ReadAllText(Path.Combine(app, "new.dll")));
        Assert.Equal("user translation", File.ReadAllText(Path.Combine(app, "Languages", "de.ini")));
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(backup, "dsm-access.exe")));

        PortablePackage.DeleteBackups(app);
        Assert.False(Directory.Exists(backup));
    }

    [Fact]
    public void A_failed_installation_puts_the_previous_files_back()
    {
        var folder = TestPaths.NewTempDirectory();
        var app = Directory.CreateDirectory(Path.Combine(folder, "app")).FullName;
        File.WriteAllText(Path.Combine(app, "a.dll"), "old a");
        Directory.CreateDirectory(Path.Combine(app, "b.dll")); // a folder where the package has a file: the copy fails
        var package = Directory.CreateDirectory(Path.Combine(folder, "package")).FullName;
        File.WriteAllText(Path.Combine(package, "a.dll"), "new a");
        File.WriteAllText(Path.Combine(package, "b.dll"), "new b");

        var error = Assert.Throws<UpdateException>(() => PortablePackage.Install(package, app, Path.Combine(app, PortablePackage.BackupPrefix + "x"), out _));

        Assert.Equal(UpdateProblem.LocalFile, error.Problem);
        Assert.Equal("old a", File.ReadAllText(Path.Combine(app, "a.dll")));
        Assert.True(Directory.Exists(Path.Combine(app, "b.dll")));
        string? failed = null;
        Assert.Throws<UpdateException>(() => PortablePackage.Install(package, app, Path.Combine(app, PortablePackage.BackupPrefix + "y"), out failed));
        Assert.Equal("b.dll", failed);
    }

    [Fact]
    public void A_folder_the_user_can_write_to_is_recognized_and_the_probe_leaves_nothing()
    {
        var folder = TestPaths.NewTempDirectory();

        Assert.True(PortablePackage.CanWriteTo(folder));
        Assert.False(PortablePackage.CanWriteTo(Path.Combine(folder, "missing")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }
}

/// <summary>How the program learns how it was installed, and the folders and files an update hands from one copy of the program to the next.</summary>
public sealed class ProgramUpdateHandOverTests
{
    [Fact]
    public void A_copy_installed_by_Setup_is_recognized_by_its_uninstall_entry_and_uninstaller()
    {
        var folder = TestPaths.NewTempDirectory();
        var app = Directory.CreateDirectory(Path.Combine(folder, "DSM Access")).FullName;

        Assert.Equal(PackageKind.Portable, AppUpdates.DetectKind(app, app + "\\"));
        File.WriteAllText(Path.Combine(app, "unins000.exe"), string.Empty);
        Assert.Equal(PackageKind.Installer, AppUpdates.DetectKind(app, app + "\\"));
        Assert.Equal(PackageKind.Installer, AppUpdates.DetectKind(app + "\\", app.ToUpperInvariant()));
        Assert.Equal(PackageKind.Portable, AppUpdates.DetectKind(app, Path.Combine(folder, "elsewhere")));
        Assert.Equal(PackageKind.Portable, AppUpdates.DetectKind(app, null));
    }

    [Fact]
    public void The_installer_AppId_is_the_one_of_the_Inno_Setup_script()
    {
        var script = File.ReadAllLines(Path.Combine(TextCalls.RepositoryRoot(), "installer", "DsmAccess.iss"));
        var line = script.Single(l => l.StartsWith("AppId=", StringComparison.Ordinal));

        Assert.Equal("AppId={" + AppUpdates.InstallerAppId, line); // "{{" in the script is one "{"
    }

    [Fact]
    public void Setup_runs_without_windows_questions_or_a_restart_of_Windows()
    {
        var arguments = UpdateRunner.SetupArguments(@"C:\Temp\DSMAccess-update-x\setup.log");

        Assert.Equal(["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/NOCANCEL", @"/LOG=C:\Temp\DSMAccess-update-x\setup.log"], arguments);
    }

    [Fact]
    public void Only_an_update_folder_of_the_program_is_recognized_and_deleted()
    {
        var own = AppUpdates.CreateFolder();
        var foreign = Path.Combine(Path.GetTempPath(), AppUpdates.FolderPrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(foreign);
        try
        {
            Assert.True(AppUpdates.IsOwnFolder(own));
            Assert.False(AppUpdates.IsOwnFolder(foreign)); // no marker
            Assert.False(AppUpdates.IsOwnFolder(TestPaths.NewTempDirectory()));
            Assert.False(AppUpdates.IsOwnFolder(null));

            AppUpdates.DeleteFolder(foreign);
            Assert.True(Directory.Exists(foreign));
            File.WriteAllText(Path.Combine(own, "file.txt"), "x");
            AppUpdates.DeleteFolder(own);
            Assert.False(Directory.Exists(own));
        }
        finally
        {
            Directory.Delete(foreign, recursive: true);
            if (Directory.Exists(own))
            {
                Directory.Delete(own, recursive: true);
            }
        }
    }

    [Fact]
    public void The_installing_copy_accepts_only_a_manifest_of_an_update_folder_that_names_the_program()
    {
        var folder = AppUpdates.CreateFolder();
        try
        {
            var app = @"C:\Users\someone\AppData\Local\Programs\DSM Access";
            UpdateManifest Manifest(string? package = null, string? executable = null, string kind = "portable") => new(
                kind, "1.1.0", "1.0.0", app, executable ?? Path.Combine(app, "dsm-access.exe"), 4242, package ?? Path.Combine(folder, "package"), null);
            string Write(UpdateManifest manifest, string name = AppUpdates.ManifestName)
            {
                var path = Path.Combine(folder, name);
                File.WriteAllText(path, JsonSerializer.Serialize(manifest));
                return path;
            }

            Assert.Equal(Manifest(), UpdateRunner.Read(Write(Manifest())));
            Assert.Null(UpdateRunner.Read(Write(Manifest(package: @"C:\Windows\System32\cmd.exe"))));
            Assert.Null(UpdateRunner.Read(Write(Manifest(executable: @"C:\Windows\System32\cmd.exe"))));
            Assert.Null(UpdateRunner.Read(Write(Manifest(kind: "script"))));
            Assert.Null(UpdateRunner.Read(Write(Manifest(), "other.json")));
            File.Delete(Path.Combine(folder, AppUpdates.MarkerName));
            Assert.Null(UpdateRunner.Read(Write(Manifest())));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Arguments_are_found_whatever_their_case()
    {
        Assert.Equal(1, AppUpdates.IndexOf(["x", "--UPDATE-FINISHED", "y"], AppUpdates.FinishedArgument));
        Assert.Equal(-1, AppUpdates.IndexOf([], AppUpdates.ApplyArgument));
    }
}

/// <summary>The update window and the update preferences, in Polish and English.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class ProgramUpdateWindowTests
{
    private static UpdateOffer Offer(bool digests = true, string tag = "v1.2.0", bool prerelease = false)
    {
        var release = ReleaseFeed.Parse(ReleaseFeedTests.List(ReleaseFeedTests.Release(tag, prerelease: prerelease, digests: digests)))[0];
        return new UpdateOffer(release, ReleaseVersion.Parse("1.0.0")!, prerelease ? UpdateChannel.Beta : UpdateChannel.Stable,
            [new ChangelogSection(release.Version, "2026-12-30", "- Two."), new ChangelogSection(ReleaseVersion.Parse("1.1.0")!, null, "- One.")]);
    }

    [Fact]
    public void An_offer_opens_on_its_summary_and_neither_Enter_nor_Esc_starts_the_download()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var form = NavigationRig.Created(UpdateForm.ForOffer(Offer()));

            Assert.Equal("Aktualizacje programu", form.Text);
            Assert.Same(form.CloseButton, form.AcceptButton);
            Assert.Same(form.CloseButton, form.CancelButton);
            Assert.Equal("&Nie teraz", form.CloseButton.Text);
            Assert.Same(form.SummaryBox, form.ActiveControl);
            Assert.True(form.PageButton.Enabled);
            Assert.StartsWith("Dostępna jest nowa wersja programu: 1.2.0.", form.SummaryBox.Text, StringComparison.Ordinal);
            Assert.Contains("Zainstalowana wersja: 1.0.0.", form.SummaryBox.Text, StringComparison.Ordinal);
            Assert.Equal("Wersja 1.2.0 (2026-12-30)\r\n- Two.\r\n\r\nWersja 1.1.0\r\n- One.", form.ChangesBox.Text);
            foreach (var box in new[] { form.SummaryBox, form.ChangesBox, form.StatusBox })
            {
                Assert.True(box.ReadOnly && box.Multiline && box.TabStop);
                Assert.Equal(ScrollBars.Vertical, box.ScrollBars);
                Assert.False(string.IsNullOrEmpty(box.AccessibleName));
            }

            foreach (var label in NavigationRig.All(form).OfType<Label>())
            {
                Assert.True(label.UseMnemonic);
                Assert.False(label.TabStop);
            }
        });
    }

    [Fact]
    public void Help_check_opens_checking_with_nothing_to_install_yet()
    {
        NavigationRig.InLanguage("en", () =>
        {
            using var form = NavigationRig.Created(UpdateForm.ForCheck());

            Assert.Equal("Program updates", form.Text);
            Assert.Equal("Checking for a new version…", form.StatusBox.Text);
            Assert.False(form.InstallButton.Enabled);
            Assert.False(form.PageButton.Enabled);
            Assert.Equal("&Close", form.CloseButton.Text);
            Assert.Same(form.StatusBox, form.ActiveControl);
        });
    }

    [Fact]
    public void An_offer_that_cannot_be_installed_automatically_says_why()
    {
        NavigationRig.InLanguage("en", () =>
        {
            var folder = @"C:\Program Files\DSM Access";

            Assert.Null(UpdateForm.BlockerText(Offer(), PackageKind.Portable, folder, _ => true));
            Assert.Null(UpdateForm.BlockerText(Offer(), PackageKind.Installer, folder, _ => false));
            Assert.Contains(folder, UpdateForm.BlockerText(Offer(), PackageKind.Portable, folder, _ => false), StringComparison.Ordinal);
            Assert.Contains("Win-DSMAccess_1.2.0_x64_setup.exe", UpdateForm.BlockerText(Offer(digests: false), PackageKind.Installer, folder, _ => true), StringComparison.Ordinal);
            Assert.Contains("SHA-256", UpdateForm.BlockerText(Offer(digests: false), PackageKind.Installer, folder, _ => true), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void The_summary_names_a_beta_and_how_the_update_is_installed()
    {
        NavigationRig.InLanguage("en", () =>
        {
            var summary = UpdateForm.SummaryText(Offer(tag: "v1.2.0-beta.1", prerelease: true), PackageKind.Installer, @"C:\Apps\DSM Access");

            Assert.Contains("A new version of the program is available: 1.2.0-beta.1.", summary, StringComparison.Ordinal);
            Assert.Contains("It is a test version (beta).", summary, StringComparison.Ordinal);
            Assert.Contains("Update channel: beta.", summary, StringComparison.Ordinal);
            Assert.Contains(@"by the installer, without questions, into the folder C:\Apps\DSM Access.", summary, StringComparison.Ordinal);
            Assert.Equal("No list of changes is available. The release is described on its page.", UpdateForm.ChangesText([]));
        });
    }

    [Fact]
    public void Every_problem_of_an_update_has_its_own_sentence_in_both_languages()
    {
        foreach (var language in new[] { "pl", "en" })
        {
            NavigationRig.InLanguage(language, () =>
            {
                var texts = Enum.GetValues<UpdateProblem>().Select(p => Strings.AppUpdProblem(new UpdateException(p, 500))).ToList();
                Assert.Equal(texts.Count, texts.Distinct().Count());
                Assert.Contains("500", texts[(int)UpdateProblem.HttpStatus], StringComparison.Ordinal);

                var failures = Enum.GetValues<UpdateFailure>().Select(f => Strings.AppUpdFailure(f, 5, "a.dll", "1.0.0", "1.1.0")).ToList();
                Assert.Equal(failures.Count, failures.Distinct().Count());
            });
        }
    }

    [Fact]
    public void The_settings_window_has_the_startup_check_and_the_channel_and_saves_them_only_when_changed()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            var saved = new List<(bool, UpdateChannel)>();
            SettingsSaveResult Save(bool check, UpdateChannel channel)
            {
                saved.Add((check, channel));
                return new SettingsSaveResult(SettingsSaveStatus.Saved);
            }

            using var form = NavigationRig.Created(new AppPreferencesForm("pl", _ => new SettingsSaveResult(SettingsSaveStatus.Saved), true, UpdateChannel.Stable, Save));
            Assert.True(form.CheckUpdatesBox.Checked);
            Assert.Equal("Sprawdzaj aktualizacje po uruchomieniu programu", form.CheckUpdatesBox.AccessibleName);
            Assert.True(form.CheckUpdatesBox.TabStop);
            Assert.Equal(["Stabilny", "Beta (wersje testowe)"], form.ChannelBox.Items.Cast<string>());
            Assert.Equal(0, form.ChannelBox.SelectedIndex);
            Assert.Equal("Kanał aktualizacji", form.ChannelBox.AccessibleName);
            var channelLabel = NavigationRig.All(form).OfType<Label>().Single(l => l.Text == "&Kanał aktualizacji:");
            Assert.Equal(form.ChannelBox.TabIndex, channelLabel.TabIndex + 1);
            Assert.True(form.CheckUpdatesBox.TabIndex < channelLabel.TabIndex);

            form.Save();
            Assert.Empty(saved);

            using var changed = NavigationRig.Created(new AppPreferencesForm("pl", _ => new SettingsSaveResult(SettingsSaveStatus.Saved), true, UpdateChannel.Stable, Save));
            changed.CheckUpdatesBox.Checked = false;
            changed.ChannelBox.SelectedIndex = 1;
            changed.Save();
            Assert.Equal([(false, UpdateChannel.Beta)], saved);
            Assert.Equal(DialogResult.OK, changed.DialogResult);
            Assert.False(changed.LanguageChanged);

            using var failing = NavigationRig.Created(new AppPreferencesForm("pl", _ => new SettingsSaveResult(SettingsSaveStatus.Saved), false, UpdateChannel.Beta,
                (_, _) => new SettingsSaveResult(SettingsSaveStatus.Failed, "disk")));
            failing.ChannelBox.SelectedIndex = 0;
            failing.Save();
            Assert.Equal(DialogResult.None, failing.DialogResult);
            Assert.NotEqual(Strings.PrefsScope, failing.StatusText);
        });
    }

    [Theory]
    [MemberData(nameof(BuiltInLanguages.Codes), MemberType = typeof(BuiltInLanguages))]
    public void The_update_windows_have_unique_access_keys_in_every_state(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            var problems = new List<string>();
            void Check(Form form, string state) =>
                problems.AddRange(NavigationRig.Duplicates(NavigationRig.FormAccessKeys(form)).Select(d => $"{form.GetType().Name} {state}: {d}"));

            using var offer = NavigationRig.Created(UpdateForm.ForOffer(Offer()));
            foreach (var close in new[] { Strings.AppUpdNotNow, Strings.AppUpdClose, Strings.AppUpdCancelDownload })
            {
                offer.CloseButton.Text = close;
                Check(offer, close);
            }

            using var check = NavigationRig.Created(UpdateForm.ForCheck());
            Check(check, "check");
            var manifest = new UpdateManifest("portable", "1.1.0", "1.0.0", @"C:\Apps\DSM Access", @"C:\Apps\DSM Access\dsm-access.exe", 1, @"C:\Temp\x\package", null);
            using var runner = NavigationRig.Created(new UpdateRunnerForm(manifest, @"C:\Temp\x"));
            Check(runner, "runner");
            Assert.Empty(problems);

            // The settings window: its new controls take letters no other control of the window uses.
            using var preferences = NavigationRig.Created(new AppPreferencesForm(language));
            var keys = NavigationRig.FormAccessKeys(preferences);
            foreach (var text in new[] { Strings.PrefsUpdatesCheck, Strings.PrefsChannelLabel })
            {
                var key = keys.Single(k => k.Text == text).Key;
                Assert.Single(keys, k => k.Key == key);
            }
        });
    }

    [Fact]
    public void Help_offers_the_check_for_updates_between_the_shortcuts_and_About()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session();
            using var hub = NavigationRig.Created(new MainHubForm(session));
            var help = hub.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().Last();

            Assert.Equal(["Skróty klawiszowe", "Sprawdź aktualizacje…", "O programie"], help.DropDownItems.OfType<ToolStripMenuItem>().Select(i => Strings.Plain(i.Text!)));
            Assert.Equal("Sprawdź aktualizacje…", help.DropDownItems[1].AccessibleName);
            Assert.Empty(NavigationRig.MenuDuplicates(help.DropDownItems));
        });
    }
}
