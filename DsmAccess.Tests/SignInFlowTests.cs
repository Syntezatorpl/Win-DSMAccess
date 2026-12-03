using DsmAccess.Core.Networking;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>
/// Sign-in regressions: single-attempt login, the Secure SignIn verification number, trusted-device
/// consent, the bounded approval wait with exactly one revoke, stale callbacks, and the forced password change. Loopback fakes only.
/// </summary>
public class SignInFlowTests
{
    private const string LoginOk = """{"success":true,"data":{"sid":"SID1","did":"DEV1","synotoken":"TOK1"}}""";
    private const string Status = "SYNO.SecureSignIn.Authenticator.Request";
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);

    private static (DsmTransport Transport, DsmAuthenticationService Auth) Create(FakeNas nas)
    {
        var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        var auth = new DsmAuthenticationService(transport) { Delay = (_, _) => Task.CompletedTask };
        return (transport, auth);
    }

    private static string Error(int code) => $$$"""{"success":false,"error":{"code":{{{code}}}}}""";

    private static string Request(int? number) => number is { } n
        ? $$$"""{"success":true,"data":{"request_id":"REQ1","request_status":"waiting","verify_number":{{{n}}}}}"""
        : """{"success":true,"data":{"request_id":"REQ1","request_status":"waiting"}}""";

    private static string Waiting(int? number) => number is { } n
        ? $$$"""{"success":true,"data":{"status":"waiting","verify_number":{{{n}}}}}"""
        : """{"success":true,"data":{"status":"waiting"}}""";

    private static string Approved(int? number = null) => number is { } n
        ? $$$"""{"success":true,"data":{"status":"approved","token":"TKN","verify_number":{{{n}}}}}"""
        : """{"success":true,"data":{"status":"approved","token":"TKN"}}""";

    private static HttpResponseMessage Timeout(RecordedRequest _) => throw new TaskCanceledException("timeout");

    // ------------------------------------------------------------ login is a single attempt

    [Fact]
    public async Task A_login_timeout_is_one_attempt_and_reports_an_unknown_outcome()
    {
        var nas = new FakeNas().OnFunc("SYNO.API.Auth", "login", Timeout);
        var (transport, auth) = Create(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.SignInAsync("alex", "Pa55-word!", null, null, false, null));

        Assert.Equal(DsmErrorKind.Network, ex.Kind);
        Assert.True(ex.IsTimeout);
        Assert.True(ex.OutcomeUnknown);
        var login = Assert.Single(nas.For("SYNO.API.Auth", "login"));
        Assert.Equal(HttpMethod.Post, login.Method);
        Assert.False(transport.HasSession);
    }

    [Fact]
    public async Task A_timed_out_otp_login_is_not_repeated_with_the_same_code()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", Error(403)).OnFunc("SYNO.API.Auth", "login", Timeout);
        var (_, auth) = Create(nas);
        var prompts = 0;

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.SignInAsync("alex", "secret", null, null, false, (_, _) =>
        {
            prompts++;
            return Task.FromResult<string?>("123456");
        }));

        Assert.True(ex.OutcomeUnknown);
        Assert.Equal(1, prompts);
        var logins = nas.For("SYNO.API.Auth", "login").ToList();
        Assert.Equal(2, logins.Count);
        Assert.Single(logins, l => l.Params.GetValueOrDefault("otp_code") == "123456");
    }

    [Fact]
    public async Task Each_login_attempt_uses_a_fresh_post_request()
    {
        var bodies = new List<string>();
        var nas = new FakeNas().OnFunc("SYNO.API.Auth", "login", r =>
        {
            bodies.Add(r.Body);
            return FakeNas.Json(Error(404));
        }).OnFunc("SYNO.API.Auth", "login", r =>
        {
            bodies.Add(r.Body);
            return FakeNas.Json(LoginOk);
        });
        var (_, auth) = Create(nas);

        await auth.SignInAsync("alex", "secret", "000000", null, false, (_, _) => Task.FromResult<string?>("123456"));

        Assert.All(nas.For("SYNO.API.Auth", "login"), l => Assert.Equal(HttpMethod.Post, l.Method));
        Assert.Equal(2, bodies.Count);
        Assert.Contains("otp_code=000000", bodies[0]);
        Assert.Contains("otp_code=123456", bodies[1]);
    }

    // ------------------------------------------------------------ Secure SignIn verification number

    private static async Task<List<int>> RunSecureSignIn(string request, params string[] statuses)
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", request, LoginOk).On(Status, "status", statuses);
        var (_, auth) = Create(nas);
        var numbers = new List<int>();
        await auth.SecureSignInAsync("alex", rememberDevice: false, onVerifyNumber: numbers.Add);
        return numbers;
    }

    [Fact]
    public async Task The_number_of_the_first_answer_is_shown_once_while_it_stays_the_same()
    {
        var numbers = await RunSecureSignIn(Request(42), Waiting(42), Waiting(null), Waiting(42), Approved(42));

        Assert.Equal([42], numbers);
    }

    [Fact]
    public async Task A_changed_number_is_shown_after_the_initial_one()
    {
        var numbers = await RunSecureSignIn(Request(42), Waiting(42), Waiting(7), Waiting(7), Approved());

        Assert.Equal([42, 7], numbers);
    }

    [Fact]
    public async Task Without_an_initial_number_the_first_number_from_polling_is_shown_once()
    {
        Assert.Equal([9], await RunSecureSignIn(Request(null), Waiting(null), Waiting(9), Waiting(9), Approved()));
        Assert.Empty(await RunSecureSignIn(Request(null), Waiting(null), Approved()));
    }

    [Fact]
    public async Task The_initial_number_is_reported_before_the_first_poll()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", Request(42), LoginOk).On(Status, "status", Approved());
        var (_, auth) = Create(nas);
        int? pollsWhenShown = null;

        await auth.SecureSignInAsync("alex", rememberDevice: false, onVerifyNumber: _ => pollsWhenShown = nas.For(Status, "status").Count());

        Assert.Equal(0, pollsWhenShown);
    }

    // ------------------------------------------------------------ stale callbacks

    [Fact]
    public void A_late_number_from_an_earlier_attempt_is_ignored_after_a_retry()
    {
        var tracker = new SignInAttemptTracker();
        var first = tracker.Begin();
        Assert.True(tracker.TryAcceptNumber(first, 42));

        var second = tracker.Begin();
        Assert.False(tracker.IsCurrent(first));
        Assert.Null(tracker.CurrentNumber);
        Assert.False(tracker.TryAcceptNumber(first, 7)); // queued by the first attempt, delivered after the retry started
        Assert.Null(tracker.CurrentNumber);

        Assert.True(tracker.TryAcceptNumber(second, 42));
        Assert.False(tracker.TryAcceptNumber(second, 42)); // the same number is shown and announced only once
        Assert.True(tracker.TryAcceptNumber(second, 7));
        Assert.Equal(7, tracker.CurrentNumber);

        tracker.End(first); // ending an old attempt never ends the current one
        Assert.True(tracker.IsCurrent(second));

        tracker.EndAll(); // the form closed
        Assert.False(tracker.IsCurrent(second));
        Assert.False(tracker.TryAcceptNumber(second, 8));
        Assert.False(tracker.TryAcceptNumber(default, 8));
    }

    // ------------------------------------------------------------ trusted-device consent

    [Fact]
    public async Task Secure_signin_without_consent_never_asks_for_a_device_token()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", Request(null), LoginOk).On(Status, "status", Approved());
        var (_, auth) = Create(nas);

        await auth.SecureSignInAsync("alex", rememberDevice: false);

        var logins = nas.For("SYNO.API.Auth", "login").ToList();
        Assert.Equal(2, logins.Count);
        Assert.All(logins, l =>
        {
            Assert.Equal(HttpMethod.Post, l.Method);
            Assert.False(l.Params.ContainsKey("enable_device_token"));
            Assert.False(l.Params.ContainsKey("device_name"));
        });
    }

    [Fact]
    public async Task Secure_signin_with_consent_asks_for_a_device_token_on_both_login_steps()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", Request(null), LoginOk).On(Status, "status", Approved());
        var (_, auth) = Create(nas);

        await auth.SecureSignInAsync("alex", rememberDevice: true);

        Assert.All(nas.For("SYNO.API.Auth", "login"), l => Assert.Equal("yes", l.Params["enable_device_token"]));
    }

    [Fact]
    public async Task Password_signin_without_consent_never_asks_for_a_device_token()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", Error(403), LoginOk);
        var (_, auth) = Create(nas);

        await auth.SignInAsync("alex", "secret", null, null, rememberDevice: false, (_, _) => Task.FromResult<string?>("123456"));

        Assert.All(nas.For("SYNO.API.Auth", "login"), l => Assert.False(l.Params.ContainsKey("enable_device_token")));
    }

    // ------------------------------------------------------------ bounded wait and revoke

    [Fact]
    public async Task Cancelling_the_wait_revokes_exactly_once_on_a_separate_token()
    {
        using var cts = new CancellationTokenSource();
        var nas = new FakeNas()
            .On("SYNO.API.Auth", "login", Request(42))
            .On(Status, "status", Waiting(42))
            .On(Status, "revoke", """{"success":true}""");
        var (transport, auth) = Create(nas);
        auth.Delay = (_, token) =>
        {
            cts.Cancel(); // the user presses "Anuluj Secure SignIn" while waiting
            return Task.Delay(System.Threading.Timeout.Infinite, token);
        };

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => auth.SecureSignInAsync("alex", false, cancellationToken: cts.Token));

        Assert.True(DsmException.IsCancellation(ex));
        var revoke = Assert.Single(nas.For(Status, "revoke"));
        Assert.Equal("REQ1", revoke.Params["request_id"]);
        Assert.False(transport.HasSession);
    }

    [Fact]
    public async Task The_approval_wait_is_bounded_and_revoked_once_when_the_limit_passes()
    {
        var nas = new FakeNas()
            .On("SYNO.API.Auth", "login", Request(null))
            .On(Status, "status", Waiting(null))
            .On(Status, "revoke", """{"success":true}""");
        var (transport, auth) = Create(nas);
        auth.ApprovalTimeLimit = TimeSpan.FromMilliseconds(100);
        auth.Delay = (_, token) => Task.Delay(System.Threading.Timeout.Infinite, token);

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.SecureSignInAsync("alex", false));

        Assert.Equal(DsmErrorKind.SecureSignInExpired, ex.Kind);
        Assert.Equal(DsmAuthenticationService.ApprovalTimeLimitDetail, ex.Detail);
        Assert.Single(nas.For(Status, "revoke"));
        Assert.False(transport.HasSession);
    }

    [Fact]
    public async Task A_network_failure_while_waiting_revokes_once()
    {
        var nas = new FakeNas()
            .On("SYNO.API.Auth", "login", Request(null))
            .OnFunc(Status, "status", _ => throw new HttpRequestException("connection reset"))
            .On(Status, "revoke", """{"success":true}""");
        var (_, auth) = Create(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.SecureSignInAsync("alex", false));

        Assert.Equal(DsmErrorKind.Network, ex.Kind);
        Assert.Single(nas.For(Status, "revoke"));
    }

    [Fact]
    public async Task A_failed_completion_revokes_once()
    {
        var nas = new FakeNas()
            .On("SYNO.API.Auth", "login", Request(null), Error(1234))
            .On(Status, "status", Approved())
            .On(Status, "revoke", """{"success":true}""");
        var (transport, auth) = Create(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.SecureSignInAsync("alex", false));

        Assert.Equal(1234, ex.Code);
        Assert.Single(nas.For(Status, "revoke"));
        Assert.False(transport.HasSession);
    }

    [Theory]
    [InlineData("denied")]
    [InlineData("timeout")]
    [InlineData("revoked")]
    public async Task A_request_the_nas_already_ended_is_not_revoked_again(string status)
    {
        var nas = new FakeNas()
            .On("SYNO.API.Auth", "login", Request(null))
            .On(Status, "status", $$$"""{"success":true,"data":{"status":"{{{status}}}"}}""")
            .On(Status, "revoke", """{"success":true}""");
        var (_, auth) = Create(nas);

        await Assert.ThrowsAsync<DsmException>(() => auth.SecureSignInAsync("alex", false));

        Assert.Empty(nas.For(Status, "revoke"));
    }

    [Fact]
    public async Task A_revoke_that_never_answers_is_bounded_by_the_cleanup_timeout()
    {
        var handler = new DelegateHandler(async (request, token) =>
        {
            var query = request.RequestUri!.Query;
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(token);
            if (query.Contains("SYNO.API.Info", StringComparison.Ordinal))
            {
                return FakeNas.Json("""{"success":true,"data":{"SYNO.API.Auth":{"path":"entry.cgi","minVersion":1,"maxVersion":7},"SYNO.SecureSignIn.Authenticator.Request":{"path":"entry.cgi","minVersion":1,"maxVersion":1}}}""");
            }

            if (body.Contains("method=login", StringComparison.Ordinal))
            {
                return FakeNas.Json(Request(null));
            }

            if (query.Contains("method=revoke", StringComparison.Ordinal))
            {
                await Task.Delay(System.Threading.Timeout.Infinite, token); // the NAS stops answering
            }

            return FakeNas.Json(Waiting(null));
        });
        using var transport = new DsmTransport(Endpoint, handler) { RetryDelay = TimeSpan.Zero };
        var auth = new DsmAuthenticationService(transport)
        {
            CleanupTimeout = TimeSpan.FromMilliseconds(200),
            Delay = (_, _) => throw new OperationCanceledException(),
        };

        var started = DateTime.UtcNow;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => auth.SecureSignInAsync("alex", false));

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10), "the cleanup must not wait for the NAS indefinitely");
    }

    // ------------------------------------------------------------ forced password change

    [Fact]
    public async Task A_forced_password_change_sends_the_new_password_exactly_and_signs_in_with_it()
    {
        const string current = "Old pass 1";
        const string proposed = "  Nowe hasło ź! ";
        var nas = new FakeNas()
            .On("SYNO.API.Auth", "login", Error(410), LoginOk)
            .On("SYNO.API.Auth", "reset", """{"success":true,"data":{}}""");
        var (transport, auth) = Create(nas);
        var challenges = new List<PasswordChangeChallenge>();
        var confirmed = new List<string>();

        var result = await auth.SignInAsync("alex", current, "111222", "DEVICE", false, null, default, new ForcedPasswordChange(
            (challenge, _) =>
            {
                challenges.Add(challenge);
                Assert.Empty(confirmed); // nothing is claimed before the NAS answered
                return Task.FromResult<string?>(proposed);
            },
            confirmed.Add));

        Assert.Equal("SID1", result.Sid);
        Assert.Equal([new PasswordChangeChallenge(null)], challenges);
        Assert.Equal([proposed], confirmed);

        var reset = Assert.Single(nas.For("SYNO.API.Auth", "reset"));
        Assert.Equal(HttpMethod.Post, reset.Method);
        Assert.Equal("6", reset.Params["version"]);
        Assert.Equal(current, reset.Params["passwd"]);
        Assert.Equal(proposed, reset.Params["new_passwd"]);

        var logins = nas.For("SYNO.API.Auth", "login").ToList();
        Assert.Equal(2, logins.Count);
        Assert.Equal(current, logins[0].Params["passwd"]);
        Assert.Equal(proposed, logins[1].Params["passwd"]);
        Assert.False(logins[1].Params.ContainsKey("otp_code")); // the upfront code may already be used
        Assert.Equal("DEVICE", logins[1].Params["device_id"]);
        Assert.Equal("all", nas.Requests.Last(r => r.Api == "SYNO.API.Info").Params["query"]);
        Assert.True(transport.HasSession);
    }

    [Fact]
    public async Task After_a_password_change_a_new_otp_challenge_is_prompted()
    {
        var nas = new FakeNas()
            .On("SYNO.API.Auth", "login", Error(410), Error(403), LoginOk)
            .On("SYNO.API.Auth", "reset", """{"success":true,"data":{}}""");
        var (_, auth) = Create(nas);

        await auth.SignInAsync("alex", "old-pass", null, null, false, (_, _) => Task.FromResult<string?>("654321"), default,
            new ForcedPasswordChange((_, _) => Task.FromResult<string?>("new-pass")));

        var logins = nas.For("SYNO.API.Auth", "login").ToList();
        Assert.Equal(3, logins.Count);
        Assert.Equal("new-pass", logins[2].Params["passwd"]);
        Assert.Equal("654321", logins[2].Params["otp_code"]);
    }

    [Fact]
    public async Task A_refused_new_password_asks_again_with_the_reason_and_succeeds_on_the_next_one()
    {
        var nas = new FakeNas()
            .On("SYNO.API.Auth", "login", Error(410), LoginOk)
            .On("SYNO.API.Auth", "reset", Error(1234), """{"success":true,"data":{}}""");
        var (_, auth) = Create(nas);
        var challenges = new List<PasswordChangeChallenge>();
        var proposals = new Queue<string>(["weak", "Strong-Enough-1"]);
        var confirmed = new List<string>();

        await auth.SignInAsync("alex", "old-pass", null, null, false, null, default, new ForcedPasswordChange(
            (challenge, _) =>
            {
                challenges.Add(challenge);
                return Task.FromResult<string?>(proposals.Dequeue());
            },
            confirmed.Add));

        Assert.Equal(2, challenges.Count);
        Assert.Null(challenges[0].PreviousError);
        Assert.Equal(1234, challenges[1].PreviousError?.Code);
        Assert.Equal(["Strong-Enough-1"], confirmed);
        Assert.Equal(["weak", "Strong-Enough-1"], nas.For("SYNO.API.Auth", "reset").Select(r => r.Params["new_passwd"]));
    }

    [Fact]
    public async Task A_refused_new_password_followed_by_cancel_changes_nothing()
    {
        var nas = new FakeNas()
            .On("SYNO.API.Auth", "login", Error(410))
            .On("SYNO.API.Auth", "reset", Error(1234));
        var (transport, auth) = Create(nas);
        var answers = new Queue<string?>(["weak", null]);
        var confirmed = new List<string>();

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.SignInAsync("alex", "old-pass", null, null, false, null, default,
            new ForcedPasswordChange((_, _) => Task.FromResult(answers.Dequeue()), confirmed.Add)));

        Assert.Equal(DsmErrorKind.Cancelled, ex.Kind);
        Assert.Empty(confirmed);
        Assert.Single(nas.For("SYNO.API.Auth", "reset"));
        Assert.Single(nas.For("SYNO.API.Auth", "login"));
        Assert.False(transport.HasSession);
    }

    [Fact]
    public async Task A_password_change_timeout_is_not_repeated_and_not_reported_as_success()
    {
        var nas = new FakeNas()
            .On("SYNO.API.Auth", "login", Error(410))
            .OnFunc("SYNO.API.Auth", "reset", Timeout);
        var (_, auth) = Create(nas);
        var prompts = 0;
        var confirmed = new List<string>();

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.SignInAsync("alex", "old-pass", null, null, false, null, default,
            new ForcedPasswordChange((_, _) =>
            {
                prompts++;
                return Task.FromResult<string?>("new-pass");
            }, confirmed.Add)));

        Assert.True(ex.OutcomeUnknown);
        Assert.Equal(1, prompts);
        Assert.Empty(confirmed);
        Assert.Single(nas.For("SYNO.API.Auth", "reset"));
    }

    /// <summary>
    /// A 3xx answer to the reset is not a NAS refusal. The password may already have changed, so the flow ends with the
    /// refused redirect instead of asking for another password and sending a second reset. Formerly the 3xx carried a DSM
    /// <see cref="DsmException.Code"/> and the loop treated it as "refused, try again".
    /// </summary>
    [Theory]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(303)]
    [InlineData(307)]
    [InlineData(308)]
    public async Task A_redirected_password_change_ends_the_flow_and_is_never_retried_as_a_refusal(int status)
    {
        var nas = new FakeNas()
            .On("SYNO.API.Auth", "login", Error(410), LoginOk)
            .OnFunc("SYNO.API.Auth", "reset", _ => RedirectFixture.Redirect(status));
        var (transport, auth) = Create(nas);
        var challenges = new List<PasswordChangeChallenge>();
        var confirmed = new List<string>();

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.SignInAsync("alex", "old-pass", null, null, false, null, default,
            new ForcedPasswordChange((challenge, _) =>
            {
                challenges.Add(challenge);
                // A second prompt would be the regression; cancelling it keeps a regressed loop from asking forever.
                return Task.FromResult<string?>(challenges.Count == 1 ? "New-Pass-1" : null);
            }, confirmed.Add)));

        Assert.Equal(DsmErrorKind.RedirectRefused, ex.Kind);
        Assert.Equal(status, ex.HttpStatus);
        Assert.Null(ex.Code);
        Assert.False(DsmException.ProvesNotApplied(ex));
        Assert.Equal([new PasswordChangeChallenge(null)], challenges);                  // asked once, never "refused, try again"
        Assert.Empty(confirmed);                                                         // the change is not reported as confirmed
        Assert.Equal(["New-Pass-1"], nas.For("SYNO.API.Auth", "reset").Select(r => r.Params["new_passwd"])); // sent once
        Assert.Single(nas.For("SYNO.API.Auth", "login"));                                // no sign-in with a password not confirmed
        Assert.DoesNotContain(nas.Requests, r => r.Uri.Host == "proxy.example");         // the redirect was not followed
        Assert.False(transport.HasSession);
    }

    [Fact]
    public async Task A_second_password_change_demand_is_reported_instead_of_looping()
    {
        var nas = new FakeNas()
            .On("SYNO.API.Auth", "login", Error(410))
            .On("SYNO.API.Auth", "reset", """{"success":true,"data":{}}""");
        var (_, auth) = Create(nas);
        var prompts = 0;

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.SignInAsync("alex", "old-pass", null, null, false, null, default,
            new ForcedPasswordChange((_, _) =>
            {
                prompts++;
                return Task.FromResult<string?>("new-pass");
            })));

        Assert.Equal(DsmErrorKind.PasswordMustChange, ex.Kind);
        Assert.Equal(1, prompts);
        Assert.Equal(2, nas.For("SYNO.API.Auth", "login").Count());
    }

    [Fact]
    public async Task Without_a_password_change_handler_the_demand_is_reported()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", Error(410));
        var (_, auth) = Create(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.SignInAsync("alex", "old-pass", null, null, false, null));

        Assert.Equal(DsmErrorKind.PasswordMustChange, ex.Kind);
        Assert.Empty(nas.For("SYNO.API.Auth", "reset"));
    }

    [Theory]
    [InlineData("current", "", "", PasswordChangeProblem.NewPasswordEmpty)]
    [InlineData("current", "new one", "new one ", PasswordChangeProblem.ConfirmationMismatch)]
    [InlineData("current", "Nowe", "nowe", PasswordChangeProblem.ConfirmationMismatch)]
    [InlineData("current", "current", "current", PasswordChangeProblem.SameAsCurrent)]
    [InlineData("current", " current", " current", PasswordChangeProblem.None)]
    [InlineData("current", "  Nowe hasło ź! ", "  Nowe hasło ź! ", PasswordChangeProblem.None)]
    public void Password_change_input_is_validated_exactly(string current, string proposed, string confirmation, PasswordChangeProblem expected) =>
        Assert.Equal(expected, PasswordChangeRules.Validate(current, proposed, confirmation));

    // ------------------------------------------------------------ no secrets in diagnostics

    [Fact]
    public async Task Sign_in_failures_never_carry_passwords_or_codes_in_their_texts()
    {
        const string password = "Tajne-Haslo-91";
        const string newPassword = "Nowe-Tajne-92";
        const string otp = "918273";
        var failures = new List<Exception>();

        var timeout = new FakeNas().OnFunc("SYNO.API.Auth", "login", Timeout);
        failures.Add(await Assert.ThrowsAsync<DsmException>(() => Create(timeout).Auth.SignInAsync("alex", password, otp, null, false, null)));

        var offline = new FakeNas().OnFunc("SYNO.API.Auth", "login", r => throw new HttpRequestException("failed " + r.Uri + " " + r.Body));
        failures.Add(await Assert.ThrowsAsync<DsmException>(() => Create(offline).Auth.SignInAsync("alex", password, otp, null, false, null)));

        var refused = new FakeNas().On("SYNO.API.Auth", "login", Error(410)).On("SYNO.API.Auth", "reset", Error(1234));
        var refusals = new List<DsmException>();
        failures.Add(await Assert.ThrowsAsync<DsmException>(() => Create(refused).Auth.SignInAsync("alex", password, null, null, false, null, default,
            new ForcedPasswordChange((challenge, _) =>
            {
                if (challenge.PreviousError is { } error)
                {
                    refusals.Add(error);
                    return Task.FromResult<string?>(null);
                }

                return Task.FromResult<string?>(newPassword);
            }))));
        failures.AddRange(refusals);

        var resetTimeout = new FakeNas().On("SYNO.API.Auth", "login", Error(410)).OnFunc("SYNO.API.Auth", "reset", Timeout);
        failures.Add(await Assert.ThrowsAsync<DsmException>(() => Create(resetTimeout).Auth.SignInAsync("alex", password, null, null, false, null, default,
            new ForcedPasswordChange((_, _) => Task.FromResult<string?>(newPassword)))));

        Assert.Equal(5, failures.Count);
        foreach (var failure in failures)
        {
            var shown = DsmException.Chain(failure);
            foreach (var secret in new[] { password, newPassword, otp })
            {
                Assert.DoesNotContain(secret, shown, StringComparison.Ordinal);
                Assert.DoesNotContain(secret, failure.Message, StringComparison.Ordinal);
                Assert.DoesNotContain(secret, (failure as DsmException)?.Detail ?? string.Empty, StringComparison.Ordinal);
            }
        }
    }
}
