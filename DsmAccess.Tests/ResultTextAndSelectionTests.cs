using System.Reflection;
using System.Text.Json;
using System.Windows.Forms;
using System.Windows.Forms.Automation;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;
using DsmAccess.Core.Packages;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// Smaller findings on a real NAS (DSM 7.4.1-90080), beside the failures in <see cref="AccountGroupsAndUpdateStatusTests"/>. The account
/// name taken (3107), the silent Administration successes, the selection after a deletion, the "failed" title of a deliberate skip, the HTML
/// of "Co nowego", the second "Źródło" row, an uninstall option shown as its DSM key and the install plan list of about one row.
/// </summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class ResultTextAndSelectionTests
{
    private const string User = "SYNO.Core.User";
    private const string Group = "SYNO.Core.Group";
    private const string Member = "SYNO.Core.Group.Member";

    private static string Accounts(params string[] names) =>
        JsonSerializer.Serialize(new
        {
            success = true,
            data = new { offset = 0, total = names.Length, users = names.Select(n => new { name = n, description = "", email = "", expired = "normal", groups = new[] { "users" } }) },
        });

    // ---------------------------------------------------------------- Administration

    [Theory]
    [InlineData("pl", "Nie utworzono konta „test-u1”: Konto o tej nazwie już istnieje.")]
    [InlineData("en", "already exists")]
    public void An_account_name_that_is_taken_is_named_instead_of_the_bare_code_3107(string language, string expected)
    {
        NavigationRig.InLanguage(language, () =>
        {
            var taken = new DsmException(DsmErrorKind.ApiError, "x") { Code = 3107 };

            var message = Strings.UsersCreateNotCreated("test-u1", AdminText.Reason(taken));

            Assert.Equal(Strings.AdminReasonUserTaken, AdminText.Reason(taken));
            Assert.Contains(expected, message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("3107", message, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void A_change_made_in_an_administration_section_is_announced_as_a_result(string language)
    {
        NoticeRig.Run(language, rig =>
        {
            var (session, nas) = DialogRig.Session(User, Group, Member);
            using var scope = session;
            nas.On(User, "list", Accounts("admin", "anna"));
            nas.On(User, "set", """{"success":true}""");
            using var form = new Form { ShowInTaskbar = false, Size = new System.Drawing.Size(800, 600) };
            using var panel = new UsersPanel(session);
            form.Controls.Add(panel);
            NoticeRig.Live(form);
            DialogRig.Wait(panel.LoadAsync());
            ListSync.Focus(ListOf(panel), "anna");
            Assert.Equal(["admin", "anna"], ListOf(panel).Items.Cast<ListViewItem>().Select(i => i.Name));

            DialogRig.Wait(Private(panel, "ToggleAsync"));
            Assert.Single(nas.For(User, "set"));

            var said = Assert.Single(rig.Raised, r => r.Text == Strings.UsersWasDisabled("anna"));
            Assert.Equal(AutomationNotificationKind.ActionCompleted, said.Kind);
            Assert.Equal(Strings.UsersWasDisabled("anna"), StatusOf(panel).Text); // still in the focusable status box
        });
    }

    [Theory]
    [InlineData("bob", "carl")]  // a row in the middle: the next one
    [InlineData("carl", "bob")]  // the last row: the one before it
    public void After_a_row_is_deleted_the_neighbour_is_selected_not_the_first_row(string deleted, string expected)
    {
        NoticeRig.Run("pl", rig =>
        {
            Assert.NotNull(rig);
            var (session, nas) = DialogRig.Session(User, Group, Member);
            using var scope = session;
            string[] all = ["admin", "anna", "bob", "carl"];
            nas.On(User, "list", Accounts(all), Accounts([.. all.Where(n => n != deleted)]));
            using var form = new Form { ShowInTaskbar = false, Size = new System.Drawing.Size(800, 600) };
            using var panel = new UsersPanel(session);
            form.Controls.Add(panel);
            NoticeRig.Live(form);
            DialogRig.Wait(panel.LoadAsync());
            var list = ListOf(panel);
            ListSync.Focus(list, deleted);
            Assert.Equal(all, list.Items.Cast<ListViewItem>().Select(i => i.Name));

            DialogRig.Wait(panel.LoadAsync()); // the reload after the deletion

            Assert.Equal(all.Where(n => n != deleted), list.Items.Cast<ListViewItem>().Select(i => i.Name));
            Assert.Equal(expected, Assert.Single(list.SelectedItems.Cast<ListViewItem>()).Name);
            Assert.Equal(expected, list.FocusedItem?.Name);
        });
    }

    /// <summary>
    /// The check on the NAS (deleting the last account): the reload left the list without a selection for a moment, the buttons were updated at
    /// once and the focused "Usuń…" button was disabled ("niedostępne"); Windows moved the focus to the list, which put it on its first row
    /// ("admin 1 z 4"), and that row stayed selected. The test cannot hold the keyboard focus (no desktop), so it checks the cause: the delete
    /// button must not be disabled while the reload removes the selected row and selects its neighbour.
    /// </summary>
    [Theory]
    [InlineData("bob", "carl")]
    [InlineData("carl", "bob")]
    public void A_reload_after_a_deletion_never_disables_the_buttons_for_a_moment(string deleted, string expected)
    {
        NoticeRig.Run("pl", rig =>
        {
            Assert.NotNull(rig);
            var (session, nas) = DialogRig.Session(User, Group, Member);
            using var scope = session;
            string[] all = ["admin", "anna", "bob", "carl"];
            nas.On(User, "list", Accounts(all), Accounts([.. all.Where(n => n != deleted)]));
            using var form = new Form { ShowInTaskbar = false, Size = new System.Drawing.Size(800, 600) };
            using var panel = new UsersPanel(session);
            form.Controls.Add(panel);
            NoticeRig.Live(form);
            DialogRig.Wait(panel.LoadAsync());
            var list = ListOf(panel);
            ListSync.Focus(list, deleted);
            var delete = NavigationRig.All(panel).OfType<Button>().Single(b => b.AccessibleName == Strings.UsersDeleteName);
            Assert.True(delete.Enabled);
            var changes = new List<bool>();
            delete.EnabledChanged += (_, _) => changes.Add(delete.Enabled);

            DialogRig.Wait(panel.LoadAsync()); // the reload after the deletion

            Assert.Empty(changes);
            Assert.Equal(expected, Assert.Single(list.SelectedItems.Cast<ListViewItem>()).Name);
        });
    }

    [Fact]
    public void A_reload_keeps_the_selection_the_user_has_and_a_first_load_selects_the_first_row()
    {
        Sta.Run(() =>
        {
            using var form = new Form { ShowInTaskbar = false };
            var list = TableRig.Table();
            form.Controls.Add(list);
            _ = form.Handle;
            GridRow Row(string key) => new(key, [key]);

            ListSync.Apply(list, [Row("a"), Row("b"), Row("c")], reorder: true);
            ListSync.Reselect(list, null);
            Assert.Equal("a", Assert.Single(list.SelectedItems.Cast<ListViewItem>()).Name);

            ListSync.Focus(list, "c");
            ListSync.Apply(list, [Row("a"), Row("b"), Row("c"), Row("d")], reorder: true);
            ListSync.Reselect(list, "c");
            Assert.Equal("c", Assert.Single(list.SelectedItems.Cast<ListViewItem>()).Name);
        });
    }

    private static ListView ListOf(Control panel) => NavigationRig.All(panel).OfType<ListView>().First();

    private static TextBox StatusOf(Control panel) => NavigationRig.All(panel).OfType<TextBox>().First(t => t.AccessibleName == Strings.ToolsStatusName);

    private static Task Private(object target, string method) =>
        (Task)target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, null)!;

    // ---------------------------------------------------------------- upload skipped by choice

    private static OperationSnapshot Upload(params Exception[] skips) => new()
    {
        Id = 1,
        Target = new OperationTarget(OperationKind.Upload, [.. skips.Select((_, i) => $@"C:\Users\Test\f{i}.txt")], "/DSM-Access", []),
        State = OperationState.Failed,
        Reason = OperationReason.None,
        Items = [.. skips.Select((e, i) => new OperationItemResult($"f{i}.txt", OperationItemOutcome.Skipped, e))],
        ItemsReported = true,
        Sent = false,
        CreatedAt = DateTimeOffset.UnixEpoch,
        EndedAt = DateTimeOffset.UnixEpoch,
    };

    [Theory]
    [InlineData("pl", "Wysyłanie – Pominięto", "Niepowodzenie")]
    [InlineData("en", "Upload – Skipped", "Failed")]
    public void An_upload_that_kept_every_existing_file_is_titled_skipped_not_failed(string language, string title, string failed)
    {
        NavigationRig.InLanguage(language, () =>
        {
            var kept = Upload(new UploadSourceException(UploadSkipReason.KeptExisting, @"C:\a"), new UploadSourceException(UploadSkipReason.KeptExisting, @"C:\b"));
            Assert.Equal(title, Strings.OpTitle(kept));
            Assert.Equal(NoticeKind.Result, OperationsUi.KindOf(kept));
            Assert.Contains(language == "pl" ? "pominięto wszystkie" : "every selected item was skipped", Strings.OpOutcome(kept), StringComparison.Ordinal);

            // A skip the user did not choose (a link, a missing file) is still a failure.
            var link = Upload(new UploadSourceException(UploadSkipReason.KeptExisting, @"C:\a"), new UploadSourceException(UploadSkipReason.Link, @"C:\b"));
            Assert.Equal(failed, Strings.OpState(link));
            Assert.Equal(NoticeKind.Failure, OperationsUi.KindOf(link));
        });
    }

    // ---------------------------------------------------------------- Package Center

    [Fact]
    public void The_html_of_a_package_text_becomes_plain_lines()
    {
        const string changelog = "<p><strong>What&#39;s New</strong></p>\n<ol><li>Added a <em>new</em> view.</li><li>Fixed A &amp; B.</li></ol><p>Notes:<br/>Restart&nbsp;needed.</p>";

        Assert.Equal("What's New\r\n- Added a new view.\r\n- Fixed A & B.\r\nNotes:\r\nRestart needed.", PackageText.Readable(changelog));
        Assert.Equal("a < b and c > d", PackageText.Readable("a < b and c > d"));            // not HTML: unchanged
        Assert.Equal("First line\r\nSecond line", PackageText.Readable("First line\n\n  Second line  "));
        Assert.Null(PackageText.Readable("<p> </p><br>"));
        Assert.Null(PackageText.Readable(null));
    }

    [Theory]
    [InlineData("pl", "Źródło: ", "Kategorie: Multimedia, Narzędzia", "Co nowego:\r\nWhat's New\r\n- Faster.")]
    [InlineData("en", "Source: ", "Categories: Multimedia, Narzędzia", "What's new:\r\nWhat's New\r\n- Faster.")]
    public void Catalog_details_name_the_categories_and_show_what_is_new_as_plain_lines(string language, string source, string categories, string changelog)
    {
        NavigationRig.InLanguage(language, () =>
        {
            const string json = """
                {"id":"AudioStation","dname":"Audio Station","version":"7.0.0","link":"https://example.com/p.spk","md5":"0123456789abcdef0123456789abcdef",
                 "size":"2048","source":"syno","type":"0","desc":"<p>Plays music.</p>","changelog":"<p><strong>What's New</strong></p><ul><li>Faster.</li></ul>"}
                """;
            using var doc = JsonDocument.Parse(json);
            var entry = PackageUpdate.Parse(doc.RootElement)!;

            var text = PackageCenterForm.CatalogDetailsText(entry, ["Multimedia", "Narzędzia"], "x");

            var lines = text.Split("\r\n");
            Assert.Single(lines, l => l.StartsWith(source, StringComparison.Ordinal));      // one origin row only
            Assert.Contains(categories, lines);
            Assert.Contains(changelog, text, StringComparison.Ordinal);
            Assert.DoesNotContain("<", text, StringComparison.Ordinal);
        });
    }

    private static string Wizard(string stepTitle, string prompt, params (string Key, string Desc)[] options) =>
        Uri.EscapeDataString(JsonSerializer.Serialize(new[]
        {
            new
            {
                step_title = stepTitle,
                items = new[] { new { type = "multiselect", desc = prompt, subitems = options.Select(o => new { key = o.Key, desc = o.Desc, defaultValue = true }).ToArray() } },
            },
        }));

    [Theory]
    [InlineData("")]                             // no text
    [InlineData("notestation:remove_database")]  // a translation key of DSM, not a sentence
    [InlineData("pkgwizard_remove_additional")]  // the key again
    public void An_uninstall_option_without_a_text_of_its_own_is_named_by_its_step_not_by_its_key(string desc)
    {
        NavigationRig.InLanguage("pl", () =>
        {
            var wizard = PackageUninstallWizard.Decode(Wizard("Usuń bazę danych Note Station", "", ("pkgwizard_remove_additional", desc)))!;

            var option = Assert.Single(Assert.Single(wizard.Fields).Options);
            Assert.Equal("Usuń bazę danych Note Station", option.Label);
            Assert.False(option.LabelIsKey);
            Assert.Equal("pkgwizard_remove_additional", option.Key); // what is sent is unchanged

            using var form = new UninstallWizardForm("Note Station", wizard);
            var check = Assert.Single(NavigationRig.All(form).OfType<CheckBox>());
            Assert.Equal("Usuń bazę danych Note Station", check.Text);
            Assert.Equal(check.Text, check.AccessibleName);
            Assert.True(check.Checked);
        });
    }

    [Theory]
    [InlineData("pl", "Opcja bez opisu, klucz DSM: remove_a")]
    [InlineData("en", "Option without a description, DSM key: remove_a")]
    public void Several_options_without_texts_say_so_and_keep_their_keys_apart(string language, string expected)
    {
        NavigationRig.InLanguage(language, () =>
        {
            var wizard = PackageUninstallWizard.Decode(Wizard("Dane", "Co usunąć?", ("remove_a", ""), ("remove_b", "")))!;
            var options = Assert.Single(wizard.Fields).Options;

            Assert.All(options, o => Assert.True(o.LabelIsKey));
            Assert.Equal(expected, UninstallWizardForm.OptionText(options[0]));
            Assert.NotEqual(UninstallWizardForm.OptionText(options[0]), UninstallWizardForm.OptionText(options[1]));
            Assert.Equal(["remove_a", "remove_b"], options.Select(o => o.Key));
        });
    }

    [Fact]
    public void An_install_plan_of_two_long_steps_shows_both_rows_above_the_horizontal_scroll_bar()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            // The measured plan: PHP 8.2 first, then Note Station; both lines are wider than the list.
            string[] steps =
            [
                "PHP 8.2 8.2.35-0171: pakiet wymagany, zostanie zainstalowany; kanał stabilny; źródło: Synology (global.download.synology.com); rozmiar 26,4 MB (DSM nie podał wersji; jedyny wpis w katalogu); kontrola podpisu kodu przez DSM: żądana",
                "Note Station 2.6.10-3938: zostanie zainstalowany; kanał stabilny; źródło: Synology (global.download.synology.com); rozmiar 48,9 MB; kontrola podpisu kodu przez DSM: żądana",
            ];
            using var dialog = ConfirmDialog.Create(new ConfirmSpec("Instalacja", "Zainstalować Note Station?", ["&Zainstaluj"], false, Strings.PkgPlanLabel, Strings.PkgPlanName, steps));
            _ = dialog.Handle;

            dialog.FitToContent(new System.Drawing.Rectangle(0, 0, 1920, 1040));
            dialog.PerformLayout();

            var list = dialog.ListControl!;
            Assert.True(list.GetItemRect(1).Bottom <= list.ClientSize.Height, $"last row ends at {list.GetItemRect(1).Bottom}, the list shows {list.ClientSize.Height}");
        });
    }
}
