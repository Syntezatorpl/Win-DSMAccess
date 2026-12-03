using System.Diagnostics;
using System.Text;
using System.Windows.Automation;

namespace DsmAccess.Tests.UiAutomation;

/// <summary>
/// End-to-end accessibility check of the compiled dsm-access.exe against an in-process mock DSM:
/// walks the live Windows UI Automation tree of the login form, the 2FA dialog, the module hub, the File Station form
/// and the new-folder prompt, and drives the whole flow with the keyboard only.
/// Needs an isolated, interactive, unlocked desktop session (real SendInput + foreground window). With DSMACCESS_SKIP_UI_TESTS=1 the test is reported
/// as SKIPPED by the framework and nothing is started (<see cref="UiTestGate"/>). Secrets of this test (the typed password and the one-time codes)
/// are registered with <see cref="UiaRedactor"/> and never read into any message (<see cref="UiaSecretPolicy"/>).
/// </summary>
[Trait("Category", "UI")]
[Collection(UiAutomationCollection.Name)] // one desktop, one keyboard: UI tests never run beside each other or beside any other test
public sealed class WindowsUiWalkthroughTests
{
    /// <summary>The test password typed on the sign-in form (a disposable fixture value, never a real credential).</summary>
    internal const string LoginPassword = "Sekret!23";

    internal const string WrongOtp = "000000";

    // Names that would reveal an English (untranslated) UI while the program runs with uiLanguage = "pl".
    private static readonly HashSet<string> EnglishNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Password", "User name", "Username", "Close", "Cancel", "Sign in", "Open", "Search", "Confirm", "Files",
        "File", "Help", "Actions", "Navigate", "Tools", "Modules", "Saved profile", "Delete profile", "NAS address",
        "Status", "Remember", "Remember password", "Save profile", "Keep me signed in after closing", "Forget sign-in data",
        "Resume session", "Previous page", "Next page", "New folder", "Current path", "Language",
    };

    private static readonly HashSet<ControlType> KeyboardTypes = [ControlType.Edit, ControlType.Button, ControlType.CheckBox, ControlType.ComboBox, ControlType.List, ControlType.Table];

    internal const string LoginTitle = "DSM Access – logowanie";

    internal const string HttpConsentTitle = "Połączenie bez szyfrowania";

    /// <summary>The hub's session box.</summary>
    internal const string HubSessionBox = "Stan sesji";

    /// <summary>The hub title: "DSM Access – &lt;NAS&gt; (tester)" (the sign-in form is "DSM Access – logowanie").</summary>
    internal static bool IsHubTitle(string title) =>
        title.StartsWith("DSM Access – ", StringComparison.Ordinal) && title.EndsWith("(tester)", StringComparison.Ordinal);

    /// <summary>
    /// Accepts the plain-HTTP consent for the loopback mock. Enter and Esc both mean "Anuluj" there, so the connect button is focused and
    /// pressed with Space, exactly as a keyboard user has to.
    /// </summary>
    internal static void AcceptHttpConsent(UiaDriver uia, AutomationElement dialog)
    {
        UiaDriver.FocusByName(dialog, "Połącz bez szyfrowania");
        Keyboard.Press(Key.Space);
        uia.WaitForWindowClosed(t => t == HttpConsentTitle, "HTTP consent dialog closed after connecting");
    }

    [UiFact]
    public void Polish_ui_is_fully_accessible_and_keyboard_operable_from_login_to_logout()
    {
        using var secrets = UiaRedactor.Shared.Know(LoginPassword, MockDsmServer.ValidOtp, WrongOtp);
        using var session = UiTestSession.Start(new MockDsmServer());
        var problems = new List<string>();
        try
        {
            RunWalkthrough(session.Uia, session.Server, session.Process, problems);
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException or ElementNotAvailableException)
        {
            problems.Add("Przerwano: " + UiaRedactor.Shared.Redact(ex.Message));
            problems.Add("Pola tekstowe (bez wartości, poza polami stanu): " + session.Uia.DescribeEdits());
            problems.Add("Żądania do mocka: " + string.Join(", ", session.Server.Calls.Select(c => c.Api + "/" + c.Method)));
        }

        Assert.True(problems.Count == 0, UiaRedactor.Shared.Redact(Environment.NewLine + string.Join(Environment.NewLine, problems)));
    }

    private static void RunWalkthrough(UiaDriver uia, MockDsmServer server, Process process, List<string> problems)
    {
        // ---------------------------------------------------------------- 1. login form
        var login = uia.WaitForWindow(t => t == LoginTitle, "login form (Polish title)");
        UiaDriver.Activate(login);
        AuditWindow(login, "Formularz logowania", problems,
            expectedNames:
            [
                "Zapisany profil", "Usuń profil", "Adres NAS-a", "Nazwa użytkownika", "Hasło", "Pokaż hasło", "Kod 2FA (OTP)",
                "Zapomnij dane logowania", "Zapisz profil", "Zapamiętaj hasło", "Zachowaj sesję po zamknięciu programu", "Zaufaj temu urządzeniu",
                "Język interfejsu", "Stan", "Zaloguj", "Secure SignIn", "Wznów sesję", "Zamknij",
            ],
            passwordNames: ["Hasło"]);
        CheckTabOrder(login, "Formularz logowania", problems,
        [
            "Zapisany profil", "Adres NAS-a", "Nazwa użytkownika", "Hasło", "Pokaż hasło", "Kod 2FA (OTP)",
            "Zapisz profil", "Zapamiętaj hasło", "Zachowaj sesję po zamknięciu programu", "Zaufaj temu urządzeniu",
            "Język interfejsu", "Stan", "Zaloguj", "Secure SignIn", "Zamknij",
        ]);

        // The typed test password is masked: the field says so (IsPassword) and nothing in the tree carries the text.
        UiaDriver.FocusByName(login, "Adres NAS-a");
        Keyboard.Type(server.Address);
        UiaDriver.FocusByName(login, "Nazwa użytkownika");
        Keyboard.Type("tester");
        UiaDriver.FocusByName(login, "Hasło");
        Keyboard.Type(LoginPassword);
        CheckNoSecretsExposed(uia, "Formularz logowania (hasło ukryte)", problems, LoginPassword);

        // "Pokaż hasło" reveals the password (IsPassword=false) and hides it again (IsPassword=true). While it is revealed the diagnostics must still not
        // contain it: the revealed field keeps its purpose (a password), so its value is neither read nor printed.
        UiaDriver.FocusByName(login, "Pokaż hasło");
        Keyboard.Press(Key.Space);
        UiaDriver.WaitUntil(() => !UiaDriver.Require(login, ControlType.Edit, "Hasło").Current.IsPassword, "password revealed after checking the box");
        // A redactor that knows no secret: only the policy (not reading the value) keeps the password out of the report.
        var revealedReport = UiaDiagnostics.DescribeEdits(uia.Nodes(ControlType.Edit), new UiaRedactor());
        if (revealedReport.Contains(LoginPassword, StringComparison.Ordinal))
        {
            problems.Add("Formularz logowania (hasło odsłonięte): opis pól zawiera wartość hasła.");
        }

        CheckNoSecretsExposed(uia, "Formularz logowania (hasło odsłonięte)", problems, LoginPassword);
        Keyboard.Press(Key.Space);
        UiaDriver.WaitUntil(() => UiaDriver.Require(login, ControlType.Edit, "Hasło").Current.IsPassword, "password hidden after unchecking the box");

        // ---------------------------------------------------------------- 2. sign in -> 2FA challenge
        UiaDriver.FocusByName(login, "Hasło");
        Keyboard.Press(Key.Enter); // AcceptButton = "Zaloguj"

        // The mock NAS is plain HTTP on loopback: the separate unencrypted-connection consent must appear before any credential is sent.
        var http = uia.WaitForWindow(t => t == HttpConsentTitle, "unencrypted HTTP consent dialog");
        UiaDriver.Activate(http);
        if (server.For("SYNO.API.Auth", "login").Any())
        {
            problems.Add("Okno zgody HTTP: logowanie wysłano przed zgodą na połączenie bez szyfrowania");
        }

        AuditWindow(http, "Okno zgody HTTP", problems,
            expectedNames: ["Ostrzeżenie", "Połącz bez szyfrowania", "Anuluj"],
            passwordNames: []);
        CheckTabOrder(http, "Okno zgody HTTP", problems, ["Ostrzeżenie", "Połącz bez szyfrowania", "Anuluj"]);
        AcceptHttpConsent(uia, http);

        var tfa = uia.WaitForWindow(t => t == "Kod 2FA", "2FA dialog");
        UiaDriver.Activate(tfa);
        AuditWindow(tfa, "Okno 2FA", problems,
            expectedNames: ["Kod 2FA", "Potwierdź", "Anuluj"],
            passwordNames: []);
        CheckTabOrder(tfa, "Okno 2FA", problems, ["Kod 2FA", "Potwierdź", "Anuluj"]);

        // A wrong code must produce a second challenge; the right one completes the sign-in.
        UiaDriver.FocusByName(tfa, "Kod 2FA");
        Keyboard.Type(WrongOtp);
        CheckNoSecretsExposed(uia, "Okno 2FA (kod wpisany)", problems, WrongOtp, LoginPassword);
        Keyboard.Press(Key.Enter);
        UiaDriver.WaitUntil(() => server.For("SYNO.API.Auth", "login").Count(c => c.Params.ContainsKey("otp_code")) >= 1, "first OTP attempt reaches the NAS");
        Thread.Sleep(800);
        var tfaAgain = uia.WaitForWindow(t => t == "Kod 2FA", "second 2FA dialog after a wrong code");
        UiaDriver.Activate(tfaAgain);
        UiaDriver.FocusByName(tfaAgain, "Kod 2FA");
        Keyboard.Type(MockDsmServer.ValidOtp);
        CheckNoSecretsExposed(uia, "Okno 2FA (drugi kod wpisany)", problems, MockDsmServer.ValidOtp, WrongOtp, LoginPassword);
        Keyboard.Press(Key.Enter);

        // ---------------------------------------------------------------- 3. main hub
        // The hub title names the NAS and the account ("DSM Access – <NAS> (<account>)"); the session box follows the list.
        var hub = uia.WaitForWindow(IsHubTitle, "module hub");
        UiaDriver.Activate(hub);
        CheckNoSecretsExposed(uia, "Hub modułów", problems, LoginPassword, MockDsmServer.ValidOtp, WrongOtp);
        AuditWindow(hub, "Hub modułów", problems,
            expectedNames: ["Menu główne", "Plik", "Operacje", "Pomoc", "Moduły", HubSessionBox, "Otwórz", "Zakończ"],
            passwordNames: []);
        CheckTabOrder(hub, "Hub modułów", problems, ["Moduły", HubSessionBox, "Otwórz", "Zakończ"]);
        var modules = UiaDriver.ListItemNames(UiaDriver.RequireList(hub, "Moduły"));
        if (!modules.SequenceEqual(["Pliki"]))
        {
            problems.Add($"Hub modułów: oczekiwano jedynego modułu 'Pliki', jest: [{string.Join(", ", modules)}]");
        }

        // ---------------------------------------------------------------- 4. File Station
        UiaDriver.FocusByName(hub, "Moduły");
        Keyboard.Press(Key.Home);
        Keyboard.Press(Key.Enter);
        var files = uia.WaitForWindow(t => t.StartsWith("Pliki – ", StringComparison.Ordinal) && t.EndsWith("(tester)", StringComparison.Ordinal), "File Station form");
        UiaDriver.Activate(files);
        UiaDriver.WaitUntil(() => UiaDriver.ListItemNames(UiaDriver.RequireList(files, "Elementy")).Contains(MockDsmServer.ShareName), "shared folder listed");
        AuditWindow(files, "File Station", problems,
            expectedNames:
            [
                "Menu modułu Pliki", "Akcje", "Nawigacja", "Narzędzia", "Bieżąca ścieżka", "Elementy", "Stan listy",
                "Poprzednia strona", "Następna strona", "Otwórz lub pobierz", "Zamknij",
            ],
            passwordNames: []);
        // Previous/next page are disabled on a single page, so they are skipped by Tab. The list status is a read-only box and a tab stop
        // (read-only outputs stay reachable with Tab).
        CheckTabOrder(files, "File Station", problems,
            ["Bieżąca ścieżka", "Elementy", "Stan listy", "Otwórz lub pobierz", "Zamknij"]);

        // The table exposes its column headers and every row exposes its cells (names alone do not prove a table).
        CheckTable(UiaDriver.RequireList(files, "Elementy"), "File Station", problems, ["Nazwa", "Rozmiar", "Typ", "Data modyfikacji"], minimumCells: 2);

        // Enter the shared folder.
        UiaDriver.FocusByName(files, "Elementy");
        Keyboard.Press(Key.Home);
        Keyboard.Press(Key.Enter);
        var pathBox = UiaDriver.Require(files, ControlType.Edit, "Bieżąca ścieżka");
        UiaDriver.WaitUntil(() => UiaDriver.ValueOf(pathBox) == "/" + MockDsmServer.ShareName, "path box shows /docs");
        UiaDriver.WaitUntil(() => UiaDriver.ListItemNames(UiaDriver.RequireList(files, "Elementy")).Contains("notatki.txt"), "folder content listed");

        // ---------------------------------------------------------------- 5. create a folder (Ctrl+N)
        UiaDriver.FocusByName(files, "Elementy");
        Keyboard.Chord(Key.Control, Key.N);
        // The prompt names its frozen target folder.
        var prompt = uia.WaitForWindow(t => t == "Nowy folder w /" + MockDsmServer.ShareName, "new-folder prompt naming /docs");
        UiaDriver.Activate(prompt);
        AuditWindow(prompt, "Okno nowego folderu", problems,
            expectedNames: ["Nazwa folderu", "OK", "Anuluj"],
            passwordNames: []);
        CheckTabOrder(prompt, "Okno nowego folderu", problems, ["Nazwa folderu", "OK", "Anuluj"]);
        UiaDriver.FocusByName(prompt, "Nazwa folderu");
        const string newFolder = "Raporty 2026";
        Keyboard.Type(newFolder);
        Keyboard.Press(Key.Enter);

        UiaDriver.WaitUntil(() => server.For("SYNO.FileStation.CreateFolder", "create").Count == 1, "CreateFolder reaches the NAS");
        var create = server.For("SYNO.FileStation.CreateFolder", "create")[0];
        if (!create.Params.GetValueOrDefault("folder_path", string.Empty).Contains("/docs") || !create.Params.GetValueOrDefault("name", string.Empty).Contains(newFolder))
        {
            problems.Add($"CreateFolder: nieoczekiwane parametry folder_path={create.Params.GetValueOrDefault("folder_path")}, name={create.Params.GetValueOrDefault("name")}");
        }

        UiaDriver.WaitUntil(() => UiaDriver.ListItemNames(UiaDriver.RequireList(files, "Elementy")).Contains(newFolder), "new folder visible in the listing");

        // ---------------------------------------------------------------- 6. back to the hub (Esc), sign out (Alt+P, W)
        UiaDriver.Activate(files);
        Keyboard.Press(Key.Escape); // CancelButton = "Zamknij"
        uia.WaitForWindowClosed(t => t.StartsWith("Pliki – ", StringComparison.Ordinal), "File Station closes on Esc");
        UiaDriver.Activate(hub);
        Keyboard.Chord(Key.Alt, Key.P); // &Plik
        Thread.Sleep(400);
        Keyboard.Press(Key.W); // &Wyloguj
        UiaDriver.WaitUntil(() => server.For("SYNO.API.Auth", "logout").Count >= 1, "logout reaches the NAS");
        var loginAgain = uia.WaitForWindow(t => t == LoginTitle, "login form after sign-out");
        UiaDriver.Activate(loginAgain);
        Keyboard.Press(Key.Escape); // CancelButton = "Zamknij" -> the program exits
        UiaDriver.WaitUntil(() => process.HasExited, "program exits after closing the login form");

        // The sequence of API calls proves the mock was driven by the real flow.
        var logins = server.For("SYNO.API.Auth", "login");
        if (logins.Count != 3 || logins[0].Params.ContainsKey("otp_code") || logins[1].Params.GetValueOrDefault("otp_code") != "000000"
            || logins[2].Params.GetValueOrDefault("otp_code") != MockDsmServer.ValidOtp)
        {
            problems.Add($"Przebieg logowania 2FA: oczekiwano 3 żądań (bez OTP, zły OTP, dobry OTP), jest {logins.Count}.");
        }

        if (server.For("SYNO.API.Info", "query").Count == 0)
        {
            problems.Add("Aplikacja nie wywołała SYNO.API.Info.");
        }
    }

    // ---------------------------------------------------------------- assertions

    internal static void AuditWindow(AutomationElement window, string screen, List<string> problems, string[] expectedNames, string[] passwordNames)
    {
        var controls = UiaDriver.InteractiveControls(window);

        foreach (var control in controls)
        {
            if (string.IsNullOrWhiteSpace(control.Name))
            {
                problems.Add($"{screen}: kontrolka bez nazwy dostępności: {control.Type.ProgrammaticName}");
            }
            else if (EnglishNames.Contains(control.Name))
            {
                problems.Add($"{screen}: nazwa nie jest polska: {control}");
            }

            var shouldBePassword = control.Type == ControlType.Edit && passwordNames.Contains(control.Name);
            if (control.Type == ControlType.Edit && control.IsPassword != shouldBePassword)
            {
                problems.Add($"{screen}: {control} ma IsPassword={control.IsPassword}, oczekiwano {shouldBePassword}");
            }

            if (KeyboardTypes.Contains(control.Type)
                && control.IsEnabled && !control.IsFocusable)
            {
                problems.Add($"{screen}: aktywna kontrolka nie jest dostępna z klawiatury: {control}");
            }
        }

        foreach (var password in passwordNames)
        {
            if (!controls.Any(c => c.Type == ControlType.Edit && c.Name == password && c.IsPassword))
            {
                problems.Add($"{screen}: pole hasła \"{password}\" nie zgłasza IsPassword=true");
            }
        }

        var names = controls.Select(c => c.Name).ToHashSet();
        foreach (var expected in expectedNames.Where(e => !names.Contains(e)))
        {
            problems.Add($"{screen}: w drzewie UI Automation brakuje kontrolki \"{expected}\". Jest: {Describe(controls)}");
        }
    }

    /// <summary>
    /// A populated table must expose its column headers (in order) and, for each row, its cells. The cell values are not read here; the
    /// header names and the number of cells are structural. Without a Table pattern the headers come from the header items.
    /// </summary>
    internal static void CheckTable(AutomationElement list, string screen, List<string> problems, string[] expectedHeaders, int minimumCells)
    {
        var headers = UiaDriver.ColumnHeaders(list);
        // A sorted column carries its state in the header text ("Nazwa (rosnąco)"); the name itself must still start the header.
        if (headers.Count < expectedHeaders.Length || !expectedHeaders.Select((h, i) => headers[i].StartsWith(h, StringComparison.Ordinal)).All(ok => ok))
        {
            problems.Add($"{screen}: tabela nie udostępnia nagłówków kolumn [{string.Join(", ", expectedHeaders)}]; jest: [{string.Join(", ", headers)}]");
        }

        var rows = list.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)).Cast<AutomationElement>().ToList();
        if (rows.Count == 0)
        {
            problems.Add($"{screen}: tabela nie ma wierszy (oczekiwano wypełnionych danych).");
        }

        foreach (var row in rows)
        {
            var cells = row.FindAll(TreeScope.Children, Condition.TrueCondition).Count;
            if (cells < minimumCells)
            {
                problems.Add($"{screen}: wiersz \"{row.Current.Name}\" udostępnia {cells} komórek, oczekiwano co najmniej {minimumCells}.");
            }
        }
    }

    /// <summary>
    /// No name, help text, status, automation id or (non-secret-purpose) value anywhere in the app's UIA tree may contain a test secret. Only the place
    /// and the property are reported, never the text (<see cref="UiaLeakScan"/>).
    /// </summary>
    internal static void CheckNoSecretsExposed(UiaDriver uia, string screen, List<string> problems, params string?[] secrets)
    {
        foreach (var finding in UiaLeakScan.Find(uia.LeakProbes(), secrets))
        {
            problems.Add($"{screen}: {finding}");
        }
    }

    internal static void CheckTabOrder(AutomationElement window, string screen, List<string> problems, string[] expected)
    {
        var visited = UiaDriver.TabCycle(window, expected);
        var wanted = expected.Append(expected[0]).Cast<string?>().ToList(); // Tab wraps around to the first control
        if (!visited.SequenceEqual(wanted))
        {
            problems.Add($"{screen}: kolejność Tab. Oczekiwano: [{string.Join(" > ", wanted)}], jest: [{string.Join(" > ", visited.Select(v => v ?? "(brak)"))}]");
        }
    }

    private static string Describe(IEnumerable<ControlInfo> controls)
    {
        var builder = new StringBuilder();
        foreach (var control in controls)
        {
            builder.Append(control).Append("; ");
        }

        return builder.ToString();
    }

    internal static string LocateExecutable()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable("DSMACCESS_EXE");
        if (!string.IsNullOrEmpty(fromEnvironment))
        {
            return fromEnvironment;
        }

        // Test output is <solution>\DsmAccess.Tests\bin\<cfg>\net10.0-windows; the app is built beside it.
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var project = Path.Combine(directory.FullName, "DsmAccess.WinForms", "bin");
            if (Directory.Exists(project))
            {
                var candidate = Directory.EnumerateFiles(project, "dsm-access.exe", SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                if (candidate is not null)
                {
                    return candidate;
                }
            }
        }

        throw new FileNotFoundException("dsm-access.exe not found; build DsmAccess.WinForms or set DSMACCESS_EXE.");
    }
}
