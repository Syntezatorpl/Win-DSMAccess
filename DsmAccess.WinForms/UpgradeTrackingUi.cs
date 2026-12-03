using DsmAccess.Core.Administration;

namespace DsmAccess.WinForms;

/// <summary>
/// The one place that tells the user how a run of the DSM update ended, wherever the user is: the update panel only shows the state in
/// place, so a result reached while the Administration window is closed, or after the check that follows a new sign-in, is never silent. Not
/// shown while the session ends (the sign-in form explains it, with <see cref="Strings.UpgCheckAfterSignInNotice"/>), after the user stopped
/// following, or when the run ended because the session ended (the next sign-in continues it).
/// <para>
/// The end of a run is a background completion. It is recorded in the session's event history (read in the operation list,
/// Ctrl+Shift+T; counted in the hub's session box), announced from the active window in its category and marked by a sound, but no message box
/// opens: a modal message on whatever window is active took the focus from the user, and keys typed at that moment answered it unseen.
/// </para>
/// </summary>
internal sealed class UpgradeTrackingUi : IDisposable
{
    private readonly DsmUpgradeTracking _tracking;
    private readonly NoticeHistory? _history;
    private readonly SynchronizationContext? _ui;
    private int _reported;
    private bool _disposed;

    /// <summary>Created on the UI thread: outcomes are reported on it.</summary>
    public UpgradeTrackingUi(DsmUpgradeTracking tracking, NoticeHistory? history = null)
    {
        _tracking = tracking;
        _history = history;
        _ui = SynchronizationContext.Current;
        _tracking.Settled += OnSettled;
    }

    /// <summary>True when the end of a run is reported here (the update panel then does not announce it a second time).</summary>
    public static bool ShowsMessage(DsmUpgradeSnapshot snapshot) =>
        !snapshot.Running && snapshot.State is not (DsmUpgradeState.Starting or DsmUpgradeState.Installing or DsmUpgradeState.Disconnected or DsmUpgradeState.Reachable)
        && snapshot.Reason is not (DsmUpgradeReason.SessionEnded or DsmUpgradeReason.TrackingStopped);

    /// <summary>The category of a run's end: only a verified update is a completion; a failure is a failure; everything else needs attention.</summary>
    public static NoticeKind KindOf(DsmUpgradeState state) => state switch
    {
        DsmUpgradeState.Verified => NoticeKind.BackgroundCompletion,
        DsmUpgradeState.Failed => NoticeKind.Failure,
        _ => NoticeKind.Warning,
    };

    private void OnSettled(object? sender, DsmUpgradeSnapshot snapshot)
    {
        if (_ui is null)
        {
            return;
        }

        try
        {
            _ui.Post(_ => Report(snapshot), null);
        }
        catch (InvalidOperationException)
        {
            // The UI is gone.
        }
    }

    /// <summary>The end of a run (UI thread): recorded once, announced where the user is, never a modal message.</summary>
    internal void Report(DsmUpgradeSnapshot snapshot)
    {
        if (_disposed || SessionUi.Ended || !ShowsMessage(snapshot))
        {
            return;
        }

        var kind = KindOf(snapshot.State);
        var text = Strings.UpgState(snapshot);
        _history?.Record(kind, text, Strings.UpgTitle, key: $"upgrade:{++_reported}");
        if (Form.ActiveForm is { IsDisposed: false } active)
        {
            Announcer.Say(active, kind, text);
        }

        CompletionSound.Play(kind);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _tracking.Settled -= OnSettled;
    }
}
