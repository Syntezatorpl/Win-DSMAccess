using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Session;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// Sessions, capabilities and forms for the navigation tests. Forms are created on an STA thread with their handles but are never shown, so
/// nothing touches the desktop and no keyboard is injected; what a real keyboard and screen reader do is not covered by these tests.
/// </summary>
internal static class NavigationRig
{
    public static readonly string[] AllApis =
    [
        "SYNO.DSM.Info", "SYNO.Core.System.Utilization", "SYNO.Core.System.Process", "SYNO.Core.System.ProcessGroup", "SYNO.Core.CurrentConnection",
        "SYNO.Core.FileServ.ServiceDiscovery", "SYNO.Storage.CGI.Storage", "SYNO.Core.ExternalDevice.Storage.USB", "SYNO.FileStation.List",
        "SYNO.DownloadStation.Task", "SYNO.Core.User", "SYNO.Core.Group", "SYNO.Core.Share", "SYNO.Core.FileServ.SMB", "SYNO.Core.SyslogClient.Log",
        "SYNO.Core.Security.AutoBlock.Rules", "SYNO.Core.Upgrade", "SYNO.Core.Network", "SYNO.Core.Package", "SYNO.USBCopy", "SYNO.Backup.Task",
        "SYNO.Docker.Container", "SYNO.Docker.Image", "SYNO.Virtualization.API.Guest", "SYNO.Virtualization.API.Guest.Action",
        "SYNO.SurveillanceStation.Camera",
    ];

    public static DsmCapabilities Caps(params string[] names)
    {
        var caps = new DsmCapabilities();
        caps.Merge(names.Select(n => new KeyValuePair<string, ApiInfoEntry>(n, new ApiInfoEntry("entry.cgi", 1, 3, null))));
        return caps;
    }

    public static AppSession Session(string[]? apis = null, NasConnectionTarget? target = null, DsmEndpoint? route = null, string? profileName = null,
        string account = "admin")
    {
        var endpoint = route ?? new DsmEndpoint(true, "nas-" + Guid.NewGuid().ToString("N")[..8] + ".invalid", 5001);
        // An http route exists only with the per-sign-in consent, as after the real dialog.
        var transport = new DsmTransport(endpoint, new FakeNas(), insecureHttpConsent: endpoint.UseHttps ? null : new InsecureHttpConsent(endpoint, false));
        transport.Capabilities.Merge(Caps(apis ?? AllApis).Names.Select(n => new KeyValuePair<string, ApiInfoEntry>(n, new ApiInfoEntry("entry.cgi", 1, 3, null))));
        return new AppSession(new CredentialStore(new InMemorySecretStore()), transport, new DsmAuthenticationService(transport),
            target ?? NasConnectionTarget.Direct(endpoint), account, false) { ProfileName = profileName };
    }

    public static void InLanguage(string code, Action work)
    {
        try
        {
            Strings.SetLanguage(code);
            Sta.Run(work);
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }

    public static T Created<T>(T control)
        where T : Control
    {
        _ = control.Handle;
        return control;
    }

    public static IEnumerable<Control> All(Control root)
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

    /// <summary>The access keys a user can press with Alt in <paramref name="form"/>: labels with mnemonics, buttons and the top-level menu items.</summary>
    public static List<(char Key, string Text)> FormAccessKeys(Form form)
    {
        var keys = new List<(char, string)>();
        foreach (var control in All(form))
        {
            if (control is Label { UseMnemonic: true } or ButtonBase && Mnemonics.Of(control.Text) is { } key)
            {
                keys.Add((key, control.Text));
            }
        }

        foreach (var item in form.MainMenuStrip?.Items.Cast<ToolStripItem>() ?? [])
        {
            if (Mnemonics.Of(item.Text ?? string.Empty) is { } key)
            {
                keys.Add((key, item.Text!));
            }
        }

        return keys;
    }

    public static List<string> Duplicates(IEnumerable<(char Key, string Text)> keys) =>
        keys.GroupBy(k => k.Key).Where(g => g.Count() > 1).Select(g => $"{g.Key}: {string.Join(" | ", g.Select(k => k.Text))}").ToList();

    public static List<string> MenuDuplicates(ToolStripItemCollection items) =>
        Duplicates(items.OfType<ToolStripMenuItem>().Select(i => (Mnemonics.Of(i.Text ?? string.Empty), i.Text ?? string.Empty))
            .Where(k => k.Item1 is not null).Select(k => (k.Item1!.Value, k.Item2)));
}

/// <summary>Information architecture: one hub entry per window, gated by exactly the window's own sections.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class HubCatalogTests
{
    [Fact]
    public void Each_window_has_one_entry_and_the_administration_is_one_entry_with_its_sections()
    {
        var items = HubCatalog.Available(NavigationRig.Caps(NavigationRig.AllApis));

        Assert.Equal(Enum.GetValues<HubEntry>(), items.Select(i => i.Entry));
        Assert.Equal(items.Count, items.Select(i => i.Entry).Distinct().Count());
        var admin = Assert.Single(items, i => i.Group == ModuleSection.Administration && i.Entry == HubEntry.Administration);
        Assert.Equal(7, admin.Sections.Count);
        Assert.Single(items, i => i.Entry == HubEntry.SystemStorage);
    }

    [Theory]
    [InlineData("SYNO.Core.Network")] // formerly "Panel sterowania": opened the update section, which needs SYNO.Core.Upgrade
    [InlineData("SYNO.Core.SmartBlock.Untrusted")] // formerly "Dzienniki i bezpieczeństwo": the window offers no SmartBlock section
    [InlineData("SYNO.Core.Security.DSM")]
    public void An_entry_is_not_listed_when_its_window_has_nothing_to_show(string api)
    {
        Assert.Empty(HubCatalog.Available(NavigationRig.Caps(api)));
    }

    [Fact]
    public void A_nas_with_only_the_dsm_update_lists_the_administration_with_that_one_section()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            var item = Assert.Single(HubCatalog.Available(NavigationRig.Caps("SYNO.Core.Upgrade")));
            Assert.Equal(HubEntry.Administration, item.Entry);
            Assert.Equal(["Aktualizacja DSM"], item.Sections);
            Assert.Equal("Administracja NAS", Strings.HubEntryTitle(item.Entry));
        });
    }

    public static TheoryData<string[]> CapabilitySets => new()
    {
        { NavigationRig.AllApis },
        { new[] { "SYNO.Core.Group", "SYNO.Core.SyslogClient.Log", "SYNO.DSM.Info", "SYNO.Storage.CGI.Storage" } },
        { new[] { "SYNO.Core.User", "SYNO.Core.Share", "SYNO.Core.Upgrade", "SYNO.Core.System.Utilization" } },
        { new[] { "SYNO.Backup.Service.NetworkBackup", "SYNO.Core.CurrentConnection" } },
    };

    [Theory]
    [MemberData(nameof(CapabilitySets))]
    public void The_hub_lists_exactly_the_sections_the_window_offers_in_its_order(string[] apis)
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session(apis);
            var items = HubCatalog.Available(session.Capabilities);
            foreach (var item in items.Where(i => i.Sections.Count > 0))
            {
                using var window = MainHubForm.CreateWindow(item.Entry, session);
                var shown = window switch
                {
                    AdministrationForm admin => admin.SectionTitles,
                    SystemStorageForm system => system.SectionTitles,
                    _ => throw new InvalidOperationException(window.GetType().Name),
                };
                Assert.Equal(shown, item.Sections);
            }
        });
    }

    [Fact]
    public void Every_entry_opens_the_window_named_by_the_entry_and_its_title_names_the_nas_and_account()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session(profileName: "Domowy NAS");
            var expected = new Dictionary<HubEntry, Type>
            {
                [HubEntry.SystemStorage] = typeof(SystemStorageForm),
                [HubEntry.Files] = typeof(FileStationForm),
                [HubEntry.Downloads] = typeof(DownloadStationForm),
                [HubEntry.Administration] = typeof(AdministrationForm),
                [HubEntry.Packages] = typeof(PackageCenterForm),
                [HubEntry.UsbCopy] = typeof(UsbCopyForm),
                [HubEntry.HyperBackup] = typeof(HyperBackupForm),
                [HubEntry.Containers] = typeof(ContainerManagerForm),
                [HubEntry.VirtualMachines] = typeof(VmmForm),
                [HubEntry.Surveillance] = typeof(SurveillanceForm),
            };
            foreach (var item in HubCatalog.Available(session.Capabilities))
            {
                using var window = MainHubForm.CreateWindow(item.Entry, session);
                Assert.IsType(expected[item.Entry], window);
                Assert.StartsWith(Strings.HubEntryTitle(item.Entry), window.Text);
                Assert.EndsWith(" – Domowy NAS (admin)", window.Text);
                Assert.True(window.KeyPreview); // Ctrl+Shift+T and F1 reach the window from any control
                Assert.Same(SessionWindows.ContextOf(window), SessionWindows.ContextOf(window));
                Assert.Equal("Domowy NAS", SessionWindows.ContextOf(window)!.NasName);
            }
        });
    }

    [Fact]
    public void A_window_with_sections_reopens_at_the_section_left_in_this_session_and_never_at_one_it_does_not_offer()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session(["SYNO.Core.User", "SYNO.Core.Group", "SYNO.Core.SyslogClient.Log", "SYNO.DSM.Info", "SYNO.Storage.CGI.Storage"]);
            using (var first = (AdministrationForm)MainHubForm.CreateWindow(HubEntry.Administration, session))
            {
                Assert.Equal(AdministrationForm.SectionId.Users, first.InitialSection);
            }

            session.Navigation.AdministrationSection = AdministrationForm.SectionId.Logs;
            session.Navigation.SystemSection = SystemStorageForm.SectionId.Disks;
            using (var again = (AdministrationForm)MainHubForm.CreateWindow(HubEntry.Administration, session))
            using (var system = (SystemStorageForm)MainHubForm.CreateWindow(HubEntry.SystemStorage, session))
            {
                Assert.Equal(AdministrationForm.SectionId.Logs, again.InitialSection);
                Assert.Equal(SystemStorageForm.SectionId.Disks, system.InitialSection);
            }

            session.Navigation.AdministrationSection = AdministrationForm.SectionId.Update; // not offered by this NAS
            using var fallback = (AdministrationForm)MainHubForm.CreateWindow(HubEntry.Administration, session);
            Assert.Equal(AdministrationForm.SectionId.Users, fallback.InitialSection);
        });
    }

    [Fact]
    public void The_hub_shows_one_row_per_window_with_group_and_sections_and_a_session_box_after_the_list()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session(profileName: "Domowy NAS");
            using var hub = NavigationRig.Created(new MainHubForm(session));

            Assert.Equal("DSM Access – Domowy NAS (admin)", hub.Text);
            var rows = hub.EntryList.Items.Cast<ListViewItem>().ToList();
            Assert.Equal(10, rows.Count);
            Assert.Equal(["Moduł", "Grupa", "Sekcje okna"], hub.EntryList.Columns.Cast<ColumnHeader>().Select(c => c.Text));
            var admin = rows.Single(r => r.Text == "Administracja NAS");
            Assert.Equal("Administracja", admin.SubItems[1].Text);
            Assert.StartsWith("7: Konta użytkowników, ", admin.SubItems[2].Text);
            Assert.DoesNotContain(rows, r => r.Text is "Panel sterowania" or "Użytkownicy i grupy" or "Usługi plików" or "Twój NAS" or "Monitor zasobów");

            Assert.Equal(View.Details, hub.EntryList.View);
            Assert.True(hub.EntryList.FullRowSelect);
            Assert.False(hub.EntryList.HideSelection);
            Assert.NotNull(hub.EntryList.ContextMenuStrip);
            Assert.True(hub.SessionBox.ReadOnly);
            Assert.True(hub.SessionBox.TabStop);
            Assert.True(hub.SessionBox.TabIndex > hub.EntryList.TabIndex);
            Assert.Equal(DialogResult.None, ((Button)hub.AcceptButton!).DialogResult);
            Assert.Equal("Otwórz", ((Button)hub.AcceptButton!).AccessibleName);
            Assert.Equal("Zakończ", ((Button)hub.CancelButton!).AccessibleName);
            Assert.Empty(NavigationRig.Duplicates(NavigationRig.FormAccessKeys(hub)));
        });
    }

    [Fact]
    public void Program_settings_are_in_the_file_menu_and_not_mixed_with_nas_administration()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session();
            using var hub = NavigationRig.Created(new MainHubForm(session));
            var file = (ToolStripMenuItem)hub.MainMenuStrip!.Items[0];
            var preferences = file.DropDownItems.OfType<ToolStripMenuItem>().First();

            Assert.Equal("Ustawienia programu…", Strings.Plain(preferences.Text!));
            Assert.Equal(Keys.Control | Keys.Oemcomma, preferences.ShortcutKeys);
            Assert.DoesNotContain(hub.MainMenuStrip.Items.OfType<ToolStripMenuItem>().SelectMany(m => m.DropDownItems.OfType<ToolStripMenuItem>()),
                i => i.Text!.Contains("Administracja", StringComparison.Ordinal));
            Assert.Empty(NavigationRig.MenuDuplicates(file.DropDownItems));
        });
    }
}

/// <summary>Session context in titles, the hub and destructive confirmations; QuickConnect identity and route stay apart.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class SessionContextTests
{
    private static readonly DsmEndpoint Route = new(true, "192.168.1.10", 5001);

    [Fact]
    public void A_title_names_the_profile_or_else_the_typed_target_and_the_account()
    {
        using var named = NavigationRig.Session(route: Route, profileName: "  Domowy NAS ");
        using var unnamed = NavigationRig.Session(route: Route);

        Assert.Equal("Pliki – Domowy NAS (admin)", Strings.WindowTitle("Pliki", SessionContext.Of(named)));
        Assert.Equal("Pliki – 192.168.1.10 (admin)", Strings.WindowTitle("Pliki", SessionContext.Of(unnamed)));
    }

    [Fact]
    public void QuickConnect_shows_the_logical_id_and_the_connected_route_and_never_one_for_the_other()
    {
        var relay = new DsmEndpoint(true, "synr-fr1.mojnas.direct.quickconnect.to", 443);
        using var session = NavigationRig.Session(target: NasConnectionTarget.QuickConnect("mojnas"), route: relay);
        var context = SessionContext.Of(session);
        string pl = string.Empty, en = string.Empty, hub = string.Empty;
        NavigationRig.InLanguage("pl", () =>
        {
            pl = Strings.DestructiveTarget(context);
            hub = Strings.HubSessionText(context, 0, null);
        });
        NavigationRig.InLanguage("en", () => en = Strings.DestructiveTarget(context));

        Assert.Equal("mojnas", context.NasName);
        Assert.Contains("QuickConnect qc:mojnas przez https://synr-fr1.mojnas.direct.quickconnect.to:443", pl);
        Assert.Contains("QuickConnect qc:mojnas through https://synr-fr1.mojnas.direct.quickconnect.to:443", en);
        Assert.Contains("Adres: QuickConnect qc:mojnas przez https://synr-fr1.mojnas.direct.quickconnect.to:443", hub);
        Assert.Contains("konto admin", pl);
        Assert.Contains("Połączenie: HTTPS, szyfrowane", hub);
        Assert.DoesNotContain("bez szyfrowania", pl);
    }

    [Fact]
    public void An_unencrypted_route_is_named_as_such()
    {
        using var session = NavigationRig.Session(route: new DsmEndpoint(false, "nas.lan", 5000));
        var context = SessionContext.Of(session);
        string pl = string.Empty, en = string.Empty;
        NavigationRig.InLanguage("pl", () => pl = Strings.DestructiveTarget(context));
        NavigationRig.InLanguage("en", () => en = Strings.DestructiveTarget(context));

        Assert.False(context.IsEncrypted);
        Assert.Contains("adres http://nas.lan:5000, bez szyfrowania", pl);
        Assert.Contains("address http://nas.lan:5000, unencrypted", en);
    }

    [Fact]
    public void A_destructive_confirmation_asked_from_a_session_window_names_the_nas_account_and_route()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session(route: Route, profileName: "Domowy NAS");
            using var module = NavigationRig.Created(ModuleWindow.Prepare(new Form { Text = "Moduł" }, session));
            using var nested = NavigationRig.Created(new Form { Owner = module });
            var panel = new Panel();
            module.Controls.Add(panel);
            var destructive = new ConfirmSpec("Usuń", "Trwale usunąć „a.txt”?", ["&Usuń"], true);
            var safe = destructive with { CancelIsDefault = false };
            var line = Strings.DestructiveTarget(SessionContext.Of(session));

            using var fromModule = ConfirmDialog.Create(destructive, module);
            using var fromNested = ConfirmDialog.Create(destructive, nested);
            using var fromPanel = ConfirmDialog.Create(destructive, panel);
            using var notDestructive = ConfirmDialog.Create(safe, module);
            using var noSession = ConfirmDialog.Create(destructive, null);

            Assert.EndsWith(line, MessageOf(fromModule));
            Assert.StartsWith("Trwale usunąć „a.txt”?", MessageOf(fromModule));
            Assert.EndsWith(line, MessageOf(fromNested));
            Assert.EndsWith(line, MessageOf(fromPanel));
            Assert.Equal("Trwale usunąć „a.txt”?", MessageOf(notDestructive));
            Assert.Equal("Trwale usunąć „a.txt”?", MessageOf(noSession));
            Assert.Contains("Dotyczy NAS-a „Domowy NAS” (adres https://192.168.1.10:5001), konto admin.", line);
            Assert.Equal("Moduł – Domowy NAS (admin)", module.Text);
            Assert.Equal("Pliki – x – Domowy NAS (admin)", SessionWindows.Title(module, "Pliki – x"));
            Assert.Equal("Pliki – x", SessionWindows.Title(new Form(), "Pliki – x"));
        });
    }

    private static string MessageOf(Form dialog) =>
        NavigationRig.All(dialog).OfType<TextBox>().Single(t => t.ReadOnly && t.Multiline).Text;

    [Fact]
    public void The_hub_session_box_says_what_still_runs_and_where_to_find_it()
    {
        using var session = NavigationRig.Session(route: Route, profileName: "Domowy NAS");
        var context = SessionContext.Of(session);
        string idle = string.Empty, busy = string.Empty, en = string.Empty;
        NavigationRig.InLanguage("pl", () =>
        {
            idle = Strings.HubSessionText(context, 0, null);
            busy = Strings.HubSessionText(context, 2, "Trwa instalacja");
        });
        NavigationRig.InLanguage("en", () => en = Strings.HubSessionText(context, 2, null));

        Assert.StartsWith("NAS: Domowy NAS\r\nKonto: admin\r\nAdres: https://192.168.1.10:5001\r\n", idle);
        Assert.Contains("Trwające operacje: brak (Ctrl+Shift+T)", idle);
        Assert.Contains("Trwające operacje: 2 (Ctrl+Shift+T)", busy);
        Assert.EndsWith("Aktualizacja DSM: Trwa instalacja", busy);
        Assert.Contains("Running operations: 2", en);
        Assert.Equal(Strings.HubSessionText(context, 0, null), MainHubForm.SessionText(session, context));
    }
}

/// <summary>Module layout: primary actions, Actions menu, equivalent context menu, reasons, selection scope, unique access keys.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class ModuleLayoutTests
{
    private static ModuleFormBase[] Windows(AppSession session) =>
    [
        new DownloadStationForm(session), new SurveillanceForm(session), new VmmForm(session), new UsbCopyForm(session), new HyperBackupForm(session),
    ];

    [Fact]
    public void Virtual_machine_search_matches_the_state_the_list_shows_in_either_interface_language()
    {
        var running = new DsmAccess.Core.VirtualMachines.VirtualMachine("g", "web", "running", null, null, null, 1, 1, false, [], []);
        var stopped = new DsmAccess.Core.VirtualMachines.VirtualMachine("h", "db", "shutdown", null, null, null, 1, 1, false, [], []);

        NavigationRig.InLanguage("pl", () =>
        {
            Assert.True(VmmForm.MatchesSearch(running, "Działa"));
            Assert.True(VmmForm.MatchesSearch(stopped, "zatrzymana"));
            Assert.False(VmmForm.MatchesSearch(stopped, "Działa"));
            Assert.False(VmmForm.MatchesSearch(running, "running")); // DSM's state code is not what the list shows
            Assert.True(VmmForm.MatchesSearch(running, "web"));
        });

        NavigationRig.InLanguage("en", () =>
        {
            Assert.True(VmmForm.MatchesSearch(running, "Running"));
            Assert.True(VmmForm.MatchesSearch(stopped, "Stopped"));
            Assert.False(VmmForm.MatchesSearch(stopped, "shutdown"));
            Assert.True(VmmForm.MatchesSearch(stopped, string.Empty));
        });
    }

    [Fact]
    public void The_keyboard_map_names_the_only_windows_where_ctrl_shift_n_and_delete_run_a_module_command()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session();
            var create = new List<string>();
            var delete = new List<string>();
            foreach (var window in Windows(session))
            {
                using (window)
                {
                    var name = window.GetType().Name;
                    if (window.ModuleActions.Any(a => a.Shortcut == "Ctrl+Shift+N"))
                    {
                        create.Add(name);
                    }

                    if (window.ModuleActions.Any(a => a.Shortcut == "Delete"))
                    {
                        delete.Add(name);
                    }
                }
            }

            Assert.Equal(["DownloadStationForm", "UsbCopyForm"], create);
            Assert.Equal(["DownloadStationForm"], delete);
            Assert.Contains("Ctrl+Shift+N – Download Station: dodaj pobranie; USB Copy: utwórz zadanie", Strings.ShortcutsText);
            Assert.Contains("Delete w Download Station – usuń zaznaczone pobrania", Strings.ShortcutsText);
            Assert.Contains("F5 – odśwież; w Administracji NAS przycisk Odśwież albo Enter poza listą", Strings.ShortcutsText);
            Assert.DoesNotContain("utwórz lub dodaj", Strings.ShortcutsText);
            Assert.DoesNotContain("Delete – usuń zaznaczone", Strings.ShortcutsText);
        });

        NavigationRig.InLanguage("en", () =>
        {
            Assert.Contains("Ctrl+Shift+N – Download Station: add a download; USB Copy: create a task", Strings.ShortcutsText);
            Assert.Contains("Delete in Download Station – remove the selected downloads", Strings.ShortcutsText);
            Assert.DoesNotContain("create or add", Strings.ShortcutsText);
            Assert.DoesNotContain("Delete – delete the selected rows", Strings.ShortcutsText);
        });
    }

    [Fact]
    public void Every_migrated_window_has_two_to_four_primary_actions_and_lists_every_action_in_the_actions_and_context_menus()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session();
            foreach (var window in Windows(session))
            {
                using (window)
                {
                    var name = window.GetType().Name;
                    Assert.InRange(window.PrimaryActions.Count, 2, ModuleFormBase.MaxPrimaryActions);
                    Assert.All(window.PrimaryActions, a => Assert.NotNull(a.Button));
                    Assert.All(window.ModuleActions.Except(window.PrimaryActions), a => Assert.Null(a.Button));

                    var menu = (ToolStripMenuItem)window.ActionsMenu!.Items[0];
                    Assert.Equal("Akcje", Strings.Plain(menu.Text!));
                    var menuCommands = menu.DropDownItems.OfType<ToolStripMenuItem>().Select(i => i.AccessibleName).ToList();
                    // The list's keyboard sort command follows the module actions, before the window commands.
                    Assert.Equal(window.ModuleActions.Select(a => a.AccessibleName).Append(Strings.SortMenuName).Concat(window.WindowActions.Select(a => a.AccessibleName)), menuCommands);
                    Assert.Contains(Strings.ModuleOperationsName, menuCommands);

                    var context = window.MainList.ContextMenuStrip!;
                    // The module actions, then the list's own sort command last.
                    Assert.Equal(window.ModuleActions.Select(a => a.AccessibleName).Append(Strings.SortMenuName), context.Items.OfType<ToolStripMenuItem>().Select(i => i.AccessibleName));
                    Assert.All(window.ModuleActions, a => Assert.Equal(2, a.MenuItems.Count)); // one in each menu, one handler

                    Assert.Empty(NavigationRig.MenuDuplicates(menu.DropDownItems));
                    Assert.Empty(NavigationRig.MenuDuplicates(context.Items));
                    Assert.Equal(window.MainMenuStrip, window.ActionsMenu);
                    Assert.Same(window.CancelButton, window.WindowActions.Last().Button);
                    Assert.True(name.Length > 0);
                }
            }
        });
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Alt_access_keys_are_unique_in_every_migrated_window_also_with_the_refresh_paused(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            using var session = NavigationRig.Session();
            var problems = new List<string>();
            foreach (var window in Windows(session))
            {
                using (window)
                {
                    problems.AddRange(NavigationRig.Duplicates(NavigationRig.FormAccessKeys(window)).Select(d => window.GetType().Name + " " + d));
                    var toggle = window.WindowActions.Single(a => a.Button is not null && a.AccessibleName == Strings.CtPauseName);
                    Assert.True(toggle.InvokeAsync().IsCompletedSuccessfully); // synchronous handler: "Wznów odświeżanie" / "Resume refresh"
                    Assert.Equal(Strings.CtResumeName, toggle.AccessibleName);
                    problems.AddRange(NavigationRig.Duplicates(NavigationRig.FormAccessKeys(window)).Select(d => window.GetType().Name + " paused " + d));
                    problems.AddRange(NavigationRig.MenuDuplicates(((ToolStripMenuItem)window.ActionsMenu!.Items[0]).DropDownItems).Select(d => window.GetType().Name + " menu " + d));
                }
            }

            Assert.Empty(problems);
        });
    }

    [Fact]
    public void Without_a_selection_every_selection_action_is_unavailable_with_a_reason_and_every_window_action_is_available()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session();
            foreach (var window in Windows(session))
            {
                using (window)
                {
                    Assert.Empty(window.MainList.Items);
                    Assert.All(window.ModuleActions.Where(a => a.Scope == ActionScope.Selection), a =>
                    {
                        Assert.False(a.Enabled, window.GetType().Name + ": " + a.AccessibleName);
                        Assert.Contains(a.DisabledReason, new[] { Strings.ApReasonSelectAny, Strings.ApReasonSelectOne });
                    });
                    Assert.All(window.ModuleActions.Where(a => a.Scope == ActionScope.Window), a => Assert.True(a.Enabled, a.AccessibleName));
                }
            }
        });
    }

    [Fact]
    public void An_unavailable_action_stays_listed_says_why_and_does_nothing()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session();
            using var downloads = NavigationRig.Created(new DownloadStationForm(session));
            var pause = downloads.ModuleActions.Single(a => a.AccessibleName == Strings.DsPauseName);

            Assert.False(pause.Enabled); // nothing selected
            Assert.Equal(Strings.ApReasonSelectAny, pause.DisabledReason);
            Assert.All(pause.MenuItems, i =>
            {
                Assert.False(i.Enabled);
                Assert.Contains("Niedostępne: zaznacz co najmniej jedną pozycję.", i.AccessibleDescription);
            });
            Assert.Contains("Niedostępne:", pause.Button!.AccessibleDescription);

            var runs = 0;
            var action = new ModuleAction("&Test", "Test", () => runs++);
            action.Set(false, "powód.");
            Assert.True(action.InvokeAsync().IsCompletedSuccessfully);
            Assert.Equal(0, runs);
            action.Set(true);
            Assert.Null(action.DisabledReason);
            Assert.True(action.InvokeAsync().IsCompletedSuccessfully);
            Assert.Equal(1, runs);
        });
    }

    [Fact]
    public void The_selection_box_names_how_many_rows_the_selection_commands_apply_to()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session();
            using var downloads = NavigationRig.Created(new DownloadStationForm(session));
            var list = NavigationRig.Created(downloads.MainList);
            foreach (var name in new[] { "a.iso", "b.iso", "c.iso" })
            {
                list.Items.Add(new ListViewItem(name) { Name = name });
            }

            list.Items[1].Selected = true;
            Assert.Equal("Zaznaczono 1 z 3: b.iso.", downloads.SelectionText);
            list.Items[2].Selected = true;
            Assert.Equal("Zaznaczono 2 z 3.", downloads.SelectionText);
            list.SelectedItems.Clear();
            Assert.Equal("Nic nie zaznaczono; pozycje na liście: 3.", downloads.SelectionText);
        });

        NavigationRig.InLanguage("en", () =>
        {
            Assert.Equal("Nothing selected; rows in the list: 4.", Strings.ApSelection(0, 4, null));
            Assert.Equal(" Rows the command does not apply to were skipped: 2.", Strings.ApSkippedOfSelection(2));
            Assert.Equal(string.Empty, Strings.ApSkippedOfSelection(0));
        });
    }

    [Fact]
    public void Compose_refuses_more_than_four_primary_actions()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session();
            var error = Assert.Throws<ArgumentException>(() => new TooManyButtonsForm(session));
            Assert.Contains("4", error.Message);
        });
    }

    private sealed class TooManyButtonsForm : ModuleFormBase
    {
        public TooManyButtonsForm(AppSession session)
            : base(session, "x", new Size(400, 300), 0, "x", "&x", "x", "&y", "y", "y", false, ("c", 50))
        {
            var actions = Enumerable.Range(0, 5).Select(i => new ModuleAction($"&{i}", $"{i}", () => { })).ToList();
            Compose(actions, []);
        }

        protected override Task RefreshAsync(bool manual) => Task.CompletedTask;

        protected override void UpdateActionStates()
        {
        }
    }

    [Fact]
    public void Menu_access_keys_are_assigned_uniquely_and_a_renamed_item_keeps_its_key()
    {
        var texts = Mnemonics.Assign(["&Odśwież", "&Otwórz", "Za&mknij", "&Zamknij okno", "Lista &operacji", "Akcja"]);

        Assert.Equal(["&Odśwież", "O&twórz", "Za&mknij", "&Zamknij okno", "&Lista operacji", "&Akcja"], texts); // O taken: the first free word start
        Assert.Equal(texts.Count, texts.Select(t => Mnemonics.Of(t)).Distinct().Count());
        Assert.Equal('W', Mnemonics.Of(Mnemonics.Keep("&Wstrzymaj odświeżanie", "&Wznów odświeżanie")));
        Assert.Equal("&Resume refresh", Mnemonics.Keep("Pause &refresh", "Resume refres&h")); // R kept, at the first word that starts with it
        Assert.Equal("Bez klawisza", Mnemonics.Keep("Bez klawisza", "Bez &klawisza"));
        Assert.Null(Mnemonics.Of("A && B"));
    }
}

/// <summary>File Station: a context menu equivalent to the Actions menu, distinct paste commands, the keyboard map.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class FileStationNavigationTests
{
    [Fact]
    public void The_context_menu_offers_open_and_every_actions_command_except_close_with_the_same_state()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session();
            using var files = NavigationRig.Created(new FileStationForm(session));
            var actions = files.ActionsMenu.DropDownItems.OfType<ToolStripMenuItem>().ToList();
            var context = files.ListContextMenu.Items.OfType<ToolStripMenuItem>().ToList();

            Assert.Equal(Strings.Plain(Strings.FsOpen), Strings.Plain(context[0].Text!));
            foreach (var command in actions.Where(a => a.AccessibleName != Strings.Plain(Strings.FsCloseWindow)))
            {
                Assert.Contains(context, c => c.AccessibleName == command.AccessibleName);
            }

            Assert.DoesNotContain(context, c => c.AccessibleName == Strings.Plain(Strings.FsCloseWindow));
            files.UpdateActions();
            Assert.All(files.Mirrors, m =>
            {
                Assert.Equal(m.Source.Enabled, m.Copy.Enabled);
                Assert.Equal(m.Source.AccessibleDescription, m.Copy.AccessibleDescription);
            });

            // Before a folder is displayed, the folder commands are unavailable and say why.
            var upload = context.Single(c => c.AccessibleName == Strings.Plain(Strings.FsUploadFiles));
            Assert.False(upload.Enabled);
            Assert.Equal(Strings.ActionUnavailable(Strings.FsNothingDisplayed), upload.AccessibleDescription);
            Assert.Equal("Ctrl+O", upload.ShortcutKeyDisplayString);
            Assert.Same(files.ListContextMenu, files.Controls.OfType<TableLayoutPanel>().SelectMany(NavigationRig.All).OfType<ListView>().Single().ContextMenuStrip);
        });
    }

    [Theory]
    [InlineData("pl", "Kopiuj", "Wytnij", "Wklej", "Kopiuj do…", "Przenieś do…")]
    [InlineData("en", "Copy", "Cut", "Paste", "Copy to…", "Move to…")]
    public void One_clipboard_serves_the_nas_and_windows_on_the_windows_keys_and_copy_to_and_move_to_have_the_shifted_ones(
        string language, string copy, string cut, string paste, string copyTo, string moveTo)
    {
        NavigationRig.InLanguage(language, () =>
        {
            using var session = NavigationRig.Session();
            using var files = NavigationRig.Created(new FileStationForm(session));

            var keys = files.ActionsMenu.DropDownItems.OfType<ToolStripMenuItem>().ToDictionary(i => i.AccessibleName!, i => i.ShortcutKeys);
            Assert.Equal(Keys.Control | Keys.C, keys[copy]);
            Assert.Equal(Keys.Control | Keys.X, keys[cut]);
            Assert.Equal(Keys.Control | Keys.V, keys[paste]);
            Assert.Equal(Keys.Control | Keys.Shift | Keys.C, keys[copyTo]);
            Assert.Equal(Keys.Control | Keys.Shift | Keys.X, keys[moveTo]);
            Assert.DoesNotContain(Keys.Control | Keys.Shift | Keys.V, keys.Values); // no second paste for the NAS
            Assert.Single(keys.Keys, k => k == paste);
            Assert.Empty(NavigationRig.MenuDuplicates(files.ActionsMenu.DropDownItems));
            Assert.Empty(NavigationRig.MenuDuplicates(files.ListContextMenu.Items));

            // The Navigate and Tools menus use their keys as authored (nothing reassigns them), so the texts themselves must not collide.
            var menus = files.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().ToList();
            Assert.Equal(3, menus.Count);
            Assert.Empty(menus.SelectMany(m => NavigationRig.MenuDuplicates(m.DropDownItems).Select(d => Strings.Plain(m.Text!) + " " + d)));
            Assert.Contains("Ctrl+C / Ctrl+X", Strings.FsShortcutsText);
            Assert.Contains("Ctrl+V", Strings.FsShortcutsText);
            Assert.Contains("Ctrl+Shift+C / Ctrl+Shift+X", Strings.FsShortcutsText);
            Assert.DoesNotContain("Ctrl+Shift+V", Strings.FsShortcutsText);
        });
    }

    /// <summary>
    /// Open and Download are two commands: Open (Enter) displays a folder or opens one file in a program of this computer, Download (Ctrl+S)
    /// saves the selection; the files opened from the NAS have a window of their own (Ctrl+E). No shortcut belongs to two commands.
    /// </summary>
    [Theory]
    [InlineData("pl", "Otwórz", "Pobierz…")]
    [InlineData("en", "Open", "Download…")]
    public void Open_and_download_are_separate_commands_with_their_own_keys(string language, string open, string download)
    {
        NavigationRig.InLanguage(language, () =>
        {
            using var session = NavigationRig.Session();
            using var files = NavigationRig.Created(new FileStationForm(session));
            var items = files.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().SelectMany(m => m.DropDownItems.OfType<ToolStripMenuItem>()).ToList();

            var openItem = Assert.Single(items, i => i.AccessibleName == open);
            var downloadItem = Assert.Single(items, i => i.AccessibleName == download);
            var opened = Assert.Single(items, i => i.AccessibleName == Strings.Plain(Strings.FsOpenedFiles));
            Assert.Equal("Enter", openItem.ShortcutKeyDisplayString);
            Assert.Equal(Keys.Control | Keys.S, downloadItem.ShortcutKeys);
            Assert.Equal(Keys.Control | Keys.E, opened.ShortcutKeys);
            var shortcuts = items.Where(i => i.ShortcutKeys != Keys.None).Select(i => i.ShortcutKeys).ToList();
            Assert.Equal(shortcuts.Count, shortcuts.Distinct().Count());
            Assert.Contains(files.ListContextMenu.Items.OfType<ToolStripMenuItem>(), c => c.AccessibleName == download);
            Assert.Contains("Ctrl+S", Strings.FsShortcutsText);
            Assert.Contains("Ctrl+E", Strings.FsShortcutsText);
        });
    }

    [Fact]
    public void The_window_of_opened_files_lists_each_copy_with_its_state_and_where_it_is()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session();
            using (var empty = NavigationRig.Created(new OpenedFilesForm(session)))
            {
                var details = NavigationRig.All(empty).OfType<TextBox>().Single(t => t.AccessibleName == Strings.OpenedDetailsName);
                Assert.Equal(Strings.OpenedEmpty, details.Text);
                Assert.All(
                    NavigationRig.All(empty).OfType<Button>().Where(b => b.AccessibleName != Strings.ToolsCloseName),
                    b => Assert.False(b.Enabled, b.AccessibleName));
            }

            // Never a copy in the session's real folder: a path in a disposable test folder that is not created.
            var copy = Path.Combine(TestPaths.NewTempDirectory(), "raport.docx");
            session.OpenedFiles.Add(
                "/docs/raport.docx", copy, new NasFileStamp(1, DateTimeOffset.UnixEpoch), new LocalFileStamp(new LocalFileStat(1, DateTime.UnixEpoch), "00"),
                readOnlyOnNas: true);
            using var window = NavigationRig.Created(new OpenedFilesForm(session));
            var list = NavigationRig.All(window).OfType<ListView>().Single();

            var row = Assert.Single(ListSync.DataItems(list));
            Assert.Equal("raport.docx: bez zmian, tylko do odczytu", row.Text);
            Assert.Equal(["/docs/raport.docx", copy], row.SubItems.Cast<ListViewItem.ListViewSubItem>().Skip(1).Select(s => s.Text));
            Assert.Equal(Strings.OpenedListName, list.AccessibleName);
        });
    }

    [Fact]
    public void Copy_and_cut_act_only_in_the_list_and_paste_is_left_to_text_boxes()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var list = new ListView();
            using var box = new TextBox();
            using var button = new Button();
            foreach (var key in new[] { Keys.Control | Keys.C, Keys.Control | Keys.X })
            {
                Assert.True(FileStationForm.ShortcutAppliesTo(key, list));
                Assert.False(FileStationForm.ShortcutAppliesTo(key, box)); // Ctrl+C copies the text of the path or status box
                Assert.False(FileStationForm.ShortcutAppliesTo(key, button));
            }

            Assert.True(FileStationForm.ShortcutAppliesTo(Keys.Control | Keys.V, list));
            Assert.True(FileStationForm.ShortcutAppliesTo(Keys.Control | Keys.V, button));
            Assert.False(FileStationForm.ShortcutAppliesTo(Keys.Control | Keys.V, box));
            Assert.True(FileStationForm.ShortcutAppliesTo(Keys.Control | Keys.Shift | Keys.C, button)); // Copy to… asks for the folder first
        });
    }

    [Theory]
    [InlineData(2u, true)] // DROPEFFECT_MOVE: Cut in File Explorer
    [InlineData(5u, false)] // DROPEFFECT_COPY | DROPEFFECT_LINK: Copy in File Explorer
    [InlineData(1u, false)]
    [InlineData(3u, false)] // copy or move offered: not a cut
    [InlineData(0u, false)]
    [InlineData(null, false)] // no marker: a copy; files are never deleted on a guess
    public void Files_cut_in_windows_are_told_from_copied_ones_by_the_preferred_effect_alone(uint? effect, bool cut) =>
        Assert.Equal(cut, WindowsFileClipboard.IsCut(effect));

    [Fact]
    public void The_keyboard_map_of_file_station_has_its_own_keys_and_the_common_ones()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session();
            using var files = new FileStationForm(session);
            using var other = new Form();

            var text = ModuleWindow.ShortcutText(files);
            Assert.StartsWith(Strings.FsShortcutsText, text);
            Assert.EndsWith(Strings.ShortcutsText, text);
            Assert.Equal(Strings.ShortcutsText, ModuleWindow.ShortcutText(other));
            foreach (var key in new[] { "Shift+F10", "Ctrl+Shift+T", "F1", "Ctrl+,", "Esc", "Enter", "Tab" })
            {
                Assert.Contains(key, Strings.ShortcutsText);
            }
        });

        NavigationRig.InLanguage("en", () =>
        {
            Assert.Contains("Shift+F10 or the context menu key", Strings.ShortcutsText);
            Assert.Contains("the focus returns to its entry in the module list", Strings.ShortcutsText);
        });
    }
}

/// <summary>Selection scope: no action silently takes only the first selected object; a busy clipboard is reported.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class SelectionScopeTests
{
    private static SharingLink Link(string id) => new(id, $"https://gofile.me/{id}", $"/docs/{id}.txt", $"{id}.txt", false, false, null, null, "valid");

    [Fact]
    public void Sharing_links_show_copy_and_name_every_selected_link()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session();
            using var form = NavigationRig.Created(new SharingLinksForm(new FileStationService(session.Transport)));
            var list = NavigationRig.Created(form.LinkList);
            string? copied = null;
            form.CopyText = text =>
            {
                copied = text;
                return SecretCopyResult.Copied;
            };
            form.Fill([Link("a"), Link("b"), Link("c")]);

            Assert.Equal("https://gofile.me/a", form.ShownUrls);
            Assert.Equal("Kopiuj adres", Strings.Plain(form.CopyButton.Text));

            foreach (ListViewItem item in list.Items)
            {
                item.Selected = true;
            }

            form.ShowSelection();
            Assert.Equal("https://gofile.me/a\r\nhttps://gofile.me/b\r\nhttps://gofile.me/c", form.ShownUrls);
            Assert.Equal("Kopiuj adresy (3)", Strings.Plain(form.CopyButton.Text));
            Assert.Equal("Kopiuj adresy (3)", form.CopyButton.AccessibleName);
            Assert.Equal("Usuń linki (3)", form.DeleteButton.AccessibleName);
            form.CopySelected();
            Assert.Equal(form.ShownUrls, copied); // all three, not the first
            Assert.Equal("Skopiowano adresy: 3.", form.StatusText);

            form.CopyText = _ => SecretCopyResult.Busy;
            form.CopySelected();
            Assert.Equal(Strings.ClipboardBusy, form.StatusText);
        });
    }

    [Fact]
    public void A_clipboard_held_by_another_program_is_busy_not_an_exception()
    {
        Assert.Equal(SecretCopyResult.Busy, PlainClipboard.Copy("x", _ => throw new ExternalException("busy", PlainClipboard.CantOpen)));
        Assert.Equal(SecretCopyResult.Failed, PlainClipboard.Copy("x", _ => throw new ExternalException("other", unchecked((int)0x80004005))));
        Assert.Equal(SecretCopyResult.Failed, PlainClipboard.Copy(string.Empty, _ => throw new InvalidOperationException("never called")));
        string? set = null;
        Assert.Equal(SecretCopyResult.Copied, PlainClipboard.Copy("y", t => set = t));
        Assert.Equal("y", set);
    }

    [Theory]
    [InlineData(true, 0, false)]
    [InlineData(true, 1, true)]
    [InlineData(true, 2, false)] // formerly went to the first selected result's folder
    [InlineData(false, 0, false)]
    [InlineData(false, 3, true)]
    public void Going_to_a_location_needs_exactly_one_search_result(bool goToLocation, int selected, bool allowed)
    {
        Assert.Equal(allowed, SearchForm.CanFinish(goToLocation ? SearchOutcome.GoToLocation : SearchOutcome.Download, selected));
    }
}

/// <summary>Navigation while work continues: previews usable from a modal module window, module window keys.</summary>
public sealed class NavigationOwnershipTests
{
    [Fact]
    public void A_preview_owned_by_another_window_is_replaced_by_one_the_asking_window_owns()
    {
        Sta.Run(() =>
        {
            using var hub = new Form();
            using var module = new Form();

            Assert.Equal(PreviewReuse.Recreate, PreviewPlacement.Decide(true, hub, module)); // the hub is disabled while the module is modal
            Assert.Equal(PreviewReuse.Recreate, PreviewPlacement.Decide(false, hub, module));
            Assert.Equal(PreviewReuse.BringForward, PreviewPlacement.Decide(true, module, module));
            Assert.Equal(PreviewReuse.ShowAgain, PreviewPlacement.Decide(false, module, module));
            Assert.Equal(PreviewReuse.Recreate, PreviewPlacement.Decide(true, null, module));
        });
    }

    [Fact]
    public void A_module_window_is_prepared_once_with_its_context_and_keys()
    {
        Sta.Run(() =>
        {
            using var session = NavigationRig.Session(profileName: "N");
            using var form = ModuleWindow.Prepare(new Form { Text = "T" }, session);

            Assert.Equal("T – N (admin)", form.Text);
            Assert.True(form.KeyPreview);
            Assert.Equal(Keys.Control | Keys.Shift | Keys.T, ModuleWindow.OperationsKey);
            Assert.Equal(Keys.F1, ModuleWindow.HelpKey);
            Assert.Equal(session.Transport.Endpoint, SessionWindows.ContextOf(form)!.Route);
        });
    }
}

/// <summary>Application preferences, separate from NAS administration.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class AppPreferencesTests
{
    [Fact]
    public void The_window_is_labelled_cancellable_and_saves_only_a_changed_language()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            var saved = new List<string>();
            using var unchanged = NavigationRig.Created(new AppPreferencesForm("pl", code =>
            {
                saved.Add(code);
                return new Core.Common.SettingsSaveResult(Core.Common.SettingsSaveStatus.Saved);
            }));

            Assert.Equal("Ustawienia programu", unchanged.Text);
            Assert.NotNull(unchanged.AcceptButton);
            Assert.NotNull(unchanged.CancelButton);
            Assert.Equal(1, unchanged.LanguageBox.SelectedIndex);
            var label = NavigationRig.All(unchanged).OfType<Label>().First();
            Assert.True(label.UseMnemonic);
            Assert.Equal(unchanged.LanguageBox.TabIndex, label.TabIndex + 1);
            Assert.Equal(Strings.LanguageName, unchanged.LanguageBox.AccessibleName);
            Assert.Contains(NavigationRig.All(unchanged).OfType<TextBox>(), t => t.ReadOnly && t.TabStop && t.Text.Contains("Plik > Zmień profil", StringComparison.Ordinal));
            unchanged.Save();
            Assert.Empty(saved);
            Assert.Equal(DialogResult.OK, unchanged.DialogResult);
            Assert.False(unchanged.LanguageChanged);

            using var changed = NavigationRig.Created(new AppPreferencesForm("pl", code =>
            {
                saved.Add(code);
                return new Core.Common.SettingsSaveResult(Core.Common.SettingsSaveStatus.Saved);
            }));
            changed.LanguageBox.SelectedIndex = 2;
            changed.Save();
            Assert.Equal(["en"], saved);
            Assert.True(changed.LanguageChanged);

            using var failing = NavigationRig.Created(new AppPreferencesForm("system", _ => new Core.Common.SettingsSaveResult(Core.Common.SettingsSaveStatus.Failed, "disk")));
            failing.LanguageBox.SelectedIndex = 1;
            failing.Save();
            Assert.Equal(DialogResult.None, failing.DialogResult);
            Assert.False(failing.LanguageChanged);
            Assert.NotEqual(Strings.PrefsScope, failing.StatusText);
        });
    }
}
