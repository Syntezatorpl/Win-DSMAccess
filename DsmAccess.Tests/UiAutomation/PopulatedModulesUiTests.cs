using System.Windows.Automation;

namespace DsmAccess.Tests.UiAutomation;

/// <summary>
/// The screens judged WITH data. The walk of the empty mock (<see cref="AllModulesUiTests"/>) proves that a screen opens; it cannot show what a
/// screen reader user meets in a populated table, in a disabled command, in a destructive question or in a secret field. These tests sign in to the
/// loopback mock with the populated fixture (<see cref="PopulatedMockData"/>) and check, with the keyboard only:
/// the table role, its column headers and the cells of every row; which commands the selected row allows; that a destructive question starts on Cancel,
/// that Enter and Esc do not delete and that the focus returns to the list; that a validation message ends with the focus on the faulty field and a
/// focusable read-only summary; and, in the new-account form, that a generated password never leaves the password control, that "Pokaż hasło" states
/// what it does, and that a deliberately revealed test password stays out of every diagnostic (<see cref="UiaSecretPolicy"/>, <see cref="UiaLeakScan"/>).
/// Rules that these tests keep: never press a copy command (the clipboard belongs to the user), never read the value of a password control, create
/// nothing on the mock. They need an isolated, interactive desktop session; the framework reports them as SKIPPED when DSMACCESS_SKIP_UI_TESTS=1.
/// What a screen reader says for any of this is a manual check, never an assertion here.
/// </summary>
[Trait("Category", "UI")]
[Collection(UiAutomationCollection.Name)]
public sealed class PopulatedModulesUiTests
{
    /// <summary>The disposable password the test types into the revealed field (never a real credential).</summary>
    private const string RevealedPassword = "Tajne!Haslo-9x";

    private static readonly string[] DownloadHeaders = ["Nazwa", "Stan", "Postęp", "Rozmiar", "Szybkość pobierania", "Szybkość wysyłania", "Folder docelowy"];

    private static readonly string[] UserHeaders = ["Nazwa", "Stan", "Administrator", "Adres e-mail", "Opis", "Grupy"];

    // ---------------------------------------------------------------- Download Station

    [UiFact]
    public void Download_station_shows_its_table_states_and_a_destructive_question_that_defaults_to_cancel()
    {
        Run((uia, session, problems) =>
        {
            var hub = UiFlow.SignIn(uia, session.Server);
            var window = UiFlow.OpenModule(uia, hub, "Download Station");
            UiaDriver.WaitUntil(() => UiaDriver.ListItemNames(UiaDriver.RequireList(window, "Pobrania")).Count == PopulatedMockData.Downloads.Count, "the three downloads are listed");

            // Role, name, headers and cells of the populated table.
            var list = UiaDriver.RequireList(window, "Pobrania");
            if (list.Current.ControlType != ControlType.Table && list.Current.ControlType != ControlType.List)
            {
                problems.Add($"Download Station: lista ma rolę {list.Current.ControlType.ProgrammaticName}, oczekiwano tabeli lub listy.");
            }

            var rows = UiaDriver.ListItemNames(list);
            foreach (var download in PopulatedMockData.Downloads.Where(d => !rows.Any(r => r.Contains(d.Title, StringComparison.Ordinal))))
            {
                problems.Add($"Download Station: wiersz pobrania \"{download.Title}\" nie jest dostępny pod nazwą zawierającą jego tytuł; wiersze: [{string.Join(" | ", rows)}]");
            }

            WindowsUiWalkthroughTests.CheckTable(list, "Download Station", problems, DownloadHeaders, minimumCells: DownloadHeaders.Length - 2);
            WindowsUiWalkthroughTests.CheckNoSecretsExposed(uia, "Download Station", problems, WindowsUiWalkthroughTests.LoginPassword, MockDsmServer.ValidOtp);

            // States follow the selected row (the second download is paused: it can be resumed, not paused).
            UiaDriver.FocusByName(window, "Pobrania");
            Keyboard.Press(Key.Home);
            Keyboard.Press(Key.Down);
            UiaDriver.WaitUntil(() => UiFlow.IsEnabled(window, ControlType.Button, "Wznów pobranie"), "Resume is available for a paused download");
            if (UiFlow.IsEnabled(window, ControlType.Button, "Wstrzymaj pobranie"))
            {
                problems.Add("Download Station: \"Wstrzymaj\" jest dostępne dla wstrzymanego pobrania.");
            }

            // Destructive question: Delete asks; the question starts on Cancel; Enter cancels; the focus returns to the list; nothing is sent.
            AskToDelete(uia, window, out var question);
            var first = UiaDriver.FocusedName();
            if (first != "Anuluj")
            {
                problems.Add($"Pytanie o usunięcie: fokus startuje na \"{first}\", oczekiwano \"Anuluj\".");
            }

            Keyboard.Press(Key.Enter);
            uia.WaitForWindowClosed(t => t == "Usunąć zaznaczone pobrania?", "the question closes on Enter");
            UiaDriver.Activate(window);
            UiaDriver.WaitUntil(() => UiaDriver.FocusedName() == "Pobrania", "focus returns to the list after Enter on the question");
            if (session.Server.For("SYNO.DownloadStation.Task", "delete").Count != 0)
            {
                problems.Add("Pytanie o usunięcie: Enter usunął pobranie.");
            }

            // Esc is the same answer.
            AskToDelete(uia, window, out question);
            Keyboard.Press(Key.Escape);
            uia.WaitForWindowClosed(t => t == "Usunąć zaznaczone pobrania?", "the question closes on Esc");
            UiaDriver.Activate(window);
            UiaDriver.WaitUntil(() => UiaDriver.FocusedName() == "Pobrania", "focus returns to the list after Esc on the question");
            if (session.Server.For("SYNO.DownloadStation.Task", "delete").Count != 0)
            {
                problems.Add("Pytanie o usunięcie: Esc usunął pobranie.");
            }

            // Only an explicit move to the action and Space removes it, exactly the selected download.
            AskToDelete(uia, window, out question);
            UiaDriver.FocusByName(question, "Usuń");
            Keyboard.Press(Key.Space);
            UiaDriver.WaitUntil(() => session.Server.For("SYNO.DownloadStation.Task", "delete").Count == 1, "the explicit removal reaches the NAS", TimeSpan.FromSeconds(15));
            var sent = session.Server.For("SYNO.DownloadStation.Task", "delete")[0];
            if (sent.Params.GetValueOrDefault("id") != "dbid_2")
            {
                problems.Add("Pytanie o usunięcie: usunięto inne pobranie niż zaznaczone.");
            }

            UiaDriver.Activate(window);
            Keyboard.Press(Key.Escape);
            uia.WaitForWindowClosed(t => t.StartsWith("Download Station – ", StringComparison.Ordinal), "Download Station closes on Esc");
        });
    }

    [UiFact]
    public void A_refused_new_download_puts_the_focus_on_the_faulty_field_and_keeps_a_focusable_summary()
    {
        Run((uia, session, problems) =>
        {
            var hub = UiFlow.SignIn(uia, session.Server);
            var window = UiFlow.OpenModule(uia, hub, "Download Station");
            UiaDriver.WaitUntil(() => UiaDriver.ListItemNames(UiaDriver.RequireList(window, "Pobrania")).Count > 0, "downloads are listed");

            UiaDriver.FocusByName(window, "Dodaj pobranie");
            Keyboard.Press(Key.Space);
            var dialog = uia.WaitForWindow(t => t == "Dodaj pobranie", "the new-download form");
            UiaDriver.Activate(dialog);
            UiaDriver.FocusByName(dialog, "Dodaj");
            Keyboard.Press(Key.Space); // nothing typed: the address is missing

            if (!UiFlow.AnswerMessageBox(uia))
            {
                problems.Add("Nowe pobranie: brak komunikatu o brakującym adresie.");
            }

            UiaDriver.Activate(dialog);
            UiaDriver.WaitUntil(() => UiaDriver.FocusedName() == "Adres pliku lub link magnet", "focus moves to the faulty field after the message");
            var summary = UiaDriver.Find(dialog, ControlType.Edit, "Błędy formularza");
            if (summary is null)
            {
                problems.Add("Nowe pobranie: brak podsumowania błędów formularza.");
            }
            else if (!summary.Current.IsKeyboardFocusable || !(summary.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) && ((ValuePattern)pattern).Current.IsReadOnly))
            {
                problems.Add("Nowe pobranie: podsumowanie błędów musi być fokusowalnym polem tylko do odczytu.");
            }

            if (session.Server.For("SYNO.DownloadStation.Task", "create").Count != 0)
            {
                problems.Add("Nowe pobranie: wysłano żądanie mimo brakującego adresu.");
            }

            // Nothing was typed: Esc closes without a question and the focus returns to the command that opened the form.
            Keyboard.Press(Key.Escape);
            uia.WaitForWindowClosed(t => t == "Dodaj pobranie", "the form closes on Esc");
            UiaDriver.Activate(window);
            UiaDriver.WaitUntil(() => UiaDriver.FocusedName() == "Dodaj pobranie", "focus returns to the command that opened the form");
            Keyboard.Press(Key.Escape);
            uia.WaitForWindowClosed(t => t.StartsWith("Download Station – ", StringComparison.Ordinal), "Download Station closes on Esc");
        });
    }

    // ---------------------------------------------------------------- accounts and their secrets

    [UiFact]
    public void The_new_account_form_keeps_generated_and_revealed_passwords_out_of_the_tree_and_out_of_every_diagnostic()
    {
        Run((uia, session, problems) =>
        {
            var hub = UiFlow.SignIn(uia, session.Server);
            var window = UiFlow.OpenModule(uia, hub, "Administracja NAS");
            UiaDriver.WaitUntil(() => UiaDriver.ListItemNames(UiaDriver.RequireList(window, "Użytkownicy")).Count == PopulatedMockData.Accounts.Count, "the three accounts are listed");
            WindowsUiWalkthroughTests.CheckTable(UiaDriver.RequireList(window, "Użytkownicy"), "Administracja NAS / Użytkownicy", problems, UserHeaders, minimumCells: UserHeaders.Length - 1);

            UiaDriver.FocusByName(window, "Nowy użytkownik");
            Keyboard.Press(Key.Space);
            var dialog = uia.WaitForWindow(t => t == "Nowy użytkownik", "the new-account form");
            UiaDriver.Activate(dialog);
            string[] secretFields = ["Hasło", "Potwierdź hasło"];

            // Masked at opening; the reveal command says what it will do.
            AssertMasked(dialog, secretFields, "Nowy użytkownik (po otwarciu)", problems);
            AssertRevealButton(dialog, "Pokaż hasło", "Nowy użytkownik (po otwarciu)", problems);

            // Generating fills both fields, leaves them password controls and the command unchanged; the message about it is answered with Enter.
            UiaDriver.FocusByName(dialog, "Generuj hasło");
            Keyboard.Press(Key.Space);
            if (!UiFlow.AnswerMessageBox(uia))
            {
                problems.Add("Nowy użytkownik: brak komunikatu po wygenerowaniu hasła.");
            }

            UiaDriver.Activate(dialog);
            AssertMasked(dialog, secretFields, "Nowy użytkownik (po wygenerowaniu)", problems);
            AssertRevealButton(dialog, "Pokaż hasło", "Nowy użytkownik (po wygenerowaniu)", problems);
            WindowsUiWalkthroughTests.CheckNoSecretsExposed(uia, "Nowy użytkownik (po wygenerowaniu)", problems, WindowsUiWalkthroughTests.LoginPassword);

            // Replace the generated text by a known test password (typing removes the "never seen" flag), so a leak can be searched for.
            foreach (var field in secretFields)
            {
                UiaDriver.FocusByName(dialog, field);
                Keyboard.Chord(Key.Control, Key.A);
                Keyboard.Press(Key.Delete);
                Keyboard.Type(RevealedPassword);
            }

            // Explicit reveal: the state is stated, the fields stop being password controls, and the diagnostics still do not contain the text.
            UiaDriver.FocusByName(dialog, "Pokaż hasło");
            Keyboard.Press(Key.Space);
            UiaDriver.WaitUntil(() => UiaDriver.Find(dialog, ControlType.Button, "Ukryj hasło") is not null, "the command now says Hide password");
            foreach (var field in secretFields)
            {
                if (UiaDriver.Require(dialog, ControlType.Edit, field).Current.IsPassword)
                {
                    problems.Add($"Nowy użytkownik (po odsłonięciu): pole \"{field}\" nadal zgłasza IsPassword mimo odsłonięcia.");
                }
            }

            var report = UiaDiagnostics.DescribeEdits(uia.Nodes(ControlType.Edit), new UiaRedactor()); // a redactor that knows nothing: only the policy protects
            if (report.Contains(RevealedPassword, StringComparison.Ordinal))
            {
                problems.Add("Nowy użytkownik (po odsłonięciu): opis pól zawiera odsłonięte hasło.");
            }

            WindowsUiWalkthroughTests.CheckNoSecretsExposed(uia, "Nowy użytkownik (po odsłonięciu)", problems, RevealedPassword, WindowsUiWalkthroughTests.LoginPassword);

            // Hiding returns both fields to password controls.
            UiaDriver.FocusByName(dialog, "Ukryj hasło");
            Keyboard.Press(Key.Space);
            UiaDriver.WaitUntil(() => UiaDriver.Find(dialog, ControlType.Button, "Pokaż hasło") is not null, "the command says Show password again");
            AssertMasked(dialog, secretFields, "Nowy użytkownik (po ukryciu)", problems);

            // Leave the form unchanged (cleared), so Esc closes it without a discard question; nothing was created.
            foreach (var field in secretFields)
            {
                UiaDriver.FocusByName(dialog, field);
                Keyboard.Chord(Key.Control, Key.A);
                Keyboard.Press(Key.Delete);
            }

            UiaDriver.Activate(dialog);
            Keyboard.Press(Key.Escape);
            uia.WaitForWindowClosed(t => t == "Nowy użytkownik", "the form closes on Esc");
            UiaDriver.Activate(window);
            UiaDriver.WaitUntil(() => UiaDriver.FocusedName() == "Nowy użytkownik", "focus returns to the command that opened the form");
            if (session.Server.For("SYNO.Core.User", "create").Count != 0)
            {
                problems.Add("Nowy użytkownik: utworzono konto, choć formularz zamknięto.");
            }

            Keyboard.Press(Key.Escape);
            uia.WaitForWindowClosed(t => t.StartsWith("Administracja NAS – ", StringComparison.Ordinal), "the administration window closes on Esc");
        });
    }

    // ---------------------------------------------------------------- helpers

    private static void AskToDelete(UiaDriver uia, AutomationElement window, out AutomationElement question)
    {
        UiaDriver.Activate(window);
        UiaDriver.FocusByName(window, "Pobrania");
        Keyboard.Press(Key.Delete);
        question = uia.WaitForWindow(t => t == "Usunąć zaznaczone pobrania?", "the delete question");
        UiaDriver.Activate(question);
    }

    private static void AssertMasked(AutomationElement dialog, string[] fields, string screen, List<string> problems)
    {
        foreach (var field in fields)
        {
            if (!UiaDriver.Require(dialog, ControlType.Edit, field).Current.IsPassword)
            {
                problems.Add($"{screen}: pole \"{field}\" nie zgłasza IsPassword.");
            }
        }
    }

    private static void AssertRevealButton(AutomationElement dialog, string name, string screen, List<string> problems)
    {
        if (UiaDriver.Find(dialog, ControlType.Button, name) is null)
        {
            problems.Add($"{screen}: polecenie odsłonięcia nie nazywa się \"{name}\".");
        }
    }

    private static void Run(Action<UiaDriver, UiTestSession, List<string>> body)
    {
        using var secrets = UiaRedactor.Shared.Know(WindowsUiWalkthroughTests.LoginPassword, MockDsmServer.ValidOtp, RevealedPassword);
        using var session = UiTestSession.Start(new MockDsmServer(allModules: true, populated: new PopulatedMockData()));
        var problems = new List<string>();
        try
        {
            body(session.Uia, session, problems);
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException or ElementNotAvailableException)
        {
            problems.Add("Przerwano: " + UiaRedactor.Shared.Redact(ex.Message));
            problems.Add("Fokus: " + UiaDriver.DumpFocus());
            problems.Add("Pola tekstowe (bez wartości, poza polami stanu): " + session.Uia.DescribeEdits());
            problems.Add("Żądania do mocka: " + string.Join(", ", session.Server.Calls.Select(c => c.Api + "/" + c.Method)));
        }

        Assert.True(problems.Count == 0, UiaRedactor.Shared.Redact(Environment.NewLine + string.Join(Environment.NewLine, problems)));
    }
}
