namespace DsmAccess.Tests.TestSupport;

/// <summary>
/// The calls <c>L("Key", ("name", value), ...)</c> of the string table's source files: the key and the names of the values each call
/// passes. A small C# scanner, enough for these files: it skips comments, character literals and every kind of string literal,
/// including interpolated strings with nested strings in their holes, so a comma or a parenthesis inside a literal never counts.
/// </summary>
public static class TextCalls
{
    public sealed record Call(string File, int Line, string Key, IReadOnlyList<string> Names);

    /// <summary>The folder of the repository: the nearest parent of the test output that holds DsmAccess.sln.</summary>
    public static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DsmAccess.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("The tests must run from a build inside the repository: DsmAccess.sln was not found above " + AppContext.BaseDirectory);
    }

    public static IReadOnlyList<Call> In(string file)
    {
        var source = File.ReadAllText(file);
        var calls = new List<Call>();
        var i = 0;
        while (i < source.Length)
        {
            var skipped = Skip(source, i);
            if (skipped != i)
            {
                i = skipped;
                continue;
            }

            if (source[i] == 'L' && i + 1 < source.Length && source[i + 1] == '(' && (i == 0 || !IsIdentifierChar(source[i - 1]))
                && i + 2 < source.Length && source[i + 2] == '"')
            {
                var arguments = Arguments(source, i + 1, out var end);
                var key = Literal(arguments[0]);
                var names = arguments.Skip(1).Select(TupleName).ToList();
                calls.Add(new Call(Path.GetFileName(file), source.AsSpan(0, i).Count('\n') + 1, key, names));
                i = end;
                continue;
            }

            i++;
        }

        return calls;
    }

    /// <summary>The top-level arguments of the call whose '(' is at <paramref name="open"/>.</summary>
    private static List<string> Arguments(string source, int open, out int end)
    {
        var arguments = new List<string>();
        var depth = 0;
        var start = open + 1;
        var i = open;
        while (true)
        {
            var skipped = Skip(source, i);
            if (skipped != i)
            {
                i = skipped;
                continue;
            }

            var c = source[i];
            if (c is '(' or '[' or '{')
            {
                depth++;
            }
            else if (c is ')' or ']' or '}')
            {
                depth--;
                if (depth == 0)
                {
                    arguments.Add(source[start..i].Trim());
                    end = i + 1;
                    return arguments;
                }
            }
            else if (c == ',' && depth == 1)
            {
                arguments.Add(source[start..i].Trim());
                start = i + 1;
            }

            i++;
        }
    }

    /// <summary>"name" of an argument ("name", value).</summary>
    private static string TupleName(string argument)
    {
        if (!argument.StartsWith("(\"", StringComparison.Ordinal))
        {
            throw new FormatException("Expected (\"name\", value): " + argument);
        }

        return Literal(argument[1..argument.IndexOf('"', 2)] + "\"");
    }

    private static string Literal(string text) =>
        text.Length >= 2 && text[0] == '"' && text[^1] == '"' ? text[1..^1] : throw new FormatException("Expected a string literal: " + text);

    private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '.';

    /// <summary>The index after a comment, a character literal or a string literal at <paramref name="i"/>; <paramref name="i"/> otherwise.</summary>
    private static int Skip(string s, int i)
    {
        if (s[i] == '/' && i + 1 < s.Length && s[i + 1] == '/')
        {
            var end = s.IndexOf('\n', i);
            return end < 0 ? s.Length : end;
        }

        if (s[i] == '/' && i + 1 < s.Length && s[i + 1] == '*')
        {
            return s.IndexOf("*/", i + 2, StringComparison.Ordinal) + 2;
        }

        if (s[i] == '\'')
        {
            var j = i + 1;
            while (s[j] != '\'')
            {
                j += s[j] == '\\' ? 2 : 1;
            }

            return j + 1;
        }

        var k = i;
        var interpolated = false;
        var verbatim = false;
        while (k < s.Length && s[k] is '$' or '@')
        {
            interpolated |= s[k] == '$';
            verbatim |= s[k] == '@';
            k++;
        }

        if (k >= s.Length || s[k] != '"' || (k > i && i > 0 && IsIdentifierChar(s[i - 1])))
        {
            return i;
        }

        if (s.AsSpan(k).StartsWith("\"\"\""))
        {
            var quotes = 3;
            while (s[k + quotes] == '"')
            {
                quotes++;
            }

            return s.IndexOf(new string('"', quotes), k + quotes, StringComparison.Ordinal) + quotes;
        }

        k++;
        while (true)
        {
            var c = s[k];
            if (c == '"')
            {
                if (verbatim && k + 1 < s.Length && s[k + 1] == '"')
                {
                    k += 2;
                    continue;
                }

                return k + 1;
            }

            if (c == '\\' && !verbatim)
            {
                k += 2;
                continue;
            }

            if (interpolated && c == '{')
            {
                if (s[k + 1] == '{')
                {
                    k += 2;
                    continue;
                }

                // A hole: up to its closing brace, skipping nested literals.
                var depth = 0;
                k++;
                while (true)
                {
                    var skipped = Skip(s, k);
                    if (skipped != k)
                    {
                        k = skipped;
                        continue;
                    }

                    if (s[k] is '(' or '[' or '{')
                    {
                        depth++;
                    }
                    else if (s[k] is ')' or ']')
                    {
                        depth--;
                    }
                    else if (s[k] == '}')
                    {
                        if (depth == 0)
                        {
                            break;
                        }

                        depth--;
                    }

                    k++;
                }
            }

            k++;
        }
    }
}
