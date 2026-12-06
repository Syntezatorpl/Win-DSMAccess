using DsmAccess.Core.Common;

namespace DsmAccess.WinForms;

/// <summary>
/// Non-secret preferences stored in %APPDATA%\DSMAccess\settings.json. Saved atomically through
/// <see cref="JsonSettingsFile"/>; an unreadable existing file is kept and reported instead of being replaced by defaults.
/// </summary>
internal static class AppSettings
{
    public const string LanguageSystem = "system";

    private const string UiLanguageKey = "uiLanguage";
    private const string LastProfileKey = "lastProfileId";

    private static JsonSettingsFile File
    {
        get
        {
            var root = Environment.GetEnvironmentVariable("APPDATA");
            if (string.IsNullOrEmpty(root))
            {
                root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            }

            return new JsonSettingsFile(Path.Combine(root, "DSMAccess", "settings.json"));
        }
    }

    /// <summary>
    /// "system" (default, also when the file is missing or unreadable) or the code of an available language, such as "pl" or "en". A saved
    /// language whose file is no longer there counts as "system".
    /// </summary>
    public static string UiLanguage =>
        ReadString(UiLanguageKey) is { } code && UiLanguages.Find(code) is { } language ? language.Code : LanguageSystem;

    /// <summary>The profile used last; the sign-in form resumes its stored session at program start.</summary>
    public static Guid? LastProfileId => Guid.TryParse(ReadString(LastProfileKey), out var id) ? id : null;

    public static SettingsSaveResult SaveUiLanguage(string code) => File.Update(root => root[UiLanguageKey] = code);

    public static SettingsSaveResult SaveLastProfileId(Guid? id) => File.Update(root =>
    {
        if (id is { } value)
        {
            root[LastProfileKey] = value.ToString("D");
        }
        else
        {
            root.Remove(LastProfileKey);
        }
    });

    private static string? ReadString(string key)
    {
        var load = File.Load();
        try
        {
            return load.Root?[key]?.GetValue<string>();
        }
        catch (InvalidOperationException)
        {
            return null; // present but not a string
        }
    }
}
