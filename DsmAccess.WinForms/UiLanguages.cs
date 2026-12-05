using System.Collections.Frozen;
using System.Globalization;

namespace DsmAccess.WinForms;

/// <summary>One interface language: the texts of a language file, checked against the English reference.</summary>
internal sealed class UiLanguage
{
    public UiLanguage(string code, string name, CultureInfo culture, FrozenDictionary<string, string> texts, string origin)
    {
        Code = code;
        Name = name;
        Culture = culture;
        Texts = texts;
        Origin = origin;
    }

    /// <summary>"en", "pl": the name of the file without ".ini" and the value saved in the settings.</summary>
    public string Code { get; }

    /// <summary>The name of the language in that language, as the language list shows it ("Polski").</summary>
    public string Name { get; }

    /// <summary>The culture whose month and weekday names the interface uses (<see cref="Strings.DateNamesCulture"/>).</summary>
    public CultureInfo Culture { get; }

    /// <summary>The usable texts. A key without a usable text here falls back to English.</summary>
    public FrozenDictionary<string, string> Texts { get; }

    /// <summary>Where the texts come from: "built-in" or the path of a file in the Languages folder.</summary>
    public string Origin { get; }

    public override string ToString() => $"{Name} ({Code}, {Origin})";
}

/// <summary>
/// The interface languages. The texts of the program are not in the code but in one file per language, <c>Languages\&lt;code&gt;.ini</c>
/// (TRANSLATING.md). The files of the repository are built into dsm-access.dll, so the program never runs without them. A
/// <c>Languages</c> folder next to dsm-access.exe can add languages, or change texts of a built-in one, without building the program: that
/// is how a translation is tried out.
/// <para>
/// English (the built-in en.ini) is the reference. A text of another language is used only when its placeholders are exactly those
/// of the English text and its braces are well formed; a key that is missing, misspelled or broken falls back to English, so a translation
/// in progress never shows a placeholder or an empty text.
/// </para>
/// </summary>
internal static class UiLanguages
{
    public const string ReferenceCode = "en";
    public const string FolderName = "Languages";

    private const string ResourcePrefix = "DsmAccess.WinForms.Languages.";
    private const string BuiltInOrigin = "built-in";

    // The two languages the program started with keep their places at the top of the list; other languages follow by name.
    private static readonly string[] FirstInList = ["pl", "en"];

    private static readonly Lazy<Catalog> Default = new(() => Load(DefaultFolder()));
    private static volatile Catalog? _override;

    private static Catalog Current => _override ?? Default.Value;

    /// <summary>The built-in English texts, the reference and the fallback of every other language.</summary>
    public static UiLanguage Reference => Current.Reference;

    /// <summary>The languages the user can choose, in the order of the language list.</summary>
    public static IReadOnlyList<UiLanguage> Available => Current.Languages;

    /// <summary>The language of the given code, or null when none is available.</summary>
    public static UiLanguage? Find(string? code) =>
        code is null ? null : Current.Languages.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The language that follows the Windows display language: the exact culture ("pt-BR"), then its parents ("pt"), otherwise English.
    /// </summary>
    public static UiLanguage ForCulture(CultureInfo uiCulture)
    {
        for (var culture = uiCulture; !string.IsNullOrEmpty(culture.Name); culture = culture.Parent)
        {
            if (Find(culture.Name) is { } exact)
            {
                return exact;
            }
        }

        return Find(uiCulture.TwoLetterISOLanguageName) ?? Find(ReferenceCode) ?? Reference;
    }

    /// <summary>The entries of a language list: <paramref name="automatic"/> first, then the name of every available language.</summary>
    public static object[] ListItems(string automatic) => [automatic, .. Available.Select(l => l.Name)];

    /// <summary>The position of <paramref name="code"/> in <see cref="ListItems"/>; 0, automatic selection, for any other code.</summary>
    public static int ListIndex(string? code)
    {
        var languages = Available;
        for (var i = 0; i < languages.Count; i++)
        {
            if (string.Equals(languages[i].Code, code, StringComparison.OrdinalIgnoreCase))
            {
                return i + 1;
            }
        }

        return 0;
    }

    /// <summary>The code saved for a position of <see cref="ListItems"/>: <see cref="AppSettings.LanguageSystem"/> for the first one.</summary>
    public static string CodeAt(int index) => index >= 1 && index <= Available.Count ? Available[index - 1].Code : AppSettings.LanguageSystem;

    /// <summary>The folder next to dsm-access.exe that can hold more language files.</summary>
    public static string DefaultFolder() => Path.Combine(AppContext.BaseDirectory, FolderName);

    /// <summary>Tests: the languages of <paramref name="folder"/> instead of the folder next to the program; null restores it.</summary>
    internal static void UseFolderForTests(string? folder) => _override = folder is null ? null : Load(folder);

    /// <summary>The built-in language files, as stored in dsm-access.dll.</summary>
    internal static IReadOnlyDictionary<string, string> BuiltInFiles()
    {
        var assembly = typeof(UiLanguages).Assembly;
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".ini", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
            files[resource[ResourcePrefix.Length..^".ini".Length]] = reader.ReadToEnd();
        }

        return files;
    }

    /// <summary>
    /// True when <paramref name="text"/> can stand for the English text of <paramref name="key"/>: English has the key, the text is not
    /// empty, its braces are well formed and it has exactly the placeholders of the English text. Checked for every language file except
    /// the built-in English itself.
    /// </summary>
    internal static bool MatchesReference(string key, string text, FrozenDictionary<string, IReadOnlySet<string>> referencePlaceholders) =>
        referencePlaceholders.TryGetValue(key, out var expected)
        && !string.IsNullOrWhiteSpace(text)
        && TextTemplate.Placeholders(text) is { } found
        && found.SetEquals(expected);

    private static Catalog Load(string folder)
    {
        var builtIn = BuiltInFiles();
        if (!builtIn.TryGetValue(ReferenceCode, out var englishContent))
        {
            throw new InvalidOperationException("The built-in English texts (Languages/en.ini) are missing from the program.");
        }

        var english = LanguageFile.Parse(englishContent);
        var referenceTexts = english.Texts.ToFrozenDictionary(StringComparer.Ordinal);
        var referencePlaceholders = english.Texts.ToFrozenDictionary(
            p => p.Key, p => TextTemplate.Placeholders(p.Value) ?? (IReadOnlySet<string>)new HashSet<string>(), StringComparer.Ordinal);
        var reference = new UiLanguage(ReferenceCode, english.Name ?? "English", CultureOf(english.Culture, ReferenceCode), referenceTexts, BuiltInOrigin);

        var byCode = new Dictionary<string, UiLanguage>(StringComparer.OrdinalIgnoreCase) { [ReferenceCode] = reference };
        foreach (var (code, content) in builtIn.Where(f => f.Key != ReferenceCode))
        {
            if (Build(code, content, BuiltInOrigin, referencePlaceholders) is { } language)
            {
                byCode[language.Code] = language;
            }
        }

        foreach (var path in FilesIn(folder))
        {
            string content;
            try
            {
                content = File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue; // an unreadable extra file only leaves that language out
            }

            if (Build(Path.GetFileNameWithoutExtension(path), content, path, referencePlaceholders) is { } language)
            {
                byCode[language.Code] = byCode.TryGetValue(language.Code, out var builtInLanguage) ? Over(builtInLanguage, language) : language;
            }
        }

        var ordered = byCode.Values
            .OrderBy(l => Array.FindIndex(FirstInList, c => c.Equals(l.Code, StringComparison.OrdinalIgnoreCase)) is var i and >= 0 ? i : FirstInList.Length)
            .ThenBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(l => l.Code, StringComparer.Ordinal)
            .ToArray();
        return new Catalog(reference, ordered);
    }

    private static IEnumerable<string> FilesIn(string folder)
    {
        try
        {
            return Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.ini")
                    .Where(p => string.Equals(Path.GetExtension(p), ".ini", StringComparison.OrdinalIgnoreCase))
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .ToArray()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>A language from a file whose name is its code; null when the file is not a language file of that code.</summary>
    private static UiLanguage? Build(string fileCode, string content, string origin, FrozenDictionary<string, IReadOnlySet<string>> referencePlaceholders)
    {
        var file = LanguageFile.Parse(content);
        if (!LanguageFile.IsValidCode(fileCode) || !string.Equals(file.Code, fileCode, StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(file.Name))
        {
            return null;
        }

        var texts = file.Texts
            .Where(p => MatchesReference(p.Key, p.Value, referencePlaceholders))
            .ToFrozenDictionary(StringComparer.Ordinal);
        return new UiLanguage(fileCode, file.Name.Trim(), CultureOf(file.Culture, fileCode), texts, origin);
    }

    /// <summary>A file for a built-in language changes the texts it has; the others stay those of the built-in file.</summary>
    private static UiLanguage Over(UiLanguage builtIn, UiLanguage file)
    {
        var texts = new Dictionary<string, string>(builtIn.Texts, StringComparer.Ordinal);
        foreach (var (key, text) in file.Texts)
        {
            texts[key] = text;
        }

        return new UiLanguage(builtIn.Code, file.Name, file.Culture, texts.ToFrozenDictionary(StringComparer.Ordinal), file.Origin);
    }

    private static CultureInfo CultureOf(string? name, string code)
    {
        foreach (var candidate in new[] { name, code })
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            try
            {
                return CultureInfo.GetCultureInfo(candidate.Trim(), predefinedOnly: true);
            }
            catch (CultureNotFoundException)
            {
            }
        }

        return CultureInfo.InvariantCulture;
    }

    private sealed record Catalog(UiLanguage Reference, IReadOnlyList<UiLanguage> Languages);
}
