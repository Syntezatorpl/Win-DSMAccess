using DsmAccess.Core.Common;
using DsmAccess.Core.Updates;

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
    private const string CheckForUpdatesKey = "checkForUpdatesAtStartup";
    private const string UpdateChannelKey = "updateChannel";
    private const string ChannelStable = "stable";
    private const string ChannelBeta = "beta";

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

    /// <summary>Whether the program looks for a new version when it starts: on unless the user turned it off.</summary>
    public static bool CheckForUpdatesAtStartup => ReadBool(CheckForUpdatesKey) ?? true;

    /// <summary>The update channel: stable unless the user chose beta.</summary>
    public static UpdateChannel UpdateChannel => ReadString(UpdateChannelKey) == ChannelBeta ? UpdateChannel.Beta : UpdateChannel.Stable;

    public static SettingsSaveResult SaveUiLanguage(string code) => File.Update(root => root[UiLanguageKey] = code);

    /// <summary>Saves the update preferences of the settings window in one write.</summary>
    public static SettingsSaveResult SaveUpdatePreferences(bool checkAtStartup, UpdateChannel channel) => File.Update(root =>
    {
        root[CheckForUpdatesKey] = checkAtStartup;
        root[UpdateChannelKey] = channel == UpdateChannel.Beta ? ChannelBeta : ChannelStable;
    });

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

    private static bool? ReadBool(string key)
    {
        var load = File.Load();
        try
        {
            return load.Root?[key]?.GetValue<bool>();
        }
        catch (InvalidOperationException)
        {
            return null; // present but not true or false
        }
    }
}
