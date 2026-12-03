using System.Windows.Forms;
using System.Runtime.InteropServices;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Networking;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// The new-account form. Controls are created and their handles exist, but the window is never shown,
/// so nothing touches the desktop, no keyboard is injected and the real clipboard is not used (a fake takes its place). What a real
/// keyboard and a screen reader do in the shown window is not covered by these tests.
/// </summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class NewAccountDialogTests
{
    private const int EmGetPasswordChar = 0x00D2;

    private sealed class FakeClipboard : ISecretClipboard
    {
        public List<string> Copied { get; } = [];

        public SecretCopyResult Result { get; set; } = SecretCopyResult.Copied;

        public SecretCopyResult Copy(string secret)
        {
            Copied.Add(secret);
            return Result;
        }
    }

    private sealed class Recorder
    {
        public List<string> Announced { get; } = [];

        public List<(string Text, MessageBoxIcon Icon)> Shown { get; } = [];

        public IEnumerable<string> AllTexts => Announced.Concat(Shown.Select(s => s.Text));
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    /// <summary>True when the edit control itself is a password control, which is what UI Automation reports as IsPassword.</summary>
    private static bool IsNativePassword(Control box) => SendMessage(box.Handle, EmGetPasswordChar, IntPtr.Zero, IntPtr.Zero) != IntPtr.Zero;

    private static readonly PasswordPolicy NoRules = new(null, false, false, false, false, false);

    private static PasswordPolicyReading Rules(PasswordPolicy? policy = null) => PasswordPolicyReading.Available(policy ?? NoRules);

    private static NewAccountDialog Open(PasswordPolicyReading policy, FakeClipboard clipboard, Recorder recorder, UserDraft? previous = null)
    {
        var dialog = new NewAccountDialog(
            [new DsmGroup("administrators", null, []), new DsmGroup("users", null, []), new DsmGroup("staff", null, [])],
            policy, previous, clipboard, recorder.Announced.Add, (text, icon) => recorder.Shown.Add((text, icon)));
        _ = dialog.Form.Handle;
        return dialog;
    }

    private static void InLanguage(string code, Action<NewAccountDialog, FakeClipboard, Recorder> work, PasswordPolicyReading? policy = null, UserDraft? previous = null)
    {
        try
        {
            Strings.SetLanguage(code);
            Sta.Run(() =>
            {
                var clipboard = new FakeClipboard();
                var recorder = new Recorder();
                using var dialog = Open(policy ?? Rules(), clipboard, recorder, previous);
                work(dialog, clipboard, recorder);
            });
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }

    private static TextBox Box(NewAccountDialog dialog, string key) => (TextBox)dialog.Form.ControlFor(key);

    private static void AssertMasked(NewAccountDialog dialog)
    {
        foreach (var key in new[] { "password", "confirm" })
        {
            Assert.True(dialog.Form.IsPasswordMasked(key), key + " is not masked");
            Assert.True(IsNativePassword(Box(dialog, key)), key + " is not a native password control");
        }

        Assert.False(dialog.PasswordRevealed);
    }

    private static void AssertRevealed(NewAccountDialog dialog)
    {
        foreach (var key in new[] { "password", "confirm" })
        {
            Assert.False(dialog.Form.IsPasswordMasked(key), key + " is still masked");
            Assert.False(IsNativePassword(Box(dialog, key)), key + " is still a native password control");
        }

        Assert.True(dialog.PasswordRevealed);
    }

    /// <summary>A record compares its group list by reference, so the fields are compared one by one.</summary>
    private static void AssertSameDraft(UserDraft expected, UserDraft actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Password, actual.Password);
        Assert.Equal(expected.Description, actual.Description);
        Assert.Equal(expected.Email, actual.Email);
        Assert.Equal(expected.Groups, actual.Groups);
        Assert.Equal(expected.PasswordExpiry, actual.PasswordExpiry);
    }

    private static IEnumerable<Control> All(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var nested in All(child))
            {
                yield return nested;
            }
        }
    }

    // ------------------------------------------------------------ masked at open

    [Theory]
    [InlineData("pl", "Pokaż hasło")]
    [InlineData("en", "Show password")]
    public void The_form_opens_with_both_fields_masked_and_a_reveal_button_that_says_what_it_will_do(string language, string name)
    {
        InLanguage(language, (dialog, _, recorder) =>
        {
            AssertMasked(dialog);
            var reveal = dialog.Form.ExtraButtonFor("reveal");
            Assert.Equal(Strings.UsersShowPassword, reveal.Text);
            Assert.Equal(name, reveal.AccessibleName);
            Assert.Equal(Strings.UsersShowPasswordHint, reveal.AccessibleDescription);
            Assert.False(((CheckBox)dialog.Form.ControlFor("neverExpire")).Checked);
            Assert.Empty(recorder.Announced);
            Assert.Empty(recorder.Shown);
        });
    }

    // ------------------------------------------------------------ generating keeps the secret masked

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Generating_a_password_fills_both_fields_and_leaves_them_masked_and_unspoken(string language)
    {
        var policy = Rules(new PasswordPolicy(12, true, true, true, true, true));
        InLanguage(language, (dialog, _, recorder) =>
        {
            dialog.Form.SetText("name", "martine");

            dialog.Generate();

            var password = dialog.Form.GetText("password");
            Assert.Equal(password, dialog.Form.GetText("confirm"));
            Assert.True(password.Length >= 16);
            Assert.Empty(policy.Policy!.Unmet(password));
            Assert.DoesNotContain("martine", password, StringComparison.OrdinalIgnoreCase);
            AssertMasked(dialog);                                                  // generating a password never unmasks it
            Assert.Equal([(Strings.UsersGenerated, MessageBoxIcon.Information)], recorder.Shown);
            Assert.Empty(recorder.Announced);
            Assert.All(recorder.AllTexts, text => Assert.DoesNotContain(password, text, StringComparison.Ordinal));
            Assert.Equal(Strings.UsersShowPassword, dialog.Form.ExtraButtonFor("reveal").Text);
        }, policy);
    }

    [Fact]
    public void Generating_again_replaces_the_password_and_keeps_masking()
    {
        InLanguage("en", (dialog, _, _) =>
        {
            dialog.Generate();
            var first = dialog.Form.GetText("password");
            dialog.Generate();

            Assert.NotEqual(first, dialog.Form.GetText("password"));
            Assert.Equal(dialog.Form.GetText("password"), dialog.Form.GetText("confirm"));
            AssertMasked(dialog);
        });
    }

    [Fact]
    public void A_reveal_the_user_chose_earlier_is_not_undone_by_generating_and_the_message_says_so()
    {
        InLanguage("pl", (dialog, _, recorder) =>
        {
            dialog.ToggleReveal();

            dialog.Generate();

            AssertRevealed(dialog);
            Assert.Equal((Strings.UsersGeneratedWhileShown, MessageBoxIcon.Information), recorder.Shown.Single());
            Assert.Equal(Strings.UsersHidePassword, dialog.Form.ExtraButtonFor("reveal").Text);
        });
    }

    [Fact]
    public void A_policy_longer_than_the_generator_makes_is_explained_and_nothing_is_filled_in()
    {
        InLanguage("en", (dialog, _, recorder) =>
        {
            dialog.Generate();

            Assert.Equal([(Strings.UsersGenerateTooLong, MessageBoxIcon.Warning)], recorder.Shown);
            Assert.Equal(string.Empty, dialog.Form.GetText("password"));
            AssertMasked(dialog);
        }, Rules(new PasswordPolicy(PasswordPolicy.MaxGeneratedLength + 1, false, false, false, false, false)));
    }

    // ------------------------------------------------------------ explicit reveal and hide

    [Theory]
    [InlineData("pl", "Ukryj hasło", "Pokaż hasło")]
    [InlineData("en", "Hide password", "Show password")]
    public void Show_and_hide_are_explicit_transitions_that_change_the_label_the_description_and_are_announced(string language, string hide, string show)
    {
        InLanguage(language, (dialog, _, recorder) =>
        {
            var secret = PasswordPolicy.Generate(null);
            dialog.Form.SetText("password", secret);
            dialog.Form.SetText("confirm", secret);
            var reveal = dialog.Form.ExtraButtonFor("reveal");

            dialog.ToggleReveal();

            AssertRevealed(dialog);
            Assert.Equal(Strings.UsersHidePassword, reveal.Text);
            Assert.Equal(hide, reveal.AccessibleName);
            Assert.Null(reveal.AccessibleDescription);                            // "Hide password" needs no explanation
            Assert.Equal([Strings.UsersPasswordNowShown], recorder.Announced);
            Assert.Equal(secret, dialog.Form.GetText("password"));                // the characters never change

            dialog.ToggleReveal();

            AssertMasked(dialog);
            Assert.Equal(Strings.UsersShowPassword, reveal.Text);
            Assert.Equal(show, reveal.AccessibleName);
            Assert.Equal(Strings.UsersShowPasswordHint, reveal.AccessibleDescription);
            Assert.Equal([Strings.UsersPasswordNowShown, Strings.UsersPasswordNowHidden], recorder.Announced);
            Assert.Equal(secret, dialog.Form.GetText("password"));
            Assert.Equal(secret, dialog.Form.GetText("confirm"));
            Assert.All(recorder.AllTexts, text => Assert.DoesNotContain(secret, text, StringComparison.Ordinal));
        });
    }

    [Fact]
    public void The_reveal_warning_says_a_screen_reader_can_read_the_password_aloud_in_both_languages()
    {
        try
        {
            Strings.SetLanguage("pl");
            Assert.Contains("czytnik ekranu", Strings.UsersShowPasswordHint, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("czytnik ekranu", Strings.UsersPasswordNowShown, StringComparison.OrdinalIgnoreCase);
            Strings.SetLanguage("en");
            Assert.Contains("screen reader", Strings.UsersShowPasswordHint, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("screen reader", Strings.UsersPasswordNowShown, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }

    // ------------------------------------------------------------ copying

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Copying_sends_the_exact_password_without_revealing_it_or_putting_it_in_a_message(string language)
    {
        InLanguage(language, (dialog, clipboard, recorder) =>
        {
            var secret = " " + PasswordPolicy.Generate(null) + "ąę ";
            dialog.Form.SetText("password", secret);
            dialog.Form.SetText("confirm", secret);

            dialog.Copy();

            Assert.Equal([secret], clipboard.Copied);                             // exact, untrimmed
            AssertMasked(dialog);
            Assert.Equal([(Strings.UsersCopied, MessageBoxIcon.Information)], recorder.Shown);
            Assert.Empty(recorder.Announced);
            Assert.All(recorder.AllTexts, text => Assert.DoesNotContain(secret.Trim(), text, StringComparison.Ordinal));
        });
    }

    [Fact]
    public void Copying_while_revealed_leaves_the_user_choice_alone()
    {
        InLanguage("en", (dialog, clipboard, _) =>
        {
            dialog.Form.SetText("password", "Abc-123-xyz");
            dialog.ToggleReveal();

            dialog.Copy();

            AssertRevealed(dialog);
            Assert.Equal(["Abc-123-xyz"], clipboard.Copied);
        });
    }

    [Theory]
    [InlineData("busy")]
    [InlineData("failed")]
    public void A_busy_or_failing_clipboard_is_explained_and_the_password_stays_where_it_was(string kind)
    {
        InLanguage("pl", (dialog, clipboard, recorder) =>
        {
            var secret = PasswordPolicy.Generate(null);
            dialog.Form.SetText("password", secret);
            clipboard.Result = kind == "busy" ? SecretCopyResult.Busy : SecretCopyResult.Failed;

            dialog.Copy();

            var expected = kind == "busy" ? Strings.UsersCopyBusy : Strings.UsersCopyFailed;
            Assert.Equal([(expected, MessageBoxIcon.Warning)], recorder.Shown);
            Assert.DoesNotContain(secret, expected, StringComparison.Ordinal);
            Assert.Equal(secret, dialog.Form.GetText("password"));
            AssertMasked(dialog);
        });
    }

    [Fact]
    public void Copying_with_nothing_typed_says_so_and_does_not_touch_the_clipboard()
    {
        InLanguage("en", (dialog, clipboard, recorder) =>
        {
            dialog.Copy();

            Assert.Empty(clipboard.Copied);
            Assert.Equal([(Strings.UsersNothingToCopy, MessageBoxIcon.Information)], recorder.Shown);
        });
    }

    // ------------------------------------------------------------ a generated password nobody has seen

    [Fact]
    public void A_generated_password_that_was_neither_shown_nor_copied_is_flagged_once_before_creating()
    {
        InLanguage("pl", (dialog, _, _) =>
        {
            dialog.Form.SetText("name", "martine");
            dialog.Generate();

            Assert.Equal(Strings.UsersGeneratedUnseen, dialog.Validate(dialog.Form.Values));
            Assert.Null(dialog.Validate(dialog.Form.Values));                      // pressed again: the user knows
            dialog.Generate();                                                     // a new password is a new warning
            Assert.Equal(Strings.UsersGeneratedUnseen, dialog.Validate(dialog.Form.Values));
        });
    }

    [Theory]
    [InlineData("show")]
    [InlineData("copy")]
    [InlineData("typed")]
    [InlineData("revealed-before")]
    public void Showing_copying_or_replacing_the_generated_password_removes_the_warning(string how)
    {
        InLanguage("en", (dialog, _, _) =>
        {
            dialog.Form.SetText("name", "martine");
            if (how == "revealed-before")
            {
                dialog.ToggleReveal();
            }

            dialog.Generate();
            switch (how)
            {
                case "show":
                    dialog.ToggleReveal();
                    break;
                case "copy":
                    dialog.Copy();
                    break;
                case "typed":
                    dialog.Form.SetText("password", "My-own-Passw0rd");
                    dialog.Form.SetText("confirm", "My-own-Passw0rd");
                    break;
            }

            Assert.Null(dialog.Validate(dialog.Form.Values));
        });
    }

    // ------------------------------------------------------------ validation never speaks the password

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Validation_names_the_problem_and_never_contains_the_password(string language)
    {
        var policy = Rules(new PasswordPolicy(12, true, true, true, false, false));
        InLanguage(language, (dialog, _, _) =>
        {
            var form = dialog.Form;
            Assert.Equal(Strings.UsersNeedName, dialog.Validate(form.Values));

            form.SetText("name", " martine ");
            Assert.Equal(Strings.UsersNeedPassword, dialog.Validate(form.Values));

            var secret = PasswordPolicy.Generate(policy.Policy);
            form.SetText("password", secret);
            form.SetText("confirm", secret + " ");                                 // exact comparison: one trailing space is a mismatch
            Assert.Equal(Strings.UsersPasswordMismatch, dialog.Validate(form.Values));
            form.SetText("confirm", secret.ToLowerInvariant() == secret ? secret.ToUpperInvariant() : secret.ToLowerInvariant());
            Assert.Equal(Strings.UsersPasswordMismatch, dialog.Validate(form.Values));

            form.SetText("confirm", secret);
            Assert.Null(dialog.Validate(form.Values));                             // typed, not generated here: no warning

            var weak = "abc";
            form.SetText("password", weak);
            form.SetText("confirm", weak);
            var message = dialog.Validate(form.Values);
            Assert.Equal(Strings.UsersPasswordRulesUnmet(policy.Policy!, [PasswordRule.MinimumLength, PasswordRule.MixedCase, PasswordRule.Digit, PasswordRule.SpecialCharacter]), message);
            Assert.Contains(Strings.UsersRuleLength(12), message);
            Assert.Contains(Strings.UsersRuleSpecial, message);
            Assert.DoesNotContain(weak + weak, message!, StringComparison.Ordinal);
            Assert.DoesNotContain("\"abc\"", message!, StringComparison.Ordinal);
        }, policy);
    }

    [Fact]
    public void Only_the_rules_that_are_broken_are_named()
    {
        InLanguage("en", (dialog, _, _) =>
        {
            dialog.Form.SetText("name", "martine");
            dialog.Form.SetText("password", "Abcdefgh1jkl");
            dialog.Form.SetText("confirm", "Abcdefgh1jkl");

            var message = dialog.Validate(dialog.Form.Values);

            Assert.Contains(Strings.UsersRuleSpecial, message);
            Assert.DoesNotContain(Strings.UsersRuleDigit, message!, StringComparison.Ordinal);
            Assert.DoesNotContain(Strings.UsersRuleMixedCase, message!, StringComparison.Ordinal);
            Assert.DoesNotContain("Abcdefgh1jkl", message!, StringComparison.Ordinal);
        }, Rules(new PasswordPolicy(8, true, true, true, false, false)));
    }

    // ------------------------------------------------------------ unavailable policy

    [Theory]
    [InlineData("pl", "Nie udało się odczytać reguł")]
    [InlineData("en", "Could not read the password rules")]
    public void An_unreadable_policy_is_explained_in_the_rules_box_and_never_shown_as_no_rules(string language, string wording)
    {
        var failure = new DsmException(DsmErrorKind.Network, "boom") { IsTimeout = true };
        var unavailable = PasswordPolicyReading.Unavailable(failure);
        InLanguage(language, (dialog, _, _) =>
        {
            var rules = (TextBox)dialog.Form.ControlFor("rules");

            Assert.Equal(Strings.UsersPolicyUnavailable(AdminText.Reason(failure)), rules.Text);
            Assert.Contains(wording, rules.Text, StringComparison.Ordinal);
            Assert.NotEqual(Strings.UsersRulesNone, rules.Text);
            Assert.True(rules.ReadOnly && rules.Multiline && rules.TabStop);       // a focusable, read-only note
            Assert.Equal(Strings.UsersRulesName, rules.AccessibleName);

            // Nothing can be judged locally: DSM decides; the generator takes the strictest alphabet.
            dialog.Form.SetText("name", "martine");
            dialog.Form.SetText("password", "a");
            dialog.Form.SetText("confirm", "a");
            Assert.Null(dialog.Validate(dialog.Form.Values));
            dialog.Generate();
            var generated = dialog.Form.GetText("password");
            Assert.Equal(16, generated.Length);
            Assert.Contains(generated, c => "!@#$%*-_=+".Contains(c));
        }, unavailable);
    }

    [Fact]
    public void A_successful_read_lists_the_rules_or_says_the_nas_reported_none()
    {
        InLanguage("en", (dialog, _, _) =>
            Assert.Equal(string.Join(Environment.NewLine, Strings.UsersRuleLength(8), Strings.UsersRuleMixedCase, Strings.UsersRuleNoName), ((TextBox)dialog.Form.ControlFor("rules")).Text),
            Rules(new PasswordPolicy(8, true, false, false, true, false)));

        InLanguage("pl", (dialog, _, _) =>
            Assert.Equal(Strings.UsersRulesNone, ((TextBox)dialog.Form.ControlFor("rules")).Text),
            Rules());
    }

    // ------------------------------------------------------------ the kept draft after a failure

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void A_reopened_form_starts_masked_with_the_kept_values_and_says_nothing(string language)
    {
        var secret = "  " + PasswordPolicy.Generate(null) + "  ";
        var previous = new UserDraft("martine", secret, "desc", "m@x.y", ["staff"], PasswordExpiryChoice.NeverExpires);
        InLanguage(language, (dialog, _, recorder) =>
        {
            // First opening: the user reveals the password ...
            dialog.ToggleReveal();
            AssertRevealed(dialog);
            recorder.Announced.Clear();
        }, previous: previous);

        InLanguage(language, (dialog, _, recorder) =>
        {
            // ... the reopened form (a new window) is masked again, with the exact kept characters and choices.
            AssertMasked(dialog);
            Assert.Equal(secret, dialog.Form.GetText("password"));
            Assert.Equal(secret, dialog.Form.GetText("confirm"));
            Assert.True(((CheckBox)dialog.Form.ControlFor("neverExpire")).Checked);
            Assert.Equal(["staff"], ((CheckedListBox)dialog.Form.ControlFor("groups")).CheckedItems.Cast<string>());
            Assert.Equal(Strings.UsersShowPassword, dialog.Form.ExtraButtonFor("reveal").Text);
            Assert.Empty(recorder.Announced);
            Assert.Empty(recorder.Shown);
            AssertSameDraft(previous, dialog.ReadDraft());
        }, previous: previous);
    }

    // ------------------------------------------------------------ the draft

    [Fact]
    public void The_draft_keeps_the_password_exactly_trims_the_other_texts_and_maps_the_expiry_choice()
    {
        InLanguage("en", (dialog, _, _) =>
        {
            var form = dialog.Form;
            var secret = "  zażółć GĘŚLĄ 1!  ";
            form.SetText("name", "  martine ");
            form.SetText("password", secret);
            form.SetText("confirm", secret);
            form.SetText("email", " m@x.y ");
            form.SetText("description", " d ");
            var groups = (CheckedListBox)form.ControlFor("groups");
            Assert.Equal(["administrators", "staff"], groups.Items.Cast<string>());   // never "users": DSM assigns it
            groups.SetItemChecked(1, true);

            var draft = dialog.ReadDraft();

            AssertSameDraft(new UserDraft("martine", secret, "d", "m@x.y", ["staff"]), draft);
            Assert.Equal(PasswordExpiryChoice.NasDefault, draft.PasswordExpiry);

            ((CheckBox)form.ControlFor("neverExpire")).Checked = true;
            Assert.Equal(PasswordExpiryChoice.NeverExpires, dialog.ReadDraft().PasswordExpiry);
        });
    }

    // ------------------------------------------------------------ keyboard and accessibility structure

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Every_control_is_named_labelled_in_tab_order_and_the_form_has_enter_and_escape(string language)
    {
        InLanguage(language, (dialog, _, _) =>
        {
            var form = dialog.Form;
            var controls = All(form).ToList();

            Assert.Equal(Strings.UsersCreate, ((Button)form.AcceptButton!).Text);
            Assert.Equal(Strings.PromptCancel, ((Button)form.CancelButton!).Text);

            foreach (var control in controls.Where(c => c is Button or CheckBox or CheckedListBox or TextBox))
            {
                Assert.False(string.IsNullOrWhiteSpace(control.AccessibleName), $"{control.GetType().Name} '{control.Text}' has no accessible name");
                Assert.True(control.TabStop, $"{control.AccessibleName} is not a tab stop");
            }

            foreach (var input in controls.OfType<TextBox>().Where(t => !t.ReadOnly))
            {
                var siblings = input.Parent!.Controls.Cast<Control>().ToList();
                var previous = siblings[siblings.IndexOf(input) - 1];
                var label = Assert.IsType<Label>(previous);
                Assert.True(label.UseMnemonic);
                Assert.Equal(input.TabIndex - 1, label.TabIndex);
            }

            var rules = (TextBox)form.ControlFor("rules");
            Assert.True(rules.ReadOnly && rules.Multiline && rules.ScrollBars == ScrollBars.Vertical && rules.TabStop);
            var neverExpire = (CheckBox)form.ControlFor("neverExpire");
            Assert.True(neverExpire.UseMnemonic);
            Assert.Equal(Strings.UsersNeverExpireName, neverExpire.AccessibleName);
            Assert.Equal(Strings.UsersNeverExpireHint, neverExpire.AccessibleDescription);
            Assert.False(neverExpire.Checked);                                      // never preselected
        });
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void The_new_mnemonics_do_not_collide_with_any_other_control_of_the_form(string language)
    {
        static char? Mnemonic(string? text)
        {
            var at = text?.IndexOf('&') ?? -1;
            return at >= 0 && at + 1 < text!.Length ? char.ToUpperInvariant(text[at + 1]) : null;
        }

        InLanguage(language, (dialog, _, _) =>
        {
            var form = dialog.Form;
            var owned = new Control[] { form.ExtraButtonFor("reveal"), form.ControlFor("neverExpire") };
            var others = All(form).Except(owned).Select(c => Mnemonic(c.Text)).OfType<char>().ToHashSet();

            foreach (var text in new[] { Strings.UsersShowPassword, Strings.UsersHidePassword, Strings.UsersNeverExpire })
            {
                var letter = Mnemonic(text);
                Assert.NotNull(letter);
                Assert.DoesNotContain(letter!.Value, others);
            }
        });
    }

    // ------------------------------------------------------------ texts

    [Fact]
    public void Every_text_of_the_secret_handling_exists_in_both_languages_and_none_is_empty_or_has_a_placeholder_left()
    {
        var failure = new DsmException(DsmErrorKind.Network, "x");
        var policy = new PasswordPolicy(8, true, true, true, true, true);
        var all = new Dictionary<string, Func<string>>
        {
            [nameof(Strings.UsersGenerateHint)] = () => Strings.UsersGenerateHint,
            [nameof(Strings.UsersGenerated)] = () => Strings.UsersGenerated,
            [nameof(Strings.UsersGeneratedWhileShown)] = () => Strings.UsersGeneratedWhileShown,
            [nameof(Strings.UsersGenerateTooLong)] = () => Strings.UsersGenerateTooLong,
            [nameof(Strings.UsersGeneratedUnseen)] = () => Strings.UsersGeneratedUnseen,
            [nameof(Strings.UsersShowPassword)] = () => Strings.UsersShowPassword,
            [nameof(Strings.UsersShowPasswordName)] = () => Strings.UsersShowPasswordName,
            [nameof(Strings.UsersShowPasswordHint)] = () => Strings.UsersShowPasswordHint,
            [nameof(Strings.UsersHidePassword)] = () => Strings.UsersHidePassword,
            [nameof(Strings.UsersHidePasswordName)] = () => Strings.UsersHidePasswordName,
            [nameof(Strings.UsersPasswordNowShown)] = () => Strings.UsersPasswordNowShown,
            [nameof(Strings.UsersPasswordNowHidden)] = () => Strings.UsersPasswordNowHidden,
            [nameof(Strings.UsersCopied)] = () => Strings.UsersCopied,
            [nameof(Strings.UsersCopyBusy)] = () => Strings.UsersCopyBusy,
            [nameof(Strings.UsersCopyFailed)] = () => Strings.UsersCopyFailed,
            [nameof(Strings.UsersNothingToCopy)] = () => Strings.UsersNothingToCopy,
            [nameof(Strings.UsersRulesNone)] = () => Strings.UsersRulesNone,
            [nameof(Strings.UsersPolicyUnavailable)] = () => Strings.UsersPolicyUnavailable(AdminText.Reason(failure)),
            [nameof(Strings.UsersPasswordRulesUnmet)] = () => Strings.UsersPasswordRulesUnmet(policy, Enum.GetValues<PasswordRule>()),
            [nameof(Strings.UsersNeverExpire)] = () => Strings.UsersNeverExpire,
            [nameof(Strings.UsersNeverExpireName)] = () => Strings.UsersNeverExpireName,
            [nameof(Strings.UsersNeverExpireHint)] = () => Strings.UsersNeverExpireHint,
            [nameof(Strings.UsersGenerateName)] = () => Strings.UsersGenerateName,
        };

        try
        {
            foreach (var (name, text) in all)
            {
                Strings.SetLanguage("pl");
                var polish = text();
                Strings.SetLanguage("en");
                var english = text();

                Assert.False(string.IsNullOrWhiteSpace(polish) || string.IsNullOrWhiteSpace(english), name);
                Assert.NotEqual(polish, english);
                Assert.DoesNotContain('{', polish + english);
                Assert.DoesNotContain('}', polish + english);
            }
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }

    [Fact]
    public void The_copy_text_says_the_opt_outs_are_requests_and_that_the_password_stays_on_the_clipboard()
    {
        try
        {
            Strings.SetLanguage("pl");
            Assert.Contains("prośba", Strings.UsersCopied, StringComparison.Ordinal);
            Assert.Contains("zostaje w schowku", Strings.UsersCopied, StringComparison.Ordinal);
            Strings.SetLanguage("en");
            Assert.Contains("only a request", Strings.UsersCopied, StringComparison.Ordinal);
            Assert.Contains("stays on the clipboard", Strings.UsersCopied, StringComparison.Ordinal);
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }
}
