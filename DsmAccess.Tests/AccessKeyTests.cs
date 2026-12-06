using System.Windows.Forms;
using DsmAccess.Core.Operations;
using DsmAccess.Core.Session;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// The same Alt+letter must not belong to two controls of one active scope. Forms are created with a handle on an STA thread
/// and never shown. The scan mirrors what Windows does: the controls of the window and of one tab page or one administration section at a time,
/// plus the top-level menu items. It proves the keys are unique; which key a screen reader announces is not tested.
/// </summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class AccessKeyTests
{
    /// <summary>Every group of controls that share an access key in one scope, as "scope :: key: text | text".</summary>
    private static List<string> Collisions(Control root, Control? extraScope = null)
    {
        var result = new List<string>();
        var pages = Pages(root).Cast<TabPage?>().ToList();
        if (pages.Count == 0)
        {
            pages.Add(null);
        }

        foreach (var page in pages)
        {
            var keys = new List<(char Key, string Text)>();
            Collect(root, keys, page);
            if (extraScope is not null)
            {
                Collect(extraScope, keys, null);
            }

            if (root is Form { MainMenuStrip: { } strip })
            {
                foreach (ToolStripItem item in strip.Items)
                {
                    if (Mnemonics.Of(item.Text ?? string.Empty) is { } k)
                    {
                        keys.Add((k, item.Text!));
                    }
                }
            }

            result.AddRange(NavigationRig.Duplicates(keys).Select(d => $"{root.GetType().Name}/{page?.Text ?? "-"} :: {d}"));
        }

        return result;
    }

    private static void Collect(Control control, List<(char, string)> keys, TabPage? only)
    {
        foreach (Control child in control.Controls)
        {
            if (child is TabControl tabs)
            {
                if (only is not null && tabs.TabPages.Contains(only))
                {
                    Collect(only, keys, null);
                }

                continue;
            }

            if (child is IAccessKeyScope)
            {
                continue; // another view of the window: scanned on its own
            }

            if ((child is Label { UseMnemonic: true } or ButtonBase) && Mnemonics.Of(child.Text) is { } key)
            {
                keys.Add((key, child.Text));
            }

            Collect(child, keys, only);
        }
    }

    private static IEnumerable<TabPage> Pages(Control control) =>
        control.Controls.Cast<Control>().SelectMany(c => c is TabControl t ? t.TabPages.Cast<TabPage>() : Pages(c));

    [Theory]
    [MemberData(nameof(BuiltInLanguages.Codes), MemberType = typeof(BuiltInLanguages))]
    public void Every_window_has_unique_access_keys_in_each_of_its_scopes(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            using var session = NavigationRig.Session();
            var problems = new List<string>();
            foreach (var entry in Enum.GetValues<HubEntry>())
            {
                using var window = MainHubForm.CreateWindow(entry, session);
                _ = window.Handle; // resolves the keys, as the real window does when it is created
                problems.AddRange(Collisions(window).Select(p => entry + " " + p));
            }

            using (var registry = new OperationRegistry())
            using (var operations = new OperationsForm(registry))
            {
                _ = operations.Handle;
                problems.AddRange(Collisions(operations));
            }

            using (var opened = new OpenedFilesForm(session))
            {
                _ = opened.Handle;
                problems.AddRange(Collisions(opened).Select(p => "OpenedFiles " + p));
            }

            Assert.Empty(problems);
        });
    }

    [Theory]
    [MemberData(nameof(BuiltInLanguages.Codes), MemberType = typeof(BuiltInLanguages))]
    public void Every_administration_section_has_unique_access_keys_together_with_the_window(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            using var session = NavigationRig.Session();
            var problems = new List<string>();
            foreach (var id in Enum.GetValues<AdministrationForm.SectionId>())
            {
                using var window = (AdministrationForm)MainHubForm.CreateWindow(HubEntry.Administration, session);
                _ = window.Handle;
                var panel = window.ShowSectionWithoutLoading(id);
                problems.AddRange(Collisions(window, panel).Select(p => id + " " + p));
            }

            Assert.Empty(problems);
        });
    }

    /// <summary>
    /// The sign-in windows are built by hand and do not go through <see cref="AccessKeys"/>, so their authored keys must be unique as written.
    /// The sign-in window is scanned in its idle state: while it waits for Secure SignIn every other input is disabled.
    /// </summary>
    [Theory]
    [MemberData(nameof(BuiltInLanguages.Codes), MemberType = typeof(BuiltInLanguages))]
    public void The_sign_in_windows_have_unique_access_keys_as_authored(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            using var signIn = new LoginForm(new CredentialStore(new InMemorySecretStore()));
            using var code = new TwoFactorForm(previousCodeWasWrong: false);
            using var password = new PasswordChangeForm("tester", "Current-1", previousError: null);
            var problems = new List<string>();
            foreach (var window in new Form[] { signIn, code, password })
            {
                _ = window.Handle;
                problems.AddRange(NavigationRig.Duplicates(NavigationRig.FormAccessKeys(window)).Select(d => window.GetType().Name + " " + d));
            }

            Assert.Empty(problems);
        });
    }

    [Theory]
    [MemberData(nameof(BuiltInLanguages.Codes), MemberType = typeof(BuiltInLanguages))]
    public void A_pause_or_resume_button_keeps_the_keys_of_its_scope_unique_in_both_states(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            using var session = NavigationRig.Session();
            var problems = new List<string>();
            var toggled = 0;
            foreach (var entry in Enum.GetValues<HubEntry>())
            {
                using var window = MainHubForm.CreateWindow(entry, session);
                _ = window.Handle;
                foreach (var button in All(window).OfType<Button>().Where(b => b.AccessibleName == Strings.CtPauseName || b.AccessibleName == Strings.CtResumeName).ToList())
                {
                    toggled++;
                    button.Text = Strings.CtResume;
                    problems.AddRange(Collisions(window).Select(p => entry + " resumed " + p));
                    button.Text = Strings.CtPause;
                    problems.AddRange(Collisions(window).Select(p => entry + " paused " + p));
                    Assert.Equal(Strings.CtPauseName, Strings.Plain(button.Text)); // the text is the name, only the mark moved
                }
            }

            Assert.True(toggled > 0, "no pause button found: the test does not look at what it should");
            Assert.Empty(problems);
        });
    }

    private static IEnumerable<Control> All(Control root) => root.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(All(c)));

    [Fact]
    public void Resolving_changes_only_the_position_of_the_mark_never_the_name_or_the_text()
    {
        NavigationRig.InLanguage("en", () =>
        {
            using var session = NavigationRig.Session();
            using var registry = new OperationRegistry();
            using var window = new OperationsForm(registry);
            var before = All(window).Where(c => c is ButtonBase or Label).ToDictionary(c => c, c => (c.Text, c.AccessibleName));
            _ = window.Handle;
            Assert.Contains(before, p => p.Value.Text != p.Key.Text); // the form had a collision, so something moved (otherwise this test proves nothing)
            foreach (var (control, was) in before)
            {
                Assert.Equal(Strings.Plain(was.Text), Strings.Plain(control.Text));
                Assert.Equal(was.AccessibleName, control.AccessibleName);
            }

            var settled = All(window).Where(c => c is ButtonBase or Label).Select(c => c.Text).ToList();
            AccessKeys.Resolve(window);
            Assert.Equal(settled, All(window).Where(c => c is ButtonBase or Label).Select(c => c.Text).ToList()); // idempotent
        });
    }

    [Theory]
    [InlineData("&Show", "Check &again", "&Show", "Check &again")] // free letters stay as authored
    [InlineData("&Pokaż podgląd", "Sprawdź &ponownie", "&Pokaż podgląd", "&Sprawdź ponownie")] // second claimant moves to the first free word start
    [InlineData("&Close", "&Cancel operation", "&Close", "Cancel &operation")]
    [InlineData("&A", "&A", "&A", "A")] // no free letter: no access key
    [InlineData("Tom && &Jerry", "&Jam", "Tom && &Jerry", "J&am")] // the escaped ampersand is text, never a mark
    public void The_first_claimant_keeps_its_letter_and_the_next_one_moves_to_a_free_letter(string first, string second, string expectedFirst, string expectedSecond)
    {
        var used = new HashSet<char>();
        Assert.Equal(expectedFirst, AccessKeys.Claim(first, used));
        Assert.Equal(expectedSecond, AccessKeys.Claim(second, used));
    }

    [Fact]
    public void Text_without_a_mark_never_gets_one()
    {
        var used = new HashSet<char>();
        Assert.Equal("Bez klawisza", AccessKeys.Claim("Bez klawisza", used));
        Assert.Empty(used);
    }
}
