using System.Runtime.CompilerServices;
using DsmAccess.Core.Common;

namespace DsmAccess.WinForms;

/// <summary>
/// The sort state of one details ListView and the commands that change it.
/// <para>
/// A sort is chosen only by an explicit command: a click on a column header (mouse), or the keyboard command "Sortuj według" in the list's context
/// menu (Shift+F10 / the Applications key; added to every table built by <see cref="DialogUi.Table"/>) and in the "Akcje" menu of module windows:
/// a column (radio-checked), the direction, "Kolejność wczytania" (back to the order of the data), "Sortuj ponownie teraz" and the clearly labelled,
/// off-by-default "Sortuj na bieżąco przy każdym odświeżeniu". The sorted column's header text carries the direction ("Nazwa (rosnąco)"), so a
/// screen reader reads it with every cell; a command announces the new state.
/// </para>
/// <para>
/// The sorter is never left in <see cref="ListView.ListViewItemSorter"/>: WinForms re-sorts the whole list on every Add/Insert while a sorter is set
/// (measured), which moved rows during live updates. The order is applied only by an explicit command, by <c>ListSync.Apply(reorder: true)</c>, or
/// at every update in the dynamic mode; ties keep their previous order. Text columns use a natural, culture-aware order; numeric columns are
/// registered with <see cref="SetNumeric"/>; an unknown number sorts last.
/// </para>
/// </summary>
internal sealed class ColumnSorter
{
    private static readonly ConditionalWeakTable<ListView, ColumnSorter> Sorters = new();

    private readonly ListView _list;
    private readonly Dictionary<int, Func<ListViewItem, double?>> _numeric = [];
    private readonly Dictionary<ColumnHeader, string> _baseTexts = [];
    private readonly HashSet<ContextMenuStrip> _hooked = [];
    private ColumnHeader? _header;
    private ContextMenuStrip? _ownMenu;

    private ColumnSorter(ListView list)
    {
        _list = list;
    }

    /// <summary>The column the list is sorted by (index), or -1 for the loaded order. A removed column (columns rebuilt) is no longer sorted.</summary>
    public int Column => _header is { } header && header.ListView == _list ? header.Index : -1;

    public bool IsActive => Column >= 0;

    public bool Ascending { get; private set; } = true;

    /// <summary>"Sortuj na bieżąco": live updates re-sort too. Off by default; only meaningful while a column is sorted.</summary>
    public bool Dynamic { get; private set; }

    /// <summary>Raised after every sort command (column, direction, loaded order, sort again, dynamic mode).</summary>
    public event EventHandler? Changed;

    /// <summary>Header click and the keyboard sort command for <paramref name="list"/> (idempotent).</summary>
    public static ColumnSorter Attach(ListView list)
    {
        if (Sorters.TryGetValue(list, out var existing))
        {
            return existing;
        }

        var sorter = new ColumnSorter(list);
        Sorters.Add(list, sorter);
        list.ColumnClick += (_, e) => sorter.SortBy(e.Column, e.Column != sorter.Column || !sorter.Ascending);
        list.ContextMenuStripChanged += (_, _) => sorter.Hook(list.ContextMenuStrip);
        if (list.ContextMenuStrip is null)
        {
            sorter._ownMenu = new ListContextMenu { AccessibleName = Strings.SortContextMenuName };
            list.ContextMenuStrip = sorter._ownMenu;
        }
        else
        {
            sorter.Hook(list.ContextMenuStrip);
        }

        list.Disposed += (_, _) => sorter._ownMenu?.Dispose();
        return sorter;
    }

    public static ColumnSorter? Of(ListView list) => Sorters.TryGetValue(list, out var sorter) ? sorter : null;

    /// <summary>Registers a numeric sort key for a column (null sorts last).</summary>
    public static void SetNumeric(ListView list, int column, Func<ListViewItem, double?> key)
    {
        if (Of(list) is { } sorter)
        {
            sorter._numeric[column] = key;
        }
    }

    /// <summary>The keyboard command "sort by this column in this direction" (also what a header click does).</summary>
    public static void SortBy(ListView list, int column, bool ascending) => Of(list)?.SortBy(column, ascending);

    public void SortBy(int column, bool ascending)
    {
        if (column < 0 || column >= _list.Columns.Count)
        {
            return;
        }

        _header = _list.Columns[column];
        Ascending = ascending;
        Apply();
    }

    /// <summary>"Sortuj ponownie teraz": the current sort applied to the current values.</summary>
    public void SortAgain()
    {
        if (IsActive)
        {
            Apply();
        }
    }

    /// <summary>"Kolejność wczytania": back to the order of the data of the last update.</summary>
    public void ShowLoadedOrder()
    {
        _header = null;
        Dynamic = false;
        UpdateHeaders();
        ListSync.ApplyOrder(_list, ListSync.LoadedOrder(_list));
        Done();
    }

    public void SetDynamic(bool on)
    {
        Dynamic = on && IsActive;
        if (Dynamic)
        {
            Apply();
        }
        else
        {
            UpdateHeaders();
            Done();
        }
    }

    /// <summary>Whether the rows are in the order of the current sort (false when live updates changed sorted values since the last sort).</summary>
    public bool InOrder()
    {
        if (!IsActive)
        {
            return true;
        }

        for (var i = 1; i < _list.Items.Count; i++)
        {
            if (Compare(_list.Items[i - 1], _list.Items[i]) > 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The state as one sentence (announced after a command).</summary>
    public string Describe() => Strings.SortState(IsActive ? BaseText(_list.Columns[Column]) : null, Ascending, Dynamic, InOrder());

    /// <summary>The items in the order of the current sort; ties keep their order in <paramref name="items"/>.</summary>
    internal List<ListViewItem> Ordered(IReadOnlyList<ListViewItem> items)
    {
        var index = new Dictionary<ListViewItem, int>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            index[items[i]] = i;
        }

        var result = items.ToList();
        result.Sort((a, b) =>
        {
            var c = Compare(a, b);
            return c != 0 ? c : index[a].CompareTo(index[b]);
        });
        return result;
    }

    /// <summary>Compares two rows by the sorted column and direction (0 when nothing is sorted or the values are equal).</summary>
    internal int Compare(ListViewItem a, ListViewItem b)
    {
        var column = Column;
        if (column < 0)
        {
            return 0;
        }

        if (_numeric.TryGetValue(column, out var key))
        {
            var ka = key(a);
            var kb = key(b);
            return (ka, kb) switch
            {
                (null, null) => 0,
                (null, _) => 1, // unknown last in both directions
                (_, null) => -1,
                _ => Ascending ? ka!.Value.CompareTo(kb!.Value) : kb!.Value.CompareTo(ka!.Value),
            };
        }

        var result = NaturalComparer.Instance.Compare(Text(a, column), Text(b, column));
        return Ascending ? result : -result;
    }

    /// <summary>
    /// Adds the "Sortuj według" command to <paramref name="items"/> at <paramref name="index"/> (end when null), after a separator when other
    /// commands precede it; its access key is chosen so that it is unique in that menu. Used for the module windows' "Akcje" menu.
    /// </summary>
    internal ToolStripMenuItem AddCommand(ToolStripItemCollection items, int? index = null)
    {
        var command = CreateCommand();
        var at = index ?? items.Count;
        if (at > 0)
        {
            items.Insert(at++, new ToolStripSeparator());
        }

        items.Insert(at, command);
        command.Text = UniqueText(items, command);
        return command;
    }

    private void Apply()
    {
        UpdateHeaders();
        ListSync.ApplyOrder(_list, Ordered(_list.Items.Cast<ListViewItem>().ToList()));
        _list.FocusedItem?.EnsureVisible();
        Done();
    }

    private void Done()
    {
        Changed?.Invoke(this, EventArgs.Empty);
        DialogUi.Announce(_list, Describe());
    }

    private void UpdateHeaders()
    {
        var column = Column;
        foreach (ColumnHeader header in _list.Columns)
        {
            var text = BaseText(header) + (header.Index == column ? Strings.SortHeaderSuffix(Ascending, Dynamic) : string.Empty);
            if (header.Text != text)
            {
                header.Text = text;
            }
        }
    }

    private string BaseText(ColumnHeader header)
    {
        if (!_baseTexts.TryGetValue(header, out var text))
        {
            _baseTexts[header] = text = header.Text;
        }

        return text;
    }

    private static string Text(ListViewItem item, int column) => column < item.SubItems.Count ? item.SubItems[column].Text : string.Empty;

    // ---------------------------------------------------------------- the command
    private void Hook(ContextMenuStrip? menu)
    {
        if (menu is null || !_hooked.Add(menu))
        {
            return;
        }

        if (_ownMenu is not null && !ReferenceEquals(menu, _ownMenu))
        {
            // The caller gave the list its own context menu: the command moves there (same position at the end, same behaviour).
            var own = _ownMenu;
            _ownMenu = null;
            _hooked.Remove(own);
            own.Dispose();
        }

        var separator = new ToolStripSeparator();
        var command = CreateCommand();
        menu.Items.Add(separator);
        menu.Items.Add(command);
        Place(menu, separator, command);
        // Callers may add items after the list got the menu; the command stays last, after a separator when something precedes it.
        menu.Opening += (_, _) => Place(menu, separator, command);
    }

    private static void Place(ContextMenuStrip menu, ToolStripSeparator separator, ToolStripMenuItem command)
    {
        if (!ReferenceEquals(menu.Items[^1], command))
        {
            menu.Items.Remove(separator);
            menu.Items.Remove(command);
            menu.Items.Add(separator);
            menu.Items.Add(command);
        }

        separator.Available = menu.Items.Count > 2;
        command.Text = UniqueText(menu.Items, command);
    }

    /// <summary>The command's text with an access key that no other command of <paramref name="items"/> uses.</summary>
    private static string UniqueText(ToolStripItemCollection items, ToolStripMenuItem command)
    {
        var others = items.OfType<ToolStripMenuItem>().Where(i => !ReferenceEquals(i, command)).Select(i => i.Text ?? string.Empty).ToList();
        return Mnemonics.Assign([.. others, Strings.SortMenu])[^1];
    }

    private ToolStripMenuItem CreateCommand()
    {
        var command = new ToolStripMenuItem(Strings.SortMenu)
        {
            AccessibleName = Strings.SortMenuName,
            AccessibleDescription = Strings.SortMenuDescription,
            ToolTipText = Strings.SortMenuDescription,
        };
        Build(command);
        command.DropDownOpening += (_, _) => Build(command);
        return command;
    }

    /// <summary>(Re)builds the submenu from the current state: columns radio-checked, the direction, loaded order, sort again, dynamic mode.</summary>
    internal void Build(ToolStripMenuItem command)
    {
        var entries = new List<(string Text, ToolStripMenuItem Item)>();
        var column = Column;
        foreach (ColumnHeader header in _list.Columns)
        {
            var index = header.Index;
            var name = BaseText(header);
            var item = new ToolStripMenuItem { AccessibleName = Strings.SortColumnName(name), Checked = index == column };
            item.Click += (_, _) => SortBy(index, index == Column ? Ascending : true);
            entries.Add((name.Replace("&", "&&", StringComparison.Ordinal), item));
        }

        var ascending = new ToolStripMenuItem { AccessibleName = Strings.SortAscendingName, Checked = column >= 0 && Ascending };
        ascending.Click += (_, _) => SortBy(Math.Max(Column, 0), true);
        var descending = new ToolStripMenuItem { AccessibleName = Strings.SortDescendingName, Checked = column >= 0 && !Ascending };
        descending.Click += (_, _) => SortBy(Math.Max(Column, 0), false);
        var loaded = new ToolStripMenuItem { AccessibleName = Strings.SortLoadedOrderName, Checked = column < 0 };
        loaded.Click += (_, _) => ShowLoadedOrder();
        var again = new ToolStripMenuItem
        {
            AccessibleName = Strings.SortAgainName,
            Enabled = column >= 0,
            AccessibleDescription = column < 0 ? Strings.ActionUnavailable(Strings.SortNeedsColumn) : InOrder() ? Strings.SortAgainCurrent : Strings.SortAgainStale,
        };
        again.Click += (_, _) => SortAgain();
        var dynamic = new ToolStripMenuItem
        {
            AccessibleName = Strings.SortDynamicName,
            Checked = Dynamic,
            Enabled = column >= 0,
            AccessibleDescription = column < 0 ? Strings.ActionUnavailable(Strings.SortNeedsColumn) : Strings.SortDynamicDescription,
        };
        dynamic.Click += (_, _) => SetDynamic(!Dynamic);
        var enabled = _list.Columns.Count > 0;
        ascending.Enabled = descending.Enabled = enabled;
        entries.Add((Strings.SortAscending, ascending));
        entries.Add((Strings.SortDescending, descending));
        entries.Add((Strings.SortLoadedOrder, loaded));
        entries.Add((Strings.SortAgain, again));
        entries.Add((Strings.SortDynamic, dynamic));
        var texts = Mnemonics.Assign(entries.Select(e => e.Text).ToList());
        for (var i = 0; i < entries.Count; i++)
        {
            entries[i].Item.Text = texts[i];
            entries[i].Item.ToolTipText = entries[i].Item.AccessibleDescription;
        }

        var columns = _list.Columns.Count;
        var old = command.DropDownItems.Cast<ToolStripItem>().ToList();
        command.DropDownItems.Clear();
        foreach (var item in old)
        {
            item.Dispose();
        }

        command.DropDownItems.AddRange([.. entries.Take(columns).Select(e => (ToolStripItem)e.Item)]);
        if (columns > 0)
        {
            command.DropDownItems.Add(new ToolStripSeparator());
        }

        command.DropDownItems.AddRange([ascending, descending, new ToolStripSeparator(), loaded, again, dynamic]);
    }
}
