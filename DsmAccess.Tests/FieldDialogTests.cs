using System.Reflection;
using System.Windows.Forms;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Common;
using DsmAccess.Core.Networking;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>Answers the two questions of a form without a message box (nothing is shown on the desktop in a test) and keeps what was asked.</summary>
internal sealed class RecordingPrompts : IFormPrompts
{
    public List<(string Title, string Message, bool Error)> Warnings { get; } = [];

    public List<string> Questions { get; } = [];

    /// <summary>The answer to "discard your edits?".</summary>
    public bool Discard { get; set; }

    public void Warn(IWin32Window owner, string title, string message, bool error) => Warnings.Add((title, message, error));

    public bool ConfirmDiscard(IWin32Window owner, string title, string message)
    {
        Questions.Add(message);
        return Discard;
    }
}

/// <summary>
/// <see cref="FieldsDialog"/> validation names the faulty field, keeps every value and moves the
/// focus after the message; saving keeps the form open until the outcome is known; leaving a changed form asks first. Forms are created with a
/// handle but never shown; what a real keyboard and a screen reader do is not covered by these tests.
/// </summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class FieldDialogValidationTests
{
    private static void InLanguage(string code, Action work) => NavigationRig.InLanguage(code, work);

    private static FieldsDialog Open(
        Func<IReadOnlyDictionary<string, object>, FieldCheck?>? validate,
        Func<IReadOnlyDictionary<string, object>, CancellationToken, Task<SaveOutcome>>? commit = null,
        bool confirmDiscard = true,
        IReadOnlyList<DialogField>? fields = null,
        RecordingPrompts? prompts = null)
    {
        var dialog = new FieldsDialog(
            "Okno testowe",
            fields ??
            [
                new TextField("name", "&Nazwa:", "Nazwa", "start"),
                new TextField("password", "&Hasło:", "Hasło", string.Empty, true, "Podpowiedź hasła"),
                new TextField("confirm", "&Powtórz hasło:", "Powtórz hasło", string.Empty, true),
                new CheckField("flag", "&Opcja", "Opcja"),
                new NumberField("count", "&Liczba:", "Liczba", 0, 10, 3),
            ],
            "&Zapisz",
            "Zapisz",
            validate,
            commit: commit,
            confirmDiscard: confirmDiscard);
        dialog.Prompts = prompts ?? new RecordingPrompts();
        _ = dialog.Handle;
        return dialog;
    }

    /// <summary>Whether the control itself is set to be visible: Control.Visible is also false while the form that holds it has not been shown, which a test never does.</summary>
    internal static bool OwnVisible(Control control) =>
        !(bool)typeof(Control).GetMethod("ShouldSerializeVisible", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(control, null)!;

    /// <summary>What the close button, Alt+F4 and Esc end in: the form is asked whether it may close (a window that is not shown gets no WM_CLOSE). True when it refused.</summary>
    internal static bool Closing(Form form, CloseReason reason = CloseReason.UserClosing)
    {
        var e = new FormClosingEventArgs(reason, false);
        typeof(Form).GetMethod("OnFormClosing", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, [e]);
        return e.Cancel;
    }

    private static RecordingPrompts PromptsOf(FieldsDialog dialog) => (RecordingPrompts)dialog.Prompts;

    private static T Wait<T>(Task<T> task)
    {
        Assert.True(task.IsCompleted, "the task did not finish synchronously");
        return task.GetAwaiter().GetResult();
    }

    // ------------------------------------------------------------ the faulty field

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void A_problem_is_listed_in_the_summary_marked_on_the_field_and_the_focus_moves_there_after_the_message(string language)
    {
        InLanguage(language, () =>
        {
            using var dialog = Open(v => FieldCheck.When(string.Equals((string)v["password"], (string)v["confirm"], StringComparison.Ordinal) ? null : Strings.UsersPasswordMismatch, "confirm", "password"));
            dialog.SetText("password", "  Tajne hasło 1  ");
            dialog.SetText("confirm", "  Tajne hasło 2  ");
            dialog.SetText("name", "zmieniona nazwa");
            dialog.ActiveControl = dialog.ControlFor("name");

            var accepted = Wait(dialog.AcceptAsync());

            Assert.False(accepted);
            Assert.NotEqual(DialogResult.OK, dialog.DialogResult);
            var warning = Assert.Single(PromptsOf(dialog).Warnings);
            Assert.Equal(Strings.UsersPasswordMismatch, warning.Message);
            Assert.Same(dialog.ControlFor("confirm"), dialog.ActiveControl);                  // the field of the problem, not the one that had the focus
            Assert.True(OwnVisible(dialog.Summary) && dialog.Summary.ReadOnly && dialog.Summary.Multiline && dialog.Summary.TabStop);
            Assert.Equal(Strings.UsersPasswordMismatch, dialog.Summary.Text);
            Assert.Equal(Strings.FormSummaryName, dialog.Summary.AccessibleName);
            Assert.Contains(Strings.UsersPasswordMismatch, dialog.ControlFor("confirm").AccessibleDescription);
            Assert.Contains(Strings.UsersPasswordMismatch, dialog.ControlFor("password").AccessibleDescription);   // the related field is marked too
            Assert.Contains("Podpowiedź hasła", dialog.ControlFor("password").AccessibleDescription);              // its own description is kept
            Assert.Equal("zmieniona nazwa", dialog.GetText("name"));                          // nothing was lost
            Assert.Equal("  Tajne hasło 1  ", dialog.GetText("password"));                    // and nothing was trimmed
            Assert.Equal("  Tajne hasło 2  ", dialog.GetText("confirm"));
            Assert.True(dialog.IsPasswordMasked("password") && dialog.IsPasswordMasked("confirm"));
            Assert.DoesNotContain("Tajne", dialog.Summary.Text);                              // the secret is in no message
            Assert.DoesNotContain("Tajne", warning.Message);
        });
    }

    [Fact]
    public void Repeated_validation_keeps_every_value_and_follows_the_first_problem_until_the_form_is_valid()
    {
        InLanguage("en", () =>
        {
            using var dialog = Open(v =>
            {
                var check = new FieldCheck();
                if (((string)v["name"]).Length == 0)
                {
                    check.Add("name", "Enter a name.");
                }

                if (((string)v["password"]).Length < 4)
                {
                    check.Add("password", "The password is too short.");
                }

                return check;
            });
            dialog.SetText("name", string.Empty);
            dialog.SetText("password", "ab");
            ((CheckBox)dialog.ControlFor("flag")).Checked = true;
            ((NumericUpDown)dialog.ControlFor("count")).Value = 7;

            Assert.False(Wait(dialog.AcceptAsync()));
            Assert.Same(dialog.ControlFor("name"), dialog.ActiveControl);
            dialog.SetText("name", "x");
            Assert.False(Wait(dialog.AcceptAsync()));
            Assert.Same(dialog.ControlFor("password"), dialog.ActiveControl);                  // the first problem is now the password
            Assert.False(Wait(dialog.AcceptAsync()));

            Assert.Equal(3, PromptsOf(dialog).Warnings.Count);
            Assert.Equal("The password is too short.", dialog.Summary.Text);
            Assert.Equal("x", dialog.GetText("name"));
            Assert.Equal("ab", dialog.GetText("password"));
            Assert.True((bool)dialog.Values["flag"]);
            Assert.Equal(7, (int)dialog.Values["count"]);

            dialog.SetText("password", "abcd");
            Assert.True(Wait(dialog.AcceptAsync()));
            Assert.Equal(DialogResult.OK, dialog.DialogResult);
            Assert.False(OwnVisible(dialog.Summary));                                          // a valid form has no summary
            Assert.DoesNotContain("too short", dialog.ControlFor("password").AccessibleDescription ?? string.Empty);
            Assert.Equal("Podpowiedź hasła", dialog.ControlFor("password").AccessibleDescription);
        });
    }

    [Fact]
    public void Several_problems_are_listed_in_screen_order_with_the_field_names_whatever_order_the_check_found_them()
    {
        InLanguage("pl", () =>
        {
            using var dialog = Open(v => new FieldCheck().Add("count", "Za duża liczba.").Add("password", "Za krótkie.").Add("name", "Wpisz nazwę."));
            dialog.SetText("name", string.Empty);

            Assert.False(Wait(dialog.AcceptAsync()));

            var problems = dialog.Problems();
            Assert.Equal(["name", "password", "count"], problems.Select(p => p.Key));
            var text = PromptsOf(dialog).Warnings.Single().Message;
            Assert.Equal(text, dialog.Summary.Text);
            Assert.StartsWith(Strings.FormProblemsHeading(3), text);
            var lines = text.Split(Environment.NewLine);
            Assert.Equal(["- Nazwa: Wpisz nazwę.", "- Hasło: Za krótkie.", "- Liczba: Za duża liczba."], lines[1..]);
            Assert.Same(dialog.ControlFor("name"), dialog.ActiveControl);
        });
    }

    [Fact]
    public void A_problem_mark_goes_away_when_the_field_is_edited()
    {
        InLanguage("en", () =>
        {
            using var dialog = Open(v => FieldCheck.When(((string)v["name"]) == "bad" ? "That name is taken." : null, "name"));
            dialog.SetText("name", "bad");
            Assert.False(Wait(dialog.AcceptAsync()));
            Assert.Contains("That name is taken.", dialog.ControlFor("name").AccessibleDescription);

            dialog.SetText("name", "better");

            Assert.True(string.IsNullOrEmpty(dialog.ControlFor("name").AccessibleDescription));
        });
    }

    [Fact]
    public void A_problem_on_an_unknown_key_still_stops_the_form_and_focuses_the_first_input()
    {
        InLanguage("en", () =>
        {
            using var dialog = Open(v => FieldCheck.Fail("nowhere", "Something is wrong."));

            Assert.False(Wait(dialog.AcceptAsync()));

            Assert.Same(dialog.ControlFor("name"), dialog.ActiveControl);
            Assert.Equal("Something is wrong.", dialog.Summary.Text);
        });
    }

    [Fact]
    public void The_form_is_native_labelled_ordered_and_keyboard_complete_with_the_summary_in_the_tab_order()
    {
        foreach (var language in new[] { "pl", "en" })
        {
            InLanguage(language, () =>
            {
                using var dialog = Open(null);
                var controls = NavigationRig.All(dialog).ToList();

                Assert.NotNull(dialog.AcceptButton);
                Assert.Same(dialog.CancelButtonControl, dialog.CancelButton);
                foreach (var control in controls.Where(c => c is Button or CheckBox or TextBox or NumericUpDown or ComboBox && c.Parent is not UpDownBase))
                {
                    Assert.False(string.IsNullOrWhiteSpace(control.AccessibleName), control.GetType().Name + " " + control.Text);
                    Assert.True(control.TabStop, control.AccessibleName);
                }

                foreach (var input in controls.OfType<TextBox>().Where(t => !t.ReadOnly && t.Parent is not UpDownBase))
                {
                    var siblings = input.Parent!.Controls.Cast<Control>().ToList();
                    var label = Assert.IsType<Label>(siblings[siblings.IndexOf(input) - 1]);
                    Assert.True(label.UseMnemonic);
                    Assert.Equal(input.TabIndex - 1, label.TabIndex);
                }

                Assert.False(OwnVisible(dialog.Summary));                                      // hidden: out of the tab order until there is something to read
                Assert.Same(dialog.ButtonRowPanel, dialog.Controls.Cast<Control>().Single(c => c.Dock == DockStyle.Bottom));
            });
        }
    }

    // ------------------------------------------------------------ choices without options

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void A_choice_without_options_shows_that_it_is_empty_blocks_saving_and_names_the_field(string language)
    {
        InLanguage(language, () =>
        {
            using var dialog = Open(null, fields: [new TextField("name", "&Nazwa:", "Nazwa", "x"), new ChoiceField("volume", "&Wolumen:", "Wolumen", [])]);
            var combo = (ComboBox)dialog.ControlFor("volume");

            Assert.Equal(-1, dialog.Values["volume"]);
            Assert.Equal(Strings.FieldNoChoicesItem, combo.Text);
            Assert.True(combo.TabStop && combo.Enabled);                                      // still focusable and readable

            Assert.False(Wait(dialog.AcceptAsync()));

            Assert.Equal(Strings.FieldNoChoices("Wolumen"), PromptsOf(dialog).Warnings.Single().Message);
            Assert.Same(combo, dialog.ActiveControl);
            Assert.Equal("x", dialog.GetText("name"));
        });
    }

    [Fact]
    public void A_choice_that_may_be_empty_does_not_block_and_a_choice_with_options_is_unchanged()
    {
        InLanguage("en", () =>
        {
            using var dialog = Open(null, fields:
            [
                new ChoiceField("optional", "&Optional:", "Optional", [], AllowEmpty: true),
                new ChoiceField("mode", "&Mode:", "Mode", ["A", "B", "C"], 2),
                new ChoiceField("clamped", "&Clamped:", "Clamped", ["A", "B"], 9),
            ]);

            Assert.Equal(-1, dialog.Values["optional"]);
            Assert.Equal(2, dialog.Values["mode"]);
            Assert.Equal(1, dialog.Values["clamped"]);
            Assert.True(Wait(dialog.AcceptAsync()));
        });
    }

    // ------------------------------------------------------------ saving with a retained draft

    [Fact]
    public void A_server_refusal_keeps_the_form_open_with_every_value_says_nothing_changed_and_focuses_the_named_field()
    {
        InLanguage("en", () =>
        {
            var calls = new List<IReadOnlyDictionary<string, object>>();
            var answers = new Queue<SaveOutcome>([SaveOutcome.NotApplied("DSM refused: the name is taken.", "name"), SaveOutcome.Saved]);
            using var dialog = Open(null, commit: (values, _) =>
            {
                calls.Add(values);
                return Task.FromResult(answers.Dequeue());
            });
            dialog.SetText("name", "taken");
            dialog.SetText("password", "  secret pass  ");
            dialog.SetText("confirm", "  secret pass  ");

            Assert.False(Wait(dialog.AcceptAsync()));

            Assert.False(dialog.IsSaving);
            Assert.NotEqual(DialogResult.OK, dialog.DialogResult);
            var warning = Assert.Single(PromptsOf(dialog).Warnings);
            Assert.Equal(("DSM refused: the name is taken.", true), (warning.Message, warning.Error));
            Assert.Equal("DSM refused: the name is taken.", dialog.Summary.Text);
            Assert.Same(dialog.ControlFor("name"), dialog.ActiveControl);
            Assert.Equal("taken", dialog.GetText("name"));
            Assert.Equal("  secret pass  ", dialog.GetText("password"));                      // the draft, secret included, is still there
            Assert.True(dialog.IsPasswordMasked("password"));
            Assert.All(NavigationRig.All(dialog).OfType<Control>().Where(c => c is TextBox { ReadOnly: false } or CheckBox or NumericUpDown), c => Assert.True(c.Enabled, c.GetType().Name));
            Assert.True(dialog.OkButton.Enabled);

            dialog.SetText("name", "free");
            Assert.True(Wait(dialog.AcceptAsync()));                                          // the same form, a second try

            Assert.Equal(DialogResult.OK, dialog.DialogResult);
            Assert.Equal("taken", calls[0]["name"]);
            Assert.Equal("free", calls[1]["name"]);
        });
    }

    [Fact]
    public void A_lost_answer_keeps_the_form_and_does_not_claim_that_nothing_was_saved()
    {
        InLanguage("pl", () =>
        {
            var timeout = new DsmException(DsmErrorKind.Network, "timeout") { IsTimeout = true, OutcomeUnknown = true };
            using var dialog = Open(null, commit: SaveOutcome.Commit(CancellationToken.None, (_, _) => throw timeout, ex => "Operacja nie powiodła się."));

            Assert.False(Wait(dialog.AcceptAsync()));

            var message = PromptsOf(dialog).Warnings.Single().Message;
            Assert.Contains("Nie wiadomo, czy NAS zapisał zmianę", message);
            Assert.DoesNotContain("Zmiany nie zapisano", message);
            Assert.Equal(message, dialog.Summary.Text);
            Assert.False(PromptsOf(dialog).Warnings.Single().Error);                         // a warning, not a verdict
            Assert.Equal("start", dialog.GetText("name"));
        });
    }

    [Theory]
    [InlineData("code", "NotApplied")]
    [InlineData("session", "NotApplied")]
    [InlineData("lost", "OutcomeUnknown")]
    [InlineData("cancelled", "OutcomeUnknown")]
    [InlineData("input", "NotApplied")]
    public void A_failure_is_classified_by_what_it_proves_about_the_request(string kind, string expectedState)
    {
        InLanguage("en", () =>
        {
            Exception failure = kind switch
            {
                "code" => new DsmException(DsmErrorKind.ApiError, "x") { Code = 3299 },
                "session" => new DsmException(DsmErrorKind.SessionExpired, "x") { Code = 119 },
                "lost" => new DsmException(DsmErrorKind.Network, "x") { IsTimeout = true, OutcomeUnknown = true },
                "cancelled" => new OperationCanceledException(),
                _ => new InvalidInputException([new InputProblem("name", InputIssue.NameHasSeparator)]),
            };

            var outcome = SaveOutcome.FromFailure(failure, ex => "described");

            var expected = Enum.Parse<SaveState>(expectedState);
            Assert.Equal(expected, outcome.State);
            Assert.False(string.IsNullOrWhiteSpace(outcome.Message));
            if (kind is "code" or "session")
            {
                Assert.Contains(Strings.SaveNotAppliedNote, outcome.Message);                  // a DSM code proves that nothing changed, so the text may say so
            }

            if (kind == "input")
            {
                Assert.Equal("name", outcome.FocusKey);
                Assert.Contains("Nothing was sent to the NAS.", outcome.Message);
            }

            if (expected == SaveState.OutcomeUnknown)
            {
                Assert.DoesNotContain(Strings.SaveNotAppliedNote, outcome.Message);              // ... and a lost answer must not
                Assert.Contains("unknown", outcome.Message, StringComparison.OrdinalIgnoreCase);
            }
        });
    }

    [Fact]
    public void Cancel_while_the_request_runs_stops_waiting_keeps_the_form_and_reports_that_the_change_may_have_reached_the_nas()
    {
        InLanguage("en", () =>
        {
            var started = new TaskCompletionSource();
            CancellationToken seen = default;
            var gate = new TaskCompletionSource<bool>();
            using var dialog = Open(null, commit: SaveOutcome.Commit(CancellationToken.None, async (_, token) =>
            {
                seen = token;
                started.SetResult();
                await gate.Task.WaitAsync(token);
            }, ex => "failed"));
            dialog.SetText("name", "draft");

            var accept = dialog.AcceptAsync();

            Assert.True(started.Task.IsCompleted);
            Assert.True(dialog.IsSaving);
            Assert.False(dialog.OkButton.Enabled);                                            // no second request
            Assert.False(dialog.ControlFor("name").Enabled);                                  // the draft is frozen while it is being sent
            Assert.Equal(Strings.FormSaving, dialog.Summary.Text);
            Assert.Same(dialog.Summary, dialog.ActiveControl);                                // the screen reader reads the state, not a dead field
            Assert.True(dialog.CancelButtonControl.Enabled);

            dialog.RequestCancel();                                                           // Esc or Cancel

            Assert.True(seen.IsCancellationRequested);
            Assert.True(dialog.AbortRequested);
            Assert.True(accept.IsCompleted);
            Assert.False(Wait(accept));
            Assert.False(dialog.IsSaving);
            Assert.NotEqual(DialogResult.Cancel, dialog.DialogResult);                         // the window is still there
            var message = PromptsOf(dialog).Warnings.Single().Message;
            Assert.Equal(Strings.SaveCancelledUnknown, message);
            Assert.Contains("unknown whether the NAS saved", message);
            Assert.DoesNotContain("nothing was", message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("draft", dialog.GetText("name"));
            Assert.True(dialog.ControlFor("name").Enabled && dialog.OkButton.Enabled);        // editable again, can be tried again
        });
    }

    [Fact]
    public void The_lifetime_of_the_owning_window_cancels_a_running_request_too()
    {
        InLanguage("en", () =>
        {
            using var lifetime = new CancellationTokenSource();
            var gate = new TaskCompletionSource<bool>();
            using var dialog = Open(null, commit: SaveOutcome.Commit(lifetime.Token, (_, token) => gate.Task.WaitAsync(token), ex => "failed"));

            var accept = dialog.AcceptAsync();
            lifetime.Cancel();

            Assert.False(Wait(accept));
            Assert.Equal(Strings.SaveCancelledUnknown, PromptsOf(dialog).Warnings.Single().Message);
        });
    }

    [Fact]
    public void A_form_without_a_commit_just_closes_with_ok_when_valid()
    {
        InLanguage("en", () =>
        {
            using var dialog = Open(v => FieldCheck.Ok);

            Assert.True(Wait(dialog.AcceptAsync()));
            Assert.Equal(DialogResult.OK, dialog.DialogResult);
            Assert.Empty(PromptsOf(dialog).Warnings);
        });
    }

    // ------------------------------------------------------------ dirty close

    [Fact]
    public void Closing_a_changed_form_asks_first_and_keeps_it_open_unless_the_edits_are_discarded()
    {
        InLanguage("pl", () =>
        {
            using var dialog = Open(null);
            var prompts = PromptsOf(dialog);

            Assert.False(dialog.IsDirty);
            dialog.SetText("name", "inne");
            Assert.True(dialog.IsDirty);

            prompts.Discard = false;
            Assert.True(Closing(dialog));                                                        // Esc, Cancel, the close button and Alt+F4 all end here

            Assert.Equal([Strings.DiscardQuestion], prompts.Questions);
            Assert.False(dialog.IsDisposed);
            Assert.Equal("inne", dialog.GetText("name"));                                      // still there
            Assert.NotEqual(DialogResult.Cancel, dialog.DialogResult);

            prompts.Discard = true;
            Assert.False(Closing(dialog));

            Assert.Equal(2, prompts.Questions.Count);
        });
    }

    [Fact]
    public void An_unchanged_form_a_confirmation_and_a_form_after_a_save_close_without_a_question()
    {
        InLanguage("en", () =>
        {
            using var clean = Open(null);
            Assert.False(Closing(clean));
            Assert.Empty(PromptsOf(clean).Questions);

            using var confirmation = Open(null, confirmDiscard: false);
            confirmation.SetText("name", "typed but irrelevant");
            Assert.False(Closing(confirmation));
            Assert.Empty(PromptsOf(confirmation).Questions);

            using var saved = Open(null, commit: (_, _) => Task.FromResult(SaveOutcome.Saved));
            saved.SetText("name", "changed");
            Assert.True(Wait(saved.AcceptAsync()));
            Assert.False(Closing(saved));
            Assert.Empty(PromptsOf(saved).Questions);
        });
    }

    [Fact]
    public void Putting_the_value_back_makes_the_form_clean_again()
    {
        InLanguage("en", () =>
        {
            using var dialog = Open(null);
            dialog.SetText("name", "other");
            ((CheckBox)dialog.ControlFor("flag")).Checked = true;
            Assert.True(dialog.IsDirty);

            dialog.SetText("name", "start");
            ((CheckBox)dialog.ControlFor("flag")).Checked = false;

            Assert.False(dialog.IsDirty);
        });
    }

    [Fact]
    public void A_form_that_reopens_with_a_draft_kept_after_a_failure_is_unsaved_from_the_start_so_cancel_does_not_throw_it_away_silently()
    {
        InLanguage("en", () =>
        {
            using var reopened = new FieldsDialog(
                "Draft", [new TextField("name", "&Name:", "Name", "typed before the failure")], "&Save", "Save", unsavedAtStart: true);
            reopened.Prompts = new RecordingPrompts();
            _ = reopened.Handle;
            using var fresh = new FieldsDialog("Fresh", [new TextField("name", "&Name:", "Name", "default")], "&Save", "Save") { Prompts = new RecordingPrompts() };
            _ = fresh.Handle;

            Assert.True(reopened.IsDirty);
            Assert.True(Closing(reopened));                                                   // asks: the draft would be lost
            Assert.Single(((RecordingPrompts)reopened.Prompts).Questions);
            Assert.False(fresh.IsDirty);
            Assert.False(Closing(fresh));
        });
    }

    [Fact]
    public void The_new_account_form_opened_with_a_kept_draft_asks_before_it_is_closed()
    {
        InLanguage("pl", () =>
        {
            var draft = new UserDraft("martine", "  Tajne  ", "d", "m@x.y", ["staff"]);
            using var account = new NewAccountDialog([new DsmGroup("staff", null, [])], PasswordPolicyReading.Available(new PasswordPolicy(null, false, false, false, false, false)), draft);
            account.Form.Prompts = new RecordingPrompts();
            _ = account.Form.Handle;

            Assert.True(account.Form.IsDirty);
            Assert.True(Closing(account.Form));
        });
    }

    [Fact]
    public void A_change_made_in_an_extra_window_counts_as_an_edit()
    {
        InLanguage("en", () =>
        {
            using var dialog = Open(null);
            Assert.False(dialog.IsDirty);

            dialog.NoteExternalEdit();

            Assert.True(dialog.IsDirty);
        });
    }

    [Fact]
    public void After_an_unknown_outcome_the_question_says_the_close_does_not_undo_a_save_that_may_have_happened()
    {
        InLanguage("en", () =>
        {
            using var dialog = Open(null, commit: (_, _) => Task.FromResult(SaveOutcome.Unknown("Lost.")));
            dialog.SetText("name", "changed");
            Assert.False(Wait(dialog.AcceptAsync()));

            Assert.True(Closing(dialog));

            var question = Assert.Single(PromptsOf(dialog).Questions);
            Assert.Equal(Strings.DiscardQuestionUnknown, question);
            Assert.Contains("does not undo it", question);
        });
    }

    [Fact]
    public void A_window_closed_by_the_program_when_the_session_ended_is_never_held_up_by_the_question()
    {
        InLanguage("en", () =>
        {
            using var dialog = Open(null);
            dialog.SetText("name", "changed");
            SessionUi.MarkEnded();
            try
            {
                Assert.False(Closing(dialog));
            }
            finally
            {
                SessionUi.End();
            }

            Assert.Empty(PromptsOf(dialog).Questions);
        });
    }

    // ------------------------------------------------------------ texts

    [Fact]
    public void Every_text_of_validation_saving_and_leaving_exists_in_both_languages_without_a_placeholder_left()
    {
        var texts = new Dictionary<string, Func<string>>
        {
            [nameof(Strings.FormSummaryLabel)] = () => Strings.FormSummaryLabel,
            [nameof(Strings.FormSummaryName)] = () => Strings.FormSummaryName,
            [nameof(Strings.FormProblemsHeading)] = () => Strings.FormProblemsHeading(3),
            [nameof(Strings.FieldErrorDescription)] = () => Strings.FieldErrorDescription("x"),
            [nameof(Strings.FieldNoChoicesItem)] = () => Strings.FieldNoChoicesItem,
            [nameof(Strings.FieldNoChoices)] = () => Strings.FieldNoChoices("x"),
            [nameof(Strings.FormSaving)] = () => Strings.FormSaving,
            [nameof(Strings.SaveCancelledUnknown)] = () => Strings.SaveCancelledUnknown,
            [nameof(Strings.SaveOutcomeUnknownNote)] = () => Strings.SaveOutcomeUnknownNote,
            [nameof(Strings.SaveNotAppliedNote)] = () => Strings.SaveNotAppliedNote,
            [nameof(Strings.DiscardQuestion)] = () => Strings.DiscardQuestion,
            [nameof(Strings.DiscardQuestionUnknown)] = () => Strings.DiscardQuestionUnknown,
            [nameof(Strings.ImageTagNoSpaces)] = () => Strings.ImageTagNoSpaces,
            [nameof(Strings.ImageReferenceNoSpaces)] = () => Strings.ImageReferenceNoSpaces("x"),
            [nameof(Strings.SharesVolumesUnreadable)] = () => Strings.SharesVolumesUnreadable("x"),
            [nameof(Strings.SmbForceEncAgain)] = () => Strings.SmbForceEncAgain,
            [nameof(Strings.ShareExpireHint)] = () => Strings.ShareExpireHint,
            [nameof(Strings.CtCreateNeedName)] = () => Strings.CtCreateNeedName,
            [nameof(Strings.CtCreateNeedImage)] = () => Strings.CtCreateNeedImage,
        };
        foreach (var issue in Enum.GetValues<InputIssue>())
        {
            texts["Input." + issue] = () => Strings.Input(new InputProblem(issue is InputIssue.ContainerPortOutOfRange ? "port.2.container" : "x.2.y", issue, "x.1.y", 99));
        }

        try
        {
            foreach (var (name, text) in texts)
            {
                Strings.SetLanguage("pl");
                var polish = text();
                Strings.SetLanguage("en");
                var english = text();

                Assert.False(string.IsNullOrWhiteSpace(polish) || string.IsNullOrWhiteSpace(english), name);
                if (name is not (nameof(Strings.FormProblemsHeading)))
                {
                    Assert.NotEqual(polish, english);
                }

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
    public void The_sentences_for_rows_name_the_row_the_port_and_the_first_row_in_both_languages()
    {
        try
        {
            Strings.SetLanguage("en");
            var repeated = Strings.Input(new InputProblem("port.3.host", InputIssue.HostPortRepeated, "port.1.host", 8080));
            Assert.Contains("8080", repeated);
            Assert.Contains("1 and 3", repeated);
            Strings.SetLanguage("pl");
            Assert.Contains("1 i 3", Strings.Input(new InputProblem("port.3.host", InputIssue.HostPortRepeated, "port.1.host", 8080)));
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }
}
