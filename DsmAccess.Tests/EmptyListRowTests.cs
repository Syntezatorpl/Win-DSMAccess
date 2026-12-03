using System.Reflection;
using System.Windows.Forms;
using DsmAccess.Core.FileStation;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// An empty list used to be silent because NVDA accepts a UI Automation focus event only from an element that reports
/// keyboard focus, and the WinForms list never does (its rows do). A filled list that is empty shows one "Brak pozycji." row while it has the
/// focus. Forms are created with their handles but never shown: focus changes are simulated by calling the handlers WinForms calls; what
/// NVDA says was checked by listening.
/// </summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class EmptyListRowTests
{
    private static void Call(Control control, string handler) =>
        control.GetType().GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Instance, [typeof(EventArgs)])!.Invoke(control, [EventArgs.Empty]);

    private static (Form Form, AccessibleListView List) Rig()
    {
        var form = new Form();
        var list = (AccessibleListView)DialogUi.Table("Pobrania", null, true, ("Nazwa", 100), ("Stan", 80), ("Rozmiar", 60));
        form.Controls.Add(list);
        NavigationRig.Created(form);
        NavigationRig.Created(list);
        return (form, list);
    }

    private static GridRow Row(string key) => new(key, [key, "Trwa", "1 MB"], key);

    [Fact]
    public void A_list_that_is_still_loading_shows_nothing_on_focus()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            var (form, list) = Rig();
            using (form)
            {
                Call(list, "OnGotFocus");
                Assert.Empty(list.Items); // not filled yet: it must not claim to be empty
                Assert.Null(list.EmptyRow);
            }
        });
    }

    [Theory]
    [InlineData("pl", "Brak pozycji.")]
    [InlineData("en", "No items.")]
    public void An_empty_filled_list_shows_one_focused_row_that_is_not_data(string language, string text)
    {
        NavigationRig.InLanguage(language, () =>
        {
            var (form, list) = Rig();
            using (form)
            {
                ListSync.Apply(list, [], reorder: true);
                Assert.Empty(list.Items); // nothing while the list has no focus

                Call(list, "OnGotFocus");
                var row = Assert.Single(list.Items.Cast<ListViewItem>());
                Assert.Same(row, list.EmptyRow);
                Assert.Equal(text, row.Text);
                Assert.Equal(list.Columns.Count, row.SubItems.Count);
                Assert.Same(row, list.FocusedItem); // the row the focus event names
                Assert.True(AccessibleListView.IsEmptyRow(row));

                Assert.Equal(0, ListSync.RowCount(list));
                Assert.Empty(ListSync.DataItems(list));
                ListSync.FocusInitial(list);
                ListSync.Focus(list);
                ListSync.Reselect(list, null);
                Assert.Empty(list.SelectedItems);

                // A refresh that still lists nothing keeps the same row (no new focus event, nothing to announce again).
                ListSync.Apply(list, [], reorder: false);
                Assert.Same(row, list.EmptyRow);

                // Leaving the list removes it, so commands run from buttons never see it; coming back shows it again.
                Call(list, "OnLostFocus");
                Assert.Empty(list.Items);
                Call(list, "OnGotFocus");
                Assert.NotNull(list.EmptyRow);
            }
        });
    }

    [Fact]
    public void The_empty_row_can_be_neither_selected_nor_activated()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            var (form, list) = Rig();
            using (form)
            {
                ListSync.Apply(list, [], reorder: true);
                Call(list, "OnGotFocus");
                var row = list.EmptyRow!;
                var activated = 0;
                list.ItemActivate += (_, _) => activated++;

                row.Selected = true; // Space, a click
                foreach (ListViewItem item in list.Items)
                {
                    item.Selected = true; // Ctrl+A in File Station
                }

                Call(list, "OnItemActivate"); // Enter, a double click

                Assert.False(row.Selected);
                Assert.Empty(list.SelectedItems);
                Assert.Equal(0, activated);
            }
        });
    }

    [Fact]
    public void Rows_that_arrive_replace_the_empty_row_and_are_selectable_and_activated_as_before()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            var (form, list) = Rig();
            using (form)
            {
                ListSync.Apply(list, [], reorder: true);
                Call(list, "OnGotFocus");
                Assert.NotNull(list.EmptyRow);

                ListSync.Apply(list, [Row("a"), Row("b")], reorder: false);

                Assert.Null(list.EmptyRow);
                Assert.Equal(["a", "b"], list.Items.Cast<ListViewItem>().Select(i => i.Name));
                Assert.Equal(2, ListSync.RowCount(list));
                var activated = 0;
                list.ItemActivate += (_, _) => activated++;
                list.Items[1].Selected = true;
                Call(list, "OnItemActivate");
                Assert.True(list.Items[1].Selected);
                Assert.Equal(1, activated);

                // The last row disappears while the list has no focus: nothing is shown until the focus comes back.
                ListSync.Apply(list, [], reorder: false);
                Assert.Empty(list.Items);
            }
        });
    }

    [Fact]
    public void The_search_windows_declare_their_empty_result_lists_before_the_first_search()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            using var session = NavigationRig.Session();
            using var search = NavigationRig.Created(new SearchForm(new FileStationService(session.Transport), "/docs"));
            var results = NavigationRig.All(search).OfType<AccessibleListView>().Single();
            NavigationRig.Created(results);

            Call(results, "OnGotFocus");

            Assert.Equal(Strings.ListNoRows, results.EmptyRow?.Text);
        });
    }
}
