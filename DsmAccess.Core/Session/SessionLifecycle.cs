using DsmAccess.Core.Networking;

namespace DsmAccess.Core.Session;

/// <summary>How a signed-in session ends.</summary>
public enum SessionEndReason
{
    /// <summary>"Zakończ" / closing the hub: the program exits.</summary>
    Exit,

    /// <summary>"Zmień profil": back to the sign-in form.</summary>
    ChangeProfile,

    /// <summary>"Wyloguj": end the session on the NAS and forget the stored session, then back to the sign-in form.</summary>
    SignOut,

    /// <summary>The NAS ended the session (106/107/119): nothing to log out, the stored session is useless.</summary>
    Expired,
}

/// <summary>What ending a session does: log out on the NAS, and/or delete the stored (resumable) session.</summary>
public readonly record struct SessionEndPlan(bool LogoutOnNas, bool ForgetStoredSession);

/// <summary>
/// The single rule for ending a session. A session the user chose to keep ("Zachowaj sesję po zamknięciu programu") survives
/// exit and change of profile; every other session is logged out. "Wyloguj" always logs out and forgets the stored session but keeps the
/// profile, the remembered password and the trusted-device token (deleting those is the separate "Zapomnij dane logowania"). An expired
/// session is not logged out (the NAS already ended it) and its stored copy is deleted.
/// </summary>
public static class SessionEndPolicy
{
    public static SessionEndPlan Decide(SessionEndReason reason, bool sessionStored) => reason switch
    {
        SessionEndReason.Exit or SessionEndReason.ChangeProfile => new SessionEndPlan(LogoutOnNas: !sessionStored, ForgetStoredSession: false),
        SessionEndReason.SignOut => new SessionEndPlan(LogoutOnNas: true, ForgetStoredSession: true),
        SessionEndReason.Expired => new SessionEndPlan(LogoutOnNas: false, ForgetStoredSession: sessionStored),
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };

    /// <summary>
    /// Executes <see cref="Decide"/>. The stored session is deleted before the logout so a failed logout cannot leave a resumable copy.
    /// Returns the result of deleting the stored session (<see cref="SecretWrite.Done"/> when nothing had to be deleted).
    /// </summary>
    public static async Task<SecretWrite> EndAsync(
        SessionEndReason reason, bool sessionStored, CredentialStore store, DsmAuthenticationService auth, string account, NasConnectionTarget target)
    {
        var plan = Decide(reason, sessionStored);
        var forgotten = plan.ForgetStoredSession ? store.ForgetSession(account, target) : SecretWrite.Done;
        if (plan.LogoutOnNas)
        {
            await auth.LogoutAsync().ConfigureAwait(false);
        }

        return forgotten;
    }
}

/// <summary>
/// The one place that reacts to the NAS ending the session. It listens to <see cref="DsmTransport.SessionEnded"/> (the transport
/// has already cleared the session, so polling and later calls fail locally without a request), raises <see cref="Expired"/> exactly once
/// and cancels <see cref="Token"/>, so screens stop their work and the app returns to sign-in once instead of every module showing its own
/// error. Nothing is retried after a new sign-in: an interrupted operation must be checked by the user.
/// </summary>
public sealed class SessionExpiryCoordinator : IDisposable
{
    private readonly DsmTransport _transport;
    private readonly CancellationTokenSource _cts = new();
    private int _expired;
    private int _disposed;

    public SessionExpiryCoordinator(DsmTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _transport.SessionEnded += OnSessionEnded;
    }

    /// <summary>Raised once, on the thread that read the session-ending answer.</summary>
    public event EventHandler<DsmSessionEndedEventArgs>? Expired;

    public bool IsExpired => Volatile.Read(ref _expired) == 1;

    /// <summary>Cancelled when the session expires.</summary>
    public CancellationToken Token => _cts.Token;

    /// <summary>The DSM code of the expiry (106, 107 or 119), once expired.</summary>
    public int? Code { get; private set; }

    private void OnSessionEnded(object? sender, DsmSessionEndedEventArgs e)
    {
        if (Interlocked.Exchange(ref _expired, 1) == 1 || Volatile.Read(ref _disposed) == 1)
        {
            return;
        }

        Code = e.Code;
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        Expired?.Invoke(this, e);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _transport.SessionEnded -= OnSessionEnded;
        _cts.Dispose();
    }
}
