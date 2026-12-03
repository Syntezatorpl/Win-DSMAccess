using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace DsmAccess.Tests.UiAutomation;

/// <summary>Thin helper around the managed UI Automation client plus SendInput keyboard simulation.</summary>
public sealed class UiaDriver
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    /// <summary>Control types that a keyboard or screen reader user interacts with and which therefore need an accessible name.</summary>
    private static readonly HashSet<ControlType> InteractiveTypes =
    [
        ControlType.Edit, ControlType.Button, ControlType.CheckBox, ControlType.RadioButton, ControlType.ComboBox,
        ControlType.List, ControlType.Table, ControlType.Tab, ControlType.TabItem, ControlType.MenuBar, ControlType.MenuItem,
        ControlType.DataGrid, ControlType.Tree, ControlType.TreeItem, ControlType.Hyperlink, ControlType.Slider,
        ControlType.Spinner,
    ];

    /// <summary>Types whose children come from the operating system (scroll bar arrows, drop-down buttons, headers, title bar).</summary>
    private static readonly HashSet<ControlType> OpaqueTypes =
    [
        ControlType.TitleBar, ControlType.ScrollBar, ControlType.Header, ControlType.ComboBox, ControlType.List, ControlType.Table,
    ];

    private readonly int _processId;

    public UiaDriver(int processId) => _processId = processId;

    public int ProcessId => _processId;

    /// <summary>Diagnostics: which element has the focus (its name only, never a value).</summary>
    public static string DumpFocus()
    {
        var fg = NativeMethods.GetForegroundWindow();
        NativeMethods.GetWindowThreadProcessId(fg, out var fgPid);
        var focused = AutomationElement.FocusedElement;
        return UiaRedactor.Shared.Redact($"foreground hwnd={fg} pid={fgPid}; focused=\"{focused?.Current.Name}\" pid={focused?.Current.ProcessId}");
    }

    public string DumpTexts() => UiaRedactor.Shared.Redact(string.Join(" | ", TopLevelWindows().SelectMany(w =>
        w.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>()
            .Select(e => w.Current.ClassName + "/" + e.Current.Name))));

    /// <summary>
    /// Diagnostics: the edit controls of every window of the process, described by structure (window, name, flags). The value of a control is read and
    /// shown only for the program's own status boxes (<see cref="UiaSecretPolicy"/>); the value of every other control, a deliberately revealed password,
    /// an OTP, a token, a key, a registry credential, an environment value or a sharing link included, is never read.
    /// This replaces <c>DumpEditValues</c>, which printed the value of every edit control.
    /// </summary>
    public string DescribeEdits() => UiaDiagnostics.DescribeEdits(Nodes(ControlType.Edit));

    /// <summary>The elements of the given type in every window of the process as <see cref="UiaNode"/> (the value is read only on demand).</summary>
    public IEnumerable<UiaNode> Nodes(ControlType type) => TopLevelWindows().SelectMany(w =>
    {
        var title = w.Current.Name;
        return w.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, type)).Cast<AutomationElement>()
            .Select(e => NodeOf(title, e)).ToList();
    }).ToList();

    private static UiaNode NodeOf(string window, AutomationElement element)
    {
        var current = element.Current;
        var readOnly = element.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) && ((ValuePattern)pattern).Current.IsReadOnly;
        return new UiaNode(window, current.ControlType.ProgrammaticName.Replace("ControlType.", string.Empty), current.Name ?? string.Empty, current.AutomationId ?? string.Empty,
            current.IsPassword, readOnly, current.IsEnabled, current.IsKeyboardFocusable, () => ValueOf(element));
    }

    /// <summary>
    /// Every text of the whole tree that a screen reader or a log could pick up (name, help text, status, automation id, and the value of every edit control
    /// that is not meant to hold a secret) as probes for <see cref="UiaLeakScan"/>. Values of secret-purpose fields are not read.
    /// </summary>
    public IReadOnlyList<UiaTextProbe> LeakProbes()
    {
        var probes = new List<UiaTextProbe>();
        foreach (var window in TopLevelWindows())
        {
            var title = window.Current.Name;
            foreach (var element in window.FindAll(TreeScope.Subtree, Condition.TrueCondition).Cast<AutomationElement>())
            {
                var current = element.Current;
                var where = $"{title} / {current.ControlType.ProgrammaticName} \"{current.Name}\" (AutomationId \"{current.AutomationId}\")";
                probes.Add(new UiaTextProbe(where, "Name", current.Name ?? string.Empty));
                probes.Add(new UiaTextProbe(where, "HelpText", current.HelpText ?? string.Empty));
                probes.Add(new UiaTextProbe(where, "ItemStatus", current.ItemStatus ?? string.Empty));
                probes.Add(new UiaTextProbe(where, "AutomationId", current.AutomationId ?? string.Empty));
                if (current.ControlType == ControlType.Edit && !current.IsPassword
                    && UiaSecretPolicy.Classify(current.Name, current.IsPassword) is UiaPurpose.Unknown or UiaPurpose.Status or UiaPurpose.Path)
                {
                    probes.Add(new UiaTextProbe(where, "Value", ValueOf(element) ?? string.Empty));
                }
            }
        }

        return probes;
    }

    /// <summary>Names of the column headers of a table or list (the header items of its Table pattern), empty when the control exposes none.</summary>
    public static IReadOnlyList<string> ColumnHeaders(AutomationElement list)
    {
        if (list.TryGetCurrentPattern(TablePattern.Pattern, out var pattern))
        {
            return ((TablePattern)pattern).Current.GetColumnHeaders().Select(h => h.Current.Name).ToList();
        }

        return list.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.HeaderItem))
            .Cast<AutomationElement>().Select(h => h.Current.Name).ToList();
    }

    // ---------------------------------------------------------------- windows

    public AutomationElement WaitForWindow(Func<string, bool> titleMatches, string description, TimeSpan? timeout = null)
    {
        AutomationElement? found = null;
        try
        {
            WaitUntil(() =>
            {
                found = TopLevelWindows().FirstOrDefault(w => titleMatches(w.Current.Name));
                return found is not null;
            }, description, timeout);
        }
        catch (TimeoutException ex)
        {
            var titles = string.Join(" | ", TopLevelWindows().Select(w => w.Current.Name));
            throw new TimeoutException(UiaRedactor.Shared.Redact($"{ex.Message}. Visible windows of the process: [{titles}]"));
        }

        return found!;
    }

    public void WaitForWindowClosed(Func<string, bool> titleMatches, string description, TimeSpan? timeout = null) =>
        WaitUntil(() => !TopLevelWindows().Any(w => titleMatches(w.Current.Name)), description, timeout);

    /// <summary>Top-level windows of the process plus owned dialogs (UI Automation exposes them either at the top or below the owner).</summary>
    public IReadOnlyList<AutomationElement> OpenWindows() => TopLevelWindows().ToList();

    private IEnumerable<AutomationElement> TopLevelWindows()
    {
        var windowCondition = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window);
        var roots = AutomationElement.RootElement
            .FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, _processId))
            .Cast<AutomationElement>()
            .Where(e => e.Current.ControlType == ControlType.Window)
            .ToList();
        return roots.Concat(roots.SelectMany(r => r.FindAll(TreeScope.Descendants, windowCondition).Cast<AutomationElement>())).ToList();
    }
    public static void WaitUntil(Func<bool> condition, string description, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? DefaultTimeout);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (condition())
                {
                    return;
                }
            }
            catch (ElementNotAvailableException)
            {
                // The element vanished between the lookup and the property read; try again.
            }

            Thread.Sleep(100);
        }

        throw new TimeoutException("Timed out waiting for: " + description);
    }

    public static void Activate(AutomationElement window)
    {
        var handle = new IntPtr(window.Current.NativeWindowHandle);
        NativeMethods.ShowWindow(handle, NativeMethods.SW_RESTORE);

        // Foreground rules: attach to the thread that owns the current foreground window while switching.
        var foreground = NativeMethods.GetForegroundWindow();
        var foregroundThread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
        var thisThread = NativeMethods.GetCurrentThreadId();
        var attached = foregroundThread != 0 && foregroundThread != thisThread && NativeMethods.AttachThreadInput(thisThread, foregroundThread, true);
        try
        {
            NativeMethods.BringWindowToTop(handle);
            NativeMethods.SetForegroundWindow(handle);
        }
        finally
        {
            if (attached)
            {
                NativeMethods.AttachThreadInput(thisThread, foregroundThread, false);
            }
        }

        WaitUntil(() => NativeMethods.GetForegroundWindow() == handle || IsForegroundOwnedBy(handle), "window to become foreground", TimeSpan.FromSeconds(5));
    }

    private static bool IsForegroundOwnedBy(IntPtr handle) => NativeMethods.GetForegroundWindow() is var fg && fg != IntPtr.Zero && NativeMethods.GetWindow(fg, NativeMethods.GW_OWNER) == handle;

    // ---------------------------------------------------------------- tree queries

    public static AutomationElement? Find(AutomationElement scope, ControlType type, string name) =>
        scope.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, type),
            new PropertyCondition(AutomationElement.NameProperty, name)));

    public static AutomationElement Require(AutomationElement scope, ControlType type, string name) =>
        Find(scope, type, name) ?? throw new InvalidOperationException($"No {type.ProgrammaticName} named \"{name}\" in the UI tree.");

    /// <summary>
    /// A details-view ListView is exposed as ControlType.List on .NET 8 and as ControlType.Table on .NET 10; both are valid list surfaces.
    /// </summary>
    public static AutomationElement RequireList(AutomationElement scope, string name) =>
        scope.FindFirst(TreeScope.Descendants, new AndCondition(
            new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.List),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Table)),
            new PropertyCondition(AutomationElement.NameProperty, name)))
        ?? throw new InvalidOperationException($"No list or table named \"{name}\" in the UI tree.");
    /// <summary>
    /// Every interactive control below <paramref name="window"/> (OS-provided sub-elements are not descended into),
    /// as (type, name, isPassword, helpText).
    /// </summary>
    public static List<ControlInfo> InteractiveControls(AutomationElement window)
    {
        var result = new List<ControlInfo>();
        Walk(window, result);
        return result;
    }

    private static void Walk(AutomationElement parent, List<ControlInfo> result)
    {
        var child = TreeWalker.ControlViewWalker.GetFirstChild(parent);
        while (child is not null)
        {
            var type = child.Current.ControlType; // nested windows are owned dialogs: audited on their own
            if (type == ControlType.TitleBar || type == ControlType.Window)
            {
                child = TreeWalker.ControlViewWalker.GetNextSibling(child);
                continue;
            }

            if (InteractiveTypes.Contains(type))
            {
                var readOnly = type == ControlType.Edit && child.TryGetCurrentPattern(ValuePattern.Pattern, out var valuePattern) && ((ValuePattern)valuePattern).Current.IsReadOnly;
                result.Add(new ControlInfo(type, child.Current.Name, child.Current.IsPassword, child.Current.IsKeyboardFocusable, child.Current.IsEnabled, readOnly));
            }

            // Menu items hide their drop-down children until expanded; the menu bar itself is audited, its items are walked too.
            if (!OpaqueTypes.Contains(type))
            {
                Walk(child, result);
            }

            child = TreeWalker.ControlViewWalker.GetNextSibling(child);
        }
    }

    public static string? FocusedName()
    {
        var focused = AutomationElement.FocusedElement;
        if (focused is null)
        {
            return null;
        }

        // A focused list row is reported by the list's name, which is what a screen reader announces first.
        if (focused.Current.ControlType == ControlType.ListItem)
        {
            var parent = TreeWalker.ControlViewWalker.GetParent(focused);
            return parent?.Current.Name;
        }

        return focused.Current.Name;
    }

    /// <summary>The value of a control for an ASSERTION (never for a message): an assertion compares it and says only whether it matched.</summary>
    public static string? ValueOf(AutomationElement edit) =>
        edit.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) ? ((ValuePattern)pattern).Current.Value : null;

    public static IReadOnlyList<string> ListItemNames(AutomationElement list) =>
        list.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem))
            .Cast<AutomationElement>().Select(e => e.Current.Name).ToList();

    /// <summary>
    /// Presses Tab repeatedly starting from the control named <paramref name="expected"/>[0] and returns the names visited,
    /// including the wrap-around back to the first control.
    /// </summary>
    public static List<string?> TabCycle(AutomationElement window, IReadOnlyList<string> expected)
    {
        Activate(window);
        FocusByName(window, expected[0]);
        var visited = new List<string?> { FocusedName() };
        for (var i = 0; i < expected.Count; i++)
        {
            var before = visited[^1];
            Keyboard.Press(Key.Tab);
            var deadline = DateTime.UtcNow.AddSeconds(3);
            string? current;
            do
            {
                Thread.Sleep(100);
                current = FocusedName();
            }
            while (current == before && DateTime.UtcNow < deadline);
            visited.Add(current);
        }

        return visited;
    }

    /// <summary>
    /// Focuses the named edit and types text into it; retries until the control really holds the text (non-password fields). A failure says that the field
    /// did not hold the text, never what it held or what was typed: the text may be a secret.
    /// </summary>
    public static void TypeInto(AutomationElement window, string name, string text, bool verify = true)
    {
        var history = new List<string>();
        for (var attempt = 0; attempt < 4; attempt++)
        {
            Activate(window);
            FocusByName(window, name);
            Thread.Sleep(250);
            Keyboard.Type(text);
            if (!verify)
            {
                return;
            }

            try
            {
                WaitUntil(() => ValueOf(Require(window, ControlType.Edit, name)) == text, $"\"{name}\" to contain the typed text", TimeSpan.FromSeconds(2));
                return;
            }
            catch (TimeoutException) when (attempt < 3)
            {
                history.Add($"#{attempt}: {(ValueOf(Require(window, ControlType.Edit, name)) == text ? "equal" : "different")}");
                Keyboard.Chord(Key.Control, Key.A);
                Keyboard.Press(Key.Delete);
            }
            catch (TimeoutException ex)
            {
                throw new TimeoutException(UiaRedactor.Shared.Redact($"{ex.Message}; attempts [{string.Join(", ", history)}]; the field \"{name}\" did not hold the {text.Length} typed characters; {DumpFocus()}"));
            }
        }
    }
    public static void FocusByName(AutomationElement window, string name)
    {
        var element = window.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.NameProperty, name),
            new PropertyCondition(AutomationElement.IsKeyboardFocusableProperty, true)))
            ?? throw new InvalidOperationException($"No focusable element named \"{name}\".");
        element.SetFocus();
        WaitUntil(() => FocusedName() == name, $"focus on \"{name}\"", TimeSpan.FromSeconds(5));
    }

    // ---------------------------------------------------------------- process

    public static Process Launch(string exePath, IDictionary<string, string> environment)
    {
        var info = new ProcessStartInfo(exePath) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exePath)! };
        foreach (var (key, value) in environment)
        {
            info.Environment[key] = value;
        }

        return Process.Start(info) ?? throw new InvalidOperationException("Could not start " + exePath);
    }
}

public sealed record ControlInfo(ControlType Type, string Name, bool IsPassword, bool IsFocusable, bool IsEnabled, bool IsReadOnly = false)
{
    public override string ToString() => $"{Type.ProgrammaticName.Replace("ControlType.", string.Empty)} \"{Name}\"";
}

/// <summary>Keyboard simulation through SendInput (real key events, like a keyboard user).</summary>
public enum Key : ushort
{
    Tab = 0x09,
    Enter = 0x0D,
    Escape = 0x1B,
    Home = 0x24,
    Down = 0x28,
    Shift = 0x10,
    Control = 0x11,
    Alt = 0x12,
    F4 = 0x73,
    Space = 0x20,
    Delete = 0x2E,
    A = 0x41,
    N = 0x4E,
    P = 0x50,
    W = 0x57,
}

public static class Keyboard
{
    public static void Press(Key key) => Send(Down(key), Up(key));

    public static void Chord(Key modifier, Key key) => Send(Down(modifier), Down(key), Up(key), Up(modifier));

    /// <summary>Types text with real virtual-key events for ASCII (like a keyboard) and Unicode packets for other characters.</summary>
    public static void Type(string text)
    {
        foreach (var character in text)
        {
            var scan = character < 128 ? NativeMethods.VkKeyScanW(character) : (short)-1;
            if (scan == -1)
            {
                Send(Unicode(character, up: false), Unicode(character, up: true));
                continue;
            }

            var vk = (ushort)(scan & 0xFF);
            var shift = (scan & 0x100) != 0;
            var keys = new List<NativeMethods.INPUT>();
            if (shift)
            {
                keys.Add(Virtual((ushort)Key.Shift, up: false));
            }

            keys.Add(Virtual(vk, up: false));
            keys.Add(Virtual(vk, up: true));
            if (shift)
            {
                keys.Add(Virtual((ushort)Key.Shift, up: true));
            }

            Send([.. keys]);
        }
    }

    private static NativeMethods.INPUT Down(Key key) => Virtual((ushort)key, up: false);

    private static NativeMethods.INPUT Up(Key key) => Virtual((ushort)key, up: true);

    private static NativeMethods.INPUT Virtual(ushort vk, bool up) => new()
    {
        type = NativeMethods.INPUT_KEYBOARD,
        u = new NativeMethods.InputUnion { ki = new NativeMethods.KEYBDINPUT { wVk = vk, dwFlags = (up ? NativeMethods.KEYEVENTF_KEYUP : 0) | (IsExtended(vk) ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0) } },
    };

    /// <summary>Navigation keys (PageUp..Down, End, Home, arrows, Insert, Delete) must carry the extended flag, otherwise Windows treats them as numpad keys.</summary>
    private static bool IsExtended(ushort vk) => vk is >= 0x21 and <= 0x2E and not 0x29 and not 0x2A and not 0x2B and not 0x2C;

    private static NativeMethods.INPUT Unicode(char character, bool up) => new()
    {
        type = NativeMethods.INPUT_KEYBOARD,
        u = new NativeMethods.InputUnion
        {
            ki = new NativeMethods.KEYBDINPUT { wScan = character, dwFlags = NativeMethods.KEYEVENTF_UNICODE | (up ? NativeMethods.KEYEVENTF_KEYUP : 0) },
        },
    };

    private static void Send(params NativeMethods.INPUT[] inputs)
    {
        var sent = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
        if (sent != inputs.Length)
        {
            throw new InvalidOperationException("SendInput failed (is this an interactive, unlocked desktop session?).");
        }

        Thread.Sleep(30);
    }
}

internal static class NativeMethods
{
    public const int SW_RESTORE = 9;
    public const uint GW_OWNER = 4;
    public const uint INPUT_KEYBOARD = 1;
    public const uint KEYEVENTF_KEYUP = 0x0002;
    public const uint KEYEVENTF_UNICODE = 0x0004;
    public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT
    {
        public uint type;
        public InputUnion u;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [DllImport("user32.dll")]
    public static extern short VkKeyScanW(char character);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int command);

    [DllImport("user32.dll")]
    public static extern IntPtr GetWindow(IntPtr hWnd, uint command);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();
}
