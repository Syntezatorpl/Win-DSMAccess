namespace DsmAccess.Core.Transfer;

/// <summary>Why a destination chosen by the user cannot be written to as typed.</summary>
public enum DestinationProblem
{
    /// <summary>No path at all.</summary>
    Empty,

    /// <summary>The path names a folder or ends with a separator or "." / ".." instead of a file name.</summary>
    NoFileName,

    /// <summary>A device namespace path (<c>\\.\</c>, <c>\\?\GLOBALROOT</c>, a volume GUID path) instead of a drive or share path.</summary>
    DeviceNamespace,

    /// <summary>A character Windows forbids in a name, an alternate data stream ("name:stream") or a drive-relative path ("C:name").</summary>
    InvalidCharacter,

    /// <summary>A component ends with a space or a dot: Windows would silently save the file under another name.</summary>
    TrailingDotOrSpace,

    /// <summary>A component is a DOS device name (CON, NUL, COM1, "nul.txt"...).</summary>
    ReservedName,

    /// <summary>A component is longer than 255 characters.</summary>
    NameTooLong,

    /// <summary>The whole path is longer than <see cref="DestinationPath.MaxPathLength"/> or cannot be resolved.</summary>
    PathTooLong,

    /// <summary>The path is an existing folder.</summary>
    IsDirectory,
}

/// <summary>
/// The destination chosen by the user was refused as typed. Nothing was created and nothing was changed: the program never
/// "fixes" a name the user confirmed, because the saved file would then not be where the confirmation said.
/// </summary>
public sealed class InvalidDestinationException : IOException
{
    public InvalidDestinationException(DestinationProblem problem, string? component, string path)
        : base(Describe(problem, component, path))
    {
        Problem = problem;
        Component = component;
        DestinationText = path;
    }

    public DestinationProblem Problem { get; }

    /// <summary>The offending path component (file or folder name), when the problem is about one.</summary>
    public string? Component { get; }

    /// <summary>The destination as it was given.</summary>
    public string DestinationText { get; }

    private static string Describe(DestinationProblem problem, string? component, string path) =>
        $"The destination \"{path}\" cannot be used as typed: {problem}" + (component is null ? "." : $" (\"{component}\").");
}

/// <summary>Result of <see cref="DestinationPath.Check"/>.</summary>
public readonly record struct DestinationCheck(DestinationProblem? Problem, string? Component)
{
    public bool IsValid => Problem is null;
}

/// <summary>
/// Validation of a destination file path that the user chose explicitly (SaveFileDialog or typed). Unlike
/// <see cref="WindowsFileNames.Suggest"/> it never rewrites anything: it either accepts the path exactly as given or says why not.
/// </summary>
public static class DestinationPath
{
    /// <summary>
    /// Longest accepted full path, in UTF-16 code units. The Win32 limit is 32,767 for extended paths; the margin leaves room for
    /// the temporary file name and the <c>\\?\</c> prefix the runtime adds for paths above the classic 260 characters.
    /// </summary>
    public const int MaxPathLength = 32_000;

    /// <summary>Checks the path text as given; touches the file system only to see whether the path is an existing folder.</summary>
    public static DestinationCheck Check(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new DestinationCheck(DestinationProblem.Empty, null);
        }

        var rest = path;
        if (StartsWithDeviceNamespace(rest))
        {
            return new DestinationCheck(DestinationProblem.DeviceNamespace, null);
        }

        if (HasExtendedPrefix(rest))
        {
            rest = rest[4..];
            if (rest.StartsWith("UNC\\", StringComparison.OrdinalIgnoreCase))
            {
                rest = "\\\\" + rest[4..];
            }
            else if (!(rest.Length >= 3 && char.IsAsciiLetter(rest[0]) && rest[1] == ':' && IsSeparator(rest[2])))
            {
                return new DestinationCheck(DestinationProblem.DeviceNamespace, null);
            }
        }

        var components = SplitComponents(rest, out var problem);
        if (problem is { } rootProblem)
        {
            return new DestinationCheck(rootProblem, null);
        }

        if (components.Count == 0 || IsDotSegment(components[^1]) || rest.EndsWith('\\') || rest.EndsWith('/'))
        {
            return new DestinationCheck(DestinationProblem.NoFileName, null);
        }

        foreach (var component in components)
        {
            if (IsDotSegment(component))
            {
                continue; // resolved by GetFullPath; it never becomes a name
            }

            if (component.Any(WindowsFileNames.IsForbiddenInName))
            {
                return new DestinationCheck(DestinationProblem.InvalidCharacter, component);
            }

            if (component[^1] is ' ' or '.')
            {
                return new DestinationCheck(DestinationProblem.TrailingDotOrSpace, component);
            }

            if (WindowsFileNames.IsReservedDeviceName(component))
            {
                return new DestinationCheck(DestinationProblem.ReservedName, component);
            }

            if (component.Length > WindowsFileNames.MaxComponentLength)
            {
                return new DestinationCheck(DestinationProblem.NameTooLong, component);
            }
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (PathTooLongException)
        {
            return new DestinationCheck(DestinationProblem.PathTooLong, null);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return new DestinationCheck(DestinationProblem.InvalidCharacter, null);
        }

        if (full.Length > MaxPathLength)
        {
            return new DestinationCheck(DestinationProblem.PathTooLong, null);
        }

        return Directory.Exists(full) ? new DestinationCheck(DestinationProblem.IsDirectory, null) : default;
    }

    /// <summary>The full path of a valid destination, exactly as the user typed it (only made absolute); otherwise <see cref="InvalidDestinationException"/>.</summary>
    /// <exception cref="InvalidDestinationException">The destination cannot be used as typed. Nothing was created.</exception>
    public static string Require(string? path)
    {
        var check = Check(path);
        if (!check.IsValid)
        {
            throw new InvalidDestinationException(check.Problem!.Value, check.Component, path ?? string.Empty);
        }

        return Path.GetFullPath(path!);
    }

    private static bool IsSeparator(char c) => c is '\\' or '/';

    private static bool IsDotSegment(string component) => component is "." or "..";

    private static bool StartsWithDeviceNamespace(string path) =>
        path.StartsWith(@"\\.\", StringComparison.Ordinal) || path.StartsWith("//./", StringComparison.Ordinal);

    private static bool HasExtendedPrefix(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith("//?/", StringComparison.Ordinal);

    /// <summary>
    /// Splits the path below its root into components. The root (<c>C:\</c>, <c>\\server\share\</c>, a leading separator) is checked and
    /// dropped; a drive letter without a separator ("C:name") is a drive-relative path and refused.
    /// </summary>
    private static List<string> SplitComponents(string path, out DestinationProblem? problem)
    {
        problem = null;
        var rest = path;
        var skipUncParts = 0;
        if (rest.Length >= 2 && char.IsAsciiLetter(rest[0]) && rest[1] == ':')
        {
            if (rest.Length == 2 || !IsSeparator(rest[2]))
            {
                problem = DestinationProblem.InvalidCharacter;
                return [];
            }

            rest = rest[3..];
        }
        else if (rest.Length >= 2 && IsSeparator(rest[0]) && IsSeparator(rest[1]))
        {
            skipUncParts = 2; // server and share
            rest = rest[2..];
        }

        var all = rest.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).ToList();
        if (skipUncParts > 0)
        {
            if (all.Count <= skipUncParts)
            {
                problem = DestinationProblem.NoFileName;
                return [];
            }

            all.RemoveRange(0, skipUncParts);
        }

        return all;
    }
}
