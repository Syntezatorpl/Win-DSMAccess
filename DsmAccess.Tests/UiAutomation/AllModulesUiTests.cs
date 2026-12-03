using System.Windows.Automation;

namespace DsmAccess.Tests.UiAutomation;

/// <summary>
/// Opens every module screen of the hub (all 10 windows) against a mock that advertises every module API and answers any call with
/// an empty success, then checks on the live UI Automation tree of each screen (and each of its tab pages):
/// every interactive control has a non-empty, non-English name, Tab never lands on an unnamed element and cycles back,
/// and Esc closes the screen (CancelButton). Message boxes raised by the empty data are dismissed with Enter. The populated screens are walked by
/// <see cref="PopulatedModulesUiTests"/>; this walk only proves that every screen opens and is operable.
/// With DSMACCESS_SKIP_UI_TESTS=1 the test is reported as skipped (<see cref="UiTestGate"/>).
/// </summary>
[Trait("Category", "UI")]
[Collection(UiAutomationCollection.Name)] // one desktop, one keyboard: UI tests never run beside each other or beside any other test
public sealed class AllModulesUiTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly HashSet<string> EnglishNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Password", "User name", "Close", "Cancel", "Sign in", "Open", "Search", "Confirm", "Files", "File", "Help",
        "Actions", "Navigate", "Tools", "Modules", "Refresh", "Delete", "Create", "Settings", "Name", "Status", "Details",
        "Save", "Apply", "Add", "Remove", "Edit", "Start", "Stop", "Restart", "Install", "Uninstall", "Update",
    };

    private const string HubList = "Moduły";

    /// <summary>One hub entry per window (10 windows).</summary>
    private const int ModuleCount = 10;

    [UiFact]
    public void Every_module_screen_is_accessible_and_closes_with_Esc()
    {
        using var secrets = UiaRedactor.Shared.Know(WindowsUiWalkthroughTests.LoginPassword, MockDsmServer.ValidOtp);
        using var session = UiTestSession.Start(new MockDsmServer(allModules: true));
        var problems = new List<string>();
        var visited = new List<string>();
        try
        {
            RunAll(session.Uia, session.Server, problems, visited);
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException or ElementNotAvailableException)
        {
            problems.Add("Przerwano: " + UiaRedactor.Shared.Redact(ex.Message) + " Pola (bez wartości): " + session.Uia.DescribeEdits() + " Fokus: " + UiaDriver.DumpFocus() + " app pid=" + session.Process.Id);
        }

        foreach (var line in visited)
        {
            output.WriteLine(line);
        }

        Assert.True(visited.Count == ModuleCount, UiaRedactor.Shared.Redact($"Otwarto {visited.Count} z {ModuleCount} modułów:" + Environment.NewLine + string.Join(Environment.NewLine, visited) + Environment.NewLine + string.Join(Environment.NewLine, problems)));
        Assert.True(problems.Count == 0, UiaRedactor.Shared.Redact(Environment.NewLine + string.Join(Environment.NewLine, problems)));
    }

    private static void RunAll(UiaDriver uia, MockDsmServer server, List<string> problems, List<string> visited)
    {
        var login = uia.WaitForWindow(t => t == "DSM Access – logowanie", "login form");
        Thread.Sleep(700); // let the freshly started window settle before the first key press
        UiaDriver.Activate(login);
        UiaDriver.FocusByName(login, "Zapisany profil");
        Keyboard.Press(Key.Tab); // a real key press first: Win32 keyboard focus follows only after the window processed input
        UiaDriver.TypeInto(login, "Adres NAS-a", server.Address);
        UiaDriver.TypeInto(login, "Nazwa użytkownika", "tester");
        UiaDriver.TypeInto(login, "Hasło", WindowsUiWalkthroughTests.LoginPassword, verify: false);
        Keyboard.Press(Key.Enter);
        var http = uia.WaitForWindow(t => t == WindowsUiWalkthroughTests.HttpConsentTitle, "unencrypted HTTP consent dialog");
        UiaDriver.Activate(http);
        WindowsUiWalkthroughTests.AcceptHttpConsent(uia, http);
        var tfa = uia.WaitForWindow(t => t == "Kod 2FA", "2FA dialog");
        UiaDriver.Activate(tfa);
        UiaDriver.FocusByName(tfa, "Kod 2FA");
        Keyboard.Type(MockDsmServer.ValidOtp);
        Keyboard.Press(Key.Enter);

        var hub = uia.WaitForWindow(WindowsUiWalkthroughTests.IsHubTitle, "module hub");
        var hubTitle = hub.Current.Name;
        UiaDriver.Activate(hub);
        var moduleNames = UiaDriver.ListItemNames(UiaDriver.RequireList(hub, HubList));
        if (moduleNames.Count != ModuleCount)
        {
            problems.Add($"Hub pokazuje {moduleNames.Count} modułów zamiast {ModuleCount}: [{string.Join(", ", moduleNames)}]");
        }

        for (var index = 0; index < moduleNames.Count; index++)
        {
            var module = moduleNames[index];
            try
            {
                visited.Add(CheckModule(uia, hub, hubTitle, module, index, problems));
            }
            catch (Exception ex) when (ex is TimeoutException or InvalidOperationException or ElementNotAvailableException)
            {
                problems.Add($"{module}: {ex.Message}");
                RecoverToHub(uia, hubTitle);
            }
        }
    }

    private static string CheckModule(UiaDriver uia, AutomationElement hub, string hubTitle, string module, int index, List<string> problems)
    {
        UiaDriver.Activate(hub);
        UiaDriver.FocusByName(hub, HubList);
        Keyboard.Press(Key.Home);
        for (var i = 0; i < index; i++)
        {
            Keyboard.Press(Key.Down);
        }

        Keyboard.Press(Key.Enter);

        AutomationElement? screen = null;
        UiaDriver.WaitUntil(() =>
        {
            screen = uia.OpenWindows().FirstOrDefault(w => w.Current.Name != hubTitle && w.Current.ClassName != MessageBoxClass);
            return screen is not null;
        }, $"screen of module \"{module}\" to open");
        var title = screen!.Current.Name;
        Settle(uia);

        screen = uia.OpenWindows().FirstOrDefault(w => w.Current.Name == title) ?? throw new InvalidOperationException("screen closed by itself");
        UiaDriver.Activate(screen);
        var where = $"{module} [{title}]";

        var controlCount = Audit(screen, where, problems);
        var tabStops = TabWalk(where, problems);
        var pages = 0;

        // Every tab page of the screen, selected in turn.
        var tabs = screen.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem)).Cast<AutomationElement>().ToList();
        foreach (var tab in tabs)
        {
            var tabName = tab.Current.Name;
            if (tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var pattern))
            {
                ((SelectionItemPattern)pattern).Select();
                Settle(uia);
                UiaDriver.Activate(screen);
                controlCount += Audit(screen, $"{where} / zakładka \"{tabName}\"", problems);
                pages++;
            }
        }

        UiaDriver.Activate(screen);
        Keyboard.Press(Key.Escape);
        try
        {
            uia.WaitForWindowClosed(t => t == title, $"screen \"{title}\" to close on Esc", TimeSpan.FromSeconds(4));
        }
        catch (TimeoutException)
        {
            problems.Add($"{where}: Esc nie zamyka okna (brak CancelButton).");
            RecoverToHub(uia, hubTitle);
        }

        return $"{module} [{title}]: kontrolek={controlCount}, przystanków Tab={tabStops}, zakładek={pages}";
    }

    private const string MessageBoxClass = "#32770";

    /// <summary>Dismisses message boxes until none shows up for 1.5 s (empty mock data makes some screens complain).</summary>
    private static void Settle(UiaDriver uia)
    {
        var quietSince = DateTime.UtcNow;
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline && DateTime.UtcNow - quietSince < TimeSpan.FromMilliseconds(1500))
        {
            var box = uia.OpenWindows().FirstOrDefault(w => w.Current.ClassName == MessageBoxClass);
            if (box is not null)
            {
                UiaDriver.Activate(box);
                Keyboard.Press(Key.Enter);
                Thread.Sleep(300);
                quietSince = DateTime.UtcNow;
            }
            else
            {
                Thread.Sleep(150);
            }
        }
    }

    private static void RecoverToHub(UiaDriver uia, string hubTitle)
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            var stray = uia.OpenWindows().FirstOrDefault(w => w.Current.Name != hubTitle && w.Current.Name != "DSM Access – logowanie");
            if (stray is null)
            {
                return;
            }

            UiaDriver.Activate(stray);
            Keyboard.Chord(Key.Alt, Key.F4);
            Thread.Sleep(400);
        }
    }

    private static int Audit(AutomationElement screen, string where, List<string> problems)
    {
        var controls = UiaDriver.InteractiveControls(screen);
        foreach (var control in controls)
        {
            if (string.IsNullOrWhiteSpace(control.Name))
            {
                problems.Add($"{where}: kontrolka bez nazwy dostępności: {control.Type.ProgrammaticName}");
            }
            else if (EnglishNames.Contains(control.Name))
            {
                problems.Add($"{where}: nazwa nie jest polska: {control}");
            }

            // By purpose, not by one word: a writable field for a password or an encryption key must be a password control.
            if (control.Type == ControlType.Edit && !control.IsReadOnly && UiaSecretPolicy.MustBeMasked(control.Name) && !control.IsPassword)
            {
                problems.Add($"{where}: pole sekretu nie zgłasza IsPassword: {control}");
            }
        }

        return controls.Count;
    }

    /// <summary>Tab through the screen: every stop must have a name and the order must come back to its starting point.</summary>
    private static int TabWalk(string where, List<string> problems)
    {
        var names = new List<string?> { UiaDriver.FocusedName() };
        var wrapped = false;
        for (var step = 0; step < 80 && !wrapped; step++)
        {
            var before = names[^1];
            Keyboard.Press(Key.Tab);
            var deadline = DateTime.UtcNow.AddMilliseconds(1500);
            string? current;
            do
            {
                Thread.Sleep(80);
                current = UiaDriver.FocusedName();
            }
            while (current == before && DateTime.UtcNow < deadline);

            if (string.IsNullOrWhiteSpace(current))
            {
                problems.Add($"{where}: Tab ląduje na elemencie bez nazwy po \"{before}\".");
                return names.Count;
            }

            wrapped = current == names[0];
            names.Add(current);
        }

        if (!wrapped)
        {
            problems.Add($"{where}: Tab nie wraca do pierwszej kontrolki w 80 krokach (pułapka klawiaturowa?): [{string.Join(" > ", names)}]");
        }
        else if (names.Count < 3)
        {
            problems.Add($"{where}: Tab odwiedza mniej niż 2 kontrolki: [{string.Join(" > ", names)}]");
        }

        return names.Count - 1;
    }
}
