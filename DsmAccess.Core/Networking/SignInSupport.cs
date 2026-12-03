namespace DsmAccess.Core.Networking;

/// <summary>Why a new password is requested during a forced password change (login answered 410).</summary>
/// <param name="PreviousError">The NAS refusal of the previously proposed password, or null on the first request.</param>
public sealed record PasswordChangeChallenge(DsmException? PreviousError);

/// <summary>
/// Callbacks for the forced password change inside <see cref="DsmAuthenticationService.SignInAsync"/>.
/// <see cref="RequestNewPassword"/> returns the new password exactly as typed, or null when the user cancels.
/// <see cref="OnChanged"/> runs once, only after the NAS confirmed the change, with the password that is now valid.
/// </summary>
public sealed record ForcedPasswordChange(
    Func<PasswordChangeChallenge, CancellationToken, Task<string?>> RequestNewPassword,
    Action<string>? OnChanged = null);

public enum PasswordChangeProblem
{
    None,
    NewPasswordEmpty,
    ConfirmationMismatch,
    SameAsCurrent,
}

/// <summary>Client-side checks before a password change is sent. Passwords are compared exactly (no trimming, ordinal).</summary>
public static class PasswordChangeRules
{
    public static PasswordChangeProblem Validate(string currentPassword, string newPassword, string confirmation)
    {
        ArgumentNullException.ThrowIfNull(currentPassword);
        ArgumentNullException.ThrowIfNull(newPassword);
        ArgumentNullException.ThrowIfNull(confirmation);

        if (newPassword.Length == 0)
        {
            return PasswordChangeProblem.NewPasswordEmpty;
        }

        if (!string.Equals(newPassword, confirmation, StringComparison.Ordinal))
        {
            return PasswordChangeProblem.ConfirmationMismatch;
        }

        return string.Equals(newPassword, currentPassword, StringComparison.Ordinal)
            ? PasswordChangeProblem.SameAsCurrent
            : PasswordChangeProblem.None;
    }
}

/// <summary>Identity of one sign-in attempt; <c>default</c> is never current.</summary>
public readonly record struct SignInAttempt(long Id);

/// <summary>
/// Tracks which sign-in attempt is current so that late callbacks (for example a Secure SignIn verification number queued to the UI
/// thread) from an earlier, cancelled or failed attempt, or arriving after the form closed, are ignored. Also remembers the number
/// already shown for the current attempt so it is displayed and announced exactly once.
/// </summary>
public sealed class SignInAttemptTracker
{
    private readonly object _gate = new();
    private long _lastId;
    private long _currentId;
    private int? _number;

    /// <summary>Starts a new attempt; every earlier attempt stops being current.</summary>
    public SignInAttempt Begin()
    {
        lock (_gate)
        {
            _currentId = ++_lastId;
            _number = null;
            return new SignInAttempt(_currentId);
        }
    }

    public bool IsCurrent(SignInAttempt attempt)
    {
        lock (_gate)
        {
            return attempt.Id != 0 && attempt.Id == _currentId;
        }
    }

    /// <summary>Ends <paramref name="attempt"/> if it is still current (a newer attempt is left untouched).</summary>
    public void End(SignInAttempt attempt)
    {
        lock (_gate)
        {
            if (attempt.Id == _currentId)
            {
                _currentId = 0;
                _number = null;
            }
        }
    }

    /// <summary>Ends whatever attempt is current (the form is closing).</summary>
    public void EndAll()
    {
        lock (_gate)
        {
            _currentId = 0;
            _number = null;
        }
    }

    /// <summary>The verification number shown for the current attempt, if any.</summary>
    public int? CurrentNumber
    {
        get
        {
            lock (_gate)
            {
                return _number;
            }
        }
    }

    /// <summary>
    /// True when <paramref name="number"/> should be shown: the attempt is current and the number differs from the one already shown.
    /// </summary>
    public bool TryAcceptNumber(SignInAttempt attempt, int number)
    {
        lock (_gate)
        {
            if (attempt.Id == 0 || attempt.Id != _currentId || _number == number)
            {
                return false;
            }

            _number = number;
            return true;
        }
    }
}
