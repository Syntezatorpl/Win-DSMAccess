using DsmAccess.Core.Administration;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;
using DsmAccess.Core.Session;

namespace DsmAccess.WinForms;

/// <summary>An authenticated connection handed from the login form to the module hub.</summary>
internal sealed class AppSession : IDisposable
{
    /// <summary>How long the end of the session waits for operations to record their outcome after their abort.</summary>
    private static readonly TimeSpan OperationShutdownGrace = TimeSpan.FromSeconds(5);

    /// <summary>Created on the UI thread (the login form).</summary>
    public AppSession(CredentialStore store, DsmTransport transport, DsmAuthenticationService auth, NasConnectionTarget target, string account,
        bool sessionStored)
    {
        Store = store;
        Transport = transport;
        Auth = auth;
        Target = target;
        Account = account;
        SessionStored = sessionStored;
        Expiry = new SessionExpiryCoordinator(transport);
        OperationsUi = new OperationsUi(Operations, Notices);
        UpgradeTracking = new DsmUpgradeTracking(transport, target);
        UpgradeUi = new UpgradeTrackingUi(UpgradeTracking, Notices);
        OpenedFiles = new OpenedFileTracker(new FileStationService(transport), Operations, FileGate, new LocalCopyStore(LocalCopyStore.DefaultRoot));
        OpenedFilesUi = new OpenedFilesUi(OpenedFiles);
    }

    private SynchronizationContext? _ui;
    private NasClipboard? _clipboard;

    /// <summary>
    /// The NAS items on the Windows clipboard (Copy and Cut in the Files window), shared by every Files window of the session and emptied
    /// when the session ends. Created on the UI thread at first use, whose context then carries the reports of the clipboard thread.
    /// </summary>
    public NasClipboard Clipboard
    {
        get
        {
            if (_clipboard is null)
            {
                _ui = SynchronizationContext.Current;
                _clipboard = new NasClipboard(new Core.FileStation.FileStationService(Transport), Operations, OnPasteDescriptionFailed);
            }

            return _clipboard;
        }
    }

    /// <summary>
    /// File Explorer asked for the list of the items, and it could not be made (the clipboard thread calls this). Explorer shows its own
    /// error; the history keeps the reason, once per clipboard content.
    /// </summary>
    private void OnPasteDescriptionFailed(Core.FileStation.ClipboardExport export, Exception error)
    {
        if (error is ObjectDisposedException)
        {
            return;
        }

        var text = Strings.ClipPasteInWindowsFailed(FileStationForm.ErrorText(error));
        void Report()
        {
            if (SessionUi.Ended || Operations.IsShuttingDown)
            {
                return;
            }

            var notice = Notices.Record(NoticeKind.Failure, text, Strings.HubEntryTitle(HubEntry.Files),
                key: "clip:" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(export));
            if (notice is null)
            {
                return; // reported for this content already
            }

            if (Form.ActiveForm is { IsDisposed: false } active)
            {
                Announcer.Say(active, NoticeKind.Failure, text);
            }

            CompletionSound.Play(NoticeKind.Failure);
        }

        try
        {
            if (_ui is null)
            {
                return;
            }

            _ui.Post(_ => Report(), null);
        }
        catch (InvalidOperationException)
        {
            // the UI is gone
        }
    }

    public CredentialStore Store { get; }
    public DsmTransport Transport { get; }
    public DsmAuthenticationService Auth { get; }
    public NasConnectionTarget Target { get; }
    public string Account { get; }

    /// <summary>
    /// The saved profile's name for this connection when there is one: the friendly NAS name in window titles and confirmations
    /// (<see cref="SessionContext"/>). Null means no saved profile; the typed address or QuickConnect ID is used instead.
    /// </summary>
    public string? ProfileName { get; init; }

    /// <summary>Which section each multi-section window showed last in this session (memory only).</summary>
    public NavigationMemory Navigation { get; } = new();

    /// <summary>True when "Zachowaj sesję po zamknięciu programu" stored this session; such a session survives exit and change of profile.</summary>
    public bool SessionStored { get; }

    /// <summary>Raises its event once when the NAS ends the session.</summary>
    public SessionExpiryCoordinator Expiry { get; }

    /// <summary>
    /// Transfers and NAS tasks of this session: they belong to the session, not to the window that started them, so closing a
    /// preview or a module does not cancel them.
    /// </summary>
    public OperationRegistry Operations { get; } = new();

    /// <summary>The single File Station operation gate, shared by every File Station window of the session.</summary>
    public FileOperationGate FileGate { get; } = new();

    public OperationsUi OperationsUi { get; }

    /// <summary>
    /// The NAS files opened in programs of this computer (File Station's Open): their changes are saved to the NAS while the session lasts,
    /// whichever window is open; owned by the session like its operations.
    /// </summary>
    public OpenedFileTracker OpenedFiles { get; }

    /// <summary>Looks at the copies of <see cref="OpenedFiles"/> on the UI thread.</summary>
    public OpenedFilesUi OpenedFilesUi { get; }

    /// <summary>The copies whose changes the NAS may lack when the session ended (<see cref="EndOperations"/>); they stay on the disk.</summary>
    public IReadOnlyList<OpenedFile> KeptCopies { get; private set; } = [];

    /// <summary>
    /// The session's event history: every result, background completion, warning and failure recorded by its owner, readable in the
    /// operation list (Ctrl+Shift+T) from every module window; memory only, ends with the session.
    /// </summary>
    public NoticeHistory Notices { get; } = new();

    /// <summary>
    /// The DSM update of this session: owned by the session like the operations above, so closing the Administration window does not
    /// stop following it; the expectation outlives the session (the restart ends it) and the next sign-in to the same NAS checks the version.
    /// </summary>
    public DsmUpgradeTracking UpgradeTracking { get; }

    /// <summary>Reports how a run of the DSM update ended, wherever the user is.</summary>
    public UpgradeTrackingUi UpgradeUi { get; }

    /// <summary>
    /// Hyper Backup runs seen running in this session and the judged result of each one that ended: kept for the session (memory only),
    /// so closing and reopening the Hyper Backup window keeps both and the results can be read later.
    /// </summary>
    public Core.HyperBackup.HyperBackupRunTracker HyperBackupRuns { get; } = new();

    /// <summary>Set by the hub before it closes; <see cref="SessionEndReason.Exit"/> unless the user chose otherwise or the session expired.</summary>
    public SessionEndReason EndReason { get; set; } = SessionEndReason.Exit;

    public DsmCapabilities Capabilities => Transport.Capabilities;

    /// <summary>
    /// The certificate prompt of this session, set by <see cref="UseTrustPrompt"/> right after the sign-in; null before.
    /// Ends with the session.
    /// </summary>
    public SessionTrustPrompt? TrustPrompt { get; private set; }

    /// <summary>
    /// Makes <paramref name="prompt"/> the certificate prompt of this session's transport (owned by the session from now on), in place of the
    /// sign-in window's prompt, which that window released when it closed. Called on the UI thread before the hub opens.
    /// </summary>
    public void UseTrustPrompt(SessionTrustPrompt prompt)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        TrustPrompt = prompt;
        if (Transport.TrustPolicy is { } policy)
        {
            policy.Prompt = prompt.AskAsync;
        }
    }

    /// <summary>
    /// The end of the session for its operations, before the logout: downloads and uploads are aborted (local files stay unchanged, the
    /// file being uploaded may not arrive), NAS tasks are no longer followed and are not stopped. A DSM update is no longer followed (the
    /// installation on the NAS goes on) and waits for the check after the next sign-in. Waits briefly for the outcomes.
    /// </summary>
    public void EndOperations()
    {
        // Certificate questions end first, so a request waiting for one is refused instead of keeping the end waiting,
        // and the logout that follows never shows a dialog.
        TrustPrompt?.End();
        // NAS items cannot be pasted without the session: the clipboard is emptied if it still holds them, and a paste in Explorer stops.
        _clipboard?.Dispose();
        OpenedFilesUi.Dispose();
        OperationsUi.Dispose();
        UpgradeUi.Dispose();
        Task.Run(() => Task.WhenAll(Operations.ShutdownAsync(OperationShutdownGrace), UpgradeTracking.EndAsync(OperationShutdownGrace)))
            .GetAwaiter().GetResult();

        // Nothing is saved after this; copies the NAS has are deleted, the others stay where they are.
        KeptCopies = OpenedFiles.End();
    }

    /// <summary>
    /// Applies <see cref="SessionEndPolicy"/>; returns the result of deleting the stored session. <paramref name="expired"/> is the
    /// expiry state taken before this call, so the logout answer itself cannot change the reason.
    /// </summary>
    public Task<SecretWrite> EndAsync(bool expired) =>
        SessionEndPolicy.EndAsync(expired ? SessionEndReason.Expired : EndReason, SessionStored, Store, Auth, Account, Target);

    public void Dispose()
    {
        if (TrustPrompt is { } prompt)
        {
            prompt.Dispose();
            Transport.TrustPolicy?.ReleasePrompt(prompt);
        }

        _clipboard?.Dispose();
        OpenedFilesUi.Dispose();
        OperationsUi.Dispose();
        UpgradeUi.Dispose();
        UpgradeTracking.Dispose();
        Operations.Dispose();
        Expiry.Dispose();
        Transport.Dispose();
    }
}
