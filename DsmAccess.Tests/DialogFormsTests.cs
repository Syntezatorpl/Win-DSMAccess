using System.Windows.Forms;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Common;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Session;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>A session whose transport is the given fake NAS, so a panel's dialog can be driven against answers the test chooses.</summary>
internal static class DialogRig
{
    public static (AppSession Session, FakeNas Nas) Session(params string[] apis)
    {
        var (nas, transport) = AdminWriteFixture.Setup(apis);
        var session = new AppSession(new CredentialStore(new InMemorySecretStore()), transport, new DsmAuthenticationService(transport),
            NasConnectionTarget.Direct(AdminWriteFixture.Endpoint), "admin", false);
        return (session, nas);
    }

    public static RecordingPrompts Prompts(FieldsDialog dialog)
    {
        var prompts = new RecordingPrompts();
        dialog.Prompts = prompts;
        _ = dialog.Handle;
        return prompts;
    }

    public static T Wait<T>(Task<T> task)
    {
        Assert.True(task.IsCompleted, "the task did not finish synchronously");
        return task.GetAwaiter().GetResult();
    }

    public static void Wait(Task task)
    {
        Assert.True(task.IsCompleted, "the task did not finish synchronously");
        task.GetAwaiter().GetResult();
    }

    /// <summary>The letters after an ampersand of every control that has one, in both the label of an input and the buttons.</summary>
    public static List<char> Mnemonics(Control root) =>
        NavigationRig.All(root).Where(c => c is Button or CheckBox or Label { UseMnemonic: true }).Select(c => c.Text)
            .Select(text => text.IndexOf('&') is var at && at >= 0 && at + 1 < text.Length ? char.ToUpperInvariant(text[at + 1]) : (char?)null)
            .OfType<char>().ToList();
}

/// <summary>
/// The forms that call <see cref="FieldsDialog"/> keep the typed draft when the request fails. Each test drives
/// the dialog a panel builds against a fake NAS: a refusal, a lost answer, then a correction in the same window. Nothing is shown on the desktop.
/// </summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class RetainedDraftTests
{
    private static void InLanguage(string code, Action work) => NavigationRig.InLanguage(code, work);

    [Fact]
    public void A_refused_group_keeps_its_form_and_a_second_try_with_another_name_closes_it()
    {
        InLanguage("en", () =>
        {
            var (session, nas) = DialogRig.Session("SYNO.Core.Group");
            using var scope = session;
            var attempt = 0;
            nas.OnFunc("SYNO.Core.Group", "create", r => ++attempt == 1 ? AdminWriteFixture.Fail("code") : AdminWriteFixture.Ok);
            using var panel = new GroupsPanel(session);
            using var dialog = panel.CreateDialog();
            var prompts = DialogRig.Prompts(dialog);
            dialog.SetText("name", "staff");
            dialog.SetText("description", "The staff group");

            Assert.False(DialogRig.Wait(dialog.AcceptAsync()));

            Assert.NotEqual(DialogResult.OK, dialog.DialogResult);
            Assert.StartsWith("Could not complete the operation:", Assert.Single(prompts.Warnings).Message);
            Assert.True(prompts.Warnings[0].Error);
            Assert.Same(dialog.ControlFor("name"), dialog.ActiveControl);
            Assert.Equal(("staff", "The staff group"), (dialog.GetText("name"), dialog.GetText("description")));

            dialog.SetText("name", "staff2");
            Assert.True(DialogRig.Wait(dialog.AcceptAsync()));

            Assert.Equal(DialogResult.OK, dialog.DialogResult);
            var sent = nas.For("SYNO.Core.Group", "create").ToList();
            Assert.Equal(["\"staff\"", "\"staff2\""], sent.Select(s => s.Params["name"]));
            Assert.Equal("\"The staff group\"", sent[1].Params["description"]);                 // the description was not retyped
        });
    }

    [Fact]
    public void A_blank_group_name_is_stopped_before_a_request_and_a_lost_answer_is_not_repeated_or_called_a_refusal()
    {
        InLanguage("pl", () =>
        {
            var (session, nas) = DialogRig.Session("SYNO.Core.Group");
            using var scope = session;
            nas.OnFunc("SYNO.Core.Group", "create", r => AdminWriteFixture.Fail("lost"));
            using var panel = new GroupsPanel(session);
            using var dialog = panel.CreateDialog();
            var prompts = DialogRig.Prompts(dialog);

            Assert.False(DialogRig.Wait(dialog.AcceptAsync()));
            Assert.Equal(Strings.GroupsNeedName, Assert.Single(prompts.Warnings).Message);
            Assert.Empty(nas.For("SYNO.Core.Group", "create"));

            dialog.SetText("name", "staff");
            Assert.False(DialogRig.Wait(dialog.AcceptAsync()));

            Assert.Single(nas.For("SYNO.Core.Group", "create"));                              // sent once, never replayed
            var message = prompts.Warnings[1].Message;
            Assert.Contains("Nie wiadomo, czy NAS zapisał zmianę", message);
            Assert.False(prompts.Warnings[1].Error);
            Assert.Equal("staff", dialog.GetText("name"));
            Assert.Same(dialog.ControlFor("name"), dialog.ActiveControl);
        });
    }

    [Fact]
    public void A_weak_password_keeps_the_edit_form_with_the_exact_typed_password_and_puts_the_focus_on_it()
    {
        InLanguage("en", () =>
        {
            var (session, nas) = DialogRig.Session("SYNO.Core.User");
            using var scope = session;
            var attempt = 0;
            nas.OnFunc("SYNO.Core.User", "set", r => ++attempt == 1 ? FakeNas.Json("""{"success":false,"error":{"code":3121}}""") : AdminWriteFixture.Ok);
            using var panel = new UsersPanel(session);
            var user = new DsmUser("martine", "Old", "old@x.y", null, [], false);
            UserEdit? sent = null;
            using var dialog = panel.EditDialog(user, edit => sent = edit);
            var prompts = DialogRig.Prompts(dialog);
            dialog.SetText("email", "new@x.y");
            dialog.SetText("password", "  P4ss  ");
            dialog.SetText("confirm", "  P4ss  ");

            Assert.False(DialogRig.Wait(dialog.AcceptAsync()));

            Assert.Null(sent);
            Assert.Same(dialog.ControlFor("password"), dialog.ActiveControl);
            Assert.Equal(("new@x.y", "  P4ss  ", "  P4ss  "), (dialog.GetText("email"), dialog.GetText("password"), dialog.GetText("confirm")));
            Assert.True(dialog.IsPasswordMasked("password") && dialog.IsPasswordMasked("confirm"));
            Assert.DoesNotContain("P4ss", prompts.Warnings.Single().Message);
            Assert.DoesNotContain("P4ss", dialog.Summary.Text);

            dialog.SetText("password", "  Better-P4ss  ");
            dialog.SetText("confirm", "  Better-P4ss  ");
            Assert.True(DialogRig.Wait(dialog.AcceptAsync()));

            Assert.Equal("  Better-P4ss  ", sent!.Password);                                   // not trimmed
            Assert.Equal("new@x.y", sent.Email);
            Assert.Null(sent.Description);                                                    // unchanged fields are not sent
            Assert.Equal("\"  Better-P4ss  \"", nas.For("SYNO.Core.User", "set").Last().Params["password"]);
        });
    }

    [Fact]
    public void A_password_that_differs_from_its_confirmation_is_stopped_locally_and_nothing_is_sent_when_nothing_changed()
    {
        InLanguage("pl", () =>
        {
            var (session, nas) = DialogRig.Session("SYNO.Core.User");
            using var scope = session;
            nas.On("SYNO.Core.User", "set", """{"success":true}""");
            using var panel = new UsersPanel(session);
            var user = new DsmUser("martine", "Old", "old@x.y", null, [], false);
            var calls = 0;
            using var dialog = panel.EditDialog(user, _ => calls++);
            var prompts = DialogRig.Prompts(dialog);

            dialog.SetText("password", "abc");
            dialog.SetText("confirm", "abd");
            Assert.False(DialogRig.Wait(dialog.AcceptAsync()));
            Assert.Equal(Strings.UsersPasswordMismatch, prompts.Warnings.Single().Message);
            Assert.Same(dialog.ControlFor("confirm"), dialog.ActiveControl);
            Assert.Empty(nas.For("SYNO.Core.User", "set"));

            dialog.SetText("password", string.Empty);
            dialog.SetText("confirm", string.Empty);
            Assert.True(DialogRig.Wait(dialog.AcceptAsync()));                                // nothing to change: the form closes, nothing is sent
            Assert.Equal(0, calls);
            Assert.Empty(nas.For("SYNO.Core.User", "set"));
        });
    }

    [Fact]
    public void An_address_that_is_not_a_full_ip_address_is_stopped_before_a_request_and_a_refusal_keeps_the_days()
    {
        InLanguage("en", () =>
        {
            var (session, nas) = DialogRig.Session("SYNO.Core.Security.AutoBlock.Rules");
            using var scope = session;
            nas.OnFunc("SYNO.Core.Security.AutoBlock.Rules", "add", r => AdminWriteFixture.Fail("code"));
            using var panel = new BlockListPanel(session);
            using var dialog = panel.AddDialog();
            var prompts = DialogRig.Prompts(dialog);
            ((NumericUpDown)dialog.ControlFor("days")).Value = 30;

            foreach (var typed in new[] { "1", "10.1", "10.0.0.256", "abc", "" })
            {
                dialog.SetText("ip", typed);
                Assert.False(DialogRig.Wait(dialog.AcceptAsync()), typed);                    // "1" is not 0.0.0.1
            }

            Assert.Empty(nas.For("SYNO.Core.Security.AutoBlock.Rules", "add"));
            dialog.SetText("ip", "10.0.0.7");
            Assert.False(DialogRig.Wait(dialog.AcceptAsync()));                               // the NAS refuses

            Assert.Single(nas.For("SYNO.Core.Security.AutoBlock.Rules", "add"));
            Assert.Equal(30, (int)dialog.Values["days"]);
            Assert.Equal("10.0.0.7", dialog.GetText("ip"));
            Assert.Same(dialog.ControlFor("ip"), dialog.ActiveControl);
            Assert.True(prompts.Warnings[^1].Error);
        });
    }

    [Fact]
    public void A_network_with_an_address_outside_its_subnet_is_stopped_locally_and_a_refusal_by_dsm_keeps_every_value()
    {
        InLanguage("en", () =>
        {
            var (session, nas) = DialogRig.Session("SYNO.Docker.Network");
            using var scope = session;
            var attempt = 0;
            nas.OnFunc("SYNO.Docker.Network", "create", r => ++attempt == 1 ? FakeNas.Json("""{"success":false,"error":{"code":1805}}""") : AdminWriteFixture.Ok);
            using var panel = new NetworksPanel(session);
            using var dialog = panel.CreateDialog();
            var prompts = DialogRig.Prompts(dialog);
            dialog.SetText("name", "app");
            ((ComboBox)dialog.ControlFor("mode")).SelectedIndex = 1;
            dialog.SetText("subnet", "172.31.0.0/16");
            dialog.SetText("range", "172.31.0.0/17");
            dialog.SetText("gateway", "10.0.0.1");
            ((CheckBox)dialog.ControlFor("ipv6")).Checked = true;

            Assert.False(DialogRig.Wait(dialog.AcceptAsync()));

            Assert.Equal(Strings.Input(new InputProblem("gateway", InputIssue.GatewayOutsideSubnet)), prompts.Warnings.Single().Message);
            Assert.Same(dialog.ControlFor("gateway"), dialog.ActiveControl);
            Assert.Empty(nas.For("SYNO.Docker.Network", "create"));
            Assert.Contains(Strings.Input(new InputProblem("gateway", InputIssue.GatewayOutsideSubnet)), dialog.ControlFor("subnet").AccessibleDescription);   // the related field says so too

            dialog.SetText("gateway", "172.31.0.1");
            Assert.False(DialogRig.Wait(dialog.AcceptAsync()));                               // locally fine; DSM answers 1805 (the gateway is in use)

            Assert.Same(dialog.ControlFor("gateway"), dialog.ActiveControl);
            Assert.Contains(Strings.CtNetworkGatewayUsed, prompts.Warnings[^1].Message);
            Assert.Equal(("app", "172.31.0.0/16", "172.31.0.0/17", "172.31.0.1"), (dialog.GetText("name"), dialog.GetText("subnet"), dialog.GetText("range"), dialog.GetText("gateway")));
            Assert.True((bool)dialog.Values["ipv6"]);

            dialog.SetText("gateway", "172.31.0.2");
            Assert.True(DialogRig.Wait(dialog.AcceptAsync()));
            Assert.Equal(2, nas.For("SYNO.Docker.Network", "create").Count());
        });
    }

    [Fact]
    public void Every_dialog_a_panel_builds_has_unique_keyboard_shortcuts_in_both_languages()
    {
        var collisions = new List<string>();
        foreach (var language in new[] { "pl", "en" })
        {
            InLanguage(language, () =>
            {
                var (session, _) = DialogRig.Session("SYNO.Core.Group", "SYNO.Core.User", "SYNO.Core.Security.AutoBlock.Rules", "SYNO.Docker.Network");
                using var scope = session;
                using var groups = new GroupsPanel(session);
                using var users = new UsersPanel(session);
                using var block = new BlockListPanel(session);
                using var networks = new NetworksPanel(session);
                using var account = new NewAccountDialog(
                    [new DsmGroup("administrators", null, []), new DsmGroup("staff", null, [])], PasswordPolicyReading.Available(new PasswordPolicy(null, false, false, false, false, false)), null);
                var dialogs = new List<(string Name, FieldsDialog Dialog)>
                {
                    ("new account", account.Form),
                    ("new group", groups.CreateDialog()),
                    ("edit user", users.EditDialog(new DsmUser("martine", null, null, null, [], false), _ => { })),
                    ("block", block.AddDialog()),
                    ("network", networks.CreateDialog()),
                };
                try
                {
                    foreach (var (name, dialog) in dialogs)
                    {
                        var letters = DialogRig.Mnemonics(dialog);
                        var repeated = letters.GroupBy(l => l).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
                        if (repeated.Count > 0)
                        {
                            collisions.Add($"{language} {name}: {string.Join(",", repeated)} in {string.Join(" | ", NavigationRig.All(dialog).Where(c => c is Button or CheckBox or Label { UseMnemonic: true } && c.Text.Contains('&')).Select(c => c.Text))}");
                        }
                    }
                }
                finally
                {
                    dialogs.ForEach(d => d.Dialog.Dispose());
                }
            });
        }

        Assert.True(collisions.Count == 0, string.Join(Environment.NewLine, collisions));
    }
}

/// <summary>The forms that have their own layout name the faulty control, keep what was typed and ask before a changed form is closed.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class CustomFormValidationTests
{
    private static void InLanguage(string code, Action work) => NavigationRig.InLanguage(code, work);

    private static ContainerCreateForm OpenCreate(AppSession session, RecordingPrompts prompts)
    {
        var form = new ContainerCreateForm(session) { Prompts = prompts };
        _ = form.Handle;
        return form;
    }

    // ------------------------------------------------------------ new container

    [Fact]
    public void The_new_container_form_names_the_missing_name_and_image_instead_of_leaving_the_button_dead()
    {
        InLanguage("pl", () =>
        {
            var (session, _) = DialogRig.Session("SYNO.Docker.Container");
            using var scope = session;
            var prompts = new RecordingPrompts();
            using var form = OpenCreate(session, prompts);

            Assert.True(form.CreateButton.Enabled);                                           // not disabled without a reason
            Assert.False(form.Check());

            Assert.Equal([Strings.CtCreateNeedName, Strings.CtCreateNeedImage], form.Problems().Select(p => p.Message));
            Assert.Same(form.NameBox, form.ActiveControl);
            Assert.Contains(Strings.CtCreateNeedImage, prompts.Warnings.Single().Message);
            Assert.Equal(prompts.Warnings.Single().Message, form.Summary.Text);
            Assert.True(form.Summary.ReadOnly && form.Summary.TabStop);
        });
    }

    [Fact]
    public void Port_folder_and_variable_rows_are_checked_with_their_numbers_and_the_focus_goes_to_the_first_faulty_row_control()
    {
        InLanguage("en", () =>
        {
            var (session, _) = DialogRig.Session("SYNO.Docker.Container");
            using var scope = session;
            var prompts = new RecordingPrompts();
            using var form = OpenCreate(session, prompts);
            form.NameBox.Text = "web";
            form.ImageBox.Items.Add("nginx:latest");
            form.ImageBox.SelectedIndex = 1;
            form.AddPort();
            form.AddPort();
            form.AddFolder();
            form.AddVariable();
            form.AddVariable();
            var (c1, h1, _) = form.PortRowAt(0);
            var (c2, h2, _) = form.PortRowAt(1);
            c1.Value = 80;
            h1.Value = 8080;
            c2.Value = 81;
            h2.Value = 8080;
            var (folder, mount) = form.FolderRowAt(0);
            folder.Text = "/docker/data";
            mount.Text = "data";
            var (k1, v1) = form.VariableRowAt(0);
            k1.Text = "TZ";
            v1.Text = "  UTC  ";
            var (k2, v2) = form.VariableRowAt(1);
            k2.Text = string.Empty;
            v2.Text = "orphan";

            Assert.False(form.Check());

            Assert.Equal(["port.2.host", "folder.1.mount", "env.2.key"], form.Problems().Select(p => p.Key));
            Assert.Same(h2, form.ActiveControl);                                              // the first faulty control, not the name
            var text = prompts.Warnings.Single().Message;
            Assert.StartsWith(Strings.FormProblemsHeading(3), text);
            Assert.Contains("1 and 2", text);                                                // the two mappings of 8080 are named
            Assert.Contains("folder row 1", text);
            Assert.Contains("environment variable 2", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("orphan", text);                                            // a value is never repeated in a message
            Assert.Equal(("web", "  UTC  ", "orphan", "data"), (form.NameBox.Text, v1.Text, v2.Text, mount.Text));   // nothing was changed or trimmed

            h2.Value = 8081;
            mount.Text = "/data";
            k2.Text = "ORPHAN";
            Assert.True(form.Check());
            Assert.False(OwnVisible(form.Summary));
        });
    }

    private static bool OwnVisible(Control control) => FieldDialogValidationTests.OwnVisible(control);

    [Fact]
    public void A_changed_new_container_form_asks_before_it_is_closed_and_an_untouched_one_does_not()
    {
        InLanguage("pl", () =>
        {
            var (session, _) = DialogRig.Session("SYNO.Docker.Container");
            using var scope = session;
            var prompts = new RecordingPrompts();
            using var form = OpenCreate(session, prompts);

            Assert.False(FieldDialogValidationTests.Closing(form));
            Assert.Empty(prompts.Questions);

            form.NameBox.Text = "web";
            Assert.True(FieldDialogValidationTests.Closing(form));
            Assert.Equal([Strings.DiscardQuestion], prompts.Questions);

            prompts.Discard = true;
            Assert.False(FieldDialogValidationTests.Closing(form));
        });
    }

    // ------------------------------------------------------------ name prompt

    [Theory]
    [InlineData("", InputIssue.NameMissing)]
    [InlineData("   ", InputIssue.NameMissing)]
    [InlineData("a/b", InputIssue.NameHasSeparator)]
    [InlineData("..", InputIssue.NameIsDotEntry)]
    [InlineData("a\tb", InputIssue.NameHasControlCharacter)]
    public void The_name_prompt_explains_a_faulty_name_keeps_it_and_returns_the_focus_to_it(string typed, InputIssue issue)
    {
        InLanguage("en", () => Sta.Run(() =>
        {
            using var prompt = new TextPromptForm("New folder", "&Name:", "Name", typed) { Prompts = new RecordingPrompts() };
            _ = prompt.Handle;

            prompt.Accept();

            var prompts = (RecordingPrompts)prompt.Prompts;
            Assert.Equal(Strings.Input(new InputProblem("name", issue)), Assert.Single(prompts.Warnings).Message);
            Assert.Equal(prompts.Warnings[0].Message, prompt.Summary.Text);
            Assert.NotEqual(DialogResult.OK, prompt.DialogResult);
            Assert.Same(prompt.Input, prompt.ActiveControl);
            Assert.Equal(typed, prompt.Input.Text);                                           // the typed text is untouched
        }));
    }

    [Fact]
    public void The_name_prompt_accepts_a_good_name_with_spaces_inside_and_trims_only_the_ends()
    {
        InLanguage("en", () => Sta.Run(() =>
        {
            using var prompt = new TextPromptForm("Rename", "&Name:", "Name", "  Holiday photos 2026  ") { Prompts = new RecordingPrompts() };
            _ = prompt.Handle;

            prompt.Accept();

            Assert.Equal(DialogResult.OK, prompt.DialogResult);
            Assert.Equal("Holiday photos 2026", prompt.Value);
            Assert.Empty(((RecordingPrompts)prompt.Prompts).Warnings);
        }));
    }

    // ------------------------------------------------------------ sharing link

    [Fact]
    public void An_expiry_that_is_no_longer_in_the_future_is_reported_on_the_date_control_and_nothing_is_sent()
    {
        InLanguage("pl", () => Sta.Run(() =>
        {
            var (nas, transport) = AdminWriteFixture.Setup();
            nas.Apis["SYNO.FileStation.Sharing"] = new FakeApi("entry.cgi", 1, 3);
            nas.On("SYNO.FileStation.Sharing", "create", """{"success":true,"data":{"links":[{"id":"L1","url":"https://gofile.me/x","path":"/a"}]}}""");
            using var scope = transport;
            var day = new DateTime(2026, 11, 21);
            using var form = new ShareCreateForm(new FileStationService(transport), new FileStationItem("a.txt", "/a", false, 1, null), () => day) { Prompts = new RecordingPrompts() };
            _ = form.Handle;
            form.ExpireCheck.Checked = true;
            Assert.Equal(day.AddDays(7), form.ExpirePicker.Value.Date);
            Assert.Equal(Strings.ShareExpireHint, form.ExpirePicker.AccessibleDescription);    // says what is not known about the hour and the zone
            Assert.Contains("godzinę wygaśnięcia ustala NAS", Strings.ShareExpireHint);

            Assert.Empty(form.Problems());
            day = day.AddDays(10);                                                            // the window stayed open past the chosen day

            var problem = Assert.Single(form.Problems());
            Assert.Equal(("expire", Strings.Input(new InputProblem("expire", InputIssue.ExpiryNotInFuture))), (problem.Key, problem.Message));
            DialogRig.Wait(form.CreateAsync());

            Assert.Empty(nas.For("SYNO.FileStation.Sharing", "create"));
            Assert.Equal(problem.Message, ((RecordingPrompts)form.Prompts).Warnings.Single().Message);
            Assert.Equal(problem.Message, form.Status.Text);
            Assert.Same(form.ExpirePicker, form.ActiveControl);
        }));
    }

    // ------------------------------------------------------------ USB Copy task editor

    [Fact]
    public void The_usb_task_editor_names_every_missing_field_and_asks_before_a_changed_editor_is_closed()
    {
        InLanguage("en", () => Sta.Run(() =>
        {
            var (session, _) = DialogRig.Session("SYNO.USBCopy");
            using var scope = session;
            using var form = new UsbCopyTaskEditorForm(session, [], null) { Prompts = new RecordingPrompts() };
            _ = form.Handle;
            var prompts = (RecordingPrompts)form.Prompts;

            form.TryAccept();

            Assert.Null(form.Creation);
            Assert.Equal(DialogResult.None, form.DialogResult);
            var text = Assert.Single(prompts.Warnings).Message;
            Assert.StartsWith(Strings.FormProblemsHeading(3), text);
            Assert.Contains(Strings.UsNeedName, text);
            Assert.Contains(Strings.UsNeedFolders, text);
            Assert.Equal(text, form.Summary.Text);
            Assert.Same(form.ControlOf("name"), form.ActiveControl);

            Assert.False(FieldDialogValidationTests.Closing(form));                          // nothing was changed: no question
            var name = (TextBox)form.ControlOf("name")!;
            name.Text = "Photos";
            Assert.True(FieldDialogValidationTests.Closing(form));
            Assert.Equal([Strings.DiscardQuestion], prompts.Questions);
        }));
    }
}
