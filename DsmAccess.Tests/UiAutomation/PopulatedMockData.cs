using System.Text.Json;

namespace DsmAccess.Tests.UiAutomation;

/// <summary>One Download Station task of the populated fixture.</summary>
public sealed record MockDownload(string Id, string Title, string Status, long Size, long Downloaded, long DownloadSpeed, long UploadSpeed, string Destination);

/// <summary>One account of the populated fixture.</summary>
public sealed record MockAccount(string Name, string Description, string Email, string State, string[] Groups);

/// <summary>
/// Data for the UI Automation tests: the screens that the walk of the empty mock cannot judge need rows, states and headers. Only disposable,
/// invented values: no real name, address or credential. The answers use the shapes that the program's own decoders read; <c>PopulatedFixtureTests</c>
/// feeds every answer to those decoders, so a fixture that the program cannot read fails a unit test, not a desktop run.
/// A password policy is deliberately present: the account form then shows its rules and generates a password.
/// </summary>
public sealed class PopulatedMockData
{
    /// <summary>Three downloads in three states: running (can be paused), paused (can be resumed), finished (neither).</summary>
    public static readonly IReadOnlyList<MockDownload> Downloads =
    [
        new("dbid_1", "ubuntu-24.04.iso", "downloading", 2_000_000_000, 500_000_000, 2_500_000, 12_000, "downloads"),
        new("dbid_2", "raport-2026.pdf", "paused", 3_000_000, 1_000_000, 0, 0, "dokumenty"),
        new("dbid_3", "zdjecia.zip", "finished", 50_000_000, 50_000_000, 0, 0, "downloads"),
    ];

    public static readonly IReadOnlyList<MockAccount> Accounts =
    [
        new("admin", "Administrator systemu", "admin@example.invalid", "normal", ["administrators", "users"]),
        new("anna", "Księgowość", "anna@example.invalid", "normal", ["users", "ksiegowosc"]),
        new("jan", "Konto wyłączone", "", "expired", ["users"]),
    ];

    public static readonly IReadOnlyList<string> GroupNames = ["administrators", "ksiegowosc", "users"];

    /// <summary>APIs the populated screens call that the plain all-modules mock does not advertise.</summary>
    public static readonly IReadOnlyList<string> ExtraApis = ["SYNO.DownloadStation.Statistic", "SYNO.Core.User.PasswordPolicy", "SYNO.Core.Group.Member"];

    /// <summary>The answer of the populated screens, or null when this fixture does not handle the call (the caller then answers its default).</summary>
    public string? TryAnswer(string api, string method)
    {
        switch (api, method)
        {
            case ("SYNO.DownloadStation.Task", "list"):
                return DownloadList();
            case ("SYNO.DownloadStation.Statistic", "getinfo"):
                return Serialize(new { success = true, data = new { speed_download = 2_500_000, speed_upload = 12_000 } });
            case ("SYNO.DownloadStation.Task", "pause" or "resume" or "delete"):
                return Serialize(new { success = true });
            case ("SYNO.Core.User", "list"):
                return UserList();
            case ("SYNO.Core.Group", "list"):
                return GroupList();
            case ("SYNO.Core.Group.Member", "list"):
                return Serialize(new { success = true, data = new { users = new[] { new { name = "anna" } } } });
            case ("SYNO.Core.User.PasswordPolicy", "get"):
                return PasswordPolicy();
            default:
                return null;
        }
    }

    /// <summary><c>{"tasks":[...],"total":n}</c> as <c>SYNO.DownloadStation.Task list</c> answers with <c>additional=detail,transfer,file</c>.</summary>
    public static string DownloadList() => Serialize(new
    {
        success = true,
        data = new
        {
            total = Downloads.Count,
            offset = 0,
            tasks = Downloads.Select(d => new
            {
                id = d.Id,
                title = d.Title,
                size = d.Size,
                status = d.Status,
                additional = new
                {
                    detail = new { destination = d.Destination },
                    transfer = new { size_downloaded = d.Downloaded, size_uploaded = 0, speed_download = d.DownloadSpeed, speed_upload = d.UploadSpeed },
                },
            }).ToArray(),
        },
    });

    public static string UserList() => Serialize(new
    {
        success = true,
        data = new
        {
            total = Accounts.Count,
            users = Accounts.Select(a => new { name = a.Name, description = a.Description, email = a.Email, expired = a.State, groups = a.Groups }).ToArray(),
        },
    });

    public static string GroupList() => Serialize(new
    {
        success = true,
        data = new { total = GroupNames.Count, groups = GroupNames.Select(g => new { name = g, description = g }).ToArray() },
    });

    /// <summary>The measured shape: a strong-password block with the rules the form shows.</summary>
    public static string PasswordPolicy() => Serialize(new
    {
        success = true,
        data = new
        {
            password_must_change = false,
            strong_password = new
            {
                exclude_common_password = false,
                exclude_username = true,
                included_numeric_char = true,
                included_special_char = true,
                min_length = 10,
                min_length_enable = true,
                mixed_case = true,
            },
        },
    });

    private static string Serialize(object value) => JsonSerializer.Serialize(value);
}
