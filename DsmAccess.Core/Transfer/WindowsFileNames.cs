using System.Globalization;
using System.Text;

namespace DsmAccess.Core.Transfer;

/// <summary>
/// Windows rules for one file name, in two roles that are deliberately kept apart:
/// <list type="bullet">
/// <item><see cref="Suggest"/> turns a name that someone else chose (a NAS item, a camera, a backup entry) into a name that is safe
/// to PROPOSE in a save dialog. Changing it is fine because the user sees the proposal and decides.</item>
/// <item><see cref="DestinationPath"/> judges a destination the USER chose. It is never adjusted: a name Windows would change or
/// misread is refused with the reason, so the file never lands under a different name than the one the user confirmed.</item>
/// </list>
/// </summary>
public static class WindowsFileNames
{
    /// <summary>NTFS limit of one path component, in UTF-16 code units.</summary>
    public const int MaxComponentLength = 255;

    /// <summary>
    /// Longest proposed name. Well below <see cref="MaxComponentLength"/> so that the folder chosen in the dialog still fits in the
    /// classic 260-character limit of the common file dialogs in most cases, and so that a proposal never needs shortening for the
    /// temporary file (<see cref="TemporaryDownloadFiles"/>).
    /// </summary>
    public const int MaxSuggestedLength = 200;

    /// <summary>Characters Windows file systems refuse in a name (the separators are included: a name has no folders).</summary>
    private static readonly char[] ForbiddenInName = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    private static readonly HashSet<string> ReservedDeviceNames = BuildReservedNames();

    private static HashSet<string> BuildReservedNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" };
        foreach (var digit in "0123456789¹²³")
        {
            names.Add("COM" + digit);
            names.Add("LPT" + digit);
        }

        return names;
    }

    /// <summary>
    /// True when Windows treats the name as a device: the part before the first dot (trailing spaces ignored) is CON, PRN, AUX, NUL,
    /// CONIN$, CONOUT$, COM0-9, LPT0-9 or COM/LPT with a superscript digit, whatever the case and whatever the extension ("NUL.txt").
    /// </summary>
    public static bool IsReservedDeviceName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        var stem = (dot < 0 ? name : name[..dot]).TrimEnd(' ');
        return ReservedDeviceNames.Contains(stem);
    }

    /// <summary>True for a character a Windows file name cannot contain (reserved punctuation, separators and control characters).</summary>
    public static bool IsForbiddenInName(char c) => c < ' ' || Array.IndexOf(ForbiddenInName, c) >= 0;

    /// <summary>
    /// A name for a save dialog made from <paramref name="nasName"/>. Deterministic and always a valid single Windows name:
    /// forbidden characters, control characters, unpaired surrogates and bidirectional override characters (which can make
    /// "gnp.exe" display as "exe.png") become "_"; the text is normalised to NFC (names created on macOS are often decomposed);
    /// leading and trailing spaces and trailing dots are removed; a device name gets a "_" prefix; a name longer than
    /// <see cref="MaxSuggestedLength"/> is shortened at a character boundary and keeps a short extension. An empty result becomes
    /// <paramref name="fallback"/>.
    /// </summary>
    public static string Suggest(string? nasName, string fallback = "download")
    {
        var name = Finish(Clean(nasName));
        if (name.Length == 0)
        {
            name = Finish(Clean(fallback));
        }

        return name.Length == 0 ? "download" : name;
    }

    private static string Finish(string cleaned)
    {
        if (cleaned.Length == 0)
        {
            return cleaned;
        }

        if (IsReservedDeviceName(cleaned))
        {
            cleaned = "_" + cleaned;
        }

        return Shorten(cleaned, MaxSuggestedLength);
    }

    private static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                builder.Append(c).Append(text[++i]);
            }
            else if (char.IsSurrogate(c) || IsForbiddenInName(c) || IsInvisibleControl(c))
            {
                builder.Append('_');
            }
            else
            {
                builder.Append(c);
            }
        }

        var normalised = builder.ToString().Normalize(NormalizationForm.FormC);
        return normalised.Trim(' ').TrimEnd('.', ' ');
    }

    /// <summary>DEL, the C1 controls and the bidirectional embedding/override/isolate characters.</summary>
    private static bool IsInvisibleControl(char c) =>
        c == '\u007f' || c is >= '\u0080' and <= '\u009f' || c is '‎' or '‏' || c is >= '‪' and <= '‮' || c is >= '⁦' and <= '⁩';

    /// <summary>
    /// Cuts <paramref name="name"/> to at most <paramref name="max"/> UTF-16 code units at a text-element boundary (a surrogate pair or
    /// a base character with its combining marks is never split), keeping an extension of up to 16 characters.
    /// </summary>
    internal static string Shorten(string name, int max)
    {
        if (name.Length <= max)
        {
            return name;
        }

        var extension = Path.GetExtension(name);
        if (extension.Length is 0 or > 16 || extension.Length >= max)
        {
            extension = string.Empty;
        }

        var stem = TakeTextElements(name[..^extension.Length], max - extension.Length).TrimEnd('.', ' ');
        return stem.Length == 0 ? "download" + extension : stem + extension;
    }

    internal static string TakeTextElements(string text, int maxUnits)
    {
        var builder = new StringBuilder();
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext())
        {
            var element = (string)enumerator.Current;
            if (builder.Length + element.Length > maxUnits)
            {
                break;
            }

            builder.Append(element);
        }

        return builder.ToString();
    }
}
