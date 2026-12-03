namespace DsmAccess.WinForms;

/// <summary>
/// The details list of every window (checked with NVDA 2026.3). Three things the plain WinForms <see cref="ListView"/> of
/// .NET 10 does not give a screen reader:
/// <list type="bullet">
/// <item>NVDA reads a WinForms list row with all its columns ("Nazwa x; Stan y; ...") and offers its table commands (Ctrl+Alt+arrows) only for a
/// list exposed as UI Automation <c>List</c> with the Table pattern. In Details view .NET 10 reports <c>Table</c> unless the role is set, so the
/// role is <see cref="AccessibleRole.List"/>; the Grid and Table patterns, the rows (<c>ListItem</c>) and the cells with their column headers stay.</item>
/// <item>WinForms raises the UI Automation focus event for a key press only when the focused row is also the first selected row. Extending the
/// selection with Shift+arrows, Shift+Home/End/PageUp/PageDown or moving the focus with Ctrl+arrows moved the focus silently; such a key press now
/// reports the newly focused row the way WinForms does when the list gets the focus.</item>
/// <item>UI Automation "focus this row" (NVDA's Ctrl+Alt+Up/Down) only selected the row; the focus now follows (see <see cref="OnSelectedIndexChanged"/>).</item>
/// <item>The context menus of the lists are <see cref="ListContextMenu"/> (Shift+F10 reports the first item); a menu assigned without a name gets
/// the list menu's name.</item>
/// <item>An empty list is silent: a window that opens on it says nothing, not even its title, and Tab or Ctrl+Tab onto
/// it says nothing. NVDA accepts a UI Automation focus event only from an element that reports keyboard focus, and the WinForms list reports
/// <c>HasKeyboardFocus</c> false by design (its rows carry the focus) and raises the focus event only for a focused row or group. While a list
/// that has been filled (<see cref="ListSync.Apply"/>) is empty and has the focus, it therefore shows one row, "Brak pozycji." (see
/// <see cref="EmptyRow"/>), which has the focus, can never be selected or activated, and is gone when the list loses the focus or gets rows.
/// Before the first fill nothing is shown, so a list that is still loading does not claim to be empty.</item>
/// </list>
/// </summary>
internal class AccessibleListView : ListView
{
    private const int WmKeyDown = 0x0100;
    private const int WmReflectNotify = 0x2000 + 0x004E; // WM_REFLECT + WM_NOTIFY: the list's own notifications, reflected by WinForms
    private const int LvnItemChanging = -100;
    private const uint LvifState = 0x0008;
    private const uint LvisSelected = 0x0002;

    private ListViewItem? _emptyRow;
    private bool _filled;

    public AccessibleListView()
    {
        AccessibleRole = AccessibleRole.List;
    }

    /// <summary>The "Brak pozycji." row while this empty list has the focus; null otherwise. It is not data: <see cref="ListSync"/> skips it.</summary>
    internal ListViewItem? EmptyRow => _emptyRow is { } row && ReferenceEquals(row.ListView, this) ? row : null;

    /// <summary>True for the <see cref="EmptyRow"/> of an <see cref="AccessibleListView"/>.</summary>
    internal static bool IsEmptyRow(ListViewItem item) => item.ListView is AccessibleListView list && ReferenceEquals(list.EmptyRow, item);

    /// <summary>
    /// Called by <see cref="ListSync.Apply"/> after it filled the list. From now on an empty list is known to be empty. When it is empty and has the
    /// focus (the first load ended without rows, or the last row disappeared), the empty row takes the focus and is announced as the focused row.
    /// </summary>
    internal void Filled()
    {
        _filled = true;
        if (Focused && Items.Count == 0 && ShowEmptyRow())
        {
            RaiseFocusOfFocusedRow();
        }
    }

    /// <summary>Removes the empty row (data arrived, or the list lost the focus).</summary>
    internal void HideEmptyRow()
    {
        var row = EmptyRow;
        _emptyRow = null;
        if (row is not null)
        {
            Items.Remove(row);
        }
    }

    private bool ShowEmptyRow()
    {
        if (VirtualMode || !_filled || Items.Count > 0 || IsDisposed)
        {
            return false;
        }

        var row = new ListViewItem(Strings.ListNoRows) { Name = "\0empty" };
        for (var i = 1; i < Columns.Count; i++)
        {
            row.SubItems.Add(string.Empty);
        }

        _emptyRow = row;
        Items.Add(row);
        row.Focused = true;
        return true;
    }

    protected override void OnGotFocus(EventArgs e)
    {
        // Before the base raises the UI Automation focus event for the focused row, so the event names the empty row.
        if (Items.Count == 0)
        {
            ShowEmptyRow();
        }

        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        HideEmptyRow(); // commands run from buttons or other windows never see it
    }

    protected override void OnItemActivate(EventArgs e)
    {
        if (EmptyRow is null)
        {
            base.OnItemActivate(e); // Enter or a double click on "Brak pozycji." opens nothing
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmReflectNotify && RefusesSelection(m.LParam))
        {
            m.Result = 1; // LVN_ITEMCHANGING answered TRUE: the empty row is never selected (Space, Ctrl+A, a click)
            return;
        }

        if (m.Msg != WmKeyDown)
        {
            base.WndProc(ref m);
            return;
        }

        var before = FocusedItem;
        base.WndProc(ref m);
        if (IsDisposed || !Focused || FocusedItem is not { } after || ReferenceEquals(after, before))
        {
            return;
        }

        // WinForms raised the event itself (OnSelectedIndexChanged) when the focused row is the first selected row.
        if (after.Selected && SelectedIndices.Count > 0 && SelectedIndices[0] == after.Index)
        {
            return;
        }

        RaiseFocusOfFocusedRow();
    }

    private int[] _lastSelected = [];

    /// <summary>
    /// UI Automation "focus this row" on a WinForms list row selects it but leaves the keyboard focus where it was, so NVDA's Ctrl+Alt+Up/Down
    /// (which ask for the next row's focus) selected a row and stayed silent. When the selection jumps to one row that does not have the focus while the
    /// list has it, and before the jump at most the focused row was selected (not a key press that toggles a row of a larger selection, not a
    /// mouse press), the focus follows the selection and is reported.
    /// </summary>
    protected override void OnSelectedIndexChanged(EventArgs e)
    {
        var previous = _lastSelected;
        base.OnSelectedIndexChanged(e);
        _lastSelected = VirtualMode ? [] : SelectedIndices.Cast<int>().ToArray();
        if (!Focused || VirtualMode || _lastSelected.Length != 1 || MouseButtons != MouseButtons.None)
        {
            return;
        }

        var focused = FocusedItem;
        var target = Items[_lastSelected[0]];
        if (ReferenceEquals(focused, target) || previous.Length > 1 || (previous.Length == 1 && focused?.Index != previous[0]))
        {
            return;
        }

        target.Focused = true;
        RaiseFocusOfFocusedRow();
    }

    /// <summary>
    /// Raises the UI Automation focus event for the focused row. WinForms has no public method for it; the list's own got-focus handling raises
    /// exactly this event for <c>AccessibilityObject.GetFocus()</c> (the focused row). No window of the program handles GotFocus of a list.
    /// </summary>
    private void RaiseFocusOfFocusedRow() => OnGotFocus(EventArgs.Empty);

    /// <summary>True for an LVN_ITEMCHANGING that would select the empty row (or all rows while it is the only one).</summary>
    private bool RefusesSelection(IntPtr notification)
    {
        if (EmptyRow is not { } row || notification == IntPtr.Zero)
        {
            return false;
        }

        // Every notification starts with NMHDR; only LVN_ITEMCHANGING carries the longer NMLISTVIEW.
        if (System.Runtime.InteropServices.Marshal.PtrToStructure<NmHdr>(notification).Code != LvnItemChanging)
        {
            return false;
        }

        var change = System.Runtime.InteropServices.Marshal.PtrToStructure<NmListView>(notification);
        return (change.Changed & LvifState) != 0
            && (change.NewState & LvisSelected) != 0
            && (change.OldState & LvisSelected) == 0
            && (change.Item == row.Index || (change.Item == -1 && Items.Count == 1));
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NmHdr
    {
        public IntPtr HwndFrom;
        public UIntPtr IdFrom;
        public int Code;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NmListView
    {
        public NmHdr Header;
        public int Item;
        public int SubItem;
        public uint NewState;
        public uint OldState;
        public uint Changed;
        public int ActionX;
        public int ActionY;
        public IntPtr Param;
    }

    protected override void OnContextMenuStripChanged(EventArgs e)
    {
        base.OnContextMenuStripChanged(e);
        if (ContextMenuStrip is { } menu && string.IsNullOrEmpty(menu.AccessibleName))
        {
            menu.AccessibleName = Strings.ModuleContextMenuName;
        }
    }
}
