namespace DsmAccess.WinForms;

/// <summary>Small factory/layout helpers that keep every File Station dialog accessible and consistent.</summary>
internal static class DialogUi
{
    /// <summary>
    /// Common window setup. <paramref name="clientSize"/> is the DESIGN size (96 DPI): it is scaled to the display's scale and then limited to the
    /// working area of the monitor the window opens on, frame included (<see cref="DialogSizing"/>), so no window is larger than the
    /// screen at 125-300% scale or on a small desktop; the minimum size follows the result.
    /// </summary>
    public static void Setup(Form form, string title, Size clientSize, bool modal = true)
    {
        form.Text = title;
        form.StartPosition = FormStartPosition.CenterParent;
        form.AutoScaleMode = AutoScaleMode.Dpi;
        form.MinimizeBox = !modal;
        form.MaximizeBox = true;
        form.ShowInTaskbar = !modal;
        DialogSizing.Apply(form, clientSize, DialogSizing.WorkingAreaFor(Form.ActiveForm));
        DialogSizing.ConstrainOnLoad(form);
    }

    public static Label Caption(string text) => new() { Text = text, UseMnemonic = true, AutoSize = true, TabStop = false };

    public static Button Action(string text, string accessibleName, string? description = null) => new()
    {
        Text = text,
        AccessibleName = accessibleName,
        AccessibleDescription = description,
        AutoSize = true,
        UseMnemonic = true,
        TabStop = true,
    };

    public static TextBox Input(string accessibleName, string? text = null) => new()
    {
        AccessibleName = accessibleName,
        Text = text ?? string.Empty,
        TabStop = true,
        Dock = DockStyle.Fill,
    };

    /// <summary>Read-only, focusable, copyable text (screen readers can walk it with the arrow keys; the focus does not select it, see <see cref="ReadOnlyTextBox"/>).</summary>
    public static TextBox ReadOnlyText(string accessibleName, bool multiline, int height = 0)
    {
        var box = new ReadOnlyTextBox
        {
            AccessibleName = accessibleName,
            Dock = DockStyle.Fill,
            Multiline = multiline,
        };
        if (multiline)
        {
            box.ScrollBars = ScrollBars.Vertical;
            box.Height = height;
        }

        return box;
    }

    public static ListView Table(string accessibleName, string? description, bool multiSelect, params (string Title, int Width)[] columns) =>
        Table(accessibleName, description, multiSelect, sortable: true, columns);

    /// <summary>
    /// A details table. A sortable table gets header-click sorting and the keyboard command "Sortuj według" in its context menu
    /// (<see cref="ColumnSorter"/>); a list whose order carries meaning (a plan's steps) passes <paramref name="sortable"/> false.
    /// </summary>
    public static ListView Table(string accessibleName, string? description, bool multiSelect, bool sortable, params (string Title, int Width)[] columns)
    {
        var list = new FileListView
        {
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = multiSelect,
            TabStop = true,
            Dock = DockStyle.Fill,
            AccessibleName = accessibleName,
            AccessibleDescription = description,
        };
        foreach (var (title, width) in columns)
        {
            list.Columns.Add(title, width);
        }

        if (sortable)
        {
            ColumnSorter.Attach(list);
        }

        return list;
    }

    /// <summary>Row of buttons with contiguous tab indexes.</summary>
    public static FlowLayoutPanel ButtonRow(params Button[] buttons)
    {
        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Dock = DockStyle.Fill, TabStop = false };
        for (var i = 0; i < buttons.Length; i++)
        {
            buttons[i].TabIndex = i;
            flow.Controls.Add(buttons[i]);
        }

        return flow;
    }

    /// <summary>
    /// Stacks controls top to bottom with strictly increasing tab indexes. The control equal to
    /// <paramref name="fill"/> takes the remaining height; all others are auto-sized.
    /// </summary>
    public static void Stack(Form form, Control? fill, params Control[] ordered)
    {
        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = ordered.Length, Dock = DockStyle.Fill, Padding = new Padding(8) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < ordered.Length; i++)
        {
            layout.RowStyles.Add(ordered[i] == fill ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            ordered[i].TabIndex = i;
            layout.Controls.Add(ordered[i], 0, i);
        }

        form.Controls.Add(layout);
    }

    /// <summary>
    /// Replaces the text of a read-only box that a screen reader user may be reading (NVDA check): while the box has the focus the
    /// caret stays on the same line instead of jumping to the start, so a refreshed line can still be reached with the arrows; otherwise
    /// the caret goes to the start. The selection is always empty, so the next focus does not select (and announce) the whole text.
    /// </summary>
    public static void ReplaceText(TextBox box, string text)
    {
        if (box.IsDisposed || text == box.Text)
        {
            return;
        }

        var keep = box.Focused;
        var line = keep ? box.GetLineFromCharIndex(box.SelectionStart) : 0;
        box.Text = text;
        var start = 0;
        if (keep)
        {
            var last = box.GetLineFromCharIndex(box.TextLength);
            start = Math.Max(0, box.GetFirstCharIndexFromLine(Math.Min(line, last)));
        }

        box.Select(start, 0);
        if (keep)
        {
            box.ScrollToCaret();
        }
    }


    /// <summary>
    /// Asks screen readers to speak <paramref name="text"/> (UIA notification) without moving the focus, in the category <paramref name="kind"/>
    /// (<see cref="Announcer"/>; the default is the result of a command the user gave in this window). The caller keeps the text in a
    /// focusable box; nothing is recorded in the session history here (the owner of an outcome records it once).
    /// </summary>
    public static void Announce(Control control, string text, NoticeKind kind = NoticeKind.Result) => Announcer.Say(control, kind, text);

    /// <summary>
    /// Adds <paramref name="line"/> at the end of a read-only box without moving the reader: the caret, the selection and the first visible
    /// line stay where they were, so a user reading an earlier line keeps it and reaches the new line with the arrow keys. Nothing follows the new
    /// text automatically.
    /// </summary>
    public static void AppendLine(TextBox box, string line)
    {
        if (box.IsDisposed)
        {
            return;
        }

        var start = box.SelectionStart;
        var length = box.SelectionLength;
        var addition = box.TextLength == 0 ? line : Environment.NewLine + line;
        if (!box.IsHandleCreated)
        {
            box.Text += addition;
            box.Select(start, length);
            return;
        }

        var first = box.Multiline ? FirstVisibleLine(box) : 0;
        box.Select(box.TextLength, 0);
        box.SelectedText = addition;
        box.Select(start, length);
        if (box.Multiline && first - FirstVisibleLine(box) is var delta and not 0)
        {
            NativeMethods.SendMessage(box.Handle, NativeMethods.EmLineScroll, IntPtr.Zero, delta);
        }
    }

    /// <summary>
    /// The final outcome in an operation's status box. When the user may be reading the box (it has the focus) or its updates are paused,
    /// the outcome is added as the last line and the reading position stays (<see cref="AppendLine"/>); otherwise the box shows the outcome alone.
    /// The outcome is stored either way.
    /// </summary>
    public static void ShowOutcome(TextBox box, string outcome, bool keepReadingPosition)
    {
        if (box.IsDisposed || box.Text.EndsWith(outcome, StringComparison.Ordinal))
        {
            return;
        }

        if (keepReadingPosition || box.Focused)
        {
            AppendLine(box, outcome);
        }
        else
        {
            ReplaceText(box, outcome);
        }
    }

    private static int FirstVisibleLine(TextBox box) => (int)NativeMethods.SendMessage(box.Handle, NativeMethods.EmGetFirstVisibleLine, IntPtr.Zero, 0);

    private static class NativeMethods
    {
        public const int EmGetFirstVisibleLine = 0x00CE;
        public const int EmLineScroll = 0x00B6;

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, int lParam);
    }

    /// <summary>
    /// A Yes/No question about a change on the NAS that cannot be taken back; No is the default (Enter), Esc answers No, and the question names
    /// the NAS, account and route when the owner belongs to a session. True only for an explicit Yes.
    /// </summary>
    public static bool ConfirmDestructive(IWin32Window? owner, string message, string title) =>
        ConfirmDialog.YesNo(owner, title, SessionWindows.WithTarget(owner, message), defaultNo: true);

    /// <summary>
    /// Error dialog of a screen. Not shown after the NAS ended the session (the sign-in form explains it once) or when the owner
    /// window is already gone (a request that finished after its screen closed).
    /// </summary>
    public static void ShowError(IWin32Window? owner, string title, string message)
    {
        if (SessionUi.Ended || owner is Control { IsDisposed: true } or Control { Disposing: true })
        {
            return;
        }

        MessageBox.Show(owner, message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
