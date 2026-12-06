using DsmAccess.Core.Transfer;

namespace DsmAccess.WinForms;

/// <summary>Texts of the local side of downloads: refused destinations, a busy destination, incomplete or unexpected answers, disk errors.</summary>
internal static partial class Strings
{
    public static string DownloadDefaultName => L("DownloadDefaultName");

    public static string SaveRefusedTitle => L("SaveRefusedTitle");

    /// <summary>Why a destination chosen by the user is refused as typed. Nothing was created or changed.</summary>
    public static string DestinationProblemText(DestinationProblem problem, string? component)
    {
        var name = component is null ? string.Empty : SpokenName(component);
        return problem switch
        {
            DestinationProblem.Empty => L("DestinationProblemText.Empty"),
            DestinationProblem.NoFileName => L("DestinationProblemText.NoFileName"),
            DestinationProblem.DeviceNamespace => L("DestinationProblemText.DeviceNamespace"),
            DestinationProblem.InvalidCharacter => component is null
                ? L("DestinationProblemText.InvalidCharacter")
                : L("DestinationProblemText.InvalidCharacter_2", ("name", name)),
            DestinationProblem.TrailingDotOrSpace => L("DestinationProblemText.TrailingDotOrSpace", ("name", name)),
            DestinationProblem.ReservedName => L("DestinationProblemText.ReservedName", ("name", name)),
            DestinationProblem.NameTooLong => L("DestinationProblemText.NameTooLong", ("name", name)),
            DestinationProblem.PathTooLong => L("DestinationProblemText.PathTooLong"),
            DestinationProblem.IsDirectory => L("DestinationProblemText.IsDirectory"),
            _ => L("DestinationProblemText.Other"),
        };
    }

    public static string DestinationBusy(string path) => L("DestinationBusy", ("path", path));

    public static string TransferIncomplete(long expected, long received) => L("TransferIncomplete", ("received", FormatSize(received)), ("expected", FormatSize(expected)));

    public static string LocalSaveProblemText(LocalSaveProblem problem) => problem switch
    {
        LocalSaveProblem.DiskFull => L("LocalSaveProblemText.DiskFull"),
        LocalSaveProblem.AccessDenied => L("LocalSaveProblemText.AccessDenied"),
        LocalSaveProblem.FileInUse => L("LocalSaveProblemText.FileInUse"),
        LocalSaveProblem.PathTooLong => L("LocalSaveProblemText.PathTooLong"),
        _ => string.Empty,
    };

    /// <summary>NAS answered a download with something other than the file: <paramref name="detail"/> is "page", "empty" or "api-answer".</summary>
    public static string UnexpectedDownload(string? detail) => detail switch
    {
        "page" => L("UnexpectedDownload.page"),
        "empty" => L("UnexpectedDownload.empty"),
        _ => L("UnexpectedDownload.Other"),
    };

    /// <summary>A name shortened for speech and dialogs: a 255-character name is not read out in full.</summary>
    private static string SpokenName(string name)
    {
        if (name.Length <= 60)
        {
            return name;
        }

        var elements = new System.Globalization.StringInfo(name);
        return elements.SubstringByTextElements(0, Math.Min(elements.LengthInTextElements, 60)) + "…";
    }
}
