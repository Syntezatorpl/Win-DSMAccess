using System.Windows.Automation;

namespace DsmAccess.Tests.UiAutomation;

/// <summary>Keyboard-only steps shared by the UI Automation tests (sign in, open a module of the hub, answer a message box). Desktop tests only.</summary>
internal static class UiFlow
{
    internal const string HubList = "Moduły";

    internal const string MessageBoxClass = "#32770";

    /// <summary>Types the address, the user and the test password, accepts the unencrypted-connection consent of the loopback mock, enters the 2FA code and returns the hub.</summary>
    internal static AutomationElement SignIn(UiaDriver uia, MockDsmServer server)
    {
        var login = uia.WaitForWindow(t => t == WindowsUiWalkthroughTests.LoginTitle, "login form");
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
        UiaDriver.Activate(hub);
        return hub;
    }

    /// <summary>Opens the hub entry with this title (Home, Down..., Enter) and returns its window; the title of a module window is "&lt;module&gt; – &lt;NAS&gt; (&lt;account&gt;)".</summary>
    internal static AutomationElement OpenModule(UiaDriver uia, AutomationElement hub, string moduleTitle)
    {
        UiaDriver.Activate(hub);
        UiaDriver.FocusByName(hub, HubList);
        var names = UiaDriver.ListItemNames(UiaDriver.RequireList(hub, HubList));
        var index = names.ToList().FindIndex(n => n.StartsWith(moduleTitle, StringComparison.Ordinal));
        if (index < 0)
        {
            throw new InvalidOperationException($"The hub does not list \"{moduleTitle}\": [{string.Join(", ", names)}]");
        }

        Keyboard.Press(Key.Home);
        for (var i = 0; i < index; i++)
        {
            Keyboard.Press(Key.Down);
        }

        Keyboard.Press(Key.Enter);
        var window = uia.WaitForWindow(t => t.StartsWith(moduleTitle + " – ", StringComparison.Ordinal), $"window \"{moduleTitle}\"");
        UiaDriver.Activate(window);
        return window;
    }

    /// <summary>Answers an open message box with Enter (its default button) after checking that there is one; false when none showed up within the time.</summary>
    internal static bool AnswerMessageBox(UiaDriver uia, TimeSpan? timeout = null)
    {
        try
        {
            UiaDriver.WaitUntil(() => uia.OpenWindows().Any(w => w.Current.ClassName == MessageBoxClass), "a message box", timeout ?? TimeSpan.FromSeconds(8));
        }
        catch (TimeoutException)
        {
            return false;
        }

        var box = uia.OpenWindows().First(w => w.Current.ClassName == MessageBoxClass);
        UiaDriver.Activate(box);
        Keyboard.Press(Key.Enter);
        UiaDriver.WaitUntil(() => !uia.OpenWindows().Any(w => w.Current.ClassName == MessageBoxClass), "the message box to close");
        return true;
    }

    /// <summary>The state of one control for an assertion: enabled and whether it holds the keyboard focus (names only, no values).</summary>
    internal static bool IsEnabled(AutomationElement window, ControlType type, string name) => UiaDriver.Require(window, type, name).Current.IsEnabled;
}
