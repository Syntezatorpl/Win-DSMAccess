using DsmAccess.Tests.UiAutomation;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// The diagnostics of the UI Automation tests must never carry a secret. These tests need no desktop: they
/// feed deliberately REVEALED test secrets and sentinel values (a password whose box was unmasked, a one-time code, a session token, an encryption key,
/// a registry credential, an environment value, a sharing link) through the redactor, the policy and the structural description, and assert that no
/// sentinel is in any output. They run in the standard validation (Category is not UI).
/// </summary>
public sealed class UiaRedactorTests
{
    private const string Sentinel = "SENTINEL-Pw-Zq7!x y";

    private static string[] AllSpellings => [.. UiaRedactor.Spellings(Sentinel)];

    [Fact]
    public void Every_spelling_of_a_known_secret_is_removed_from_any_text()
    {
        var redactor = new UiaRedactor();
        using var scope = redactor.Know(Sentinel);
        var spellings = AllSpellings;

        Assert.True(spellings.Length >= 4, "the raw, URL-escaped, form-encoded and JSON spellings must all be known");
        foreach (var spelling in spellings)
        {
            var text = $"before {spelling} after, twice: {spelling}.";
            var result = redactor.Redact(text);

            Assert.DoesNotContain(spelling, result);
            Assert.Equal(2, result.Split(UiaRedactor.Mask).Length - 1);
            Assert.StartsWith("before ", result);
        }
    }

    [Theory]
    [InlineData("GET /webapi/entry.cgi?api=SYNO.API.Auth&_sid=SENTINEL-sid-1234&SynoToken=SENTINEL-token-5678&x=1")]
    [InlineData("body: passwd=SENTINEL-pass-91&new_passwd=SENTINEL-new-92&otp_code=SENTINEL-otp&enc_passwd=SENTINEL-key-93")]
    [InlineData("""{"sid":"SENTINEL-sid-1","synotoken":"SENTINEL-token-2","passwd":"SENTINEL-pass-3","otp_code":"SENTINEL-otp-4"}""")]
    [InlineData("Cookie: id=SENTINEL-cookie-0123456789; other=1")]
    [InlineData("Authorization: Bearer SENTINEL-bearer-0123456789")]
    public void Secrets_in_the_shapes_of_the_programs_traffic_are_removed_even_when_the_test_does_not_know_them(string text)
    {
        var result = new UiaRedactor().Redact(text);

        Assert.DoesNotContain("SENTINEL", result);
        Assert.Contains(UiaRedactor.Mask, result);
    }

    [Fact]
    public void A_url_keeps_only_its_origin_so_a_sharing_link_or_a_session_in_its_path_never_survives()
    {
        var redactor = new UiaRedactor();

        var link = redactor.Redact("Link: https://gofile.me/SENTINEL-link-id/SENTINEL-link-token and https://user:SENTINEL-url-pass@nas.invalid:5001/sharing/SENTINEL-abc?x=SENTINEL-q#f");

        Assert.DoesNotContain("SENTINEL", link);
        Assert.Contains("https://gofile.me/" + UiaRedactor.Mask, link);
        Assert.Contains("https://nas.invalid:5001/" + UiaRedactor.Mask, link);
        Assert.DoesNotContain("user:", link);
        Assert.Equal("Adres: http://127.0.0.1:5000", redactor.Redact("Adres: http://127.0.0.1:5000"));
    }

    [Fact]
    public void Text_without_a_secret_is_returned_unchanged_and_redaction_is_idempotent()
    {
        var redactor = new UiaRedactor();
        using var scope = redactor.Know(Sentinel);
        const string harmless = "Stan logowania: Błąd 403, spróbuj ponownie. Nowy folder w /docs. Okno 'Wymagana zmiana hasła'.";

        Assert.Equal(harmless, redactor.Redact(harmless));
        var once = redactor.Redact("x " + Sentinel + " y _sid=ABCDEFGH");
        Assert.Equal(once, redactor.Redact(once));
        Assert.Equal(string.Empty, redactor.Redact(null));
        Assert.Equal(string.Empty, redactor.Redact(string.Empty));
    }

    [Fact]
    public void A_value_registered_in_a_scope_is_known_only_inside_it_and_the_longer_spelling_wins()
    {
        var redactor = new UiaRedactor();
        using (redactor.Know("abc-secret"))
        {
            Assert.DoesNotContain("abc-secret", redactor.Redact("x abc-secret y"));
        }

        Assert.Equal("x abc-secret y", redactor.Redact("x abc-secret y"));

        using var scope = redactor.Know("abcdef-long", "abcdef");
        Assert.DoesNotContain("long", redactor.Redact("value abcdef-long end"));
    }

    [Fact]
    public void A_secret_too_short_to_redact_is_refused_instead_of_damaging_every_text()
    {
        var redactor = new UiaRedactor();

        Assert.Throws<ArgumentException>(() => redactor.Know("ab"));
        Assert.Throws<ArgumentException>(() => redactor.Know("ok-secret", "1"));
        using var blanks = redactor.Know(null, string.Empty); // blank values are ignored
        Assert.Equal("text", redactor.Redact("text"));
    }
}

/// <summary>The policy: what a control is for decides whether its value may be read; the default is "hidden".</summary>
public sealed class UiaSecretPolicyTests
{
    [Theory]
    [InlineData("Hasło", true, UiaPurpose.Password)]
    [InlineData("Hasło", false, UiaPurpose.Password)]                              // a deliberately revealed password keeps its purpose
    [InlineData("Password", false, UiaPurpose.Password)]
    [InlineData("Kod 2FA (OTP)", false, UiaPurpose.OneTimeCode)]
    [InlineData("Kod 2FA", false, UiaPurpose.OneTimeCode)]
    [InlineData("Klucz szyfrowania (puste = bez szyfrowania)", false, UiaPurpose.EncryptionKey)]
    [InlineData("Encryption key (empty = not encrypted)", false, UiaPurpose.EncryptionKey)]
    [InlineData("Nazwa użytkownika rejestru", false, UiaPurpose.RegistryCredential)]
    [InlineData("Registry username", false, UiaPurpose.RegistryCredential)]
    [InlineData("Adres linku", false, UiaPurpose.SharingLink)]
    [InlineData("Adresy zaznaczonych linków", false, UiaPurpose.SharingLink)]
    [InlineData("Wartość zmiennej 2", false, UiaPurpose.EnvironmentValue)]
    [InlineData("Value of variable 2", false, UiaPurpose.EnvironmentValue)]
    [InlineData("Stan", false, UiaPurpose.Status)]                                 // the status box of the sign-in and password-change windows
    [InlineData("Status", false, UiaPurpose.Status)]
    [InlineData("Stan logowania", false, UiaPurpose.Unknown)]                      // not a name the program uses: hidden by default
    [InlineData("Stan zmiany hasła", false, UiaPurpose.Password)]                  // a name the program does not use is judged by its words
    [InlineData("Bieżąca ścieżka", false, UiaPurpose.Path)]
    [InlineData("Adres NAS-a", false, UiaPurpose.Unknown)]
    [InlineData(null, false, UiaPurpose.Unknown)]
    public void The_purpose_follows_the_name_and_a_password_control_is_always_a_password(string? name, bool isPassword, UiaPurpose expected) =>
        Assert.Equal(expected, UiaSecretPolicy.Classify(name, isPassword));

    [Theory]
    [InlineData("Stan", false, true)]
    [InlineData("Status", false, true)]
    [InlineData("Bieżąca ścieżka", false, true)]
    [InlineData("Stan", true, false)]                                   // a password control never shows its value
    [InlineData("Hasło", false, false)]
    [InlineData("Kod 2FA (OTP)", false, false)]
    [InlineData("Adres NAS-a", false, false)]                                     // unknown purpose: hidden by default
    [InlineData("", false, false)]
    [InlineData(null, false, false)]
    public void Only_the_programs_own_status_and_path_boxes_may_show_a_value(string? name, bool isPassword, bool mayShow) =>
        Assert.Equal(mayShow, UiaSecretPolicy.MayShowValue(name, isPassword));

    [Theory]
    [InlineData("Hasło", true)]
    [InlineData("Potwierdź hasło", true)]
    [InlineData("Nowe hasło (puste = bez zmiany)", true)]
    [InlineData("Klucz szyfrowania (puste = bez szyfrowania)", true)]
    [InlineData("Password", true)]
    [InlineData("Kod 2FA", false)]                                  // a one-time code is typed in the clear on purpose
    [InlineData("Stan", false)]
    [InlineData("Nazwa użytkownika", false)]
    public void A_writable_password_or_key_field_must_be_a_password_control(string name, bool mustBeMasked) =>
        Assert.Equal(mustBeMasked, UiaSecretPolicy.MustBeMasked(name));

    [Fact]
    public void A_hidden_value_says_why_and_never_how_long()
    {
        foreach (var purpose in Enum.GetValues<UiaPurpose>())
        {
            var text = UiaSecretPolicy.HiddenText(purpose);

            Assert.StartsWith("[ukryte", text);
            Assert.DoesNotContain(" znak", text, StringComparison.OrdinalIgnoreCase);
            Assert.False(text.Any(char.IsDigit), "a hidden value must not reveal its length");
        }
    }
}

/// <summary>The structural description: deliberately revealed secrets of every kind are never read and never printed.</summary>
public sealed class UiaDiagnosticsTests
{
    private const string Secret = "SENTINEL-Revealed-Zq7";

    private static UiaNode Edit(string name, bool isPassword, bool readOnly, Func<string?> read, string window = "Okno testowe") =>
        new(window, "Edit", name, string.Empty, isPassword, readOnly, true, true, read);

    private static Func<string?> MustNotBeRead => () => throw new InvalidOperationException("the value of a hidden control was read");

    public static TheoryData<string, bool, bool> SecretFields => new()
    {
        { "Hasło", false, false },                                                  // the password box after "Pokaż hasło"
        { "Nowe hasło (puste = bez zmiany)", false, false },
        { "Potwierdź hasło", false, false },
        { "Kod 2FA (OTP)", false, false },                              // a one-time code box is never a password control
        { "Kod 2FA", false, false },
        { "Klucz szyfrowania (puste = bez szyfrowania)", false, false },
        { "Potwierdź klucz szyfrowania", false, false },
        { "Nazwa użytkownika rejestru", false, false },
        { "Hasło (opcjonalne)", false, false },
        { "Adres linku", false, true },                                             // the bearer link in its read-only box
        { "Wartość zmiennej 1", false, false },                                     // an environment value (secret or not: the program cannot know)
        { "Hasło", true, false },                                                   // a masked password
        { "Pole, którego nikt nie zna", false, false },                             // unknown purpose: hidden by default
    };

    [Theory]
    [MemberData(nameof(SecretFields))]
    public void The_value_of_a_secret_field_is_not_read_and_not_printed(string name, bool isPassword, bool readOnly)
    {
        var node = Edit(name, isPassword, readOnly, MustNotBeRead);

        var line = UiaDiagnostics.Describe(node, new UiaRedactor());

        Assert.Contains(name, line);
        Assert.Contains("[ukryte", line);
    }

    [Fact]
    public void A_revealed_password_in_a_whole_window_never_reaches_the_report_even_without_a_known_secret()
    {
        // The state the test cares about: the user pressed "Pokaż hasło", so the control reports IsPassword = false and holds the text.
        UiaNode[] window =
        [
            Edit("Hasło", false, false, () => Secret),
            Edit("Potwierdź hasło", false, false, () => Secret),
            Edit("Kod 2FA (OTP)", false, false, () => Secret + "-otp"),
            Edit("Klucz szyfrowania (puste = bez szyfrowania)", false, false, () => Secret + "-key"),
            Edit("Nazwa użytkownika rejestru", false, false, () => Secret + "-registry"),
            Edit("Adres linku", false, true, () => "https://gofile.me/" + Secret),
            Edit("Wartość zmiennej 2", false, false, () => Secret + "-env"),
            Edit("Stan", false, true, () => "Hasła nie są identyczne."),
            new UiaNode("Okno testowe", "Button", "Ukryj hasło", string.Empty, false, false, true, true, () => Secret),
        ];

        var report = UiaDiagnostics.DescribeEdits(window, new UiaRedactor());

        Assert.DoesNotContain("SENTINEL", report);
        Assert.Contains("Hasła nie są identyczne.", report);                      // the program's own status text is the only value shown
        Assert.DoesNotContain("Ukryj hasło", report);                              // a button is not an edit control
        Assert.Equal(8, report.Split(" | ").Length);
    }

    [Fact]
    public void A_status_box_shows_its_text_but_a_secret_inside_it_is_still_masked()
    {
        var redactor = new UiaRedactor();
        using var scope = redactor.Know(Secret);
        var node = Edit("Stan", false, true, () => $"Błąd. {Secret} w tekście i https://nas.invalid/sharing/{Secret}?_sid=ABCDEFGH1234");

        var line = UiaDiagnostics.Describe(node, redactor);

        Assert.DoesNotContain("SENTINEL", line);
        Assert.DoesNotContain("ABCDEFGH1234", line);
        Assert.Contains("Błąd.", line);
        Assert.Contains("tylko do odczytu", line);
    }

    [Fact]
    public void A_status_box_that_vanishes_while_it_is_read_is_described_without_a_value()
    {
        var node = Edit("Stan", false, true, () => throw new InvalidOperationException("gone"));

        Assert.Contains("(brak wartości)", UiaDiagnostics.Describe(node, new UiaRedactor()));
    }

    [Fact]
    public void A_node_prints_its_role_and_name_only()
    {
        var node = Edit("Hasło", false, false, () => Secret);

        Assert.Equal("Edit \"Hasło\"", node.ToString());
        Assert.DoesNotContain(Secret, node.ToString());
    }

    [Fact]
    public void A_window_title_or_a_name_that_carries_a_secret_is_masked_too()
    {
        var redactor = new UiaRedactor();
        using var scope = redactor.Know(Secret);
        var node = Edit("Pole " + Secret, false, false, MustNotBeRead, window: "Okno " + Secret);

        var line = UiaDiagnostics.Describe(node, redactor);

        Assert.DoesNotContain("SENTINEL", line);
    }
}

/// <summary>The tree scan reports where a secret is found, never what it is.</summary>
public sealed class UiaLeakScanTests
{
    private const string Secret = "SENTINEL-Tree-Zq7!";

    [Fact]
    public void A_secret_in_any_property_is_found_and_reported_without_its_text()
    {
        UiaTextProbe[] probes =
        [
            new("Okno / Edit \"Pole\"", "Name", "nic"),
            new("Okno / Button \"Kopiuj\"", "HelpText", "Skopiowano " + Secret),
            new("Okno / Edit \"Stan\"", "Value", Uri.EscapeDataString(Secret)),
            new("Okno / Text \"Etykieta\"", "ItemStatus", string.Empty),
        ];

        var findings = UiaLeakScan.Find(probes, [Secret, null, string.Empty]);

        Assert.Equal(2, findings.Count);
        Assert.Contains("HelpText", findings[0]);
        Assert.Contains("Value", findings[1]);
        Assert.All(findings, f => Assert.DoesNotContain("SENTINEL", f));
    }

    [Fact]
    public void A_clean_tree_gives_no_finding()
    {
        UiaTextProbe[] probes = [new("Okno", "Name", "Hasło"), new("Okno", "HelpText", "Pole hasła")];

        Assert.Empty(UiaLeakScan.Find(probes, [Secret]));
        Assert.Empty(UiaLeakScan.Find(probes, []));
    }
}

/// <summary>The policy must follow the program's own texts: a renamed or new secret field is caught here, not on a desktop.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class UiaPolicyFollowsTheProgramTests
{
    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Every_secret_field_name_of_the_program_is_hidden_and_the_safe_names_are_the_programs_own(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            string[] secretFields =
            [
                Strings.PasswordName, Strings.OtpName, Strings.TfaCodeName, Strings.PwChangeNewName, Strings.PwChangeConfirmName,
                Strings.UsersFieldPasswordName, Strings.UsersFieldConfirmName, Strings.UsersFieldNewPasswordName,
                Strings.SharesFieldKeyName, Strings.SharesFieldKeyConfirmName, Strings.CtRegistryPasswordName, Strings.CtRegistryUserName,
                Strings.SharePasswordName, Strings.ShareUrlName, Strings.LinksUrlName, Strings.CtCreateVariableValueName(1), Strings.CtCreateVariableValueName(12),
            ];
            foreach (var name in secretFields)
            {
                Assert.False(UiaSecretPolicy.MayShowValue(name, isPassword: false), $"the value of \"{name}\" may be shown");
                Assert.NotEqual(UiaPurpose.Unknown, UiaSecretPolicy.Classify(name, isPassword: false));
            }

            // The names the policy trusts are the real names of the program's status and path boxes, in both languages.
            string[] safe = [Strings.StatusName, Strings.PwChangeStatusName, Strings.FsPathName];
            foreach (var name in safe)
            {
                Assert.True(UiaSecretPolicy.MayShowValue(name, isPassword: false), $"\"{name}\" is no longer in the safe list");
            }

            Assert.Equal(UiaSecretPolicy.SafeNames.Count, safe.Distinct().Count() * 2);   // both status boxes share one name
        });
    }

    [Fact]
    public void The_secret_fields_that_hold_a_password_or_a_key_must_be_masked_by_the_audit_and_the_otp_and_the_status_boxes_must_not()
    {
        foreach (var language in new[] { "pl", "en" })
        {
            NavigationRig.InLanguage(language, () =>
            {
                string[] masked =
                [
                    Strings.PasswordName, Strings.PwChangeNewName, Strings.PwChangeConfirmName, Strings.UsersFieldPasswordName, Strings.UsersFieldConfirmName,
                    Strings.UsersFieldNewPasswordName, Strings.SharesFieldKeyName, Strings.SharesFieldKeyConfirmName, Strings.CtRegistryPasswordName, Strings.SharePasswordName,
                ];
                foreach (var name in masked)
                {
                    Assert.True(UiaSecretPolicy.MustBeMasked(name), $"\"{name}\" is not audited as a password control");
                }

                string[] notMasked = [Strings.OtpName, Strings.TfaCodeName, Strings.StatusName, Strings.PwChangeStatusName, Strings.CtRegistryUserName, Strings.UsersFieldNameName];
                foreach (var name in notMasked)
                {
                    Assert.False(UiaSecretPolicy.MustBeMasked(name), $"\"{name}\" is wrongly audited as a password control");
                }
            });
        }
    }
}
