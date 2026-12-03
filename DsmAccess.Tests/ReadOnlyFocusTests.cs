using System.Reflection;
using System.Windows.Forms;
using System.Windows.Forms.Automation;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Session;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// The first focus of a read-only box does not select its text (NVDA read the text a second time as the selection), File
/// Station starts on its list, and the DSM update panel announces the outcome of a check. Forms are created with their handles but never shown,
/// so the focus itself is not moved here: <c>OnGotFocus</c> is called the way WinForms calls it. What NVDA says was checked by listening.
/// </summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class ReadOnlyFocusTests
{
    private static readonly MethodInfo GotFocus = typeof(Control).GetMethod("OnGotFocus", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static void Focus(Control control) => GotFocus.Invoke(control, [EventArgs.Empty]);

    [Fact]
    public void A_read_only_box_keeps_its_caret_on_focus_where_a_plain_text_box_selects_all_of_it()
    {
        Sta.Run(() =>
        {
            using var form = new Form();
            var plain = new TextBox { ReadOnly = true };
            var box = new ReadOnlyTextBox();
            form.Controls.AddRange([plain, box]);
            NavigationRig.Created(form);
            NavigationRig.Created(plain);
            NavigationRig.Created(box);
            plain.Text = "Adres używa HTTP bez szyfrowania.";
            box.Text = "Adres używa HTTP bez szyfrowania.";

            Focus(plain);
            Focus(box);

            Assert.Equal(plain.TextLength, plain.SelectionLength); // what WinForms does by itself: NVDA said "zaznaczone" and the text again
            Assert.Equal((0, 0), (box.SelectionStart, box.SelectionLength));
            Assert.True(box is { ReadOnly: true, TabStop: true });

            // A new text (a status that changed) and a caret the user left inside it: the next focus still selects nothing and keeps the caret.
            box.Text = "Pakiety: 3, aktualizacje: 1.";
            box.Select(9, 0);
            Focus(box);
            Assert.Equal((9, 0), (box.SelectionStart, box.SelectionLength));

            // A selection the user made is kept as it is.
            box.Select(2, 5);
            Focus(box);
            Assert.Equal((2, 5), (box.SelectionStart, box.SelectionLength));
        });
    }

    [Fact]
    public void An_editable_box_of_that_type_still_selects_its_text_on_the_first_focus()
    {
        Sta.Run(() =>
        {
            using var form = new Form();
            var box = new ReadOnlyTextBox { ReadOnly = false };
            form.Controls.Add(box);
            NavigationRig.Created(form);
            NavigationRig.Created(box);
            box.Text = "Kopia";

            Focus(box);

            Assert.Equal(box.TextLength, box.SelectionLength); // typing replaces the text, as in any other input field
        });
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void The_read_only_boxes_of_the_dialogs_that_open_on_them_do_not_select_on_focus(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            using var http = NavigationRig.Created(new InsecureHttpPromptForm(new DsmEndpoint(false, "nas.invalid", 5000), rememberRequested: true));
            using var info = NavigationRig.Created(new InfoForm(Strings.ShortcutsTitle, Strings.ShortcutsLabel, Strings.ShortcutsText));
            using var question = NavigationRig.Created(ConfirmDialog.CreateYesNo("Pytanie", "Treść pytania.", defaultNo: false));
            foreach (Form form in new Form[] { http, info, question })
            {
                var boxes = NavigationRig.All(form).OfType<TextBox>().Where(b => b.ReadOnly).ToList();
                Assert.NotEmpty(boxes);
                Assert.All(boxes, b => Assert.IsType<ReadOnlyTextBox>(b));
                Assert.IsType<ReadOnlyTextBox>(form.ActiveControl); // the first focus is on such a box
            }

            Assert.IsType<ReadOnlyTextBox>(DialogUi.ReadOnlyText("Stan", false));
        });
    }

    [Fact]
    public void File_station_starts_on_its_list_not_on_the_path_box()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session();
            using var files = NavigationRig.Created(new FileStationForm(session));
            var list = files.Controls.OfType<TableLayoutPanel>().SelectMany(NavigationRig.All).OfType<ListView>().Single();
            var path = NavigationRig.All(files).OfType<TextBox>().Single(b => b.AccessibleName == Strings.FsPathName);

            Assert.Same(list, files.ActiveControl);
            Assert.IsType<ReadOnlyTextBox>(path);
        });
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void The_outcome_of_an_online_update_check_is_announced_as_a_result(string language)
    {
        NoticeRig.Run(language, rig =>
        {
            using var nas = new UpgradeRig();
            var session = new AppSession(new CredentialStore(new InMemorySecretStore()), nas.Transport, new DsmAuthenticationService(nas.Transport),
                NasConnectionTarget.Direct(nas.Transport.Endpoint), "tester", false);
            using var panel = NoticeRig.Live(new UpdatePanel(session));

            panel.ApplyOnlineCheck(new OnlineUpdate(true, "DSM 7.4.1-90080 Update 2", null), null);
            panel.ApplyOnlineCheck(new OnlineUpdate(false, null, null), null);
            Assert.Equal(Strings.UpdOnlineNone, panel.ShownStatus); // the box keeps what was said
            panel.ApplyOnlineCheck(null, null); // a failed check: its error message is the announcement

            Assert.Equal([Strings.UpdOnlineAvailable("DSM 7.4.1-90080 Update 2"), Strings.UpdOnlineNone], rig.Texts);
            Assert.All(rig.Raised, r => Assert.Equal(AutomationNotificationKind.ActionCompleted, r.Kind));
            Assert.Empty(rig.FocusRequests);
        });
    }
}
