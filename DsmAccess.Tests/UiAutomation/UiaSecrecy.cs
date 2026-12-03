using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;

namespace DsmAccess.Tests.UiAutomation;

/// <summary>What a control is for, as far as a diagnostic is concerned. Anything but <see cref="Status"/> and <see cref="Path"/> is hidden.</summary>
public enum UiaPurpose
{
    /// <summary>Not recognised: hidden, because a diagnostic must not guess that a free text box is harmless.</summary>
    Unknown,

    /// <summary>The program's own status or message box (sign-in status, password-change status); its text is written by the program, never by the user.</summary>
    Status,

    /// <summary>The path box of File Station.</summary>
    Path,

    Password,
    OneTimeCode,
    Token,
    EncryptionKey,
    RegistryCredential,
    SharingLink,
    EnvironmentValue,
}

/// <summary>
/// Decides, from what a control is FOR and not only from <c>IsPassword</c>, whether a diagnostic may read and print its value. The default is "hidden":
/// only the few boxes in <see cref="SafeNames"/> (texts the program writes itself) may show a value. A password that the user deliberately revealed
/// has <c>IsPassword = false</c> and the same name, so it stays hidden; so does an OTP box, which is never a password control.
/// </summary>
public static class UiaSecretPolicy
{
    /// <summary>Accessible names (Polish and English) of the boxes whose text is safe to print. Checked against <c>Strings</c> by a unit test.</summary>
    public static readonly IReadOnlyDictionary<string, UiaPurpose> SafeNames = new Dictionary<string, UiaPurpose>(StringComparer.Ordinal)
    {
        ["Stan"] = UiaPurpose.Status,
        ["Status"] = UiaPurpose.Status,
        ["Bieżąca ścieżka"] = UiaPurpose.Path,
        ["Current path"] = UiaPurpose.Path,
    };

    // Stems of the words that name a secret in the program's own texts (Polish and English), compared case-insensitively.
    private static readonly (string Stem, UiaPurpose Purpose)[] Stems =
    [
        ("otp", UiaPurpose.OneTimeCode),
        ("2fa", UiaPurpose.OneTimeCode),
        ("kod weryfik", UiaPurpose.OneTimeCode),
        ("verification code", UiaPurpose.OneTimeCode),
        ("token", UiaPurpose.Token),
        ("klucz", UiaPurpose.EncryptionKey),
        ("encryption key", UiaPurpose.EncryptionKey),
        ("rejestr", UiaPurpose.RegistryCredential),
        ("registry", UiaPurpose.RegistryCredential),
        ("adres linku", UiaPurpose.SharingLink),
        ("adresy zaznaczonych linków", UiaPurpose.SharingLink),
        ("urls of the selected links", UiaPurpose.SharingLink),
        ("link url", UiaPurpose.SharingLink),
        ("sharing link", UiaPurpose.SharingLink),
        ("sharing links", UiaPurpose.SharingLink),
        ("hasł", UiaPurpose.Password),
        ("password", UiaPurpose.Password),
        ("zmienn", UiaPurpose.EnvironmentValue), // "zmienna", "zmiennej": the value box is named like its label, "Wartość zmiennej 1"
        ("variable", UiaPurpose.EnvironmentValue),
    ];

    /// <summary>The purpose of a control by its accessible name; a password control (<paramref name="isPassword"/>) is always a password.</summary>
    public static UiaPurpose Classify(string? name, bool isPassword)
    {
        if (isPassword)
        {
            return UiaPurpose.Password;
        }

        if (name is null)
        {
            return UiaPurpose.Unknown;
        }

        if (SafeNames.TryGetValue(name, out var safe))
        {
            return safe;
        }

        foreach (var (stem, purpose) in Stems)
        {
            if (name.Contains(stem, StringComparison.CurrentCultureIgnoreCase))
            {
                return purpose;
            }
        }

        return UiaPurpose.Unknown;
    }

    private static readonly string[] MaskedStems = ["hasł", "password", "klucz szyfrowania", "klucza szyfrowania", "encryption key"];

    /// <summary>
    /// True for the accessible name of a WRITABLE field that must be a password control: a password or an encryption key (an OTP is typed in the clear on
    /// purpose; a registry or link user name is not a secret to mask). The program's own status boxes are never password fields.
    /// </summary>
    public static bool MustBeMasked(string? name) =>
        name is not null && !SafeNames.ContainsKey(name) && MaskedStems.Any(s => name.Contains(s, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>True only for the boxes in <see cref="SafeNames"/>. The value of any other control is not even read by a diagnostic.</summary>
    public static bool MayShowValue(string? name, bool isPassword) => !isPassword && name is not null && SafeNames.ContainsKey(name);

    /// <summary>The word a diagnostic prints instead of a hidden value: the reason, never a part of the value (not even its length).</summary>
    public static string HiddenText(UiaPurpose purpose) => purpose switch
    {
        UiaPurpose.Password => "[ukryte: hasło]",
        UiaPurpose.OneTimeCode => "[ukryte: kod jednorazowy]",
        UiaPurpose.Token => "[ukryte: token]",
        UiaPurpose.EncryptionKey => "[ukryte: klucz szyfrowania]",
        UiaPurpose.RegistryCredential => "[ukryte: dane rejestru]",
        UiaPurpose.SharingLink => "[ukryte: link udostępniania]",
        UiaPurpose.EnvironmentValue => "[ukryte: wartość zmiennej]",
        _ => "[ukryte]",
    };
}

/// <summary>
/// Removes secrets from any text a test is about to print: the exact values the test knows (every spelling a request or a log can have), then the
/// shapes that carry secrets in the program's traffic (query and body pairs, JSON members, cookies, authorization headers, the path of any URL).
/// It is a second line of defence behind <see cref="UiaSecretPolicy"/>, which already keeps the values out of the diagnostics.
/// </summary>
public sealed class UiaRedactor
{
    public const string Mask = "[ukryte]";

    /// <summary>The redactor of the running UI Automation suite (the tests run one at a time).</summary>
    public static UiaRedactor Shared { get; } = new();

    private static readonly Regex Pairs = new(
        @"(?<key>\b(?:_sid|synotoken|sid|did|device_id|passwd|new_passwd|password|enc_passwd|encryption_key|otp_code|otp|token|secret)=)(?<value>[^&\s""'<>;,]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex JsonMembers = new(
        @"(?<key>""(?:_sid|synotoken|sid|did|device_id|passwd|new_passwd|password|enc_passwd|encryption_key|otp_code|otp|token|secret)""\s*:\s*"")(?<value>(?:[^""\\]|\\.)*)(?<end>"")",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex Cookies = new(@"(?<key>\b(?:set-)?cookie\W+(?:[^=;\s]+=[^;\s]*;\s*)*id=)(?<value>[^;\s""']+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex Authorization = new(@"(?<key>\bauthorization\W+\w+\s+)(?<value>\S+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex Urls = new(@"\b(?<scheme>https?|wss?)://(?<rest>[^\s""'<>]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly object _gate = new();
    private readonly List<string> _known = [];

    /// <summary>Registers values that must never appear in any output until the returned scope is disposed. Blank values are ignored; a value of one or two characters would
    /// damage every text, so it is refused (a sentinel must be a real test secret).</summary>
    public IDisposable Know(params string?[] secrets)
    {
        var added = new List<string>();
        foreach (var secret in secrets)
        {
            if (string.IsNullOrEmpty(secret))
            {
                continue;
            }

            if (secret.Length < 3)
            {
                throw new ArgumentException("A secret of fewer than three characters cannot be redacted without damaging every text; use a longer test value.", nameof(secrets));
            }

            added.AddRange(Spellings(secret));
        }

        lock (_gate)
        {
            _known.AddRange(added);
        }

        return new Scope(this, added);
    }

    /// <summary>Every way a value can show up in a request, a log line or an error text.</summary>
    public static IEnumerable<string> Spellings(string secret)
    {
        var json = JsonSerializer.Serialize(secret);
        var seen = new HashSet<string>(StringComparer.Ordinal)
        {
            secret,
            Uri.EscapeDataString(secret),
            HttpUtility.UrlEncode(secret),
            json[1..^1],
            JsonSerializer.Serialize(secret, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })[1..^1],
            Convert.ToBase64String(Encoding.UTF8.GetBytes(secret)),
        };
        return seen.Where(s => s.Length >= 3);
    }

    public string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        string[] known;
        lock (_gate)
        {
            known = [.. _known.OrderByDescending(k => k.Length)];
        }

        var result = text;
        foreach (var secret in known)
        {
            result = result.Replace(secret, Mask, StringComparison.Ordinal);
        }

        result = Cookies.Replace(result, m => m.Groups["key"].Value + Mask);
        result = Authorization.Replace(result, m => m.Groups["key"].Value + Mask);
        result = JsonMembers.Replace(result, m => m.Groups["key"].Value + Mask + m.Groups["end"].Value);
        result = Pairs.Replace(result, m => m.Groups["key"].Value + Mask);
        result = Urls.Replace(result, ReduceUrl);
        return result;
    }

    /// <summary>A URL keeps only its scheme and authority (user information removed): its path and query may be a bearer link or carry a session.</summary>
    private static string ReduceUrl(Match match)
    {
        var rest = match.Groups["rest"].Value;
        var slash = rest.IndexOfAny(['/', '?', '#']);
        var authority = slash < 0 ? rest : rest[..slash];
        var at = authority.LastIndexOf('@');
        if (at >= 0)
        {
            authority = authority[(at + 1)..];
        }

        return match.Groups["scheme"].Value + "://" + authority + (slash < 0 ? string.Empty : "/" + Mask);
    }

    private sealed class Scope(UiaRedactor owner, List<string> added) : IDisposable
    {
        public void Dispose()
        {
            lock (owner._gate)
            {
                foreach (var value in added)
                {
                    owner._known.Remove(value);
                }
            }
        }
    }
}

/// <summary>One element of the accessibility tree as a diagnostic sees it. The value is read lazily and only when the policy allows it.</summary>
public sealed record UiaNode(string Window, string Role, string Name, string AutomationId, bool IsPassword, bool IsReadOnly, bool IsEnabled, bool IsFocusable, Func<string?> ReadValue)
{
    /// <summary>Never prints the value reader or anything it could read.</summary>
    public override string ToString() => $"{Role} \"{Name}\"";
}

/// <summary>Structural, secret-free descriptions of controls for failure messages and logs.</summary>
public static class UiaDiagnostics
{
    /// <summary>
    /// One line per edit control: window, name, flags and, only for the program's own status boxes, the redacted text. A value that the policy hides is
    /// not read at all, so it cannot reach any output, not even by an exception text.
    /// </summary>
    public static string DescribeEdits(IEnumerable<UiaNode> nodes, UiaRedactor? redactor = null) =>
        string.Join(" | ", nodes.Where(n => n.Role == "Edit").Select(n => Describe(n, redactor ?? UiaRedactor.Shared)));

    public static string Describe(UiaNode node, UiaRedactor redactor)
    {
        var purpose = UiaSecretPolicy.Classify(node.Name, node.IsPassword);
        var flags = new List<string>();
        if (node.IsPassword)
        {
            flags.Add("pole hasła");
        }

        if (node.IsReadOnly)
        {
            flags.Add("tylko do odczytu");
        }

        if (!node.IsEnabled)
        {
            flags.Add("wyłączone");
        }

        if (!node.IsFocusable)
        {
            flags.Add("bez fokusu");
        }

        string value;
        if (UiaSecretPolicy.MayShowValue(node.Name, node.IsPassword))
        {
            string? text;
            try
            {
                text = node.ReadValue();
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Windows.Automation.ElementNotAvailableException)
            {
                text = null;
            }

            value = text is null ? "(brak wartości)" : "\"" + redactor.Redact(text) + "\"";
        }
        else
        {
            value = UiaSecretPolicy.HiddenText(purpose);
        }

        var name = redactor.Redact(node.Name);
        var window = redactor.Redact(node.Window);
        return $"{window}/{name}{(flags.Count == 0 ? string.Empty : " (" + string.Join(", ", flags) + ")")} = {value}";
    }
}

/// <summary>One text of the tree to check for a leaked secret: where it was found (never the text itself).</summary>
public sealed record UiaTextProbe(string Where, string Property, string Text);

/// <summary>Finds known secrets in the texts of the tree. A finding names the place and the property; it never contains the secret.</summary>
public static class UiaLeakScan
{
    public static IReadOnlyList<string> Find(IEnumerable<UiaTextProbe> probes, IEnumerable<string?> secrets)
    {
        var needles = secrets.Where(s => !string.IsNullOrEmpty(s)).SelectMany(s => UiaRedactor.Spellings(s!)).Distinct(StringComparer.Ordinal).ToList();
        var findings = new List<string>();
        foreach (var probe in probes)
        {
            if (needles.Any(n => probe.Text.Contains(n, StringComparison.Ordinal)))
            {
                findings.Add($"{probe.Where}: właściwość {probe.Property} ujawnia hasło lub inny sekret.");
            }
        }

        return findings;
    }
}
