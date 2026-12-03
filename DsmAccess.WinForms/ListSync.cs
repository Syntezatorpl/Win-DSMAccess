using System.Runtime.CompilerServices;

namespace DsmAccess.WinForms;

/// <summary>
/// One table row: a stable key (the object's real identity, so live updates keep selection and cursor), the cell texts and an optional payload.
/// Several rows with the same key are kept and shown, but they are genuinely indistinguishable (see <see cref="ListSyncResult.AmbiguousKeys"/>).
/// </summary>
internal readonly record struct GridRow(string Key, string[] Cells, object? Tag = null);

/// <summary>What one <see cref="ListSync.Apply"/> did.</summary>
/// <param name="Added">Rows that got a new list item.</param>
/// <param name="Removed">List items whose key was no longer listed.</param>
/// <param name="AmbiguousKeys">Keys that occur more than once in the update (first-occurrence order); their rows are matched to the existing items of
/// that key in display order, which is the only matching possible because nothing distinguishes them. No key is invented for them.</param>
/// <param name="FocusMovedFrom">The key of the focused row when it disappeared and the focus moved to its neighbour; null otherwise.</param>
internal readonly record struct ListSyncResult(int Added, int Removed, IReadOnlyList<string> AmbiguousKeys, string? FocusMovedFrom);

/// <summary>
/// Updates a details ListView in place. Existing items keep their objects, selection, focus and native
/// list items; a text is written only when it changed, so a screen reader cursor does not jump during automatic refresh.
/// <para>
/// <c>reorder: false</c> (live update, background polling, reload after an action) never moves an existing row, also when a sorted column's value
/// changed: rows that disappeared are removed (the focus goes to the nearest remaining neighbour; the selection is never moved to an object the user
/// did not choose), new rows are inserted where the current order puts them (by the active sort, else after the row that precedes them in the
/// data), and the first visible row stays the same object. Only the explicit "Sortuj na bieżąco" mode of <see cref="ColumnSorter"/> re-sorts here.
/// </para>
/// <para>
/// <c>reorder: true</c> (an explicit refresh, a new search or filter, navigation) puts the rows in the order of the data and then applies the active
/// sort, moving the existing items (native sort) instead of re-creating them; the focused row is kept visible.
/// </para>
/// </summary>
internal static class ListSync
{
    /// <summary>The order of the rows of the last update, per list (the "loaded order" a sort can return to).</summary>
    private static readonly ConditionalWeakTable<ListView, List<ListViewItem>> SourceOrders = new();

    public static ListSyncResult Apply(ListView list, IReadOnlyList<GridRow> rows, bool reorder)
    {
        // The "Brak pozycji." row of an empty list that has the focus is not data (AccessibleListView).
        var accessible = list as AccessibleListView;
        if (accessible?.EmptyRow is not null)
        {
            if (rows.Count == 0 && list.Items.Count == 1)
            {
                // Still nothing to list: the row stays where the user is, and a refresh does not announce it again.
                SourceOrders.AddOrUpdate(list, []);
                return new ListSyncResult(0, 0, [], null);
            }

            accessible.HideEmptyRow();
        }

        var result = ApplyRows(list, rows, reorder);
        accessible?.Filled();
        return result;
    }

    /// <summary>The rows of data in <paramref name="list"/>: its items without the "Brak pozycji." row of an empty list that has the focus.</summary>
    public static int RowCount(ListView list) => list.Items.Count - ((list as AccessibleListView)?.EmptyRow is null ? 0 : 1);

    /// <summary>The items of <paramref name="list"/> that are data (without the "Brak pozycji." row).</summary>
    public static IEnumerable<ListViewItem> DataItems(ListView list) => list.Items.Cast<ListViewItem>().Where(i => !AccessibleListView.IsEmptyRow(i));

    private static ListSyncResult ApplyRows(ListView list, IReadOnlyList<GridRow> rows, bool reorder)
    {
        var sorter = ColumnSorter.Of(list);
        list.BeginUpdate();
        try
        {
            var before = list.Items.Cast<ListViewItem>().ToList();
            var focused = list.FocusedItem;
            var top = TopOf(list);

            // Match by the real key; several rows with one key take that key's existing items in display order (no invented "#2" identity).
            var pool = new Dictionary<string, Queue<ListViewItem>>(StringComparer.Ordinal);
            foreach (var item in before)
            {
                if (!pool.TryGetValue(item.Name, out var queue))
                {
                    pool[item.Name] = queue = new Queue<ListViewItem>();
                }

                queue.Enqueue(item);
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var ambiguous = new List<string>();
            var matched = new ListViewItem[rows.Count];
            var fresh = new HashSet<ListViewItem>();
            for (var i = 0; i < rows.Count; i++)
            {
                var key = rows[i].Key;
                if (!seen.Add(key) && !ambiguous.Contains(key))
                {
                    ambiguous.Add(key);
                }

                if (pool.TryGetValue(key, out var queue) && queue.Count > 0)
                {
                    matched[i] = queue.Dequeue();
                }
                else
                {
                    matched[i] = new ListViewItem { Name = key };
                    fresh.Add(matched[i]);
                }

                Fill(matched[i], rows[i]);
            }

            var kept = matched.Where(i => !fresh.Contains(i)).ToHashSet();
            var gone = before.Where(i => !kept.Contains(i)).ToList();
            var focusTarget = focused is not null && !kept.Contains(focused) ? Neighbour(before, before.IndexOf(focused), kept) : null;
            var topTarget = top is not null && !kept.Contains(top) ? Neighbour(before, before.IndexOf(top), kept) : top;
            foreach (var item in gone)
            {
                list.Items.Remove(item);
            }

            var order = before.Where(kept.Contains).ToList();
            if (reorder)
            {
                foreach (var item in matched.Where(fresh.Contains))
                {
                    list.Items.Add(item);
                }

                var target = matched.ToList();
                if (sorter is { IsActive: true })
                {
                    target = sorter.Ordered(target);
                }

                ApplyOrder(list, target);
            }
            else
            {
                PlaceNew(list, order, matched, fresh, sorter);
                if (sorter is { IsActive: true, Dynamic: true })
                {
                    ApplyOrder(list, sorter.Ordered(list.Items.Cast<ListViewItem>().ToList()));
                }
            }

            string? movedFrom = null;
            if (focusTarget is not null && list.FocusedItem is null)
            {
                focusTarget.Focused = true;
                movedFrom = focused!.Name;
            }

            SourceOrders.AddOrUpdate(list, [.. matched]);
            if (reorder)
            {
                list.FocusedItem?.EnsureVisible();
            }
            else
            {
                RestoreTop(list, topTarget);
            }

            return new ListSyncResult(fresh.Count, gone.Count, ambiguous, movedFrom);
        }
        finally
        {
            list.EndUpdate();
        }
    }

    /// <summary>Selects and focuses the row with the key, or the first row (an explicit choice: after creating an object, or a navigation).</summary>
    public static void Focus(ListView list, string? key = null)
    {
        if (RowCount(list) == 0)
        {
            return;
        }

        var target = key is null ? null : list.Items.Cast<ListViewItem>().FirstOrDefault(i => i.Name == key);
        target ??= list.Items[0];
        list.SelectedItems.Clear();
        target.Selected = true;
        target.Focused = true;
        target.EnsureVisible();
    }

    /// <summary>
    /// Runs <paramref name="update"/> (the state of the buttons that act on the selection) when the selection of <paramref name="list"/> changes:
    /// a selection at once, an empty selection after the current message, once. Seen on a NAS: the reload after deleting an
    /// account left the list without a selection for a moment; the update disabled the focused "Usuń…" button, Windows moved the focus to the
    /// list, the list put it on its first row and that row stayed selected instead of the neighbour. When the deferred update runs, the reload
    /// has already selected the neighbour (<see cref="Reselect"/>); a list that really has no selection then gets its buttons disabled.
    /// </summary>
    public static void FollowSelection(ListView list, Action update)
    {
        var pending = false;
        list.SelectedIndexChanged += (_, _) =>
        {
            if (list.SelectedItems.Count > 0 || !list.IsHandleCreated)
            {
                update();
                return;
            }

            if (pending)
            {
                return;
            }

            pending = true;
            list.BeginInvoke(() =>
            {
                pending = false;
                if (!list.IsDisposed)
                {
                    update();
                }
            });
        };
    }

    /// <summary>
    /// After a reload that left no row selected: selects the row that has the focus, which is the nearest neighbour when the selected row was
    /// removed (<see cref="Apply"/> moves the focus there), else the row with <paramref name="key"/>, else the first row. Without this,
    /// deleting an account would move the selection to the first row instead of the neighbour. A selection the user already has is never replaced.
    /// </summary>
    public static void Reselect(ListView list, string? key)
    {
        if (list.SelectedItems.Count > 0 || RowCount(list) == 0)
        {
            return;
        }

        if (list.FocusedItem is { } focused)
        {
            focused.Selected = true;
            focused.EnsureVisible();
            return;
        }

        Focus(list, key);
    }

    /// <summary>
    /// After an explicit load: selects and focuses the first row only when no row is selected and none has the focus (the first display of the list,
    /// so the keyboard lands on a row). A refresh never replaces a selection or a focused row the user already has.
    /// </summary>
    public static void FocusInitial(ListView list)
    {
        if (RowCount(list) > 0 && list.SelectedItems.Count == 0 && list.FocusedItem is null)
        {
            Focus(list);
        }
    }

    /// <summary>The rows in the order of the last update (items still in the list only), used to return from a sort to the loaded order.</summary>
    internal static List<ListViewItem> LoadedOrder(ListView list)
    {
        var current = list.Items.Cast<ListViewItem>().ToList();
        if (!SourceOrders.TryGetValue(list, out var source))
        {
            return current;
        }

        var present = current.ToHashSet();
        var ordered = source.Where(present.Contains).ToList();
        ordered.AddRange(current.Where(i => !ordered.Contains(i)));
        return ordered;
    }

    /// <summary>
    /// Puts the items into <paramref name="target"/> order without re-creating them: the native sort moves list items with their selection and
    /// focus (measured). The list must hold exactly the items of <paramref name="target"/>.
    /// </summary>
    internal static void ApplyOrder(ListView list, IReadOnlyList<ListViewItem> target)
    {
        var current = list.Items.Cast<ListViewItem>().ToList();
        if (current.SequenceEqual(target))
        {
            return;
        }

        if (!list.IsHandleCreated)
        {
            list.Items.Clear();
            list.Items.AddRange([.. target]);
            return;
        }

        var position = new Dictionary<ListViewItem, int>(target.Count);
        for (var i = 0; i < target.Count; i++)
        {
            position[target[i]] = i;
        }

        // The setter sorts at once (measured); it is cleared right away so that no later Add/Insert re-sorts the whole list (measured too).
        list.ListViewItemSorter = new PositionComparer(position);
        list.ListViewItemSorter = null;
    }

    private static void PlaceNew(ListView list, List<ListViewItem> order, ListViewItem[] matched, HashSet<ListViewItem> fresh, ColumnSorter? sorter)
    {
        if (fresh.Count == 0)
        {
            return;
        }

        if (order.Count == 0)
        {
            IReadOnlyList<ListViewItem> all = sorter is { IsActive: true } ? sorter.Ordered(matched) : matched;
            list.Items.AddRange([.. all]);
            return;
        }

        List<ListViewItem> final;
        if (sorter is { IsActive: true })
        {
            // Existing rows keep their places (even if their values no longer fit the sort); a new row goes before the first row that sorts after it.
            final = order;
            foreach (var item in matched.Where(fresh.Contains))
            {
                var at = final.FindIndex(existing => sorter.Compare(item, existing) < 0);
                final.Insert(at < 0 ? final.Count : at, item);
            }
        }
        else
        {
            // A new row follows the row that precedes it in the data (or leads when nothing precedes it).
            var head = new List<ListViewItem>();
            var after = new Dictionary<ListViewItem, List<ListViewItem>>();
            var group = head;
            foreach (var item in matched)
            {
                if (fresh.Contains(item))
                {
                    group.Add(item);
                }
                else if (after.TryGetValue(item, out var followers))
                {
                    group = followers;
                }
                else
                {
                    group = after[item] = [];
                }
            }

            final = [.. head];
            foreach (var existing in order)
            {
                final.Add(existing);
                if (after.TryGetValue(existing, out var followers))
                {
                    final.AddRange(followers);
                }
            }
        }

        for (var i = 0; i < final.Count; i++)
        {
            if (fresh.Contains(final[i]))
            {
                list.Items.Insert(i, final[i]);
            }
        }
    }

    /// <summary>The nearest item of <paramref name="kept"/> after <paramref name="index"/> in <paramref name="before"/>, else the nearest before it.</summary>
    private static ListViewItem? Neighbour(List<ListViewItem> before, int index, HashSet<ListViewItem> kept)
    {
        for (var i = index + 1; i < before.Count; i++)
        {
            if (kept.Contains(before[i]))
            {
                return before[i];
            }
        }

        for (var i = index - 1; i >= 0; i--)
        {
            if (kept.Contains(before[i]))
            {
                return before[i];
            }
        }

        return null;
    }

    private static ListViewItem? TopOf(ListView list)
    {
        if (!list.IsHandleCreated || list.View != View.Details || list.Items.Count == 0)
        {
            return null;
        }

        try
        {
            return list.TopItem;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static void RestoreTop(ListView list, ListViewItem? top)
    {
        if (top is null || top.ListView != list || !list.IsHandleCreated || list.View != View.Details)
        {
            return;
        }

        try
        {
            if (!ReferenceEquals(list.TopItem, top))
            {
                list.TopItem = top;
            }
        }
        catch (InvalidOperationException)
        {
            // TopItem is only defined for the details view of a created list.
        }
    }

    private static void Fill(ListViewItem item, GridRow row)
    {
        item.Tag = row.Tag;
        if (item.Text != row.Cells[0])
        {
            item.Text = row.Cells[0];
        }

        while (item.SubItems.Count < row.Cells.Length)
        {
            item.SubItems.Add(string.Empty);
        }

        for (var c = 1; c < row.Cells.Length; c++)
        {
            if (item.SubItems[c].Text != row.Cells[c])
            {
                item.SubItems[c].Text = row.Cells[c];
            }
        }
    }

    private sealed class PositionComparer(Dictionary<ListViewItem, int> position) : System.Collections.IComparer
    {
        public int Compare(object? x, object? y) =>
            (x is ListViewItem a && position.TryGetValue(a, out var pa) ? pa : int.MaxValue)
                .CompareTo(y is ListViewItem b && position.TryGetValue(b, out var pb) ? pb : int.MaxValue);
    }
}
