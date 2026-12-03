using System.Net;
using System.Text.RegularExpressions;

namespace DsmAccess.Core.Packages;

/// <summary>
/// Turns the descriptive texts of a package (the "changelog" and the description of the catalog and of an installed package) into plain lines
/// for a read-only text box. DSM sends the changelog as HTML (it starts like <c>&lt;p&gt;&lt;strong&gt;...</c>); a screen
/// reader user reads the box line by line, so paragraphs and list items become lines, list items start with "- ", the other tags are dropped,
/// entities are decoded and blank lines are removed. A text without HTML only gets its line breaks normalized.
/// </summary>
public static partial class PackageText
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>The readable form of <paramref name="text"/>, lines separated by CR LF; null when nothing readable is left.</summary>
    public static string? Readable(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var lines = LooksLikeHtml(text) ? FromHtml(text) : text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var kept = lines.Split('\n').Select(Collapse).Where(line => line.Length > 0).ToList();
        return kept.Count == 0 ? null : string.Join("\r\n", kept);
    }

    /// <summary>True when the text contains a tag (a name right after '&lt;') or a character entity; "a &lt; b" is not HTML.</summary>
    internal static bool LooksLikeHtml(string text) => TagPattern().IsMatch(text) || EntityPattern().IsMatch(text);

    private static string FromHtml(string html)
    {
        // In HTML a line break of the source is only a space; the structure comes from the tags.
        var text = html.Replace("\r", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\t', ' ');
        text = HiddenPattern().Replace(text, " ");
        text = BreakPattern().Replace(text, "\n");
        text = ItemPattern().Replace(text, "\n- ");
        text = BlockPattern().Replace(text, "\n");
        text = TagPattern().Replace(text, string.Empty);
        return WebUtility.HtmlDecode(text);
    }

    private static string Collapse(string line) => SpacePattern().Replace(line.Replace(' ', ' '), " ").Trim();

    // As in HTML, the tag name follows '<' (or "</") directly, so "a < b and c > d" is text.
    [GeneratedRegex(@"</?[a-z][a-z0-9]*(\s[^<>]*)?/?\s*>", Options)]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"&(#[0-9]{1,7}|#x[0-9a-f]{1,6}|[a-z][a-z0-9]{1,31});", Options)]
    private static partial Regex EntityPattern();

    [GeneratedRegex(@"<(script|style)\b[^>]*>.*?</\1\s*>", Options | RegexOptions.Singleline)]
    private static partial Regex HiddenPattern();

    [GeneratedRegex(@"<br\b[^>]*>", Options)]
    private static partial Regex BreakPattern();

    [GeneratedRegex(@"<li\b[^>]*>", Options)]
    private static partial Regex ItemPattern();

    [GeneratedRegex(@"</?(p|div|ul|ol|li|h[1-6]|tr|table|blockquote|pre|section|article|header|footer|dl|dt|dd)\b[^>]*>", Options)]
    private static partial Regex BlockPattern();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex SpacePattern();
}
