using System.Diagnostics;
using System.Windows.Automation;

namespace DsmAccess.Tests.UiAutomation;

/// <summary>
/// End-to-end checks of the compiled app against the loopback mock: the forced password change dialog (native, masked, keyboard
/// operable, success only after the NAS) and the Secure SignIn verification number field. Same requirements as
/// <see cref="WindowsUiWalkthroughTests"/>: isolated, interactive unlocked desktop, no keyboard/mouse use while running; with DSMACCESS_SKIP_UI_TESTS=1 the
/// tests are reported as skipped (<see cref="UiTestGate"/>). Diagnostics never print edit values (they may hold passwords): see <see cref="UiaSecretPolicy"/>.
/// </summary>
[Trait("Category", "UI")]
[Collection(UiAutomationCollection.Name)]
public sealed class SignInFlowUiTests
{
    private const string PasswordChangeTitle = "Wymagana zmiana hasła";
    private const string VerifyNumberName = "Numer do wybrania na telefonie";
    private static readonly string[] Secrets = [MockDsmServer.OldPassword, MockDsmServer.NewPassword, MockDsmServer.RejectedPassword];

    [UiFact]
    public void Forced_password_change_is_keyboard_operable_and_succeeds_only_after_the_nas_confirms()
    {
        Run(MockLoginScenario.PasswordChange, (uia, server, _, problems) =>
        {
            var login = OpenLogin(uia, server);
            UiaDriver.TypeInto(login, "Hasło", MockDsmServer.OldPassword, verify: false);
            Keyboard.Press(Key.Enter); // AcceptButton = "Zaloguj"
            AcceptConsent(uia);

            // ------------------------------------------------ the dialog: names, masking, tab order
            var dialog = uia.WaitForWindow(t => t == PasswordChangeTitle, "password change dialog");
            UiaDriver.Activate(dialog);
            string[] fields = ["Nowe hasło", "Powtórz nowe hasło", "Stan", "Zmień hasło", "Anuluj"];
            WindowsUiWalkthroughTests.AuditWindow(dialog, "Okno zmiany hasła", problems, fields, passwordNames: ["Nowe hasło", "Powtórz nowe hasło"]);
            WindowsUiWalkthroughTests.CheckTabOrder(dialog, "Okno zmiany hasła", problems, fields);

            // ------------------------------------------------ mismatch: stays open, focus on the confirmation, nothing sent
            Replace(dialog, "Nowe hasło", MockDsmServer.NewPassword);
            Replace(dialog, "Powtórz nowe hasło", "Inne!");
            Keyboard.Press(Key.Enter);
            UiaDriver.WaitUntil(() => UiaDriver.FocusedName() == "Powtórz nowe hasło", "focus on the confirmation after a mismatch");
            UiaDriver.WaitUntil(() => StatusOf(dialog).Contains("nie są identyczne", StringComparison.Ordinal), "mismatch explained in the status field");
            if (server.For("SYNO.API.Auth", "reset").Count != 0)
            {
                problems.Add("Zmiana hasła: wysłano żądanie mimo niezgodnego potwierdzenia.");
            }

            CheckNoSecretsExposed(uia, "Okno zmiany hasła (niezgodność)", problems);

            // ------------------------------------------------ NAS refusal: the dialog comes back with the reason
            Replace(dialog, "Nowe hasło", MockDsmServer.RejectedPassword);
            Replace(dialog, "Powtórz nowe hasło", MockDsmServer.RejectedPassword);
            Keyboard.Press(Key.Enter);
            UiaDriver.WaitUntil(() => server.For("SYNO.API.Auth", "reset").Count == 1, "first reset reaches the NAS");
            AutomationElement? again = null;
            UiaDriver.WaitUntil(() =>
            {
                again = uia.OpenWindows().FirstOrDefault(w => w.Current.Name == PasswordChangeTitle && StatusOf(w).Contains("odrzucił", StringComparison.Ordinal));
                return again is not null;
            }, "dialog reopened with the NAS refusal");
            UiaDriver.Activate(again!);
            if (uia.OpenWindows().Any(w => WindowsUiWalkthroughTests.IsHubTitle(w.Current.Name)))
            {
                problems.Add("Zmiana hasła: sesja otwarta mimo odrzucenia hasła przez NAS.");
            }

            CheckNoSecretsExposed(uia, "Okno zmiany hasła (odrzucenie)", problems);

            // ------------------------------------------------ success: sign-in continues with the exact new password
            Replace(again!, "Nowe hasło", MockDsmServer.NewPassword);
            Replace(again!, "Powtórz nowe hasło", MockDsmServer.NewPassword);
            Keyboard.Press(Key.Enter);
            var hub = uia.WaitForWindow(WindowsUiWalkthroughTests.IsHubTitle, "module hub after the password change");
            UiaDriver.Activate(hub);
            CheckNoSecretsExposed(uia, "Hub po zmianie hasła", problems);

            var resets = server.For("SYNO.API.Auth", "reset").Select(c => c.Params.GetValueOrDefault("new_passwd")).ToList();
            if (!resets.SequenceEqual([MockDsmServer.RejectedPassword, MockDsmServer.NewPassword])
                || server.For("SYNO.API.Auth", "reset").Any(c => c.Params.GetValueOrDefault("passwd") != MockDsmServer.OldPassword))
            {
                problems.Add($"Zmiana hasła: oczekiwano 2 żądań reset (odrzucone, przyjęte) z dotychczasowym hasłem, jest {resets.Count}.");
            }

            var logins = server.For("SYNO.API.Auth", "login").Select(c => c.Params.GetValueOrDefault("passwd")).ToList();
            if (!logins.SequenceEqual([MockDsmServer.OldPassword, MockDsmServer.NewPassword]))
            {
                problems.Add($"Zmiana hasła: oczekiwano logowania starym, a potem dokładnie nowym hasłem; liczba logowań: {logins.Count}.");
            }
        });
    }

    [UiFact]
    public void Secure_signin_shows_the_first_number_in_a_focusable_field_and_cancel_revokes_once()
    {
        Run(MockLoginScenario.SecureSignIn, (uia, server, _, problems) =>
        {
            var login = OpenLogin(uia, server);
            UiaDriver.FocusByName(login, "Secure SignIn");
            Keyboard.Press(Key.Space);
            AcceptConsent(uia);
            UiaDriver.Activate(login);

            // The number of the very first answer must be shown in its own read-only field, which receives the focus.
            UiaDriver.WaitUntil(() => UiaDriver.Find(login, ControlType.Edit, VerifyNumberName) is { } e && UiaDriver.ValueOf(e) == "42",
                "verification number 42 shown");
            var field = UiaDriver.Require(login, ControlType.Edit, VerifyNumberName);
            if (field.Current.IsPassword || !field.Current.IsKeyboardFocusable)
            {
                problems.Add("Secure SignIn: pole numeru musi być zwykłym, fokusowalnym polem tylko do odczytu.");
            }

            if (field.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) && !((ValuePattern)pattern).Current.IsReadOnly)
            {
                problems.Add("Secure SignIn: pole numeru nie jest tylko do odczytu.");
            }

            UiaDriver.WaitUntil(() => UiaDriver.FocusedName() == VerifyNumberName, "focus moves to the number when it first appears");

            // Polling keeps returning the same number: the field must stay as it is.
            UiaDriver.WaitUntil(() => server.For("SYNO.SecureSignIn.Authenticator.Request", "status").Count >= 2, "a second poll", TimeSpan.FromSeconds(15));
            if (UiaDriver.ValueOf(UiaDriver.Require(login, ControlType.Edit, VerifyNumberName)) != "42")
            {
                problems.Add("Secure SignIn: numer zmienił się mimo tej samej odpowiedzi NAS-a.");
            }

            // Esc cancels the wait: exactly one revoke, the number disappears, focus returns to the Secure SignIn button.
            UiaDriver.Activate(login);
            Keyboard.Press(Key.Escape);
            UiaDriver.WaitUntil(() => server.For("SYNO.SecureSignIn.Authenticator.Request", "revoke").Count >= 1, "revoke reaches the NAS");
            UiaDriver.WaitUntil(() => UiaDriver.Find(login, ControlType.Edit, VerifyNumberName) is null, "number field hidden after cancel");

            // Re-activating restores the form's own focused control, so another window taking the foreground does not hide the result.
            UiaDriver.Activate(login);
            UiaDriver.WaitUntil(() => UiaDriver.FocusedName() == "Secure SignIn", "focus back on the Secure SignIn button");
            Thread.Sleep(1500);
            var revokes = server.For("SYNO.SecureSignIn.Authenticator.Request", "revoke").Count;
            if (revokes != 1)
            {
                problems.Add($"Secure SignIn: oczekiwano jednego revoke, jest {revokes}.");
            }

            if (server.For("SYNO.API.Auth", "login").Any(c => c.Params.ContainsKey("enable_device_token")))
            {
                problems.Add("Secure SignIn: zażądano zaufanego urządzenia bez zgody użytkownika.");
            }
        });
    }

    // ---------------------------------------------------------------- helpers

    private static void Run(MockLoginScenario scenario, Action<UiaDriver, MockDsmServer, Process, List<string>> body)
    {
        using var secrets = UiaRedactor.Shared.Know(Secrets);
        using var session = UiTestSession.Start(new MockDsmServer(scenario: scenario));
        var problems = new List<string>();
        try
        {
            body(session.Uia, session.Server, session.Process, problems);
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

    private static AutomationElement OpenLogin(UiaDriver uia, MockDsmServer server)
    {
        var login = uia.WaitForWindow(t => t == WindowsUiWalkthroughTests.LoginTitle, "login form");
        UiaDriver.Activate(login);
        UiaDriver.TypeInto(login, "Adres NAS-a", server.Address);
        UiaDriver.TypeInto(login, "Nazwa użytkownika", "tester");
        return login;
    }

    private static void AcceptConsent(UiaDriver uia)
    {
        var http = uia.WaitForWindow(t => t == WindowsUiWalkthroughTests.HttpConsentTitle, "unencrypted HTTP consent dialog");
        UiaDriver.Activate(http);
        WindowsUiWalkthroughTests.AcceptHttpConsent(uia, http);
    }

    /// <summary>Replaces the content of a (password) field with the keyboard only.</summary>
    private static void Replace(AutomationElement window, string name, string text)
    {
        UiaDriver.Activate(window);
        UiaDriver.FocusByName(window, name);
        Keyboard.Chord(Key.Control, Key.A);
        Keyboard.Press(Key.Delete);
        Keyboard.Type(text);
    }

    private static string StatusOf(AutomationElement dialog) =>
        UiaDriver.Find(dialog, ControlType.Edit, "Stan") is { } status ? UiaDriver.ValueOf(status) ?? string.Empty : string.Empty;

    /// <summary>
    /// No name, help text, status, automation id or (non-secret-purpose) value anywhere in the app's UIA tree may contain a test password. Only the place
    /// and the property are reported, never the text (<see cref="UiaLeakScan"/>).
    /// </summary>
    private static void CheckNoSecretsExposed(UiaDriver uia, string screen, List<string> problems) =>
        WindowsUiWalkthroughTests.CheckNoSecretsExposed(uia, screen, problems, Secrets);
}
