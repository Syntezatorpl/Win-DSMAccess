using System.Text.Json;
using System.Text.Json.Nodes;

namespace DsmAccess.Core.Common;

public enum SettingsLoadStatus
{
    Loaded,

    /// <summary>No file yet: defaults apply and the first save creates it.</summary>
    Missing,

    /// <summary>The file exists but cannot be read or understood; it is never overwritten.</summary>
    Unreadable,
}

public sealed record SettingsLoad(SettingsLoadStatus Status, JsonObject? Root, string? Error = null);

public enum SettingsSaveStatus
{
    Saved,

    /// <summary>The existing file is unreadable (or from a newer schema); it was left untouched.</summary>
    RefusedUnreadable,

    /// <summary>Writing failed; the previous file, if any, is unchanged.</summary>
    Failed,
}

public sealed record SettingsSaveResult(SettingsSaveStatus Status, string? Error = null)
{
    public bool Succeeded => Status == SettingsSaveStatus.Saved;
}

/// <summary>
/// A small JSON settings file (non-secret preferences). Saving reads the current file, applies a change and replaces the file atomically
/// (temporary file in the same folder, flushed, then moved over the original), so a crash leaves either the old or the new file. An
/// existing file that cannot be read, is not a JSON object, or carries a newer <c>schemaVersion</c> is reported and never overwritten.
/// </summary>
public sealed class JsonSettingsFile
{
    public const int SchemaVersion = 1;
    public const string SchemaVersionKey = "schemaVersion";

    public JsonSettingsFile(string path)
    {
        Path = path ?? throw new ArgumentNullException(nameof(path));
    }

    public string Path { get; }

    public SettingsLoad Load()
    {
        string text;
        try
        {
            text = File.ReadAllText(Path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new SettingsLoad(SettingsLoadStatus.Missing, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new SettingsLoad(SettingsLoadStatus.Unreadable, null, ex.Message);
        }

        try
        {
            if (JsonNode.Parse(text) is not JsonObject root)
            {
                return new SettingsLoad(SettingsLoadStatus.Unreadable, null, "The settings file is not a JSON object.");
            }

            // Present but not an integer the program knows (an object, a string, a newer number): written by something else; keep it.
            if (root.TryGetPropertyValue(SchemaVersionKey, out var version) && version is not null
                && !(version is JsonValue value && value.TryGetValue<int>(out var number) && number <= SchemaVersion))
            {
                return new SettingsLoad(SettingsLoadStatus.Unreadable, null, "The settings file was written by a newer version of the program.");
            }

            return new SettingsLoad(SettingsLoadStatus.Loaded, root);
        }
        catch (JsonException ex)
        {
            return new SettingsLoad(SettingsLoadStatus.Unreadable, null, ex.Message);
        }
    }

    /// <summary>Applies <paramref name="change"/> to the current settings (or to empty settings when there is no file) and saves.</summary>
    public SettingsSaveResult Update(Action<JsonObject> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var load = Load();
        if (load.Status == SettingsLoadStatus.Unreadable)
        {
            return new SettingsSaveResult(SettingsSaveStatus.RefusedUnreadable, load.Error);
        }

        var root = load.Root ?? new JsonObject();
        change(root);
        root[SchemaVersionKey] = SchemaVersion;

        var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!;
        var temporary = System.IO.Path.Combine(directory, System.IO.Path.GetFileName(Path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            Directory.CreateDirectory(directory);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)))
            {
                writer.Write(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, Path, overwrite: true);
            return new SettingsSaveResult(SettingsSaveStatus.Saved);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            TryDelete(temporary);
            return new SettingsSaveResult(SettingsSaveStatus.Failed, ex.Message);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: a leftover *.tmp file is harmless and never read.
        }
    }
}
