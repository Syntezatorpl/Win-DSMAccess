using System.Globalization;
using System.Text;

namespace DsmAccess.WinForms;

/// <summary>
/// The placeholders of a text from a language file: <c>{name}</c> or <c>{name:format}</c> is replaced by the value passed under that name,
/// formatted as C# string interpolation does (the current culture, the format after the colon); <c>{{</c> and <c>}}</c> are braces.
/// </summary>
internal static class TextTemplate
{
    /// <summary>The names of the placeholders of <paramref name="template"/>, or null when its braces are not well formed.</summary>
    public static IReadOnlySet<string>? Placeholders(string template)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        return Scan(template, null, [], names) ? names : null;
    }

    /// <summary>
    /// The text with every placeholder replaced. A placeholder without a value, or a template that is not well formed, stays as it is
    /// (a language file is checked against en.ini when it is loaded, so this does not happen with the files the program uses).
    /// </summary>
    public static string Format(string template, ReadOnlySpan<(string Name, object? Value)> values)
    {
        if (!template.Contains('{', StringComparison.Ordinal) && !template.Contains('}', StringComparison.Ordinal))
        {
            return template;
        }

        var result = new StringBuilder(template.Length + 32);
        return Scan(template, result, values, null) ? result.ToString() : template;
    }

    private static bool Scan(string template, StringBuilder? result, ReadOnlySpan<(string Name, object? Value)> values, HashSet<string>? names)
    {
        for (var i = 0; i < template.Length; i++)
        {
            var c = template[i];
            if (c == '}')
            {
                if (i + 1 < template.Length && template[i + 1] == '}')
                {
                    result?.Append('}');
                    i++;
                    continue;
                }

                return false;
            }

            if (c != '{')
            {
                result?.Append(c);
                continue;
            }

            if (i + 1 < template.Length && template[i + 1] == '{')
            {
                result?.Append('{');
                i++;
                continue;
            }

            var end = template.IndexOf('}', i + 1);
            if (end < 0)
            {
                return false;
            }

            var inner = template.AsSpan(i + 1, end - i - 1);
            var colon = inner.IndexOf(':');
            var name = colon < 0 ? inner : inner[..colon];
            var format = colon < 0 ? null : inner[(colon + 1)..].ToString();
            if (!IsName(name))
            {
                return false;
            }

            names?.Add(name.ToString());
            if (result is not null)
            {
                if (Find(values, name, out var value))
                {
                    result.Append(FormatValue(value, format));
                }
                else
                {
                    result.Append(template, i, end - i + 1);
                }
            }

            i = end;
        }

        return true;
    }

    private static bool Find(ReadOnlySpan<(string Name, object? Value)> values, ReadOnlySpan<char> name, out object? value)
    {
        foreach (var (n, v) in values)
        {
            if (name.SequenceEqual(n))
            {
                value = v;
                return true;
            }
        }

        value = null;
        return false;
    }

    /// <summary>As an interpolated string formats a value: IFormattable with the current culture, null as nothing.</summary>
    private static string FormatValue(object? value, string? format) => value switch
    {
        null => string.Empty,
        string s => s,
        IFormattable f => f.ToString(format, CultureInfo.CurrentCulture),
        _ => value.ToString() ?? string.Empty,
    };

    private static bool IsName(ReadOnlySpan<char> name)
    {
        if (name.IsEmpty || !(char.IsAsciiLetter(name[0]) || name[0] == '_'))
        {
            return false;
        }

        foreach (var c in name)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_')
            {
                return false;
            }
        }

        return true;
    }
}
