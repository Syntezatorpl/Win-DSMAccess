using System.Runtime.InteropServices;

namespace DsmAccess.WinForms;

/// <summary>How copying a secret to the clipboard ended.</summary>
internal enum SecretCopyResult
{
    /// <summary>The secret is on the clipboard (together with the requests that history, cloud sync and monitors skip it).</summary>
    Copied,

    /// <summary>Another program held the clipboard open for the whole retry time: nothing was copied, the clipboard is unchanged.</summary>
    Busy,

    /// <summary>Anything else (no clipboard in this thread, a refusal of the system): nothing was copied.</summary>
    Failed,
}

/// <summary>The clipboard seen by the code that copies a secret; tests give it a fake so that the real clipboard is never touched.</summary>
internal interface ISecretClipboard
{
    SecretCopyResult Copy(string secret);
}

/// <summary>
/// Copies a secret to the Windows clipboard and asks the system to keep it out of clipboard history, cloud sync and clipboard monitors
/// (the formats are the documented opt-outs of Windows 10 1809 and later).
/// <para>
/// <b>Best effort, not secrecy.</b> The three formats are requests: Windows' own history and cloud clipboard honour them, other programs
/// that read the clipboard (clipboard managers, remote-desktop clipboard redirection, any program of the same user) are free to ignore them
/// and can read the password while it is there. The secret stays on the clipboard until something else replaces it: <c>copy: true</c> keeps
/// it after this program exits, and no timer clears it (a clear that is not certain to find the same value would destroy
/// unrelated content, and the user decides when the paste is done).
/// </para>
/// </summary>
internal sealed class WindowsSecretClipboard : ISecretClipboard
{
    /// <summary>Clipboard monitors that honour this format skip the content.</summary>
    public const string ExcludeFromMonitors = "ExcludeClipboardContentFromMonitorProcessing";

    /// <summary>DWORD 0: not to be added to the clipboard history (Win+V).</summary>
    public const string IncludeInHistory = "CanIncludeInClipboardHistory";

    /// <summary>DWORD 0: not to be synchronised to the cloud clipboard.</summary>
    public const string UploadToCloud = "CanUploadToCloudClipboard";

    /// <summary>The clipboard is open in another process (<c>CLIPBRD_E_CANT_OPEN</c>).</summary>
    internal const int ClipboardCantOpen = unchecked((int)0x800401D0);

    /// <summary>Opening the clipboard is retried this many times, this many milliseconds apart (the window's thread waits at most about a second).</summary>
    internal const int RetryTimes = 10;

    internal const int RetryDelayMilliseconds = 100;

    private readonly Action<DataObject> _store;

    public WindowsSecretClipboard()
        : this(data => Clipboard.SetDataObject(data, true, RetryTimes, RetryDelayMilliseconds))
    {
    }

    internal WindowsSecretClipboard(Action<DataObject> store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    /// <summary>The data object that is put on the clipboard: the text and the three opt-out formats, each four zero bytes.</summary>
    internal static DataObject Package(string secret)
    {
        var data = new DataObject();
        data.SetText(secret);
        foreach (var format in new[] { ExcludeFromMonitors, IncludeInHistory, UploadToCloud })
        {
            data.SetData(format, new MemoryStream(new byte[4]));
        }

        return data;
    }

    public SecretCopyResult Copy(string secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);
        try
        {
            _store(Package(secret));
            return SecretCopyResult.Copied;
        }
        catch (Exception ex) when (ex is ExternalException or ThreadStateException)
        {
            return Classify(ex);
        }
    }

    internal static SecretCopyResult Classify(Exception ex) =>
        ex is ExternalException { ErrorCode: ClipboardCantOpen } ? SecretCopyResult.Busy : SecretCopyResult.Failed;
}
