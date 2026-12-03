using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DsmAccess.Core.Networking;

/// <summary>The answer of a successful login. Session id, device id and token are secrets: <c>ToString()</c> hides them.</summary>
public sealed record LoginResult(string Sid, string? Did, string? SynoToken)
{
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Sid = ").Append(SecretRedaction.Mask).Append(", Did = ").Append(Did is null ? "(none)" : SecretRedaction.Mask)
            .Append(", SynoToken = ").Append(SynoToken is null ? "(none)" : SecretRedaction.Mask);
        return true;
    }
}

/// <summary>Resumable session blob: {"sid":"...","synoToken":"..."} (token omitted when absent).</summary>
public sealed record StoredDsmSession(
    [property: JsonPropertyName("sid")] string Sid,
    [property: JsonPropertyName("synoToken"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SynoToken)
{
    // The session is a secret: printing it would leak it into a log line, an exception text or a failing assertion.
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Sid = ").Append(SecretRedaction.Mask).Append(", SynoToken = ").Append(SynoToken is null ? "(none)" : SecretRedaction.Mask);
        return true;
    }

    public static StoredDsmSession? From(LoginResult result) =>
        string.IsNullOrEmpty(result.Sid) ? null : new StoredDsmSession(result.Sid, result.SynoToken);

    public string ToJson() => JsonSerializer.Serialize(this);

    public static StoredDsmSession? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var session = JsonSerializer.Deserialize<StoredDsmSession>(json);
            return session is { Sid.Length: > 0 } ? session : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public sealed record SecureSignInRequest(string RequestId, string? RequestStatus, int? VerifyNumber);

public enum SecureSignInState
{
    Waiting,
    Approved,
    Denied,
    Expired,
    Revoked,
}

/// <summary>One answer of the Secure SignIn poll. <see cref="Token"/> completes the sign-in, so <c>ToString()</c> hides it.</summary>
public sealed record SecureSignInStatus(SecureSignInState State, string? Token, int? VerifyNumber)
{
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("State = ").Append(State).Append(", Token = ").Append(Token is null ? "(none)" : SecretRedaction.Mask).Append(", VerifyNumber = ").Append(VerifyNumber);
        return true;
    }
}

/// <summary>Why a verification code is requested.</summary>
public sealed record OtpChallenge(bool PreviousCodeWasWrong);

public enum SessionResumeOutcome
{
    Resumed,

    /// <summary>The NAS refused the stored session (106/107/119): delete it.</summary>
    Expired,

    /// <summary>Could not verify (network, certificate...): keep the stored session.</summary>
    Unverified,
}

/// <summary>SYNO.API.Auth and SYNO.SecureSignIn client.</summary>
public sealed class DsmAuthenticationService
{
    public const string DeviceName = "DSM Access (Windows)";
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(5);

    private readonly DsmTransport _transport;

    public DsmAuthenticationService(DsmTransport transport, bool postLogin = true)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        PostLogin = postLogin;
    }

    /// <summary>
    /// Sends the password login as POST (hardened: credentials stay out of the URL and access logs).
    /// The macOS app uses GET; DSM accepts both with the same parameters.
    /// </summary>
    public bool PostLogin { get; }

    /// <summary>Delay between Secure SignIn polls; replaceable in tests.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = (span, token) => Task.Delay(span, token);

    // ---------------------------------------------------------------- password login

    /// <summary>Single login call. Establishes the transport session on success.</summary>
    public async Task<LoginResult> LoginAsync(
        string account,
        string password,
        string? otpCode = null,
        string? deviceId = null,
        bool rememberDevice = false,
        CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["account"] = account.Trim(),
            ["passwd"] = password,
            ["format"] = "sid",
            ["enable_syno_token"] = "yes",
        };

        if (!string.IsNullOrWhiteSpace(otpCode))
        {
            parameters["otp_code"] = otpCode.Trim();
        }

        if (!string.IsNullOrEmpty(deviceId))
        {
            parameters["device_id"] = deviceId;
        }

        if (rememberDevice)
        {
            parameters["enable_device_token"] = "yes";
            parameters["device_name"] = DeviceName;
        }

        return await LoginCallAsync(parameters, secureSignIn: false, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Full sign-in: login (optionally with an upfront OTP code), challenge-triggered OTP prompts through
    /// <paramref name="otpProvider"/> (returns null when the user cancels), then SYNO.API.Info query=all.
    /// If discovery fails the session is logged out again.
    /// <para>
    /// A 410 answer (password must change) goes through <paramref name="passwordChange"/> when given: the new password is sent with
    /// <see cref="ResetPasswordAsync"/>; a NAS refusal asks again with the error; after the confirmed change the sign-in is repeated once
    /// with the new password and without the upfront code (it may already be used), so a fresh OTP challenge is possible. A second 410
    /// is reported, never looped. Without <paramref name="passwordChange"/> the 410 is reported to the caller.
    /// </para>
    /// </summary>
    /// <param name="rememberDevice">The user's explicit consent to become a trusted device (device token); independent of storing the
    /// password or the session.</param>
    public async Task<LoginResult> SignInAsync(
        string account,
        string password,
        string? upfrontOtp,
        string? deviceId,
        bool rememberDevice,
        Func<OtpChallenge, CancellationToken, Task<string?>>? otpProvider,
        CancellationToken cancellationToken = default,
        ForcedPasswordChange? passwordChange = null)
    {
        LoginResult result;
        try
        {
            result = await PasswordSignInAsync(account, password, upfrontOtp, deviceId, rememberDevice, otpProvider, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DsmException ex) when (ex.Kind == DsmErrorKind.PasswordMustChange && passwordChange is not null)
        {
            var newPassword = await ChangeRequiredPasswordAsync(account, password, passwordChange, cancellationToken).ConfigureAwait(false);
            result = await PasswordSignInAsync(account, newPassword, null, deviceId, rememberDevice, otpProvider, cancellationToken)
                .ConfigureAwait(false);
        }

        await DiscoverOrLogoutAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task<LoginResult> PasswordSignInAsync(
        string account,
        string password,
        string? upfrontOtp,
        string? deviceId,
        bool rememberDevice,
        Func<OtpChallenge, CancellationToken, Task<string?>>? otpProvider,
        CancellationToken cancellationToken)
    {
        var hasUpfrontOtp = !string.IsNullOrWhiteSpace(upfrontOtp);
        try
        {
            // A device token is only requested together with an OTP code.
            return await LoginAsync(account, password, hasUpfrontOtp ? upfrontOtp : null, hasUpfrontOtp ? null : deviceId,
                hasUpfrontOtp && rememberDevice, cancellationToken).ConfigureAwait(false);
        }
        catch (DsmException ex) when (ex.Kind is DsmErrorKind.NeedsOtp or DsmErrorKind.BadOtp && otpProvider is not null)
        {
            return await ChallengeLoopAsync(account, password, rememberDevice, otpProvider, ex.Kind == DsmErrorKind.BadOtp, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Asks for a new password until the NAS accepts one. Only a NAS refusal (an answer with an error code) asks again; network,
    /// certificate, timeout (outcome unknown) and cancellation end the flow. Returns the password the NAS confirmed.
    /// </summary>
    private async Task<string> ChangeRequiredPasswordAsync(
        string account, string currentPassword, ForcedPasswordChange passwordChange, CancellationToken cancellationToken)
    {
        DsmException? previous = null;
        while (true)
        {
            var proposed = await passwordChange.RequestNewPassword(new PasswordChangeChallenge(previous), cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(proposed))
            {
                throw new DsmException(DsmErrorKind.Cancelled, "Password change cancelled.");
            }

            try
            {
                await ResetPasswordAsync(account, currentPassword, proposed, cancellationToken).ConfigureAwait(false);
            }
            catch (DsmException ex) when (ex.Code is not null && !ex.OutcomeUnknown)
            {
                previous = ex;
                continue;
            }

            passwordChange.OnChanged?.Invoke(proposed);
            return proposed;
        }
    }

    private async Task<LoginResult> ChallengeLoopAsync(
        string account,
        string password,
        bool rememberDevice,
        Func<OtpChallenge, CancellationToken, Task<string?>> otpProvider,
        bool wrongCode,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            var code = await otpProvider(new OtpChallenge(wrongCode), cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(code))
            {
                throw new DsmException(DsmErrorKind.Cancelled, "Verification cancelled.");
            }

            try
            {
                // The OTP retry never sends device_id.
                return await LoginAsync(account, password, code, null, rememberDevice, cancellationToken).ConfigureAwait(false);
            }
            catch (DsmException ex) when (ex.Kind == DsmErrorKind.BadOtp)
            {
                wrongCode = true;
            }
        }
    }

    private async Task DiscoverOrLogoutAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _transport.DiscoverAllAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await LogoutAsync().ConfigureAwait(false);
            throw;
        }
    }

    // ---------------------------------------------------------------- Secure SignIn

    /// <summary>
    /// Client-side limit of the approval wait. The NAS normally ends the request itself (status "timeout"); its own limit is not
    /// measured, so this bound only guarantees that the wait cannot run forever. Replaceable in tests.
    /// </summary>
    public TimeSpan ApprovalTimeLimit { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Time allowed for the best-effort revoke, on its own token (independent of a cancelled sign-in).</summary>
    public TimeSpan CleanupTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary><see cref="DsmException.Detail"/> of the <see cref="DsmErrorKind.SecureSignInExpired"/> raised by <see cref="ApprovalTimeLimit"/>.</summary>
    public const string ApprovalTimeLimitDetail = "client-approval-time-limit";

    /// <summary>
    /// Passwordless sign-in: request, poll every 5 s until approved (at most <see cref="ApprovalTimeLimit"/>), complete, discover.
    /// <paramref name="onVerifyNumber"/> receives the number to confirm on the phone, including one already present in the first
    /// answer, once per distinct value. Every failure that leaves the request open on the NAS (cancellation, the client time limit,
    /// network or protocol errors, a failed completion) revokes it exactly once on a separate short token; a request the NAS already
    /// ended (denied, expired, revoked) is not revoked again.
    /// </summary>
    /// <param name="rememberDevice">The user's explicit consent to become a trusted device; independent of storing a password or session.</param>
    public async Task<LoginResult> SecureSignInAsync(
        string account,
        bool rememberDevice,
        Action<SecureSignInRequest>? onRequestStarted = null,
        Action<int>? onVerifyNumber = null,
        CancellationToken cancellationToken = default)
    {
        await _transport.DiscoverAsync([DsmApi.SecureSignIn.Name], cancellationToken).ConfigureAwait(false);
        if (!_transport.Capabilities.Supports(DsmApi.SecureSignIn))
        {
            throw new DsmException(DsmErrorKind.UnsupportedApi, "Secure SignIn is not available.") { ApiName = DsmApi.SecureSignIn.Name };
        }

        var request = await RequestSecureSignInAsync(account, rememberDevice, cancellationToken).ConfigureAwait(false);

        LoginResult result;
        try
        {
            onRequestStarted?.Invoke(request);
            var token = await AwaitApprovalWithinLimitAsync(account, request, onVerifyNumber, cancellationToken).ConfigureAwait(false);
            result = await CompleteSecureSignInAsync(account, request.RequestId, token, rememberDevice, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (LeavesRequestOpen(ex))
        {
            await RevokeSecureSignInAsync(account, request.RequestId).ConfigureAwait(false);
            throw;
        }

        await DiscoverOrLogoutAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task<string> AwaitApprovalWithinLimitAsync(
        string account, SecureSignInRequest request, Action<int>? onVerifyNumber, CancellationToken cancellationToken)
    {
        using var phase = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        phase.CancelAfter(ApprovalTimeLimit);
        try
        {
            return await AwaitApprovalAsync(account, request, onVerifyNumber, DefaultPollInterval, phase.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (DsmException.IsCancellation(ex) && phase.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new DsmException(DsmErrorKind.SecureSignInExpired, "No approval within the client time limit.", ex) { Detail = ApprovalTimeLimitDetail };
        }
    }

    /// <summary>False only for final states reported by the NAS itself; everything else may leave the request pending.</summary>
    private static bool LeavesRequestOpen(Exception ex) => ex switch
    {
        DsmException { Kind: DsmErrorKind.SecureSignInDenied or DsmErrorKind.SecureSignInRevoked } => false,
        DsmException { Kind: DsmErrorKind.SecureSignInExpired, Detail: var detail } => detail == ApprovalTimeLimitDetail,
        OutOfMemoryException => false,
        _ => true,
    };

    public async Task<SecureSignInRequest> RequestSecureSignInAsync(string account, bool rememberDevice, CancellationToken cancellationToken = default)
    {
        using var envelope = await SecureSignInLoginCallAsync(account.Trim(), authenticatorToken: string.Empty, requestId: string.Empty,
            action: "get_status", rememberDevice, cancellationToken).ConfigureAwait(false);

        var data = envelope.RequireData();
        var id = FlexString(data, "request_id");
        return string.IsNullOrEmpty(id)
            ? throw new DsmException(DsmErrorKind.Decoding, "Missing request_id.") { Detail = "request_id" }
            : new SecureSignInRequest(id, FlexString(data, "request_status"), FlexInt(data, "verify_number"));
    }

    public async Task<SecureSignInStatus> GetSecureSignInStatusAsync(string account, string requestId, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter> { ["account"] = account.Trim(), ["request_id"] = requestId };
        using var envelope = await _transport.ReadAsync(DsmApi.SecureSignIn, "status", parameters, authenticated: false, cancellationToken)
            .ConfigureAwait(false);

        var data = envelope.RequireData();
        var number = FlexInt(data, "verify_number");
        var token = FlexString(data, "token");
        switch (FlexString(data, "status"))
        {
            case "waiting":
                return new SecureSignInStatus(SecureSignInState.Waiting, null, number);
            case "approved" when !string.IsNullOrEmpty(token):
                return new SecureSignInStatus(SecureSignInState.Approved, token, number);
            case "denied" or "corrupted":
                return new SecureSignInStatus(SecureSignInState.Denied, null, number);
            case "timeout":
                return new SecureSignInStatus(SecureSignInState.Expired, null, number);
            case "revoked":
                return new SecureSignInStatus(SecureSignInState.Revoked, null, number);
            default:
                throw new DsmException(DsmErrorKind.InvalidResponse, "Unknown Secure SignIn status.");
        }
    }

    /// <summary>
    /// First status call is immediate; afterwards a poll every <paramref name="interval"/> while waiting. The number from the initial
    /// request is reported first (before any poll); later answers report only a different number, and an answer without a number keeps
    /// the one already reported.
    /// </summary>
    public async Task<string> AwaitApprovalAsync(
        string account,
        SecureSignInRequest request,
        Action<int>? onVerifyNumber,
        TimeSpan interval,
        CancellationToken cancellationToken)
    {
        int? reported = null;
        void Report(int? number)
        {
            if (number is { } value && value != reported)
            {
                reported = value;
                onVerifyNumber?.Invoke(value);
            }
        }

        Report(request.VerifyNumber);
        while (true)
        {
            var status = await GetSecureSignInStatusAsync(account, request.RequestId, cancellationToken).ConfigureAwait(false);
            Report(status.VerifyNumber);

            switch (status.State)
            {
                case SecureSignInState.Approved:
                    return status.Token!;
                case SecureSignInState.Denied:
                    throw new DsmException(DsmErrorKind.SecureSignInDenied, "Sign-in denied in the Secure SignIn app.");
                case SecureSignInState.Expired:
                    throw new DsmException(DsmErrorKind.SecureSignInExpired, "The approval request expired.");
                case SecureSignInState.Revoked:
                    throw new DsmException(DsmErrorKind.SecureSignInRevoked, "The approval request was cancelled.");
            }

            await Delay(interval, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<LoginResult> CompleteSecureSignInAsync(
        string account, string requestId, string token, bool rememberDevice, CancellationToken cancellationToken = default)
    {
        using var envelope = await SecureSignInLoginCallAsync(account.Trim(), token, requestId, "approved", rememberDevice, cancellationToken)
            .ConfigureAwait(false);
        return Establish(envelope.RequireData());
    }

    /// <summary>
    /// Best effort, single attempt: every error is swallowed. Uses its own short timeout (<see cref="CleanupTimeout"/>), independent of
    /// any cancelled token.
    /// </summary>
    public async Task RevokeSecureSignInAsync(string account, string requestId)
    {
        try
        {
            using var cts = new CancellationTokenSource(CleanupTimeout);
            var parameters = new Dictionary<string, DsmParameter> { ["account"] = account.Trim(), ["request_id"] = requestId };
            using var envelope = await _transport.SendAsync(DsmApi.SecureSignIn, "revoke", parameters, authenticated: false,
                DsmHttpMethod.Get, DsmRequestPolicy.SingleAttempt, CleanupTimeout, cts.Token).ConfigureAwait(false);
        }
        catch
        {
            // Intentionally ignored.
        }
    }

    private async Task<DsmEnvelope> SecureSignInLoginCallAsync(
        string account, string authenticatorToken, string requestId, string action, bool rememberDevice, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["account"] = account,
            ["passwd"] = string.Empty,
            ["authenticator_token"] = authenticatorToken,
            ["logintype"] = "local",
            ["type"] = "authenticator",
            ["application"] = "DSM",
            ["request_id"] = requestId,
            ["action"] = action,
        };

        if (rememberDevice)
        {
            parameters["enable_device_token"] = "yes";
            parameters["device_name"] = DeviceName;
        }

        var envelope = await SendLoginAsync(parameters, DsmHttpMethod.Post, cancellationToken).ConfigureAwait(false);
        if (!envelope.Success)
        {
            var error = MapLoginError(envelope.Error, secureSignIn: true);
            envelope.Dispose();
            throw error;
        }

        return envelope;
    }

    // ---------------------------------------------------------------- password reset, logout, resume

    /// <summary>
    /// Forced password change after a 410 answer (SYNO.API.Auth v6 reset): POST, single attempt, passwords sent exactly as given.
    /// A timeout is reported with <see cref="DsmException.OutcomeUnknown"/>: the change may or may not have happened.
    /// </summary>
    public async Task ResetPasswordAsync(string account, string currentPassword, string newPassword, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["account"] = account.Trim(),
            ["passwd"] = currentPassword,
            ["new_passwd"] = newPassword,
        };

        try
        {
            await _transport.PerformAsync(DsmApi.AuthReset, "reset", parameters, authenticated: false, DsmHttpMethod.Post, null, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DsmException ex) when (ex.IsTimeout)
        {
            throw new DsmException(DsmErrorKind.Network, "The password change timed out; whether it took effect is unknown. It was not repeated.", ex)
            {
                IsTimeout = true,
                OutcomeUnknown = true,
            };
        }
    }

    /// <summary>Logs out on the NAS (errors ignored) and always clears the local session.</summary>
    public async Task LogoutAsync()
    {
        if (!_transport.HasSession)
        {
            return;
        }

        try
        {
            using var cts = new CancellationTokenSource(DsmTransport.DefaultTimeout);
            await _transport.PerformAsync(DsmApi.Auth, "logout", cancellationToken: cts.Token).ConfigureAwait(false);
        }
        catch
        {
            // The local session is cleared regardless.
        }
        finally
        {
            _transport.ClearSession();
        }
    }

    /// <summary>Why the last <see cref="SessionResumeOutcome.Unverified"/> resume could not be verified (for the message).</summary>
    public DsmException? LastResumeFailure { get; private set; }

    /// <summary>
    /// The authenticated probe of a resumed session: <c>SYNO.DSM.Info getinfo</c>, the call the macOS app uses for this purpose
    /// ("Your NAS" module, measured on DSM 7.x by the macOS port). It is a read open to every account, so it needs
    /// no administrator right; <c>SYNO.API.Info</c> is unauthenticated and proves nothing.
    /// </summary>
    public static readonly DsmApi SessionProbeApi = new("SYNO.DSM.Info", 2);

    /// <summary>Resumes a stored session with the default probe (<see cref="SessionProbeApi"/>).</summary>
    public Task<SessionResumeOutcome> ResumeAsync(StoredDsmSession stored, CancellationToken cancellationToken = default) =>
        ResumeAsync(stored, async (transport, token) =>
        {
            using var envelope = await transport.ReadAsync(SessionProbeApi, "getinfo", cancellationToken: token).ConfigureAwait(false);
        }, cancellationToken);

    /// <summary>
    /// Resumes a stored session: adopts it, discovers APIs and runs an authenticated probe. Only an answer of the NAS to that probe
    /// decides: success or a 105 refusal (the session exists but lacks the right) resume it; 106/107/119 mean it expired; everything else
    /// (network, certificate, unsupported API, other API errors, and any answer of the unauthenticated discovery, a session-end code
    /// included) leaves it unverified and not adopted.
    /// </summary>
    public async Task<SessionResumeOutcome> ResumeAsync(
        StoredDsmSession stored, Func<DsmTransport, CancellationToken, Task> probe, CancellationToken cancellationToken = default)
    {
        LastResumeFailure = null;
        _transport.AdoptSession(stored.Sid, stored.SynoToken);
        var probing = false;
        try
        {
            // SYNO.API.Info is sent without the session: whatever it answers says nothing about the stored session, a session-end code
            // included. Only the probe's answer may delete the stored copy.
            await _transport.DiscoverAllAsync(cancellationToken).ConfigureAwait(false);
            probing = true;
            await probe(_transport, cancellationToken).ConfigureAwait(false);
            return SessionResumeOutcome.Resumed;
        }
        catch (DsmException ex) when (ex.Kind == DsmErrorKind.SessionExpired && probing)
        {
            _transport.ClearSession();
            return SessionResumeOutcome.Expired;
        }
        catch (DsmException ex) when (ex.ProvesSessionIsAlive && probing)
        {
            return SessionResumeOutcome.Resumed;
        }
        catch (DsmException ex) when (ex.Kind != DsmErrorKind.Cancelled)
        {
            LastResumeFailure = ex;
            _transport.ClearSession();
            return SessionResumeOutcome.Unverified;
        }
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>
    /// Every login step is a single attempt (fresh request, never repeated): a lost answer may still have opened a session or used a
    /// one-time code, so a timeout is reported as <see cref="DsmException.OutcomeUnknown"/> instead of sending the credentials again.
    /// </summary>
    private async Task<DsmEnvelope> SendLoginAsync(
        Dictionary<string, DsmParameter> parameters, DsmHttpMethod httpMethod, CancellationToken cancellationToken)
    {
        try
        {
            return await _transport.SendAsync(DsmApi.Auth, "login", parameters, authenticated: false, httpMethod,
                DsmRequestPolicy.SingleAttempt, null, cancellationToken).ConfigureAwait(false);
        }
        catch (DsmException ex) when (ex.IsTimeout)
        {
            throw new DsmException(DsmErrorKind.Network, "The sign-in request timed out; its result is unknown. It was not repeated.", ex)
            {
                IsTimeout = true,
                OutcomeUnknown = true,
            };
        }
    }

    private async Task<LoginResult> LoginCallAsync(
        Dictionary<string, DsmParameter> parameters, bool secureSignIn, CancellationToken cancellationToken)
    {
        using var envelope = await SendLoginAsync(parameters, PostLogin ? DsmHttpMethod.Post : DsmHttpMethod.Get, cancellationToken)
            .ConfigureAwait(false);

        if (!envelope.Success)
        {
            throw MapLoginError(envelope.Error, secureSignIn);
        }

        return Establish(envelope.Data ?? throw MapLoginError(null, secureSignIn));
    }

    private LoginResult Establish(JsonElement data)
    {
        var sid = FlexString(data, "sid");
        if (string.IsNullOrEmpty(sid))
        {
            throw new DsmException(DsmErrorKind.Decoding, "The login answer has no session id.") { Detail = "sid" };
        }

        var result = new LoginResult(sid, FlexString(data, "did"), FlexString(data, "synotoken"));
        _transport.AdoptSession(result.Sid, result.SynoToken);
        return result;
    }

    /// <summary>Login error mapping; login does not use the generic errors[] handling.</summary>
    public static DsmException MapLoginError(DsmErrorBody? body, bool secureSignIn) => body?.Code switch
    {
        400 when secureSignIn => new DsmException(DsmErrorKind.SecureSignInExpired, "The approval request expired.") { Code = 400 },
        400 => new DsmException(DsmErrorKind.InvalidCredentials, "Incorrect username or password.") { Code = 400 },
        401 => new DsmException(DsmErrorKind.AccountDisabled, "This account is disabled.") { Code = 401 },
        402 => new DsmException(DsmErrorKind.PermissionDenied, "Permission denied.") { Code = 402 },
        403 => new DsmException(DsmErrorKind.NeedsOtp, "A two-factor verification code is required.") { Code = 403 },
        404 => new DsmException(DsmErrorKind.BadOtp, "Incorrect verification code.") { Code = 404 },
        406 => new DsmException(DsmErrorKind.OtpEnforced, "Two-factor authentication is required for this account.") { Code = 406 },
        410 => new DsmException(DsmErrorKind.PasswordMustChange, "The password must be changed.") { Code = 410 },
        { } code => new DsmException(DsmErrorKind.ApiError, $"NAS error (code {DsmException.CodeText(code)}).") { Code = code },
        _ => new DsmException(DsmErrorKind.InvalidResponse, "Unexpected response from the NAS."),
    };

    private static string? FlexString(JsonElement data, string name)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty(name, out var v))
        {
            return null;
        }

        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            _ => null,
        };
    }

    private static int? FlexInt(JsonElement data, string name)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty(name, out var v))
        {
            return null;
        }

        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var number))
        {
            return number;
        }

        return v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }
}
