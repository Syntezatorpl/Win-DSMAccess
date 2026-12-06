using System.Text;
using System.Text.RegularExpressions;

namespace DsmAccess.Core.Updates;

/// <summary>The changes of one version, as plain text that a screen reader reads line by line.</summary>
/// <param name="Date">The text in parentheses after the version in the heading, such as "2026-12-04"; null when there is none.</param>
public sealed record ChangelogSection(ReleaseVersion Version, string? Date, string Text);

/// <summary>
/// Reads CHANGELOG.md: every "## &lt;version&gt; (&lt;date&gt;)" heading begins the changes of that version; "## Unreleased" and other headings
/// that are not a version are left out. The Markdown of the file is turned into plain text: a line wrapped in the file becomes one line, an
/// item of a list keeps its "- ", and emphasis, code marks and the addresses of links are dropped.
/// </summary>
public static partial class Changelog
{
    /// <summary>Every version section of <paramref name="markdown"/>, in the order of the file.</summary>
    public static IReadOnlyList<ChangelogSection> Parse(string markdown)
    {
        var sections = new List<ChangelogSection>();
        ReleaseVersion? version = null;
        string? date = null;
        var body = new List<string>();

        void Flush()
        {
            if (version is not null)
            {
                sections.Add(new ChangelogSection(version, date, ToPlainText(string.Join('\n', body))));
            }

            body.Clear();
        }

        foreach (var line in Lines(markdown))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal) || line == "##")
            {
                Flush();
                var heading = VersionHeading().Match(line);
                version = heading.Success ? ReleaseVersion.Parse(heading.Groups["version"].Value) : null;
                date = heading.Success && heading.Groups["date"].Success ? heading.Groups["date"].Value.Trim() : null;
                continue;
            }

            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                Flush();
                version = null; // the title of the file
                continue;
            }

            body.Add(line);
        }

        Flush();
        return sections;
    }

    /// <summary>
    /// The sections after <paramref name="installed"/> up to <paramref name="target"/> that the channel offers, newest first: everything an
    /// update from the installed version brings.
    /// </summary>
    public static IReadOnlyList<ChangelogSection> Between(IEnumerable<ChangelogSection> sections, UpdateChannel channel, ReleaseVersion installed, ReleaseVersion target) =>
        [.. sections
            .Where(s => s.Version > installed && s.Version <= target && (channel == UpdateChannel.Beta || s.Version.IsStable))
            .GroupBy(s => s.Version)
            .Select(g => g.First())
            .OrderByDescending(s => s.Version)];

    /// <summary>
    /// Plain text of a piece of Markdown, lines separated by CR LF as a Windows text box needs: paragraphs and list items joined into one
    /// line each, headings without "#", inline marks removed, links reduced to their text.
    /// </summary>
    public static string ToPlainText(string markdown)
    {
        var output = new List<string>();
        var current = new StringBuilder();
        var inFence = false;

        void FlushLine()
        {
            if (current.Length > 0)
            {
                output.Add(Inline(current.ToString()));
                current.Clear();
            }
        }

        void Blank()
        {
            FlushLine();
            if (output.Count > 0 && output[^1].Length > 0)
            {
                output.Add(string.Empty);
            }
        }

        foreach (var raw in Lines(markdown))
        {
            var trimmed = raw.Trim();
            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                FlushLine();
                inFence = !inFence;
                continue;
            }

            if (inFence)
            {
                output.Add(raw.TrimEnd());
                continue;
            }

            if (trimmed.Length == 0)
            {
                Blank();
                continue;
            }

            if (trimmed.StartsWith('#'))
            {
                Blank();
                output.Add(Inline(trimmed.TrimStart('#').Trim()));
                continue;
            }

            if (ListItem().Match(trimmed) is { Success: true } item)
            {
                FlushLine();
                current.Append("- ").Append(item.Groups["text"].Value.Trim());
                continue;
            }

            if (current.Length > 0)
            {
                current.Append(' ');
            }

            current.Append(trimmed);
        }

        FlushLine();
        while (output.Count > 0 && output[^1].Length == 0)
        {
            output.RemoveAt(output.Count - 1);
        }

        return string.Join("\r\n", output);
    }

    private static IEnumerable<string> Lines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    private static string Inline(string text)
    {
        text = Image().Replace(text, "${text}");
        text = Link().Replace(text, "${text}");
        text = AutoLink().Replace(text, "${url}");
        text = text.Replace("**", string.Empty, StringComparison.Ordinal).Replace("__", string.Empty, StringComparison.Ordinal);
        text = text.Replace("`", string.Empty, StringComparison.Ordinal);
        return Escaped().Replace(text, "${char}");
    }

    [GeneratedRegex(@"^##\s+v?(?<version>[0-9][0-9A-Za-z.+-]*)(?:\s+\((?<date>[^)]*)\))?\s*$")]
    private static partial Regex VersionHeading();

    [GeneratedRegex(@"^(?:[-*+]|\d{1,3}[.)])\s+(?<text>.*)$")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"!\[(?<text>[^\]]*)\]\([^)]*\)")]
    private static partial Regex Image();

    [GeneratedRegex(@"\[(?<text>[^\]]+)\]\([^)]*\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"<(?<url>https?://[^>\s]+)>")]
    private static partial Regex AutoLink();

    [GeneratedRegex(@"\\(?<char>[\\`*_{}\[\]()#+\-.!>])")]
    private static partial Regex Escaped();
}
