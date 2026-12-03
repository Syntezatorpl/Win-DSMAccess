using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Windows.Forms;
using DsmAccess.Core.Networking;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// Access keys, texts in the interface language (questions, DSM errors, dates) and list announcements, as NVDA 2026.3 showed them. Forms
/// get handles but are never shown and no key is sent; what NVDA speaks was checked by hand.
/// </summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class AccessKeyLanguageAndListTests
{
    // ------------------------------------------------------------ access keys

    [Fact]
    public void Only_ASCII_letters_and_digits_become_access_keys_and_an_ampersand_before_a_space_is_text()
    {
        Assert.Equal("&Pokaż hasło", AccessKeys.Claim("Poka&ż hasło", []));            // ż needs AltGr: not pressable with Alt
        Assert.Equal("&Wybrany plik .pat:", AccessKeys.Claim("Wybrany plik &.pat:", [])); // a full stop is no key
        Assert.Equal("Wznów o&dświeżanie", AccessKeys.Claim("&Wznów odświeżanie", ['W', 'O', 'Z', 'N'])); // ó and ś are skipped
        Assert.Equal("Data & settings", AccessKeys.Claim("Data & settings", []));
        Assert.Equal("&Zaloguj", AccessKeys.Claim("&Zaloguj", []));
        Assert.True(AccessKeys.IsKey('7'));
        Assert.False(AccessKeys.IsKey('ó'));
        Assert.False(AccessKeys.IsKey('.'));
    }

    private static List<(char Key, string Text)> AccessKeyList(Control root) =>
        NavigationRig.All(root).Where(c => c is Label { UseMnemonic: true } or ButtonBase { UseMnemonic: true })
            .Select(c => (Key: Mnemonics.Of(c.Text), c.Text)).Where(k => k.Key is not null).Select(k => (k.Key!.Value, k.Text)).ToList();

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner)!;

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void The_container_form_keeps_the_keys_of_Create_and_Cancel_and_gives_the_same_keys_on_every_pass(string language) => NavigationRig.InLanguage(language, () =>
    {
        using var session = NavigationRig.Session();
        using var form = new ContainerCreateForm(session);
        _ = form.Handle;
        var create = Field<Button>(form, "_create");
        var cancel = Field<Button>(form, "_cancel");
        var before = (Create: Mnemonics.Of(create.Text), Cancel: Mnemonics.Of(cancel.Text));
        Assert.NotNull(before.Create);
        Assert.NotNull(before.Cancel);

        foreach (var add in new[] { "AddPort", "AddPort", "AddFolder", "AddFolder", "AddVariable", "AddVariable", "AddVariable" })
        {
            typeof(ContainerCreateForm).GetMethod(add, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, null);
        }

        // Before the fix the rows, which come first in tab order, took "Utwórz"'s T and then left it without a key.
        Assert.Equal(before, (Mnemonics.Of(create.Text), Mnemonics.Of(cancel.Text)));
        var keys = AccessKeyList(form);
        Assert.True(keys.Count > 15, "the rows were not added: the test does not look at what it should");
        Assert.Empty(NavigationRig.Duplicates(keys));
        Assert.All(keys, k => Assert.True(AccessKeys.IsKey(k.Key), $"\"{k.Text}\" has a key that cannot be pressed with Alt"));

        var texts = NavigationRig.All(form).Select(c => c.Text).ToList();
        AccessKeys.Resolve(form);
        Assert.Equal(texts, NavigationRig.All(form).Select(c => c.Text).ToList()); // a further pass changes nothing
    });

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void The_Download_Station_delete_question_has_one_key_per_control(string language) => NavigationRig.InLanguage(language, () =>
    {
        using var dialog = ConfirmDialog.Create(new ConfirmSpec(Strings.DsDeleteTitle, Strings.DsDeleteMessage(1), [Strings.DsDeleteAction, Strings.DsDeleteForceAction], CancelIsDefault: true));
        _ = dialog.Handle;
        var keys = AccessKeyList(dialog);
        Assert.True(keys.Count >= 4, "message label and three buttons expected");
        Assert.Empty(NavigationRig.Duplicates(keys)); // was Alt+U twice (pl), Alt+C twice (en)
    });

    // ------------------------------------------------------------ Yes/No questions in the interface language

    [Theory]
    [InlineData("pl", "&Tak", "&Nie")]
    [InlineData("en", "&Yes", "&No")]
    public void Yes_no_questions_have_buttons_in_the_interface_language_and_No_is_the_default_unless_asked_otherwise(string language, string yes, string no) => NavigationRig.InLanguage(language, () =>
    {
        using var question = ConfirmDialog.CreateYesNo("Tytuł", "Odrzucić zmiany?", defaultNo: true);
        var buttons = question.ButtonRowPanel.Controls.OfType<Button>().ToList();
        Assert.Equal([yes, no], buttons.Select(b => b.Text).ToArray());
        Assert.Same(buttons[1], question.AcceptButton);
        Assert.Same(buttons[1], question.CancelButton);
        Assert.Equal("Odrzucić zmiany?", question.MessageText.Text);

        using var yesFirst = ConfirmDialog.CreateYesNo("Tytuł", "Kontynuować?", defaultNo: false);
        var yesButtons = yesFirst.ButtonRowPanel.Controls.OfType<Button>().ToList();
        Assert.Same(yesButtons[0], yesFirst.AcceptButton);
        Assert.Same(yesButtons[1], yesFirst.CancelButton);
    });

    // ------------------------------------------------------------ DSM errors in the interface language

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void A_DSM_error_never_shows_the_English_diagnostic_of_the_core(string language) => NavigationRig.InLanguage(language, () =>
    {
        DsmException[] errors =
        [
            new(DsmErrorKind.ApiError, "NAS error (code 408).") { Code = 408 },
            new(DsmErrorKind.ItemOperationFailed, "Operation failed (code 1000, item code 408).") { Code = 1000, ItemCode = 408 },
            new(DsmErrorKind.InvalidResponse, "No item information returned."),
            new(DsmErrorKind.InvalidResponse, "HTTP 500."),
            new(DsmErrorKind.InvalidEndpoint, "The terminal host is not an approved route of this connection."),
        ];
        foreach (var error in errors)
        {
            var text = Strings.DsmError(error);
            Assert.DoesNotContain(error.Message, text, StringComparison.Ordinal);
            if (language == "pl")
            {
                Assert.DoesNotContain("error", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("returned", text, StringComparison.OrdinalIgnoreCase);
            }
        }

        Assert.Contains("408", Strings.DsmError(errors[0]), StringComparison.Ordinal);
        Assert.Contains("1000", Strings.DsmError(errors[1]), StringComparison.Ordinal);
        Assert.Contains("HTTP 500", Strings.DsmError(errors[3]), StringComparison.Ordinal);
    });

    // ------------------------------------------------------------ month names in the interface language

    [Fact]
    public void Dates_with_month_names_follow_the_interface_language_and_keep_a_matching_regional_format()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            var at = new DateTime(2026, 11, 21, 18, 41, 30);
            CultureInfo.CurrentCulture = new CultureInfo("pl-PL");
            NavigationRig.InLanguage("en", () => Assert.Equal("21 Nov 2026, 18:41:30", Formatters.Date(at))); // was "21 lis 2026"
            NavigationRig.InLanguage("pl", () => Assert.Equal("21 lis 2026, 18:41:30", Formatters.Date(at)));
            NavigationRig.InLanguage("pl", () => Assert.Same(CultureInfo.CurrentCulture, Strings.DateNamesCulture));

            CultureInfo.CurrentCulture = new CultureInfo("en-GB");
            NavigationRig.InLanguage("en", () => Assert.Same(CultureInfo.CurrentCulture, Strings.DateNamesCulture)); // the user's English format stays
            NavigationRig.InLanguage("pl", () => Assert.Equal("21 lis 2026, 18:41", Formatters.DateShort(at)));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    // ------------------------------------------------------------ lists and their context menus

    [Fact]
    public void Every_details_list_is_a_UIA_list_and_its_context_menus_are_named_list_menus()
    {
        Sta.Run(() =>
        {
            using var list = DialogUi.Table("Lista", null, false, ("A", 50));
            Assert.IsAssignableFrom<AccessibleListView>(list);
            Assert.Equal(AccessibleRole.List, list.AccessibleRole); // NVDA's WinForms list support needs UIA List, .NET 10 says Table otherwise
            using var hub = new ModuleListView();
            Assert.Equal(AccessibleRole.List, hub.AccessibleRole);

            // The sortable table's own menu and the menu of a module window are list menus (Shift+F10 reports the first item).
            Assert.IsType<ListContextMenu>(list.ContextMenuStrip);
            using var actions = ActionMenus.ContextMenu("Menu", [new ModuleAction("A", "A", () => Task.CompletedTask)]);
            Assert.IsType<ListContextMenu>(actions);
            using var menu = new ListContextMenu();
            Assert.Equal(Strings.ModuleContextMenuName, menu.AccessibleName);

            using var plain = new ContextMenuStrip();
            list.ContextMenuStrip = plain;
            Assert.Equal(Strings.ModuleContextMenuName, plain.AccessibleName); // a plain menu given to a list is named too
            using var named = new ContextMenuStrip { AccessibleName = "Menu podręczne folderów" };
            list.ContextMenuStrip = named;
            Assert.Equal("Menu podręczne folderów", named.AccessibleName);
        });
    }

    // ------------------------------------------------------------ the first load of a module window is announced once

    [Fact]
    public void A_quick_first_load_is_not_announced_again_and_a_slow_one_and_later_loads_are()
    {
        NoticeRig.Run("pl", rig =>
        {
            using var session = NavigationRig.Session();
            using var quick = NoticeRig.Live(new FirstLoadModule(session));
            quick.Open();
            Application.DoEvents();
            Assert.Equal("3 pozycje.", quick.Status.Text); // the window text holds the summary that NVDA reads with the new window
            rig.Time.Advance(TimeSpan.FromSeconds(5));
            Assert.Empty(rig.Texts); // neither the summary nor a late "Wczytywanie…"

            quick.Reload();
            Assert.Equal(["3 pozycje."], rig.Texts); // F5 is still answered

            rig.Raised.Clear();
            using var slow = NoticeRig.Live(new FirstLoadModule(session) { LoadGate = new TaskCompletionSource() });
            slow.Open();
            rig.Time.Advance(TimeSpan.FromSeconds(1));
            slow.LoadGate!.SetResult();
            Application.DoEvents();
            Assert.Equal(["Wczytywanie…", "3 pozycje."], rig.Texts); // "Wczytywanie…" was spoken, so the outcome is too
        });
    }

    private sealed class FirstLoadModule : ModuleFormBase
    {
        public FirstLoadModule(AppSession session)
            : base(session, "Moduł testowy", new Size(600, 400), 0, "Wczytywanie…", "Szukaj", "Szukaj", "Lista", "Lista", "Lista.", false, ("Nazwa", 100))
        {
            Compose([new ModuleAction("A", "A", () => Task.CompletedTask)], []);
        }

        public TaskCompletionSource? LoadGate;

        public TextBox Status => StatusBox;

        public void Open() => OnShown(EventArgs.Empty);

        public void Reload() => RefreshAsync(manual: true).GetAwaiter().GetResult();

        protected override async Task RefreshAsync(bool manual)
        {
            if (LoadGate is { } gate)
            {
                await gate.Task;
            }

            SetStatus("3 pozycje.", manual ? NoticeKind.Result : null);
        }

        protected override void UpdateActionStates()
        {
        }
    }
}
