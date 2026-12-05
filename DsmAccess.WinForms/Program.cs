using DsmAccess.Core.Administration;
using DsmAccess.Core.Session;

namespace DsmAccess.WinForms;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Strings.SetLanguage(AppSettings.UiLanguage);
        // Windows Credential Manager, unless a test that starts the real program asked for an in-memory store.
        CredentialStore store;
        try
        {
            store = new CredentialStore(SecretStoreChoice.FromEnvironment());
        }
        catch (InvalidOperationException)
        {
            MessageBox.Show(Strings.SecretStoreChoiceInvalid, Strings.LoginTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        // The stored session of the last profile is resumed only at program start, not after "Zmień profil" or "Wyloguj".
        var autoResume = true;
        string? notice = null;
        while (true)
        {
            AppSession? session;
            using (var login = new LoginForm(store, autoResume, notice))
            {
                if (login.ShowDialog() != DialogResult.OK || login.Session is null)
                {
                    return;
                }

                session = login.Session;
            }

            // The closed sign-in window released its certificate prompt; from now on a certificate that changes during the
            // session is asked about by the session itself, on this (UI) thread, over the session's active window, until the session ends.
            // Its context is never disposed: that would break this thread's context for the next sign-in (SessionTrustPrompt.ForUiThread).
            session.UseTrustPrompt(SessionTrustPrompt.ForUiThread());

            autoResume = false;
            notice = null;
            SessionUi.Begin();
            DialogResult result;
            using (var hub = new MainHubForm(session))
            {
                result = hub.ShowDialog();
            }

            // Decided before the logout: a logout answered with 106/119 (a session that had quietly expired) must not turn a normal
            // exit or sign-out into an "expired" notice.
            var expired = session.Expiry.IsExpired;

            // Operations end with the session, before the logout: transfers abort, NAS tasks are no longer followed.
            session.EndOperations();

            // SessionEndPolicy: kept sessions survive exit/change of profile; everything else is logged out.
            var forgotten = Task.Run(() => session.EndAsync(expired)).GetAwaiter().GetResult();
            session.Dispose();
            SessionUi.End();

            if (expired)
            {
                notice = Strings.SessionExpiredNotice;

                // The user confirmed leaving such copies when they ended the session; an expired session asked nobody.
                if (session.KeptCopies.Count > 0)
                {
                    notice += " " + Strings.OpenedKeptNotice(session.KeptCopies, session.OpenedFiles.Store.Root);
                }
            }

            // A DSM update whose following ended with this session is checked after the next sign-in to the same NAS, in this run only.
            if (DsmUpgradeFollowUps.Shared.AwaitsCheckAfterSignIn(session.Target))
            {
                var pending = result == DialogResult.Retry ? Strings.UpgCheckAfterSignInNotice : Strings.UpgNotCheckedOnExitNotice;
                notice = notice is null ? pending : notice + " " + pending;
            }

            if (!forgotten.Succeeded)
            {
                var reason = Strings.StoredSessionNotDeleted(Strings.SecretFailure(forgotten.Failure, forgotten.ErrorCode));
                notice = notice is null ? reason : notice + " " + reason;
            }

            if (result != DialogResult.Retry)
            {
                if (notice is not null)
                {
                    MessageBox.Show(notice, Strings.LoginTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                return;
            }
        }
    }
}

/// <summary>
/// UI-wide state of the current signed-in session. After the NAS ended the session, error dialogs of screens still finishing their
/// requests are not shown: the sign-in form shows one explanation instead (no dialog storm).
/// </summary>
internal static class SessionUi
{
    private static volatile bool _ended;

    public static bool Ended => _ended;

    public static void Begin() => _ended = false;

    public static void MarkEnded() => _ended = true;

    public static void End() => _ended = false;
}
