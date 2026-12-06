using System.Text;
using System.Text.RegularExpressions;

namespace DsmAccess.WinForms;

/// <summary>
/// One language file, <c>Languages\&lt;code&gt;.ini</c>: the metadata of its <c>[Language]</c> section and the texts of all other sections.
/// The format is described in the header of <c>en.ini</c> and in TRANSLATING.md:
/// <list type="bullet">
/// <item><c>Key=Text</c>; spaces around the key and the text are left out; the sections only group the texts.</item>
/// <item>Escapes: <c>\n</c> line break (CR LF, as Windows text boxes need), <c>\s</c> space, <c>\\</c> backslash. A line that ends
/// with an odd number of backslashes continues on the next line, without that line's leading spaces.</item>
/// <item>Lines starting with <c>;</c> or <c>#</c> are comments.</item>
/// </list>
/// A line that cannot be read is skipped and reported in <see cref="Problems"/>; reading never throws for the content of a file.
/// </summary>
internal sealed partial class LanguageFile
{
    public const string MetadataSection = "Language";

    private LanguageFile(IReadOnlyDictionary<string, string> metadata, IReadOnlyDictionary<string, string> texts, IReadOnlyList<string> problems)
    {
        Metadata = metadata;
        Texts = texts;
        Problems = problems;
    }

    /// <summary>The entries of the <c>[Language]</c> section: <c>Code</c>, <c>Name</c>, <c>Culture</c>.</summary>
    public IReadOnlyDictionary<string, string> Metadata { get; }

    /// <summary>The texts by key, unescaped, in file order.</summary>
    public IReadOnlyDictionary<string, string> Texts { get; }

    /// <summary>Lines that were skipped or are suspicious, with their line numbers. Empty for a correct file.</summary>
    public IReadOnlyList<string> Problems { get; }

    public string? Code => Metadata.GetValueOrDefault("Code");

    public string? Name => Metadata.GetValueOrDefault("Name");

    public string? Culture => Metadata.GetValueOrDefault("Culture");

    /// <summary>A language code as used for the file name: "en", "pl", "pt-BR".</summary>
    public static bool IsValidCode(string? code) => code is not null && CodePattern().IsMatch(code);

    public static LanguageFile Parse(string content)
    {
        var metadata = new Dictionary<string, string>(StringComparer.Ordinal);
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        var problems = new List<string>();
        string? section = null;
        var lines = content.TrimStart('﻿').ReplaceLineEndings("\n").Split('\n');

        for (var i = 0; i < lines.Length; i++)
        {
            var lineNumber = i + 1;
            var line = lines[i].Trim();
            if (line.Length == 0 || line[0] is ';' or '#')
            {
                continue;
            }

            if (line[0] == '[')
            {
                if (line[^1] != ']' || line.Length < 3)
                {
                    problems.Add($"Line {lineNumber}: a section name must be written as [Name].");
                    section = null;
                    continue;
                }

                section = line[1..^1].Trim();
                continue;
            }

            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                problems.Add($"Line {lineNumber}: expected Key=Text.");
                continue;
            }

            var key = line[..equals].Trim();
            var raw = new StringBuilder(line[(equals + 1)..].TrimStart());
            while (EndsWithContinuation(raw) && i + 1 < lines.Length)
            {
                raw.Length--;
                raw.Append(lines[++i].Trim());
            }

            if (!KeyPattern().IsMatch(key))
            {
                problems.Add($"Line {lineNumber}: \"{key}\" is not a valid key.");
                continue;
            }

            if (section is null)
            {
                problems.Add($"Line {lineNumber}: the key {key} is outside a section.");
                continue;
            }

            var value = Unescape(raw.ToString(), out var badEscape);
            if (badEscape is not null)
            {
                problems.Add($"Line {lineNumber}: unknown escape \"{badEscape}\" in {key}; use \\n, \\s or \\\\.");
            }

            var target = section == MetadataSection ? metadata : texts;
            if (!target.TryAdd(key, value))
            {
                problems.Add($"Line {lineNumber}: the key {key} appears more than once; the first one is used.");
            }
        }

        if (!IsValidCode(metadata.GetValueOrDefault("Code")))
        {
            problems.Add("The [Language] section has no valid Code, such as Code=en.");
        }

        if (string.IsNullOrWhiteSpace(metadata.GetValueOrDefault("Name")))
        {
            problems.Add("The [Language] section has no Name, such as Name=English.");
        }

        return new LanguageFile(metadata, texts, problems);
    }

    /// <summary>True when the text ends with an odd number of backslashes: the last one joins the next line.</summary>
    private static bool EndsWithContinuation(StringBuilder raw)
    {
        var count = 0;
        for (var i = raw.Length - 1; i >= 0 && raw[i] == '\\'; i--)
        {
            count++;
        }

        return count % 2 == 1;
    }

    private static string Unescape(string raw, out string? badEscape)
    {
        badEscape = null;
        if (!raw.Contains('\\', StringComparison.Ordinal))
        {
            return raw;
        }

        var result = new StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (c != '\\' || i + 1 >= raw.Length)
            {
                result.Append(c);
                continue;
            }

            var next = raw[++i];
            switch (next)
            {
                case 'n':
                    result.Append("\r\n");
                    break;
                case 's':
                    result.Append(' ');
                    break;
                case '\\':
                    result.Append('\\');
                    break;
                default:
                    badEscape ??= "\\" + next;
                    result.Append('\\').Append(next);
                    break;
            }
        }

        return result.ToString();
    }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z0-9_]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"^[a-z]{2,3}(-[A-Za-z0-9]{2,8})*$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}
