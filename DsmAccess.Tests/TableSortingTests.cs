using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using DsmAccess.Core.Administration;
using DsmAccess.Core.DownloadStation;
using DsmAccess.Core.FileStation;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// Helpers for details lists with handles on an STA thread, never shown and never given input. A header click is the framework's own
/// <c>OnColumnClick</c>; a keyboard command is <see cref="ToolStripItem.PerformClick"/> on the menu item a user reaches with Shift+F10 or Alt.
/// </summary>
internal static class TableRig
{
    public static GridRow Row(string key, string name, double value) => new(key, [name, value.ToString(System.Globalization.CultureInfo.InvariantCulture)], value);

    public static ListView Table(bool multiSelect = true, int height = 0)
    {
        var list = DialogUi.Table("Lista", null, multiSelect, ("Nazwa", 120), ("Wartość", 80));
        if (height > 0)
        {
            list.Dock = DockStyle.None;
            list.Size = new Size(300, height);
        }

        _ = list.Handle;
        ColumnSorter.SetNumeric(list, 1, i => i.Tag as double?);
        return list;
    }

    public static string[] Keys(ListView list) => list.Items.Cast<ListViewItem>().Select(i => i.Name).ToArray();

    public static string[] Selected(ListView list) => list.SelectedItems.Cast<ListViewItem>().Select(i => i.Name).ToArray();

    public static ListViewItem Item(ListView list, string key) => list.Items.Cast<ListViewItem>().Single(i => i.Name == key);

    public static void ClickHeader(ListView list, int column) =>
        typeof(ListView).GetMethod("OnColumnClick", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(list, [new ColumnClickEventArgs(column)]);

    /// <summary>The "Sortuj według" command of a menu (built as when the user opens it).</summary>
    public static ToolStripMenuItem SortCommand(ToolStripItemCollection items) =>
        items.OfType<ToolStripMenuItem>().Single(i => i.AccessibleName == Strings.SortMenuName);

    /// <summary>Opens <paramref name="command"/>'s submenu content for <paramref name="list"/> and returns the entry with <paramref name="accessibleName"/>.</summary>
    public static ToolStripMenuItem Entry(ListView list, ToolStripMenuItem command, string accessibleName)
    {
        ColumnSorter.Of(list)!.Build(command);
        return command.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.AccessibleName == accessibleName);
    }

    public static void Open(ContextMenuStrip menu) =>
        typeof(ToolStripDropDown).GetMethod("OnOpening", BindingFlags.NonPublic | BindingFlags.Instance, [typeof(System.ComponentModel.CancelEventArgs)])!
            .Invoke(menu, [new System.ComponentModel.CancelEventArgs()]);

    public static void InPolish(Action work) => NavigationRig.InLanguage("pl", work);
}

/// <summary>Live updates keep the order, the row objects, the selection, the focus and the first visible row; explicit commands re-sort.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class LiveUpdateOrderTests
{
    [Fact]
    public void A_sorted_value_that_changes_during_polling_does_not_move_its_row_until_an_explicit_re_sort() => TableRig.InPolish(() =>
    {
        using var list = TableRig.Table();
        ListSync.Apply(list, [TableRig.Row("a", "alfa", 1), TableRig.Row("b", "beta", 2), TableRig.Row("c", "gamma", 3)], reorder: true);
        ColumnSorter.SortBy(list, 1, ascending: false);
        Assert.Equal(["c", "b", "a"], TableRig.Keys(list));
        var objects = list.Items.Cast<ListViewItem>().ToArray();

        // Polling: "a" becomes the largest value; nothing moves (ListSync used to sort in its finally block: a, c, b).
        var result = ListSync.Apply(list, [TableRig.Row("a", "alfa", 9), TableRig.Row("b", "beta", 2), TableRig.Row("c", "gamma", 3)], reorder: false);
        Assert.Equal(["c", "b", "a"], TableRig.Keys(list));
        Assert.Equal(objects, list.Items.Cast<ListViewItem>().ToArray());
        Assert.Equal("9", TableRig.Item(list, "a").SubItems[1].Text);
        Assert.Equal((0, 0), (result.Added, result.Removed));
        Assert.False(ColumnSorter.Of(list)!.InOrder());
        Assert.Contains("zmieniły się", ColumnSorter.Of(list)!.Describe());

        // An explicit refresh (reorder: true) or "Sortuj ponownie" re-sorts, with the same row objects.
        ListSync.Apply(list, [TableRig.Row("a", "alfa", 9), TableRig.Row("b", "beta", 2), TableRig.Row("c", "gamma", 3)], reorder: true);
        Assert.Equal(["a", "c", "b"], TableRig.Keys(list));
        Assert.Equal(objects.OrderBy(o => o.Name).ToArray(), list.Items.Cast<ListViewItem>().OrderBy(o => o.Name).ToArray());
        Assert.True(ColumnSorter.Of(list)!.InOrder());
    });

    [Fact]
    public void Sort_again_applies_the_current_values_and_the_dynamic_mode_sorts_at_every_update() => TableRig.InPolish(() =>
    {
        using var list = TableRig.Table();
        var sorter = ColumnSorter.Of(list)!;
        ListSync.Apply(list, [TableRig.Row("a", "alfa", 1), TableRig.Row("b", "beta", 2)], reorder: true);
        sorter.SortBy(1, ascending: true);
        ListSync.Apply(list, [TableRig.Row("a", "alfa", 5), TableRig.Row("b", "beta", 2)], reorder: false);
        Assert.Equal(["a", "b"], TableRig.Keys(list));
        sorter.SortAgain();
        Assert.Equal(["b", "a"], TableRig.Keys(list));

        sorter.SetDynamic(true);
        Assert.Equal("Wartość (rosnąco, na bieżąco)", list.Columns[1].Text);
        ListSync.Apply(list, [TableRig.Row("a", "alfa", 0), TableRig.Row("b", "beta", 2)], reorder: false);
        Assert.Equal(["a", "b"], TableRig.Keys(list)); // the opt-in mode moves rows during live updates

        sorter.SetDynamic(false);
        Assert.Equal("Wartość (rosnąco)", list.Columns[1].Text);
        ListSync.Apply(list, [TableRig.Row("a", "alfa", 7), TableRig.Row("b", "beta", 2)], reorder: false);
        Assert.Equal(["a", "b"], TableRig.Keys(list));
    });

    [Fact]
    public void A_new_row_is_inserted_where_the_sort_puts_it_and_no_existing_row_moves() => TableRig.InPolish(() =>
    {
        using var list = TableRig.Table();
        ListSync.Apply(list, [TableRig.Row("a", "alfa", 10), TableRig.Row("b", "beta", 20), TableRig.Row("c", "gamma", 30)], reorder: true);
        ColumnSorter.SortBy(list, 1, ascending: true);
        // "c" changed to 5 (stays last), "d" is new with 15: it goes before the first row that sorts after it ("b").
        var result = ListSync.Apply(list, [TableRig.Row("a", "alfa", 10), TableRig.Row("b", "beta", 20), TableRig.Row("c", "gamma", 5), TableRig.Row("d", "delta", 15)], reorder: false);
        Assert.Equal(["a", "d", "b", "c"], TableRig.Keys(list));
        Assert.Equal(1, result.Added);
    });

    [Fact]
    public void Without_a_sort_a_new_row_follows_the_row_that_precedes_it_in_the_data() => TableRig.InPolish(() =>
    {
        using var list = TableRig.Table();
        ListSync.Apply(list, [TableRig.Row("a", "a", 1), TableRig.Row("b", "b", 2), TableRig.Row("c", "c", 3)], reorder: true);
        ListSync.Apply(list, [TableRig.Row("x", "x", 0), TableRig.Row("a", "a", 1), TableRig.Row("b", "b", 2), TableRig.Row("y", "y", 0), TableRig.Row("z", "z", 0), TableRig.Row("c", "c", 3)], reorder: false);
        Assert.Equal(["x", "a", "b", "y", "z", "c"], TableRig.Keys(list));
    });

    [Fact]
    public void When_the_focused_row_disappears_the_neighbour_gets_the_focus_and_nothing_is_selected_for_the_user() => TableRig.InPolish(() =>
    {
        using var list = TableRig.Table();
        ListSync.Apply(list, [TableRig.Row("a", "a", 1), TableRig.Row("b", "b", 2), TableRig.Row("c", "c", 3)], reorder: true);
        TableRig.Item(list, "b").Selected = true;
        TableRig.Item(list, "b").Focused = true;

        var result = ListSync.Apply(list, [TableRig.Row("a", "a", 1), TableRig.Row("c", "c", 3)], reorder: false);
        Assert.Equal("c", list.FocusedItem?.Name); // the next row; the previous one when the last row went
        Assert.Empty(list.SelectedItems);
        Assert.Equal("b", result.FocusMovedFrom);
        Assert.Equal(1, result.Removed);

        TableRig.Item(list, "c").Selected = true;
        ListSync.Apply(list, [TableRig.Row("a", "a", 1)], reorder: false);
        Assert.Equal("a", list.FocusedItem?.Name);
        Assert.Empty(list.SelectedItems);

        ListSync.Apply(list, [], reorder: false);
        Assert.Empty(list.Items);
    });

    [Fact]
    public void A_multi_selection_survives_live_updates_and_an_explicit_re_sort() => TableRig.InPolish(() =>
    {
        using var list = TableRig.Table();
        ListSync.Apply(list, [TableRig.Row("a", "a", 4), TableRig.Row("b", "b", 3), TableRig.Row("c", "c", 2), TableRig.Row("d", "d", 1)], reorder: true);
        TableRig.Item(list, "a").Selected = true;
        TableRig.Item(list, "c").Selected = true;
        TableRig.Item(list, "c").Focused = true;

        ListSync.Apply(list, [TableRig.Row("a", "a", 5), TableRig.Row("b", "b", 3), TableRig.Row("c", "c", 0), TableRig.Row("d", "d", 1)], reorder: false);
        Assert.Equal(["a", "c"], TableRig.Selected(list).Order().ToArray());
        Assert.Equal("c", list.FocusedItem?.Name);

        ColumnSorter.SortBy(list, 1, ascending: true);
        Assert.Equal(["c", "d", "b", "a"], TableRig.Keys(list));
        Assert.Equal(["a", "c"], TableRig.Selected(list).Order().ToArray());
        Assert.Equal("c", list.FocusedItem?.Name);
    });

    [Fact]
    public void Repeated_keys_are_reported_and_never_take_the_identity_of_another_real_key() => TableRig.InPolish(() =>
    {
        using var list = TableRig.Table();
        ListSync.Apply(list, [new GridRow("a", ["a", "x"]), new GridRow("a#2", ["a#2", "real"])], reorder: false);
        var real = TableRig.Item(list, "a#2");
        real.Selected = true;

        // Formerly the second "a" was keyed "a#2" and took over the real "a#2" row (its selection then showed "dup").
        var result = ListSync.Apply(list, [new GridRow("a", ["a", "x"]), new GridRow("a", ["a", "dup"]), new GridRow("a#2", ["a#2", "real"])], reorder: false);
        Assert.Same(real, list.SelectedItems.Cast<ListViewItem>().Single());
        Assert.Equal("real", real.SubItems[1].Text);
        Assert.Equal(["a"], result.AmbiguousKeys);
        Assert.Equal(3, list.Items.Count); // nothing the NAS listed is hidden
        Assert.Equal(2, list.Items.Cast<ListViewItem>().Count(i => i.Name == "a")); // both carry the real key; none an invented one

        // The repeated rows keep their items in display order (nothing else distinguishes them); the next update without the repeat removes one.
        var second = list.Items.Cast<ListViewItem>().Where(i => i.Name == "a").ElementAt(1);
        ListSync.Apply(list, [new GridRow("a", ["a", "x"]), new GridRow("a", ["a", "dup2"]), new GridRow("a#2", ["a#2", "real"])], reorder: false);
        Assert.Equal("dup2", second.SubItems[1].Text);
        result = ListSync.Apply(list, [new GridRow("a", ["a", "x"]), new GridRow("a#2", ["a#2", "real"])], reorder: false);
        Assert.Empty(result.AmbiguousKeys);
        Assert.Equal(["a", "a#2"], TableRig.Keys(list));
    });

    [Fact]
    public void A_new_key_gets_a_new_row_and_a_deleted_key_loses_its_row_in_both_modes() => TableRig.InPolish(() =>
    {
        using var list = TableRig.Table();
        ListSync.Apply(list, [TableRig.Row("1", "one", 1), TableRig.Row("2", "two", 2)], reorder: true);
        var one = TableRig.Item(list, "1");
        var result = ListSync.Apply(list, [TableRig.Row("1", "one", 1), TableRig.Row("3", "three", 3)], reorder: true);
        Assert.Equal((1, 1), (result.Added, result.Removed));
        Assert.Same(one, TableRig.Item(list, "1"));
        Assert.Equal(["1", "3"], TableRig.Keys(list));
        Assert.Equal("1", TableRig.Item(list, "1").Name);
    });

    [Fact]
    public void The_first_visible_row_stays_the_same_object_when_rows_above_it_disappear() => TableRig.InPolish(() =>
    {
        using var form = new Form { ShowInTaskbar = false, Size = new Size(400, 300) };
        var list = TableRig.Table(height: 120);
        form.Controls.Add(list);
        _ = form.Handle;
        var rows = Enumerable.Range(0, 60).Select(i => TableRig.Row(i.ToString("00"), "row " + i, i)).ToList();
        ListSync.Apply(list, rows, reorder: true);
        list.TopItem = TableRig.Item(list, "30");
        var top = list.TopItem;
        Assert.Equal("30", top?.Name); // measured: TopItem works for a created, unshown list
        ListSync.Apply(list, rows.Where(r => r.Key is not ("05" or "06" or "07")).ToList(), reorder: false);
        Assert.Same(top, list.TopItem);

        ListSync.Apply(list, rows.Where(r => r.Key is not ("05" or "06" or "07" or "30")).ToList(), reorder: false);
        Assert.Equal("31", list.TopItem?.Name); // the neighbour of the first visible row that went
    });

    [Fact]
    public void A_sort_of_a_column_that_was_rebuilt_ends_and_the_loaded_order_returns() => TableRig.InPolish(() =>
    {
        using var list = TableRig.Table();
        ListSync.Apply(list, [TableRig.Row("b", "b", 1), TableRig.Row("a", "a", 2)], reorder: true);
        ColumnSorter.SortBy(list, 0, ascending: true);
        Assert.Equal(["a", "b"], TableRig.Keys(list));

        ColumnSorter.Of(list)!.ShowLoadedOrder();
        Assert.Equal(["b", "a"], TableRig.Keys(list));
        Assert.Equal(["Nazwa", "Wartość"], list.Columns.Cast<ColumnHeader>().Select(c => c.Text));

        ColumnSorter.SortBy(list, 0, ascending: false);
        list.Columns.Clear(); // a window that rebuilds its columns (logs, system sections)
        list.Columns.Add("Inna", 100);
        Assert.Equal(-1, ColumnSorter.Of(list)!.Column);
        ListSync.Apply(list, [TableRig.Row("b", "b", 1), TableRig.Row("a", "a", 2)], reorder: true);
        Assert.Equal(["b", "a"], TableRig.Keys(list));
    });

    [Fact]
    public void An_explicit_load_selects_the_first_row_only_when_the_user_has_none() => TableRig.InPolish(() =>
    {
        using var list = TableRig.Table();
        ListSync.Apply(list, [TableRig.Row("a", "a", 1), TableRig.Row("b", "b", 2), TableRig.Row("c", "c", 3)], reorder: true);
        ListSync.FocusInitial(list);
        Assert.Equal(["a"], TableRig.Selected(list));

        list.SelectedItems.Clear();
        TableRig.Item(list, "c").Selected = true;
        TableRig.Item(list, "c").Focused = true;
        ListSync.Apply(list, [TableRig.Row("a", "a", 1), TableRig.Row("b", "b", 2), TableRig.Row("c", "c", 3)], reorder: true);
        ListSync.FocusInitial(list); // several panels used to call ListSync.Focus(list) here and move the selection to the first row
        Assert.Equal(["c"], TableRig.Selected(list));

        TableRig.Item(list, "c").Selected = false; // a focused row without selection is the user's choice too
        ListSync.FocusInitial(list);
        Assert.Empty(list.SelectedItems);
        Assert.Equal("c", list.FocusedItem?.Name);
    });
}

/// <summary>The keyboard sort command, its state and its announcement text.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class SortCommandTests
{
    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Every_table_has_the_sort_command_in_its_context_menu_with_columns_direction_and_modes(string language) => NavigationRig.InLanguage(language, () =>
    {
        using var list = TableRig.Table();
        ListSync.Apply(list, [TableRig.Row("a", "b-name", 2), TableRig.Row("b", "a-name", 1)], reorder: true);
        var menu = list.ContextMenuStrip!;
        var command = TableRig.SortCommand(menu.Items);
        Assert.Equal(Strings.SortMenuDescription, command.AccessibleDescription);
        Assert.Equal(["Nazwa", "Wartość"], command.DropDownItems.OfType<ToolStripMenuItem>().Take(2).Select(i => Strings.Plain(i.Text!)));
        Assert.False(TableRig.Entry(list, command, Strings.SortAscendingName).Checked);
        Assert.True(TableRig.Entry(list, command, Strings.SortLoadedOrderName).Checked);
        Assert.False(TableRig.Entry(list, command, Strings.SortAgainName).Enabled);
        Assert.False(TableRig.Entry(list, command, Strings.SortDynamicName).Enabled);
        Assert.Empty(NavigationRig.MenuDuplicates(command.DropDownItems));

        TableRig.Entry(list, command, Strings.SortColumnName("Nazwa")).PerformClick();
        Assert.Equal(["b", "a"], TableRig.Keys(list));
        Assert.Null(list.ListViewItemSorter); // never left assigned: WinForms would re-sort the whole list at every Add/Insert (measured)
        Assert.Equal("Nazwa" + Strings.SortAscendingSuffix, list.Columns[0].Text);
        Assert.True(TableRig.Entry(list, command, Strings.SortColumnName("Nazwa")).Checked);
        Assert.True(TableRig.Entry(list, command, Strings.SortAscendingName).Checked);

        TableRig.Entry(list, command, Strings.SortDescendingName).PerformClick();
        Assert.Equal(["a", "b"], TableRig.Keys(list));
        Assert.Equal("Nazwa" + Strings.SortDescendingSuffix, list.Columns[0].Text);

        TableRig.Entry(list, command, Strings.SortColumnName("Wartość")).PerformClick(); // another column: ascending, the old header loses its suffix
        Assert.Equal(["b", "a"], TableRig.Keys(list));
        Assert.Equal(["Nazwa", "Wartość" + Strings.SortAscendingSuffix], list.Columns.Cast<ColumnHeader>().Select(c => c.Text));

        TableRig.Entry(list, command, Strings.SortDynamicName).PerformClick();
        Assert.True(ColumnSorter.Of(list)!.Dynamic);
        TableRig.Entry(list, command, Strings.SortLoadedOrderName).PerformClick();
        Assert.Equal(["a", "b"], TableRig.Keys(list));
        Assert.False(ColumnSorter.Of(list)!.Dynamic);
        Assert.Equal(-1, ColumnSorter.Of(list)!.Column);
    });

    [Fact]
    public void A_header_click_is_the_same_command_and_toggles_the_direction() => TableRig.InPolish(() =>
    {
        using var list = TableRig.Table();
        ListSync.Apply(list, [TableRig.Row("a", "x10", 1), TableRig.Row("b", "x9", 2)], reorder: true);
        TableRig.ClickHeader(list, 0);
        Assert.Equal(["b", "a"], TableRig.Keys(list)); // natural order: x9 before x10
        TableRig.ClickHeader(list, 0);
        Assert.Equal(["a", "b"], TableRig.Keys(list));
        Assert.Equal("Nazwa (malejąco)", list.Columns[0].Text);
    });

    [Fact]
    public void Unknown_numbers_sort_last_in_both_directions_and_ties_keep_their_order() => TableRig.InPolish(() =>
    {
        using var list = TableRig.Table();
        ListSync.Apply(list, [new GridRow("n", ["n", "-"], null), TableRig.Row("a", "a", 1), TableRig.Row("t1", "t1", 2), TableRig.Row("t2", "t2", 2)], reorder: true);
        ColumnSorter.SortBy(list, 1, ascending: true);
        Assert.Equal(["a", "t1", "t2", "n"], TableRig.Keys(list));
        ColumnSorter.SortBy(list, 1, ascending: false);
        Assert.Equal(["t1", "t2", "a", "n"], TableRig.Keys(list));
    });

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void The_sort_state_is_described_in_both_languages(string language) => NavigationRig.InLanguage(language, () =>
    {
        using var list = TableRig.Table();
        var sorter = ColumnSorter.Of(list)!;
        ListSync.Apply(list, [TableRig.Row("a", "a", 1)], reorder: true);
        var loaded = sorter.Describe();
        sorter.SortBy(1, ascending: false);
        var sorted = sorter.Describe();
        sorter.SetDynamic(true);
        var dynamic = sorter.Describe();

        Assert.Equal(language == "pl" ? "Kolejność wczytania, bez sortowania." : "Loaded order, not sorted.", loaded);
        Assert.Equal(language == "pl"
            ? "Posortowano: Wartość, malejąco."
            : "Sorted: Wartość, descending.", sorted);
        Assert.Contains(language == "pl" ? "Na bieżąco" : "Kept sorted", dynamic);
        Assert.EndsWith(".", Strings.SortDynamicDescription);
        Assert.EndsWith(".", Strings.SortMenuDescription);
    });

    [Fact]
    public void A_context_menu_given_later_gets_the_command_at_its_end_after_its_own_items() => TableRig.InPolish(() =>
    {
        using var list = TableRig.Table();
        var own = list.ContextMenuStrip!;
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("&Szczegóły") { AccessibleName = "Szczegóły" });
        list.ContextMenuStrip = menu;
        Assert.True(own.IsDisposed);
        menu.Items.Add(new ToolStripMenuItem("S&prawdź") { AccessibleName = "Sprawdź" }); // added after the list got the menu (Package Center does so)
        TableRig.Open(menu);

        Assert.Equal(["Szczegóły", "Sprawdź", Strings.SortMenuName], menu.Items.OfType<ToolStripMenuItem>().Select(i => i.AccessibleName));
        Assert.IsType<ToolStripSeparator>(menu.Items[^2]);
        Assert.Equal(1, menu.Items.OfType<ToolStripMenuItem>().Count(i => i.AccessibleName == Strings.SortMenuName));
        Assert.Empty(NavigationRig.MenuDuplicates(menu.Items)); // "Sortuj według" does not take the S of "Szczegóły"
        Assert.Equal(1, menu.Items.IndexOf(menu.Items.OfType<ToolStripMenuItem>().Single(i => i.AccessibleName == "Sprawdź")));
    });

    [Fact]
    public void A_list_whose_order_is_the_plan_is_not_sortable() => TableRig.InPolish(() =>
    {
        using var dialog = ConfirmDialog.Create(new ConfirmSpec("Plan", "Kroki planu:", ["&Zainstaluj"], true, "&Kroki:", "Kroki planu", ["krok 2", "krok 1"]));
        var list = NavigationRig.All(dialog).OfType<ListView>().Single();
        Assert.Null(ColumnSorter.Of(list));
        Assert.Null(list.ContextMenuStrip);
        Assert.Equal(["krok 2", "krok 1"], list.Items.Cast<ListViewItem>().Select(i => i.Text));
    });

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Module_windows_offer_the_command_in_the_actions_menu_between_their_actions_and_the_window_commands(string language) =>
        NavigationRig.InLanguage(language, () =>
        {
            using var session = NavigationRig.Session();
            using var window = new DownloadStationForm(session);
            var menu = (ToolStripMenuItem)window.ActionsMenu!.Items[0];
            var names = menu.DropDownItems.OfType<ToolStripMenuItem>().Select(i => i.AccessibleName).ToList();
            Assert.Equal(window.ModuleActions.Count, names.IndexOf(Strings.SortMenuName));
            Assert.Empty(NavigationRig.MenuDuplicates(menu.DropDownItems));
            Assert.Empty(NavigationRig.MenuDuplicates(window.MainList.ContextMenuStrip!.Items));

            var command = TableRig.SortCommand(menu.DropDownItems);
            TableRig.Entry(window.MainList, command, Strings.SortColumnName(Strings.Plain(Strings.DsColProgress))).PerformClick();
            Assert.EndsWith(Strings.SortAscendingSuffix, window.MainList.Columns[2].Text);
        });
}

/// <summary>Windows that used to clear and re-add their rows, explicit refresh versus polling, and the return from a modal edit.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class TableRefreshTests
{
    private static BackgroundTaskInfo Task(string id, double progress = 0.5) => new("SYNO.FileStation.CopyMove", id, false, null, "/x/" + id, null, progress, null, null);

    private static SharingLink Link(string id) => new(id, $"https://gofile.me/{id}", $"/docs/{id}.txt", $"{id}.txt", false, false, null, null, "valid");

    [Fact]
    public void Background_task_polling_keeps_rows_order_and_selection_and_never_selects_for_the_user() => TableRig.InPolish(() =>
    {
        using var session = NavigationRig.Session();
        using var form = NavigationRig.Created(new BackgroundTasksForm(new FileStationService(session.Transport)));
        var list = NavigationRig.Created((ListView)typeof(BackgroundTasksForm).GetField("_list", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form)!);
        var fill = typeof(BackgroundTasksForm).GetMethod("Fill", BindingFlags.NonPublic | BindingFlags.Instance)!;
        fill.Invoke(form, [new List<BackgroundTaskInfo> { Task("1"), Task("2"), Task("3") }, true]); // first display (explicit)
        Assert.Equal(["1"], TableRig.Selected(list));
        var objects = list.Items.Cast<ListViewItem>().ToArray();

        ColumnSorter.SortBy(list, 2, ascending: true); // "Postęp"
        list.SelectedItems.Clear();
        TableRig.Item(list, "2").Selected = true;
        TableRig.Item(list, "2").Focused = true;
        var order = TableRig.Keys(list);
        fill.Invoke(form, [new List<BackgroundTaskInfo> { Task("1", 0.9), Task("2", 0.1), Task("3", 0.6) }, false]); // a 3-second poll
        Assert.Equal(order, TableRig.Keys(list));
        Assert.Equal(objects.OrderBy(o => o.Name), list.Items.Cast<ListViewItem>().OrderBy(o => o.Name));
        Assert.Equal(["2"], TableRig.Selected(list));

        fill.Invoke(form, [new List<BackgroundTaskInfo> { Task("1"), Task("3") }, false]); // task 2 ended elsewhere
        Assert.Empty(list.SelectedItems); // formerly the first task was selected
        Assert.Equal("3", list.FocusedItem?.Name);
    });

    [Fact]
    public void Refreshing_or_deleting_sharing_links_keeps_the_users_selection_or_drops_it_never_moves_it() => TableRig.InPolish(() =>
    {
        using var session = NavigationRig.Session();
        using var form = NavigationRig.Created(new SharingLinksForm(new FileStationService(session.Transport)));
        var list = NavigationRig.Created(form.LinkList);
        form.Fill([Link("a"), Link("b"), Link("c")]);
        Assert.Equal(["a"], form.SelectedLinks.Select(l => l.Id)); // first display: the first link
        list.SelectedItems.Clear();
        TableRig.Item(list, "b").Selected = true;
        TableRig.Item(list, "b").Focused = true;

        form.Fill([Link("a"), Link("b"), Link("c")]); // "Odśwież"
        Assert.Equal(["b"], form.SelectedLinks.Select(l => l.Id));
        Assert.Equal("https://gofile.me/b", form.ShownUrls);

        form.Fill([Link("a"), Link("c")]); // after deleting "b"
        Assert.Empty(form.SelectedLinks); // the next Delete cannot hit a link nobody chose
        Assert.Equal("c", list.FocusedItem?.Name);
        Assert.False(form.DeleteButton.Enabled);
    });

    [Fact]
    public void Download_station_polling_keeps_a_progress_sorted_list_still_and_refresh_re_sorts() => TableRig.InPolish(() =>
    {
        using var session = NavigationRig.Session();
        using var window = new DownloadStationForm(session);
        var list = NavigationRig.Created(window.MainList);
        var tasks = typeof(DownloadStationForm).GetField("_tasks", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var populate = typeof(DownloadStationForm).GetMethod("Populate", BindingFlags.NonPublic | BindingFlags.Instance)!;
        static DownloadTask Task(string id, long done) => new(id, "plik " + id, "downloading", 100, done, 0, 10, 0, "/d");

        tasks.SetValue(window, new List<DownloadTask> { Task("a", 10), Task("b", 50), Task("c", 90) });
        populate.Invoke(window, [true]);
        ColumnSorter.SortBy(list, 2, ascending: false); // "Postęp", highest first
        Assert.Equal(["c", "b", "a"], TableRig.Keys(list));
        TableRig.Item(list, "b").Selected = true;
        TableRig.Item(list, "b").Focused = true;

        tasks.SetValue(window, new List<DownloadTask> { Task("a", 95), Task("b", 60), Task("c", 91) });
        populate.Invoke(window, [false]); // the 5-second timer path (RefreshAsync(manual: false))
        Assert.Equal(["c", "b", "a"], TableRig.Keys(list));
        Assert.Equal(["b"], TableRig.Selected(list));
        Assert.Equal(Formatters.Percent(95), TableRig.Item(list, "a").SubItems[2].Text);

        populate.Invoke(window, [true]); // "Odśwież" (F5) or a new search: explicit, re-sorted
        Assert.Equal(["a", "c", "b"], TableRig.Keys(list));
        Assert.Equal(["b"], TableRig.Selected(list));
    });

    [Fact]
    public void After_a_modal_edit_the_edited_row_keeps_its_place_selection_and_focus() => TableRig.InPolish(() =>
    {
        using var window = new EditableModule(NavigationRig.Session());
        var list = NavigationRig.Created(window.MainList);
        window.Data = [TableRig.Row("a", "alfa", 1), TableRig.Row("b", "beta", 2), TableRig.Row("c", "gamma", 3)];
        Assert.True(window.Refresh(manual: true).IsCompletedSuccessfully);
        Assert.Equal(["a"], TableRig.Selected(list)); // first display
        ColumnSorter.SortBy(list, 1, ascending: true);
        list.SelectedItems.Clear();
        TableRig.Item(list, "b").Selected = true;
        TableRig.Item(list, "b").Focused = true;

        // The edit dialog saved "b" with a value that sorts last; AfterSavedAsync reads the list again (silent path).
        window.Data = [TableRig.Row("a", "alfa", 1), TableRig.Row("b", "beta", 9), TableRig.Row("c", "gamma", 3)];
        Assert.True(window.Saved("Zapisano").IsCompletedSuccessfully);
        Assert.Equal(["a", "b", "c"], TableRig.Keys(list));
        Assert.Equal(["b"], TableRig.Selected(list));
        Assert.Equal("b", list.FocusedItem?.Name);
        Assert.Equal("Zapisano", window.Status);

        // "Odśwież" re-sorts and keeps the selection; it does not move it to the first row.
        Assert.True(window.Refresh(manual: true).IsCompletedSuccessfully);
        Assert.Equal(["a", "c", "b"], TableRig.Keys(list));
        Assert.Equal(["b"], TableRig.Selected(list));
    });

    [Fact]
    public void A_permission_edit_keeps_the_row_in_place_and_says_it_is_unsaved_next_to_the_last_read() => TableRig.InPolish(() =>
    {
        using var session = NavigationRig.Session();
        using var form = NavigationRig.Created(SharePermissionsForm.ForFolder(session, "docs"));
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var list = NavigationRig.Created((ListView)typeof(SharePermissionsForm).GetField("_list", flags)!.GetValue(form)!);
        var baseline = (Dictionary<string, SharePermission>)typeof(SharePermissionsForm).GetField("_baseline", flags)!.GetValue(form)!;
        var draft = (Dictionary<string, SharePermission>)typeof(SharePermissionsForm).GetField("_draft", flags)!.GetValue(form)!;
        var status = (TextBox)typeof(SharePermissionsForm).GetField("_status", flags)!.GetValue(form)!;
        var rows = new[]
        {
            new SharePermission("anna", SharePermission.UserType, PermissionLevel.ReadOnly, null, false),
            new SharePermission("bob", SharePermission.UserType, PermissionLevel.ReadWrite, null, false),
            new SharePermission("ewa", SharePermission.UserType, null, PermissionLevel.ReadOnly, false),
        };
        foreach (var row in rows)
        {
            baseline[row.HolderType + ":" + row.Name] = row;
            draft[row.HolderType + ":" + row.Name] = row;
        }

        typeof(SharePermissionsForm).GetMethod("Render", flags)!.Invoke(form, [rows.Select(r => r.HolderType + ":" + r.Name).ToList()]);
        ColumnSorter.SortBy(list, 2, ascending: true); // "Prawo jawne"
        var order = TableRig.Keys(list);
        var anna = TableRig.Item(list, SharePermission.UserType + ":anna");
        anna.Selected = true;
        anna.Focused = true;

        typeof(SharePermissionsForm).GetMethod("SetLevel", flags)!.Invoke(form, [PermissionLevel.NoAccess]); // the draft changes the sorted column
        Assert.Equal(order, TableRig.Keys(list)); // formerly ListSync sorted and the edited row jumped away
        Assert.True(anna.Selected);
        Assert.Equal(Strings.PermLevelNone + Strings.PermLastReadOwn(Strings.PermLevelReadOnly) + Strings.PermChangedSuffix, anna.SubItems[2].Text);
        Assert.Equal(Strings.PermLevelReadOnly + Strings.PermEffectiveBeforeChange, anna.SubItems[4].Text); // the server's last read
        Assert.EndsWith(Strings.PermPendingCount(1), status.Text);
        Assert.Contains("niezapisan", Strings.PermChangedSuffix);
    });

    [Fact]
    public void File_station_reloading_the_shown_page_keeps_the_users_row_while_navigation_selects_the_first() => TableRig.InPolish(() =>
    {
        using var session = NavigationRig.Session();
        using var files = NavigationRig.Created(new FileStationForm(session));
        var list = NavigationRig.All(files).OfType<FileListView>().Single();
        _ = list.Handle;
        var render = typeof(FileStationForm).GetMethod("Render", BindingFlags.NonPublic | BindingFlags.Instance)!;
        static FileStationItem File(string name) => new(name, "/docs/" + name, false, 10, null);
        static FileBrowserView View(long generation, string path, string? focus, params FileStationItem[] items) => new(generation, path, 0, items.Length, items, focus);

        render.Invoke(files, [View(1, "/docs", null, File("a.txt"), File("b.txt"), File("c.txt"))]); // navigation into /docs
        Assert.Equal(["/docs/a.txt"], TableRig.Selected(list));
        var b = TableRig.Item(list, "/docs/b.txt");
        list.SelectedItems.Clear();
        b.Selected = true;
        b.Focused = true;

        render.Invoke(files, [View(2, "/docs", null, File("a.txt"), File("b.txt"), File("c.txt"), File("d.txt"))]); // reload after an upload ended
        Assert.Equal(["/docs/b.txt"], TableRig.Selected(list)); // formerly the first row
        Assert.Same(b, TableRig.Item(list, "/docs/b.txt"));

        render.Invoke(files, [View(3, "/docs", null, File("a.txt"), File("c.txt"), File("d.txt"))]); // reload after b was deleted
        Assert.Empty(list.SelectedItems);
        Assert.Equal("/docs/c.txt", list.FocusedItem?.Name);

        render.Invoke(files, [View(4, "/docs", "e.txt", File("a.txt"), File("c.txt"), File("d.txt"), File("e.txt"))]); // created e.txt: it is selected
        Assert.Equal(["/docs/e.txt"], TableRig.Selected(list));

        render.Invoke(files, [View(5, "/music", null, new FileStationItem("x.mp3", "/music/x.mp3", false, 10, null))]); // another folder: navigation
        Assert.Equal(["/music/x.mp3"], TableRig.Selected(list));
    });

    [Fact]
    public void The_keyboard_map_names_the_sort_command_in_both_languages()
    {
        NavigationRig.InLanguage("pl", () => Assert.Contains("„Sortuj według” – kolumna i kierunek sortowania listy", Strings.ShortcutsText));
        NavigationRig.InLanguage("en", () => Assert.Contains("\"Sort by\" – the column and direction a list is sorted by", Strings.ShortcutsText));
    }

    /// <summary>A module window whose rows come from <see cref="Data"/>; its refresh follows the pattern of the real ones (DownloadStationForm).</summary>
    private sealed class EditableModule : ModuleFormBase
    {
        private readonly AppSession _owned;

        public EditableModule(AppSession session)
            : base(session, "Moduł", new Size(600, 400), 0, "Wczytywanie", "&Szukaj:", "Szukaj", "&Lista:", "Lista", "Opis listy.", true, ("Nazwa", 120), ("Wartość", 80))
        {
            _owned = session;
            ColumnSorter.SetNumeric(List, 1, i => i.Tag as double?);
            var edit = new ModuleAction("&Edytuj", "Edytuj", () => System.Threading.Tasks.Task.CompletedTask, null);
            var other = new ModuleAction("&Inne", "Inne", () => System.Threading.Tasks.Task.CompletedTask, null);
            Compose([edit, other], []);
            Disposed += (_, _) => _owned.Dispose();
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public IReadOnlyList<GridRow> Data { get; set; } = [];

        public string Status => StatusBox.Text;

        public Task Refresh(bool manual) => RefreshAsync(manual);

        public Task Saved(string message) => AfterSavedAsync(message);

        protected override Task RefreshAsync(bool manual)
        {
            ListSync.Apply(List, Data, reorder: manual);
            if (manual)
            {
                FocusAfterManualLoad();
            }

            return System.Threading.Tasks.Task.CompletedTask;
        }

        protected override void UpdateActionStates()
        {
        }
    }
}
