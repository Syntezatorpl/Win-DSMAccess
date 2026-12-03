using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Text.Json;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Networking;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

// Passwords in these tests are generated (PasswordPolicy.Generate)
// or obviously synthetic; no test touches the real clipboard, a real NAS or Credential Manager.

/// <summary>The account's password expiry is the user's explicit choice; nothing is decided silently.</summary>
public sealed class AccountExpiryChoiceTests
{
    private static (FakeNas Nas, DsmTransport Transport) Setup() => AdminWriteFixture.Setup("SYNO.Core.User", "SYNO.Core.Group.Member");

    private static async Task<RecordedRequest> CreateAsync(UserDraft draft)
    {
        var (nas, transport) = Setup();
        nas.On("SYNO.Core.User", "create", """{"success":true}""");
        nas.On("SYNO.Core.Group.Member", "change", """{"success":true}""");
        using var _ = transport;
        var result = await new AdministrationService(transport).CreateAccountAsync(draft);
        Assert.True(result.IsComplete);
        return Assert.Single(nas.For("SYNO.Core.User", "create"));
    }

    [Fact]
    public async Task A_new_account_without_an_explicit_choice_leaves_the_expiry_to_the_nas()
    {
        var create = await CreateAsync(new UserDraft("martine", PasswordPolicy.Generate(null), "d", "m@x.y", ["a"]));

        Assert.False(create.Params.ContainsKey("password_never_expire"));
        Assert.Equal(
            ["cannot_chg_passwd", "description", "email", "expired", "name", "password"],
            create.Params.Keys.Except(["api", "method", "version", "_sid", "SynoToken"]).Order(StringComparer.Ordinal));
        Assert.Equal("normal", JsonSerializer.Deserialize<string>(create.Params["expired"]));
        Assert.Equal("false", create.Params["cannot_chg_passwd"]);
    }

    [Fact]
    public async Task The_explicit_never_expires_choice_is_the_only_way_to_send_password_never_expire()
    {
        var draft = new UserDraft("martine", PasswordPolicy.Generate(null), "d", "m@x.y", [], PasswordExpiryChoice.NeverExpires);

        var create = await CreateAsync(draft);

        Assert.Equal("true", create.Params["password_never_expire"]);
        Assert.Equal(
            ["cannot_chg_passwd", "description", "email", "expired", "name", "password", "password_never_expire"],
            create.Params.Keys.Except(["api", "method", "version", "_sid", "SynoToken"]).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_nas_default_is_what_a_draft_means_unless_it_says_otherwise()
    {
        Assert.Equal(PasswordExpiryChoice.NasDefault, new UserDraft("a", "b", "", "", []).PasswordExpiry);
        Assert.Equal(default, new UserDraft("a", "b", "", "", []).PasswordExpiry);

        // The list-returning compatibility view takes the same path.
        var (nas, transport) = Setup();
        nas.On("SYNO.Core.User", "create", """{"success":true}""");
        using var _ = transport;
        await new AdministrationService(transport).CreateUserAsync(new UserDraft("martine", PasswordPolicy.Generate(null), "", "", []));
        Assert.False(Assert.Single(nas.For("SYNO.Core.User", "create")).Params.ContainsKey("password_never_expire"));
    }

    [Theory]
    [InlineData("  leading and trailing spaces  ")]
    [InlineData("zażółć GĘŚLĄ jaźń 123")]
    [InlineData("p+a&s=s%20w#o?r/d\\\"'<>")]
    [InlineData("!@#$%*-_=+")]
    [InlineData("tab\there")]
    public async Task The_password_reaches_the_nas_with_exactly_its_characters_in_the_body_only(string secret)
    {
        var create = await CreateAsync(new UserDraft("martine", secret, "", "", []));

        Assert.Equal(secret, JsonSerializer.Deserialize<string>(create.Params["password"]));
        Assert.Equal(HttpMethod.Post, create.Method);
        var uri = create.Uri.OriginalString;
        foreach (var form in new[] { secret, Uri.EscapeDataString(secret), Uri.EscapeDataString("\"" + secret + "\"") })
        {
            Assert.DoesNotContain(form, uri, StringComparison.Ordinal);
        }
    }
}

/// <summary>Reading the NAS password rules: a failed or unreadable read is "unavailable", never "no rules".</summary>
public sealed class PasswordPolicyReadTests
{
    private const string Api = "SYNO.Core.User.PasswordPolicy";

    private static async Task<PasswordPolicyReading> ReadAsync(Func<FakeNas, FakeNas> route)
    {
        var (nas, transport) = AdminWriteFixture.Setup(Api);
        using var _ = transport;
        route(nas);
        return await new AdministrationService(transport).ReadPasswordPolicyAsync();
    }

    private static Task<PasswordPolicyReading> ReadAsync(string body) => ReadAsync(nas => nas.On(Api, "get", body));

    [Fact]
    public async Task A_complete_answer_is_available_with_its_rules()
    {
        var reading = await ReadAsync("""{"success":true,"data":{"password_must_change":true,"strong_password":{"exclude_common_password":false,"exclude_username":true,"included_numeric_char":true,"included_special_char":false,"min_length":8,"min_length_enable":true,"mixed_case":true}}}""");

        Assert.True(reading.IsAvailable);
        Assert.Null(reading.Failure);
        Assert.Equal(new PasswordPolicy(8, true, true, false, true, false), reading.Policy);
    }

    [Fact]
    public async Task A_successful_read_of_a_policy_without_rules_is_not_the_same_as_an_unavailable_one()
    {
        // DSM keeps min_length although the rule is off; absent flags and JSON null mean "not required" (macOS model).
        var off = await ReadAsync("""{"success":true,"data":{"strong_password":{"min_length":8,"min_length_enable":false,"mixed_case":null}}}""");

        Assert.True(off.IsAvailable);
        Assert.False(off.Policy!.HasRules);
        Assert.Null(off.Policy.MinimumLength);

        var unavailable = await ReadAsync("""{"success":true,"data":{}}""");
        Assert.False(unavailable.IsAvailable);
        Assert.Null(unavailable.Policy);
    }

    [Theory]
    [InlineData("""{"success":true,"data":{}}""", "strong_password")]
    [InlineData("""{"success":true,"data":{"strong_password":[]}}""", "strong_password")]
    [InlineData("""{"success":true,"data":{"strong_password":{"mixed_case":"maybe"}}}""", "mixed_case")]
    [InlineData("""{"success":true,"data":{"strong_password":{"included_numeric_char":{}}}}""", "included_numeric_char")]
    [InlineData("""{"success":true,"data":{"strong_password":{"min_length_enable":true,"min_length":"many"}}}""", "min_length")]
    [InlineData("""{"success":true,"data":{"strong_password":{"min_length_enable":true}}}""", "min_length")]
    [InlineData("""{"success":true,"data":{"strong_password":{"min_length_enable":true,"min_length":-3}}}""", "min_length")]
    [InlineData("""{"success":true,"data":{"strong_password":{"min_length_enable":"x","min_length":8}}}""", "min_length_enable")]
    public async Task An_answer_with_a_rule_that_cannot_be_read_is_unavailable_and_names_the_field(string body, string field)
    {
        var reading = await ReadAsync(body);

        Assert.False(reading.IsAvailable);
        var failure = Assert.IsType<DsmException>(reading.Failure);
        Assert.Equal(DsmErrorKind.Decoding, failure.Kind);
        Assert.Equal(field, failure.Detail);
    }

    [Fact]
    public async Task An_inactive_rule_with_an_unreadable_value_is_ignored_like_an_inactive_rule()
    {
        var reading = await ReadAsync("""{"success":true,"data":{"strong_password":{"min_length_enable":false,"min_length":"garbage","mixed_case":true}}}""");

        Assert.True(reading.IsAvailable);
        Assert.Equal(new PasswordPolicy(null, true, false, false, false, false), reading.Policy);
    }

    [Theory]
    [InlineData("""{"success":false,"error":{"code":105}}""", DsmErrorKind.PermissionDenied)]
    [InlineData("""{"success":false,"error":{"code":3299}}""", DsmErrorKind.ApiError)]
    public async Task A_refused_read_is_unavailable_with_the_nas_error_as_its_reason(string body, DsmErrorKind kind)
    {
        var reading = await ReadAsync(body);

        Assert.False(reading.IsAvailable);
        Assert.Equal(kind, Assert.IsType<DsmException>(reading.Failure).Kind);
    }

    [Fact]
    public async Task A_lost_answer_is_unavailable_and_the_reason_is_kept()
    {
        var reading = await ReadAsync(nas => nas.OnFunc(Api, "get", _ => AdminWriteFixture.Fail("lost")));

        Assert.False(reading.IsAvailable);
        Assert.True(Assert.IsType<DsmException>(reading.Failure).IsTimeout);
    }

    [Theory]
    [InlineData(106)]
    [InlineData(107)]
    [InlineData(119)]
    public async Task A_session_that_ended_is_not_an_unavailable_policy(int code)
    {
        var (nas, transport) = AdminWriteFixture.Setup(Api);
        using var _ = transport;
        nas.On(Api, "get", """{"success":false,"error":{"code":""" + code + "}}");

        var ex = await Assert.ThrowsAsync<DsmException>(() => new AdministrationService(transport).ReadPasswordPolicyAsync());

        Assert.Equal(DsmErrorKind.SessionExpired, ex.Kind);
    }

    [Fact]
    public async Task Cancelling_the_read_stays_a_cancellation()
    {
        var (nas, transport) = AdminWriteFixture.Setup(Api);
        using var _ = transport;
        nas.On(Api, "get", """{"success":true,"data":{"strong_password":{}}}""");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var ex = await Record.ExceptionAsync(() => new AdministrationService(transport).ReadPasswordPolicyAsync(cts.Token));

        Assert.NotNull(ex);
        Assert.True(DsmException.IsCancellation(ex), ex.ToString());
    }
}

/// <summary>The generator keeps its cryptographic source and satisfies every rule that is available; an unavailable policy assumes the strictest alphabet.</summary>
public sealed class PasswordGeneratorTests
{
    private const string LookAlikes = "l1IO0";
    private const string Specials = "!@#$%*-_=+";

    public static TheoryData<int?, bool, bool, bool> Policies()
    {
        var data = new TheoryData<int?, bool, bool, bool>();
        foreach (var min in new int?[] { null, 6, 8, 20, 64, 256 })
        {
            foreach (var mixed in new[] { false, true })
            {
                foreach (var digit in new[] { false, true })
                {
                    foreach (var special in new[] { false, true })
                    {
                        data.Add(min, mixed, digit, special);
                    }
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Policies))]
    public void A_generated_password_meets_every_available_rule(int? min, bool mixed, bool digit, bool special)
    {
        var policy = new PasswordPolicy(min, mixed, digit, special, false, false);

        for (var i = 0; i < 25; i++)
        {
            var password = PasswordPolicy.Generate(policy);

            Assert.Empty(policy.Unmet(password));
            Assert.True(password.Length >= Math.Max(16, min ?? 0));
            Assert.DoesNotContain(password, c => LookAlikes.Contains(c));
            Assert.Contains(password, char.IsUpper);
            Assert.Contains(password, char.IsLower);
            Assert.Contains(password, char.IsDigit);
            Assert.Equal(special, password.Any(c => Specials.Contains(c)));
        }
    }

    [Theory]
    [InlineData("martine")]
    [InlineData("Admin")]
    [InlineData("ab")]
    [InlineData("Z")]
    [InlineData("9")]
    public void When_the_policy_excludes_the_account_name_the_password_never_contains_it(string name)
    {
        var policy = new PasswordPolicy(16, true, true, true, true, true);

        for (var i = 0; i < 200; i++)
        {
            var password = PasswordPolicy.Generate(policy, [name, "A description of the account"]);

            Assert.DoesNotContain(name, password, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("A description of the account", password, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(policy.Unmet(password));
        }
    }

    [Fact]
    public void Without_that_rule_the_account_name_is_not_avoided()
    {
        var policy = new PasswordPolicy(null, false, false, false, false, false);
        var seen = Enumerable.Range(0, 300).Select(_ => PasswordPolicy.Generate(policy, ["a"])).Any(p => p.Contains('a', StringComparison.OrdinalIgnoreCase));

        Assert.True(seen);
    }

    [Fact]
    public void An_unavailable_policy_is_not_proof_of_no_rules_so_the_strictest_known_alphabet_is_used()
    {
        for (var i = 0; i < 100; i++)
        {
            var password = PasswordPolicy.Generate(null, ["martine"]);

            Assert.Equal(16, password.Length);
            Assert.Contains(password, char.IsUpper);
            Assert.Contains(password, char.IsLower);
            Assert.Contains(password, char.IsDigit);
            Assert.Contains(password, c => Specials.Contains(c));
            Assert.DoesNotContain("martine", password, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void A_policy_that_demands_more_than_the_generator_makes_is_refused_not_truncated()
    {
        var tooLong = new PasswordPolicy(PasswordPolicy.MaxGeneratedLength + 1, true, true, true, false, false);

        Assert.False(tooLong.CanGenerate);
        Assert.Throws<InvalidOperationException>(() => PasswordPolicy.Generate(tooLong));
        Assert.Equal(PasswordPolicy.MaxGeneratedLength, PasswordPolicy.Generate(new PasswordPolicy(PasswordPolicy.MaxGeneratedLength, false, false, false, false, false)).Length);
    }

    [Fact]
    public void Generated_passwords_differ_and_are_not_a_function_of_the_policy()
    {
        var policy = new PasswordPolicy(20, true, true, true, false, false);
        var passwords = Enumerable.Range(0, 500).Select(_ => PasswordPolicy.Generate(policy)).ToList();

        Assert.Equal(500, passwords.Distinct().Count());
        // Every position draws from the whole alphabet: no position is constant over 500 draws.
        for (var position = 0; position < 20; position++)
        {
            Assert.True(passwords.Select(p => p[position]).Distinct().Count() > 10, $"position {position} is nearly constant");
        }
    }

    [Theory]
    [InlineData("short1A", 8, true, true, false, new[] { PasswordRule.MinimumLength })]
    [InlineData("abcdefg1", 8, true, true, false, new[] { PasswordRule.MixedCase })]
    [InlineData("AbCdEfGh", 8, true, true, false, new[] { PasswordRule.Digit })]
    [InlineData("Abcdefg1", 8, true, true, true, new[] { PasswordRule.SpecialCharacter })]
    [InlineData("abc", 8, true, true, true, new[] { PasswordRule.MinimumLength, PasswordRule.MixedCase, PasswordRule.Digit, PasswordRule.SpecialCharacter })]
    [InlineData("Abcdefg1!", 8, true, true, true, new PasswordRule[0])]
    [InlineData("Abcdefg1 ", 8, true, true, true, new PasswordRule[0])]            // a space counts as special: generous on purpose
    [InlineData("ŻÓŁĆ-źółć1", 8, true, true, true, new PasswordRule[0])]            // letter case is Unicode, not ASCII
    [InlineData("ąęśćźż", 10, false, false, false, new PasswordRule[0])]            // 12 bytes: DSM's counting unit is unmeasured, so never refuse here
    public void The_local_check_names_the_rules_that_are_certainly_broken_and_never_refuses_what_dsm_could_accept(
        string password, int min, bool mixed, bool digit, bool special, PasswordRule[] expected)
    {
        var policy = new PasswordPolicy(min, mixed, digit, special, true, true);

        Assert.Equal(expected, policy.Unmet(password));
    }

    [Fact]
    public void The_name_and_common_password_rules_are_the_nas_decision()
    {
        var policy = new PasswordPolicy(null, false, false, false, true, true);

        Assert.Empty(policy.Unmet("martine"));
        Assert.Empty(policy.Unmet("password"));
    }
}

/// <summary>The secret never reaches a text: not through a record's ToString, not through an error text.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class AccountSecretTextTests
{
    [Fact]
    public void Printing_a_draft_or_an_edit_hides_the_password_and_keeps_the_rest()
    {
        var secret = PasswordPolicy.Generate(null);

        var draft = new UserDraft("martine", secret, "d", "m@x.y", ["a", "b"], PasswordExpiryChoice.NeverExpires).ToString();
        var edit = new UserEdit("martine", secret, null, null).ToString();

        Assert.DoesNotContain(secret, draft, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, edit, StringComparison.Ordinal);
        Assert.Contains("martine", draft, StringComparison.Ordinal);
        Assert.Contains("NeverExpires", draft, StringComparison.Ordinal);
        Assert.Contains("(unchanged)", new UserEdit("martine", null, "e", null).ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("code")]
    [InlineData("weak")]
    [InlineData("lost")]
    [InlineData("session")]
    [InlineData("echo")]
    public async Task Error_texts_of_a_failed_creation_never_contain_the_password(string failure)
    {
        var secret = PasswordPolicy.Generate(null);
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.User", "SYNO.Core.Group.Member");
        using var _ = transport;
        nas.OnFunc("SYNO.Core.User", "create", request => failure switch
        {
            "code" => AdminWriteFixture.Fail("code"),
            "weak" => FakeNas.Json("""{"success":false,"error":{"code":3121}}"""),
            "lost" => AdminWriteFixture.Fail("lost"),
            "session" => AdminWriteFixture.Fail("session"),
            _ => throw new HttpRequestException("gateway echoed the request: " + request.Uri + " " + request.Body),
        });

        var result = await new AdministrationService(transport).CreateAccountAsync(new UserDraft("martine", secret, "d", "m@x.y", ["a"]));

        var error = Assert.IsAssignableFrom<Exception>(result.Steps[0].Error);
        foreach (var language in new[] { "pl", "en" })
        {
            try
            {
                Strings.SetLanguage(language);
                var texts = new List<string>
                {
                    error.Message,
                    DsmException.Chain(error),
                    AdminText.Reason(error),
                    Strings.AdmStepLine(result.Steps[0]),
                    Strings.AdmResultSummary(result),
                    Strings.UsersCreateNotCreated("martine", AdminText.Reason(error)),
                    Strings.UsersCreateLostButAbsent("martine"),
                    Strings.UsersCreateUnknown("martine"),
                    Strings.OperationFailed(AdminText.Reason(error)),
                };
                texts.AddRange(result.Steps.Select(Strings.AdmStepLine));
                foreach (var text in texts)
                {
                    Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
                    Assert.DoesNotContain(Uri.EscapeDataString(secret), text, StringComparison.Ordinal);
                    Assert.DoesNotContain(Uri.EscapeDataString("\"" + secret + "\""), text, StringComparison.Ordinal);
                }
            }
            finally
            {
                Strings.SetLanguage(null);
            }
        }
    }

    [Fact]
    public void The_weak_password_answer_is_explained_without_the_password()
    {
        var weak = new DsmException(DsmErrorKind.ApiError, "x") { Code = AdministrationService.WeakPasswordCode };
        try
        {
            Strings.SetLanguage("pl");
            Assert.Equal("hasło nie spełnia reguł NAS-a", AdminText.Reason(weak));
            Strings.SetLanguage("en");
            Assert.Equal("the password does not meet the NAS rules", AdminText.Reason(weak));
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }
}

/// <summary>The clipboard package keeps the history/cloud opt-outs; a busy clipboard is explained; the real clipboard is never used here.</summary>
public sealed class SecretClipboardTests
{
    private static byte[] Bytes(System.Runtime.InteropServices.ComTypes.IDataObject data, string format)
    {
        var request = new System.Runtime.InteropServices.ComTypes.FORMATETC
        {
            cfFormat = unchecked((short)DataFormats.GetFormat(format).Id),
            dwAspect = System.Runtime.InteropServices.ComTypes.DVASPECT.DVASPECT_CONTENT,
            lindex = -1,
            ptd = IntPtr.Zero,
            tymed = System.Runtime.InteropServices.ComTypes.TYMED.TYMED_HGLOBAL,
        };
        data.GetData(ref request, out var medium);
        try
        {
            var size = (int)GlobalSize(medium.unionmember);
            var bytes = new byte[size];
            var pointer = GlobalLock(medium.unionmember);
            try
            {
                Marshal.Copy(pointer, bytes, 0, size);
            }
            finally
            {
                _ = GlobalUnlock(medium.unionmember);
            }

            return bytes;
        }
        finally
        {
            ReleaseStgMedium(ref medium);
        }
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalLock(IntPtr handle);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern UIntPtr GlobalSize(IntPtr handle);

    [DllImport("ole32.dll")]
    private static extern void ReleaseStgMedium(ref System.Runtime.InteropServices.ComTypes.STGMEDIUM medium);

    [Fact]
    public void The_package_holds_the_text_and_asks_history_cloud_and_monitors_to_skip_it()
    {
        var secret = PasswordPolicy.Generate(null);

        var bytes = Sta.Run(() =>
        {
            var package = WindowsSecretClipboard.Package(secret);
            var com = (System.Runtime.InteropServices.ComTypes.IDataObject)package;
            Assert.Equal(secret, package.GetText());
            return new[] { WindowsSecretClipboard.ExcludeFromMonitors, WindowsSecretClipboard.IncludeInHistory, WindowsSecretClipboard.UploadToCloud }
                .Select(format => Bytes(com, format)).ToArray();
        });

        // Four zero bytes: DWORD 0 = "not in history" / "not to the cloud"; the monitor format only has to be present.
        Assert.All(bytes, b => Assert.Equal(new byte[4], b));
        Assert.Equal("ExcludeClipboardContentFromMonitorProcessing", WindowsSecretClipboard.ExcludeFromMonitors);
        Assert.Equal("CanIncludeInClipboardHistory", WindowsSecretClipboard.IncludeInHistory);
        Assert.Equal("CanUploadToCloudClipboard", WindowsSecretClipboard.UploadToCloud);
    }

    [Fact]
    public void Copy_stores_one_package_with_the_exact_text_and_reports_copied()
    {
        var secret = "  " + PasswordPolicy.Generate(null) + "  ";
        var stored = new List<string?>();

        var result = Sta.Run(() => new WindowsSecretClipboard(data => stored.Add(data.GetText())).Copy(secret));

        Assert.Equal(SecretCopyResult.Copied, result);
        Assert.Equal([secret], stored);
    }

    [Fact]
    public void A_clipboard_held_open_by_another_program_is_busy_and_other_failures_are_failures()
    {
        Assert.Equal(SecretCopyResult.Busy, new WindowsSecretClipboard(_ => throw new ExternalException("busy", WindowsSecretClipboard.ClipboardCantOpen)).Copy("x"));
        Assert.Equal(SecretCopyResult.Failed, new WindowsSecretClipboard(_ => throw new ExternalException("other", unchecked((int)0x80070005))).Copy("x"));
        Assert.Equal(SecretCopyResult.Failed, new WindowsSecretClipboard(_ => throw new ThreadStateException("not STA")).Copy("x"));
        Assert.Equal(SecretCopyResult.Busy, WindowsSecretClipboard.Classify(new COMException("busy", WindowsSecretClipboard.ClipboardCantOpen)));
    }

    [Fact]
    public void Anything_that_is_not_a_clipboard_failure_is_not_swallowed_and_an_empty_secret_is_never_copied()
    {
        Assert.Throws<InvalidOperationException>(() => new WindowsSecretClipboard(_ => throw new InvalidOperationException("bug")).Copy("x"));
        Assert.Throws<ArgumentException>(() => new WindowsSecretClipboard(_ => throw new InvalidOperationException("must not be reached")).Copy(string.Empty));
    }

    [Fact]
    public void Waiting_for_a_busy_clipboard_is_bounded()
    {
        Assert.InRange(WindowsSecretClipboard.RetryTimes * WindowsSecretClipboard.RetryDelayMilliseconds, 1, 2000);
    }
}
