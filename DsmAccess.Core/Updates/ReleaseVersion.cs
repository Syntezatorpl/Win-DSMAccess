namespace DsmAccess.Core.Updates;

/// <summary>
/// A version of the program in the Semantic Versioning 2.0.0 form used by its tags and <c>&lt;Version&gt;</c>: <c>1.2.3</c> or
/// <c>1.2.3-beta.1</c>, optionally with build metadata after "+", which the comparison ignores. A version with a pre-release part, such as
/// a beta, comes before the release of the same numbers: 1.1.0-beta.2 &lt; 1.1.0.
/// </summary>
public sealed class ReleaseVersion : IComparable<ReleaseVersion>, IEquatable<ReleaseVersion>
{
    private readonly string[] _prerelease;

    private ReleaseVersion(int major, int minor, int patch, string[] prerelease)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        _prerelease = prerelease;
    }

    public int Major { get; }

    public int Minor { get; }

    public int Patch { get; }

    /// <summary>"beta.1" for 1.2.3-beta.1; empty for a release.</summary>
    public string Prerelease => string.Join('.', _prerelease);

    /// <summary>True for a version without a pre-release part: the only versions the stable update channel offers.</summary>
    public bool IsStable => _prerelease.Length == 0;

    /// <summary>
    /// Reads "1.2.3", "1.2.3-beta.1" or "1.2.3+build"; a leading "v" (as in a tag, "v1.2.3") is accepted. Numbers have no leading zeros, as
    /// Semantic Versioning requires. Anything else is null.
    /// </summary>
    public static ReleaseVersion? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var value = text.Length > 1 && text[0] is 'v' or 'V' ? text[1..] : text;
        var plus = value.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0)
        {
            if (!ValidIdentifiers(value[(plus + 1)..], numericRule: false))
            {
                return null;
            }

            value = value[..plus];
        }

        string[] prerelease = [];
        var dash = value.IndexOf('-', StringComparison.Ordinal);
        if (dash >= 0)
        {
            var part = value[(dash + 1)..];
            if (!ValidIdentifiers(part, numericRule: true))
            {
                return null;
            }

            prerelease = part.Split('.');
            value = value[..dash];
        }

        var numbers = value.Split('.');
        if (numbers.Length != 3
            || !TryNumber(numbers[0], out var major)
            || !TryNumber(numbers[1], out var minor)
            || !TryNumber(numbers[2], out var patch))
        {
            return null;
        }

        return new ReleaseVersion(major, minor, patch, prerelease);
    }

    public int CompareTo(ReleaseVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var numbers = (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));
        if (numbers != 0)
        {
            return numbers;
        }

        // A release ranks above every pre-release of the same numbers.
        if (_prerelease.Length == 0 || other._prerelease.Length == 0)
        {
            return other._prerelease.Length.CompareTo(_prerelease.Length);
        }

        for (var i = 0; i < Math.Min(_prerelease.Length, other._prerelease.Length); i++)
        {
            var result = CompareIdentifier(_prerelease[i], other._prerelease[i]);
            if (result != 0)
            {
                return result;
            }
        }

        return _prerelease.Length.CompareTo(other._prerelease.Length);
    }

    public bool Equals(ReleaseVersion? other) => CompareTo(other) == 0;

    public override bool Equals(object? obj) => obj is ReleaseVersion other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch, Prerelease);

    /// <summary>"1.2.3" or "1.2.3-beta.1", without build metadata: the form used in the names of the release files.</summary>
    public override string ToString() => IsStable ? $"{Major}.{Minor}.{Patch}" : $"{Major}.{Minor}.{Patch}-{Prerelease}";

    public static bool operator <(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) >= 0;

    private static int CompareIdentifier(string left, string right)
    {
        var leftNumeric = IsNumeric(left);
        var rightNumeric = IsNumeric(right);
        if (leftNumeric && rightNumeric)
        {
            // Compared as numbers of any length: a longer number without leading zeros is larger.
            return left.Length != right.Length ? left.Length.CompareTo(right.Length) : string.CompareOrdinal(left, right);
        }

        if (leftNumeric != rightNumeric)
        {
            return leftNumeric ? -1 : 1; // numeric identifiers rank below alphanumeric ones
        }

        return string.CompareOrdinal(left, right);
    }

    private static bool TryNumber(string text, out int value)
    {
        value = 0;
        return text.Length is > 0 and <= 9 && IsNumeric(text) && (text.Length == 1 || text[0] != '0') && int.TryParse(text, out value);
    }

    private static bool IsNumeric(string text) => text.Length > 0 && text.All(char.IsAsciiDigit);

    /// <summary>Dot-separated, non-empty identifiers of ASCII letters, digits and "-"; numeric pre-release identifiers without leading zeros.</summary>
    private static bool ValidIdentifiers(string text, bool numericRule)
    {
        if (text.Length == 0)
        {
            return false;
        }

        foreach (var identifier in text.Split('.'))
        {
            if (identifier.Length == 0 || !identifier.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            {
                return false;
            }

            if (numericRule && identifier.Length > 1 && identifier[0] == '0' && IsNumeric(identifier))
            {
                return false;
            }
        }

        return true;
    }
}
