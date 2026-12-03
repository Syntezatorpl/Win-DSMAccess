using DsmAccess.Core.Networking;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

public class AuthenticationTests
{
    private const string LoginOk = """{"success":true,"data":{"sid":"SID1","did":"DEV1","synotoken":"TOK1"}}""";
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);

    private static (DsmTransport Transport, DsmAuthenticationService Auth) Create(FakeNas nas, bool post = true)
    {
        var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        var auth = new DsmAuthenticationService(transport, post) { Delay = (_, _) => Task.CompletedTask };
        return (transport, auth);
    }

    private static string Error(int code) => $$$"""{"success":false,"error":{"code":{{{code}}}}}""";

    // ------------------------------------------------------------ standard login

    [Fact]
    public async Task Login_sends_the_documented_parameters_and_establishes_the_session()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", LoginOk);
        var (transport, auth) = Create(nas);

        var result = await auth.LoginAsync("  alex  ", "p@ss word+1");

        Assert.Equal(new LoginResult("SID1", "DEV1", "TOK1"), result);
        Assert.Equal("SID1", transport.SessionId);
        Assert.Equal("TOK1", transport.SynoToken);

        var call = nas.For("SYNO.API.Auth", "login").Single();
        Assert.Equal(HttpMethod.Post, call.Method);
        Assert.Equal(string.Empty, call.Uri.Query);
        Assert.Equal("7", call.Params["version"]);
        Assert.Equal("alex", call.Params["account"]);
        Assert.Equal("p@ss word+1", call.Params["passwd"]);
        Assert.Equal("sid", call.Params["format"]);
        Assert.Equal("yes", call.Params["enable_syno_token"]);
        foreach (var absent in new[] { "session", "otp_code", "device_id", "enable_device_token", "device_name", "_sid", "SynoToken" })
        {
            Assert.False(call.Params.ContainsKey(absent), absent + " must not be sent");
        }
    }

    [Fact]
    public async Task Login_can_use_GET_like_the_macos_app()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", LoginOk);
        var (_, auth) = Create(nas, post: false);

        await auth.LoginAsync("alex", "secret");

        var call = nas.For("SYNO.API.Auth", "login").Single();
        Assert.Equal(HttpMethod.Get, call.Method);
        Assert.Contains("passwd=secret", call.Uri.Query);
    }

    [Fact]
    public async Task Login_uses_version_six_when_the_nas_only_offers_six()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", LoginOk);
        nas.Apis["SYNO.API.Auth"] = new FakeApi("entry.cgi", 1, 6);
        var (_, auth) = Create(nas);

        await auth.LoginAsync("alex", "secret");

        Assert.Equal("6", nas.For("SYNO.API.Auth", "login").Single().Params["version"]);
    }

    [Fact]
    public async Task Login_fails_when_the_nas_only_offers_versions_below_the_minimum()
    {
        var nas = new FakeNas();
        nas.Apis["SYNO.API.Auth"] = new FakeApi("entry.cgi", 1, 2);
        var (_, auth) = Create(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.LoginAsync("alex", "secret"));
        Assert.Equal(DsmErrorKind.UnsupportedApiVersion, ex.Kind);
    }

    [Fact]
    public async Task Login_with_otp_device_id_and_remember_device_sends_the_extra_parameters()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", LoginOk);
        var (_, auth) = Create(nas);

        await auth.LoginAsync("alex", "secret", " 123456 ", "DEVICE", rememberDevice: true);

        var call = nas.For("SYNO.API.Auth", "login").Single();
        Assert.Equal("123456", call.Params["otp_code"]);
        Assert.Equal("DEVICE", call.Params["device_id"]);
        Assert.Equal("yes", call.Params["enable_device_token"]);
        Assert.Equal("DSM Access (Windows)", call.Params["device_name"]);
    }

    [Theory]
    [InlineData(400, DsmErrorKind.InvalidCredentials)]
    [InlineData(401, DsmErrorKind.AccountDisabled)]
    [InlineData(402, DsmErrorKind.PermissionDenied)]
    [InlineData(403, DsmErrorKind.NeedsOtp)]
    [InlineData(404, DsmErrorKind.BadOtp)]
    [InlineData(406, DsmErrorKind.OtpEnforced)]
    [InlineData(410, DsmErrorKind.PasswordMustChange)]
    [InlineData(1234, DsmErrorKind.ApiError)]
    public async Task Login_error_codes_are_mapped(int code, DsmErrorKind expected)
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", Error(code));
        var (transport, auth) = Create(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.LoginAsync("alex", "secret"));

        Assert.Equal(expected, ex.Kind);
        Assert.Equal(code, ex.Code);
        Assert.False(transport.HasSession);
    }

    [Fact]
    public async Task Login_does_not_treat_session_codes_as_session_expiry()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", Error(105));
        var (_, auth) = Create(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.LoginAsync("alex", "secret"));
        Assert.Equal(DsmErrorKind.ApiError, ex.Kind);
    }

    [Fact]
    public async Task Login_without_a_session_id_is_a_decoding_error()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", """{"success":true,"data":{"did":"x"}}""");
        var (_, auth) = Create(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.LoginAsync("alex", "secret"));
        Assert.Equal(DsmErrorKind.Decoding, ex.Kind);
    }

    [Fact]
    public async Task Login_ignores_unknown_fields_and_a_missing_synotoken()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", """{"success":true,"data":{"sid":"S","is_portal_port":false,"account":"alex"}}""");
        var (transport, auth) = Create(nas);

        var result = await auth.LoginAsync("alex", "secret");

        Assert.Equal(new LoginResult("S", null, null), result);
        Assert.Equal("S", transport.SessionId);
    }

    // ------------------------------------------------------------ 2FA

    [Fact]
    public async Task Challenge_triggered_otp_is_prompted_and_retried_without_the_device_id()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", Error(403), LoginOk);
        var (transport, auth) = Create(nas);
        var challenges = new List<OtpChallenge>();

        var result = await auth.SignInAsync("alex", "secret", null, "OLD-DEVICE", rememberDevice: true, (challenge, _) =>
        {
            challenges.Add(challenge);
            return Task.FromResult<string?>("654321");
        });

        Assert.Equal("DEV1", result.Did);
        Assert.Equal([new OtpChallenge(false)], challenges);

        var calls = nas.For("SYNO.API.Auth", "login").ToList();
        Assert.Equal(2, calls.Count);
        Assert.Equal("OLD-DEVICE", calls[0].Params["device_id"]);
        Assert.False(calls[0].Params.ContainsKey("otp_code"));
        Assert.False(calls[0].Params.ContainsKey("enable_device_token"));
        Assert.Equal("654321", calls[1].Params["otp_code"]);
        Assert.False(calls[1].Params.ContainsKey("device_id"));
        Assert.Equal("yes", calls[1].Params["enable_device_token"]);
        Assert.Equal("DSM Access (Windows)", calls[1].Params["device_name"]);

        Assert.Equal("all", nas.Requests.Last(r => r.Api == "SYNO.API.Info").Params["query"]);
        Assert.Equal("SID1", transport.SessionId);
    }

    [Fact]
    public async Task A_wrong_code_asks_again_and_flags_the_challenge()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", Error(403), Error(404), LoginOk);
        var (_, auth) = Create(nas);
        var challenges = new List<OtpChallenge>();
        var codes = new Queue<string>(["000000", "123456"]);

        await auth.SignInAsync("alex", "secret", null, null, false, (challenge, _) =>
        {
            challenges.Add(challenge);
            return Task.FromResult<string?>(codes.Dequeue());
        });

        Assert.Equal([new OtpChallenge(false), new OtpChallenge(true)], challenges);
        Assert.Equal(3, nas.For("SYNO.API.Auth", "login").Count());
    }

    [Fact]
    public async Task Dismissing_the_otp_prompt_cancels_the_sign_in()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", Error(403));
        var (transport, auth) = Create(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() =>
            auth.SignInAsync("alex", "secret", null, null, false, (_, _) => Task.FromResult<string?>(null)));

        Assert.Equal(DsmErrorKind.Cancelled, ex.Kind);
        Assert.False(transport.HasSession);
    }

    [Fact]
    public async Task Without_an_otp_provider_the_challenge_is_reported_to_the_caller()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", Error(403));
        var (_, auth) = Create(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.SignInAsync("alex", "secret", null, null, false, null));
        Assert.Equal(DsmErrorKind.NeedsOtp, ex.Kind);
    }

    [Fact]
    public async Task Upfront_otp_is_sent_with_the_first_login_and_requests_a_device_token()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", LoginOk);
        var (_, auth) = Create(nas);

        await auth.SignInAsync("alex", "secret", "111222", "OLD-DEVICE", rememberDevice: true, otpProvider: null);

        var call = nas.For("SYNO.API.Auth", "login").Single();
        Assert.Equal("111222", call.Params["otp_code"]);
        Assert.Equal("yes", call.Params["enable_device_token"]);
        Assert.False(call.Params.ContainsKey("device_id"));
    }

    [Fact]
    public async Task A_wrong_upfront_code_falls_back_to_the_prompt()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", Error(404), LoginOk);
        var (_, auth) = Create(nas);
        OtpChallenge? seen = null;

        await auth.SignInAsync("alex", "secret", "000000", null, false, (challenge, _) =>
        {
            seen = challenge;
            return Task.FromResult<string?>("123456");
        });

        Assert.Equal(new OtpChallenge(true), seen);
    }

    [Fact]
    public async Task Sign_in_without_otp_never_requests_a_device_token_on_the_first_attempt()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", LoginOk);
        var (_, auth) = Create(nas);

        await auth.SignInAsync("alex", "secret", null, "DEVICE", rememberDevice: true, otpProvider: null);

        var call = nas.For("SYNO.API.Auth", "login").Single();
        Assert.Equal("DEVICE", call.Params["device_id"]);
        Assert.False(call.Params.ContainsKey("enable_device_token"));
    }

    // ------------------------------------------------------------ session lifecycle

    [Fact]
    public async Task A_failed_capability_discovery_after_login_logs_out_again()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", LoginOk).On("SYNO.API.Auth", "logout", """{"success":true}""");
        nas.InfoOverride = r => r.Params["query"] == "all" ? FakeNas.Json("""{"success":false,"error":{"code":102}}""") : null;
        var (transport, auth) = Create(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.SignInAsync("alex", "secret", null, null, false, null));

        Assert.Equal(DsmErrorKind.ApiError, ex.Kind);
        Assert.False(transport.HasSession);
        var logout = nas.For("SYNO.API.Auth", "logout").Single();
        Assert.Equal("SID1", logout.Params["_sid"]);
    }

    [Fact]
    public async Task Logout_is_authenticated_without_a_session_parameter_and_clears_the_session()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", LoginOk).On("SYNO.API.Auth", "logout", """{"success":true}""");
        var (transport, auth) = Create(nas);
        await auth.LoginAsync("alex", "secret");

        await auth.LogoutAsync();

        var call = nas.For("SYNO.API.Auth", "logout").Single();
        Assert.Equal("SID1", call.Params["_sid"]);
        Assert.Equal("TOK1", call.Params["SynoToken"]);
        Assert.Equal("7", call.Params["version"]);
        Assert.False(call.Params.ContainsKey("session"));
        Assert.False(transport.HasSession);
        Assert.Null(transport.SynoToken);
    }

    [Fact]
    public async Task Logout_clears_the_local_session_even_when_the_nas_is_unreachable()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", LoginOk)
            .OnFunc("SYNO.API.Auth", "logout", _ => throw new HttpRequestException("offline"));
        var (transport, auth) = Create(nas);
        await auth.LoginAsync("alex", "secret");

        await auth.LogoutAsync();

        Assert.False(transport.HasSession);
    }

    [Fact]
    public async Task Logout_without_a_session_sends_nothing()
    {
        var nas = new FakeNas();
        var (_, auth) = Create(nas);

        await auth.LogoutAsync();

        Assert.Empty(nas.Requests);
    }

    [Fact]
    public async Task Resume_with_a_valid_session_adopts_it_and_probes()
    {
        var nas = new FakeNas();
        var (transport, auth) = Create(nas);
        var probed = false;

        var outcome = await auth.ResumeAsync(new StoredDsmSession("S", "T"), (t, _) =>
        {
            probed = true;
            Assert.Equal("S", t.SessionId);
            Assert.Equal("T", t.SynoToken);
            return Task.CompletedTask;
        });

        Assert.Equal(SessionResumeOutcome.Resumed, outcome);
        Assert.True(probed);
        Assert.Equal("all", nas.Requests.Single().Params["query"]);
        Assert.True(transport.HasSession);
    }

    [Theory]
    [InlineData(DsmErrorKind.SessionExpired, null, SessionResumeOutcome.Expired)]
    [InlineData(DsmErrorKind.PermissionDenied, 105, SessionResumeOutcome.Resumed)]
    // A generic API error, an unsupported API/version or a code-less refusal does not prove the stored session is alive.
    [InlineData(DsmErrorKind.PermissionDenied, null, SessionResumeOutcome.Unverified)]
    [InlineData(DsmErrorKind.ApiError, 4562, SessionResumeOutcome.Unverified)]
    [InlineData(DsmErrorKind.UnsupportedApi, null, SessionResumeOutcome.Unverified)]
    [InlineData(DsmErrorKind.UnsupportedApiVersion, null, SessionResumeOutcome.Unverified)]
    [InlineData(DsmErrorKind.ItemOperationFailed, 1100, SessionResumeOutcome.Unverified)]
    [InlineData(DsmErrorKind.Network, null, SessionResumeOutcome.Unverified)]
    [InlineData(DsmErrorKind.UntrustedCertificate, null, SessionResumeOutcome.Unverified)]
    public async Task Resume_classifies_probe_failures(DsmErrorKind failure, int? code, SessionResumeOutcome expected)
    {
        var (transport, auth) = Create(new FakeNas());

        var outcome = await auth.ResumeAsync(new StoredDsmSession("S", "T"), (_, _) => throw new DsmException(failure) { Code = code });

        Assert.Equal(expected, outcome);
        Assert.Equal(expected == SessionResumeOutcome.Resumed, transport.HasSession);
    }

    [Fact]
    public void Stored_session_json_matches_the_documented_schema()
    {
        Assert.Equal("""{"sid":"S","synoToken":"T"}""", new StoredDsmSession("S", "T").ToJson());
        Assert.Equal("""{"sid":"S"}""", new StoredDsmSession("S", null).ToJson());
        Assert.Equal(new StoredDsmSession("S", "T"), StoredDsmSession.TryParse("""{"sid":"S","synoToken":"T"}"""));
        Assert.Null(StoredDsmSession.From(new LoginResult("", null, "T")));
        Assert.Equal(new StoredDsmSession("S", null), StoredDsmSession.From(new LoginResult("S", "D", null)));
        Assert.Null(StoredDsmSession.TryParse("nonsense"));
        Assert.Null(StoredDsmSession.TryParse("""{"sid":""}"""));
        Assert.Null(StoredDsmSession.TryParse(null));
    }

    // ------------------------------------------------------------ Secure SignIn

    private const string RequestOk = """{"success":true,"data":{"request_id":"REQ1","request_status":"waiting","verify_number":42}}""";

    [Fact]
    public async Task Secure_signin_requests_polls_until_approval_and_completes()
    {
        var nas = new FakeNas()
            .On("SYNO.API.Auth", "login", RequestOk, LoginOk)
            .On("SYNO.SecureSignIn.Authenticator.Request", "status",
                """{"success":true,"data":{"status":"waiting"}}""",
                """{"success":true,"data":{"status":"waiting","verify_number":"7"}}""",
                """{"success":true,"data":{"status":"approved","token":"TKN"}}""");
        var (transport, auth) = Create(nas);
        var delays = new List<TimeSpan>();
        auth.Delay = (span, _) =>
        {
            delays.Add(span);
            return Task.CompletedTask;
        };
        var numbers = new List<int>();
        SecureSignInRequest? started = null;

        var result = await auth.SecureSignInAsync("alex", rememberDevice: true, r => started = r, numbers.Add);

        Assert.Equal("SID1", result.Sid);
        Assert.Equal(new SecureSignInRequest("REQ1", "waiting", 42), started);
        Assert.Equal([42, 7], numbers); // the number of the first answer is shown too, then the change
        Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5)], delays);
        Assert.Equal("SID1", transport.SessionId);

        var logins = nas.For("SYNO.API.Auth", "login").ToList();
        var step1 = logins[0].Params;
        Assert.Equal(HttpMethod.Post, logins[0].Method);
        Assert.Equal("7", step1["version"]);
        Assert.Equal("alex", step1["account"]);
        Assert.Equal(string.Empty, step1["passwd"]);
        Assert.Equal(string.Empty, step1["authenticator_token"]);
        Assert.Equal("local", step1["logintype"]);
        Assert.Equal("authenticator", step1["type"]);
        Assert.Equal("DSM", step1["application"]);
        Assert.Equal(string.Empty, step1["request_id"]);
        Assert.Equal("get_status", step1["action"]);
        Assert.Equal("yes", step1["enable_device_token"]);
        Assert.Equal("DSM Access (Windows)", step1["device_name"]);
        Assert.False(step1.ContainsKey("format"));
        Assert.False(step1.ContainsKey("enable_syno_token"));

        var step3 = logins[1].Params;
        Assert.Equal("TKN", step3["authenticator_token"]);
        Assert.Equal("REQ1", step3["request_id"]);
        Assert.Equal("approved", step3["action"]);

        var polls = nas.For("SYNO.SecureSignIn.Authenticator.Request", "status").ToList();
        Assert.Equal(3, polls.Count);
        Assert.All(polls, p =>
        {
            Assert.Equal(HttpMethod.Get, p.Method);
            Assert.Equal("alex", p.Params["account"]);
            Assert.Equal("REQ1", p.Params["request_id"]);
            Assert.False(p.Params.ContainsKey("_sid"));
        });
        Assert.Equal("all", nas.Requests.Last(r => r.Api == "SYNO.API.Info").Params["query"]);
    }

    [Theory]
    [InlineData("denied", DsmErrorKind.SecureSignInDenied)]
    [InlineData("corrupted", DsmErrorKind.SecureSignInDenied)]
    [InlineData("timeout", DsmErrorKind.SecureSignInExpired)]
    [InlineData("revoked", DsmErrorKind.SecureSignInRevoked)]
    [InlineData("mystery", DsmErrorKind.InvalidResponse)]
    public async Task Secure_signin_final_states_are_mapped(string status, DsmErrorKind expected)
    {
        var nas = new FakeNas()
            .On("SYNO.API.Auth", "login", RequestOk)
            .On("SYNO.SecureSignIn.Authenticator.Request", "status", $$$"""{"success":true,"data":{"status":"{{{status}}}"}}""");
        var (transport, auth) = Create(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.SecureSignInAsync("alex", rememberDevice: false));

        Assert.Equal(expected, ex.Kind);
        Assert.False(transport.HasSession);
    }

    [Fact]
    public async Task Secure_signin_approved_without_a_token_is_invalid()
    {
        var nas = new FakeNas()
            .On("SYNO.API.Auth", "login", RequestOk)
            .On("SYNO.SecureSignIn.Authenticator.Request", "status", """{"success":true,"data":{"status":"approved"}}""");
        var (_, auth) = Create(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.SecureSignInAsync("alex", rememberDevice: false));
        Assert.Equal(DsmErrorKind.InvalidResponse, ex.Kind);
    }

    [Fact]
    public async Task Cancelling_the_approval_wait_revokes_the_request()
    {
        var nas = new FakeNas()
            .On("SYNO.API.Auth", "login", RequestOk)
            .On("SYNO.SecureSignIn.Authenticator.Request", "status", """{"success":true,"data":{"status":"waiting"}}""")
            .On("SYNO.SecureSignIn.Authenticator.Request", "revoke", """{"success":true}""");
        var (transport, auth) = Create(nas);
        auth.Delay = (_, _) => throw new OperationCanceledException();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => auth.SecureSignInAsync("alex", rememberDevice: false));

        var revoke = nas.For("SYNO.SecureSignIn.Authenticator.Request", "revoke").Single();
        Assert.Equal("REQ1", revoke.Params["request_id"]);
        Assert.Equal("alex", revoke.Params["account"]);
        Assert.False(transport.HasSession);
    }

    [Fact]
    public async Task A_failing_revoke_is_swallowed()
    {
        var nas = new FakeNas().OnFunc("SYNO.SecureSignIn.Authenticator.Request", "revoke", _ => throw new HttpRequestException("offline"));
        var (_, auth) = Create(nas);

        await auth.RevokeSecureSignInAsync("alex", "REQ1");
    }

    [Fact]
    public async Task Secure_signin_is_refused_when_the_nas_does_not_offer_it()
    {
        var nas = new FakeNas();
        nas.Apis.Remove("SYNO.SecureSignIn.Authenticator.Request");
        var (_, auth) = Create(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.SecureSignInAsync("alex", rememberDevice: false));

        Assert.Equal(DsmErrorKind.UnsupportedApi, ex.Kind);
        Assert.Empty(nas.For("SYNO.API.Auth", "login"));
    }

    [Fact]
    public async Task Secure_signin_login_step_400_means_the_request_expired()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "login", Error(400));
        var (_, auth) = Create(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.SecureSignInAsync("alex", rememberDevice: false));
        Assert.Equal(DsmErrorKind.SecureSignInExpired, ex.Kind);
    }

    // ------------------------------------------------------------ password reset

    [Fact]
    public async Task Password_reset_uses_auth_version_six()
    {
        var nas = new FakeNas().On("SYNO.API.Auth", "reset", """{"success":true,"data":{}}""");
        var (_, auth) = Create(nas);

        await auth.ResetPasswordAsync("alex", "old", "new");

        var call = nas.For("SYNO.API.Auth", "reset").Single();
        Assert.Equal("6", call.Params["version"]);
        Assert.Equal("old", call.Params["passwd"]);
        Assert.Equal("new", call.Params["new_passwd"]);
    }

    [Fact]
    public async Task Password_reset_needs_exactly_version_six()
    {
        var nas = new FakeNas();
        nas.Apis["SYNO.API.Auth"] = new FakeApi("entry.cgi", 1, 5);
        var (_, auth) = Create(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => auth.ResetPasswordAsync("alex", "old", "new"));
        Assert.Equal(DsmErrorKind.UnsupportedApiVersion, ex.Kind);
    }
}
