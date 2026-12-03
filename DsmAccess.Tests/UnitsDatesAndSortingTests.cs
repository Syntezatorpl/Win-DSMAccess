using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Containers;
using DsmAccess.Core.FileStation;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>Units that say what they mean, unambiguous dates and an unknown kind, and numeric sorting of columns that show text.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed partial class UnitsDatesAndSortingTests
{
    [GeneratedRegex(@"\d (KB|MB|GB|TB|PB)\b")]
    private static partial Regex AmbiguousBinary();

    private static void InEnglishCulture(Action work)
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            NavigationRig.InLanguage("en", work);
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Fact]
    public void Binary_sizes_use_IEC_symbols_and_decimal_sizes_use_SI_symbols_so_a_symbol_has_one_meaning() => InEnglishCulture(() =>
    {
        Assert.Equal("1.5 MiB", Formatters.BinaryBytes(1_572_864));
        Assert.Equal("1 KiB", Strings.FormatSize(1024));
        Assert.Equal("1.5 MB", Formatters.DecimalBytes(1_500_000));
        Assert.Equal("1.5 kB", Formatters.DecimalBytes(1_500));
        Assert.Equal("512 B", Strings.FormatSize(512));
        Assert.Equal("—", Formatters.BinaryBytes(null));

        // The two rules never print the same symbol for different sizes: every 1024-based text has an "i".
        foreach (var bytes in new long[] { 1023, 1024, 5_000_000, 3L << 30, 7L << 40, 2L << 50 })
        {
            Assert.DoesNotMatch(AmbiguousBinary(), Strings.FormatSize(bytes));
            Assert.DoesNotMatch(AmbiguousBinary(), Formatters.BinaryBytes(bytes));
            Assert.DoesNotMatch(AmbiguousBinary(), Formatters.BinaryRate(bytes));
        }
    });

    [Fact]
    public void Details_that_show_a_rounded_size_also_show_the_exact_byte_count() => InEnglishCulture(() =>
    {
        Assert.Equal("1.5 MiB (1,572,864 B)", Strings.FormatSizeExact(1_572_864));
        Assert.Equal("512 B", Strings.FormatSizeExact(512));
        Assert.Equal("1.5 MB (1,500,000 B)", Formatters.DecimalBytesExact(1_500_000));
        Assert.Equal("999 B", Formatters.DecimalBytesExact(999));
        Assert.Equal("—", Formatters.DecimalBytesExact(null));
        Assert.Equal("—", Formatters.DecimalBytesExact(-1));
    });

    private static FileStationDetails Details(string json) => FileStationDetails.Parse(JsonDocument.Parse(json).RootElement);

    [Theory]
    [InlineData("pl", "Rodzaj: nieznane", "Rodzaj: Folder", "Rodzaj: Plik")]
    [InlineData("en", "Kind: unknown", "Kind: Folder", "Kind: File")]
    public void A_missing_folder_flag_reads_as_unknown_not_as_a_file(string language, string unknown, string folder, string file) => NavigationRig.InLanguage(language, () =>
    {
        var missing = Details("""{"name":"a","path":"/v/a","additional":{"size":2048}}""");
        Assert.Null(missing.IsDirectory);
        var text = Strings.PropDetails(missing);
        Assert.Contains(unknown, text);
        Assert.DoesNotContain(folder, text);
        Assert.DoesNotContain(file, text);
        Assert.Contains("2 KiB", text); // the size is not hidden: the kind is not known to be a folder

        Assert.Contains(folder, Strings.PropDetails(Details("""{"name":"d","path":"/v/d","isdir":true}""")));
        Assert.Contains(file, Strings.PropDetails(Details("""{"name":"f","path":"/v/f","isdir":false,"additional":{"size":7}}""")));
    });

    [Fact]
    public void Dates_in_details_name_their_UTC_offset() => InEnglishCulture(() =>
    {
        var text = Formatters.DateWithZone(new DateTimeOffset(2026, 11, 21, 10, 30, 0, TimeSpan.Zero));
        var offset = TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 11, 21, 10, 30, 0, DateTimeKind.Utc));
        Assert.EndsWith($"(UTC{(offset < TimeSpan.Zero ? "-" : "+")}{offset.Duration():hh\\:mm})", text);
        var details = Strings.PropDetails(Details("""{"name":"f","path":"/v/f","isdir":false,"additional":{"time":{"mtime":1763721000}}}"""));
        Assert.Matches(@"Modified: .*\(UTC[+-]\d\d:\d\d\)", details);
    });

    private static ListView ListOf(object panel) =>
        (ListView)panel.GetType().GetField("_list", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(panel)!;

    private static ListViewItem Row(string key, string text, object tag, int cells)
    {
        var item = new ListViewItem(key) { Name = key, Tag = tag };
        for (var i = 1; i < cells; i++)
        {
            item.SubItems.Add(i == cells - 1 ? text : string.Empty);
        }

        return item;
    }

    private static string[] Order(ListView list) => list.Items.Cast<ListViewItem>().Select(i => i.Name).ToArray();

    private static SharedFolder Share(long megabytes, bool known = true) =>
        new("s", "/volume1", null, false, false, 0, false, false, megabytes, false, false, false, false, false) { QuotaKnown = known };

    [Fact]
    public void Shares_sort_by_the_exact_limit_with_unlimited_after_every_limit_and_an_unknown_one_last() => NavigationRig.InLanguage("en", () =>
    {
        using var session = NavigationRig.Session();
        using var panel = new SharesPanel(session);
        var list = ListOf(panel);
        _ = list.Handle;
        // As text "100,000 MB" < "2 GB" < "500 MB" would be the order; as numbers it is 500 MB, 2 GB, then 100,000 MB.
        list.Items.AddRange([
            Row("big", "100,000 MB", Share(100_000), 6), Row("unknown", "?", Share(0, known: false), 6), Row("two", "2 GB", Share(2048), 6),
            Row("none", "—", Share(0), 6), Row("small", "500 MB", Share(500), 6),
        ]);
        ColumnSorter.SortBy(list, 5, ascending: true);
        Assert.Equal(["small", "two", "big", "none", "unknown"], Order(list));
        ColumnSorter.SortBy(list, 5, ascending: false);
        Assert.Equal(["none", "big", "two", "small", "unknown"], Order(list)); // unknown stays last in both directions
    });

    [Fact]
    public void The_system_log_sorts_by_time_not_by_the_text_of_the_time() => NavigationRig.InLanguage("en", () =>
    {
        using var session = NavigationRig.Session();
        using var panel = new LogsPanel(session);
        var list = ListOf(panel);
        _ = list.Handle;
        SystemLogEntry Entry(DateTime? date) => new("t", date, null, null, null, "m", null, null, null, false);
        list.Items.AddRange([
            Row("feb12", "12 Feb 2026", Entry(new DateTime(2026, 2, 12)), 1), Row("mar3", "3 Mar 2026", Entry(new DateTime(2026, 3, 3)), 1),
            Row("none", "—", Entry(null), 1), Row("jan30", "30 Jan 2026", Entry(new DateTime(2026, 1, 30)), 1),
        ]);
        ColumnSorter.SortBy(list, 0, ascending: true);
        Assert.Equal(["jan30", "feb12", "mar3", "none"], Order(list)); // by text: 12 Feb, 3 Mar, 30 Jan
    });

    [Fact]
    public void Blocked_addresses_sort_by_time_with_a_permanent_block_after_every_expiry() => NavigationRig.InLanguage("en", () =>
    {
        using var session = NavigationRig.Session();
        using var panel = new BlockListPanel(session);
        var list = ListOf(panel);
        _ = list.Handle;
        list.Items.AddRange([
            Row("perm", "permanent", new BlockedAddress("1.1.1.1", null, new DateTime(2026, 1, 1), null), 4),
            Row("late", "x", new BlockedAddress("2.2.2.2", null, new DateTime(2026, 1, 2), new DateTime(2026, 12, 1)), 4),
            Row("soon", "y", new BlockedAddress("3.3.3.3", null, new DateTime(2026, 1, 3), new DateTime(2026, 2, 1)), 4),
        ]);
        ColumnSorter.SortBy(list, 2, ascending: true);
        Assert.Equal(["soon", "late", "perm"], Order(list));
        ColumnSorter.SortBy(list, 1, ascending: false);
        Assert.Equal(["soon", "late", "perm"], Order(list));
    });

    [Fact]
    public void Compose_projects_sort_the_container_count_as_a_number() => NavigationRig.InLanguage("en", () =>
    {
        using var session = NavigationRig.Session();
        using var panel = new ProjectsPanel(session);
        var list = ListOf(panel);
        _ = list.Handle;
        DockerProject Project(int count) => new("i", "n", "/p", "RUNNING", count, null, null);
        list.Items.AddRange([Row("ten", "10", Project(10), 5), Row("two", "2", Project(2), 5), Row("nine", "9", Project(9), 5)]);
        ColumnSorter.SortBy(list, 2, ascending: true);
        Assert.Equal(["two", "nine", "ten"], Order(list)); // by text: 10, 2, 9
    });

    private static SharingLink Link(string id, string? expires) => new(id, $"https://gofile.me/{id}", $"/docs/{id}.txt", $"{id}.txt", false, false, null, expires, "valid");

    [Theory]
    [InlineData("pl", "bez terminu", "nieczytelna data: jutro")]
    [InlineData("en", "never expires", "unreadable date: jutro")]
    public void A_link_without_a_date_never_expires_and_an_unreadable_date_is_shown_as_it_came(string language, string none, string unreadable) => NavigationRig.InLanguage(language, () =>
    {
        using var session = NavigationRig.Session();
        using var form = new SharingLinksForm(new FileStationService(session.Transport));
        _ = form.Handle;
        form.Fill([Link("a", null), Link("b", "2026-12-31"), Link("c", "2027-01-05 08:30"), Link("d", "jutro")]);
        string Cell(string key) => form.LinkList.Items.Cast<ListViewItem>().Single(i => i.Name == key).SubItems[2].Text;
        Assert.Equal(none, Cell("a"));
        Assert.Equal("2026-12-31", Cell("b"));
        Assert.Equal("2027-01-05 08:30", Cell("c"));
        Assert.Equal(unreadable, Cell("d"));
        Assert.Contains(language == "pl" ? "bez strefy czasowej" : "without a time zone", form.LinkList.AccessibleDescription);
        Assert.DoesNotContain(language == "pl" ? "wybranego linku" : "the selected link is", form.LinkList.AccessibleDescription); // it names every selected link
    });

    private static IEnumerable<ToolStripMenuItem> MenuItems(ToolStripItemCollection items) =>
        items.OfType<ToolStripMenuItem>().SelectMany(i => new[] { i }.Concat(MenuItems(i.DropDownItems)));

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void The_File_Station_shortcut_help_lists_every_shortcut_the_window_really_has(string language) => NavigationRig.InLanguage(language, () =>
    {
        using var session = NavigationRig.Session();
        using var window = new FileStationForm(session);
        var help = ModuleWindow.ShortcutText(window);
        var converter = new KeysConverter();
        var shortcuts = MenuItems(window.MainMenuStrip!.Items).Where(i => i.ShortcutKeys != Keys.None)
            .Select(i => converter.ConvertToString(null, CultureInfo.InvariantCulture, i.ShortcutKeys)!.Replace("PgUp", "PageUp").Replace("PgDn", "PageDown")).Distinct().ToList();
        Assert.True(shortcuts.Count >= 15, "the menus were not found: the test does not look at what it should");
        Assert.Empty(shortcuts.Where(s => !help.Contains(s, StringComparison.Ordinal)));
    });

    [Fact]
    public void Delete_and_F2_act_on_the_selection_only_while_the_list_has_the_focus_other_keys_are_not_limited()
    {
        Sta.Run(() =>
        {
            using var list = new ListView();
            using var box = new TextBox { ReadOnly = true };
            using var button = new Button();
            Assert.True(FileStationForm.ShortcutAppliesTo(Keys.Delete, list));
            Assert.True(FileStationForm.ShortcutAppliesTo(Keys.F2, list));
            Assert.False(FileStationForm.ShortcutAppliesTo(Keys.Delete, box));
            Assert.False(FileStationForm.ShortcutAppliesTo(Keys.F2, button));
            Assert.False(FileStationForm.ShortcutAppliesTo(Keys.Delete, null));
            Assert.True(FileStationForm.ShortcutAppliesTo(Keys.Control | Keys.N, box)); // other window shortcuts keep working from any control
            Assert.True(FileStationForm.ShortcutAppliesTo(Keys.F5, button));
            Assert.True(FileStationForm.ShortcutAppliesTo(Keys.Control | Keys.Delete, box));
        });
    }
}

/// <summary>A form whose rows are added by the user (ports, folders, variables) repeats the mnemonic of the row caption for every row.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class RowFormAccessKeyTests
{
    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void The_container_form_keeps_one_access_key_per_letter_with_several_rows(string language) => NavigationRig.InLanguage(language, () =>
    {
        using var session = NavigationRig.Session();
        using var form = new ContainerCreateForm(session);
        _ = form.Handle;
        foreach (var add in new[] { "AddPort", "AddPort", "AddFolder", "AddFolder", "AddVariable", "AddVariable", "AddVariable" })
        {
            typeof(ContainerCreateForm).GetMethod(add, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(form, null);
        }

        var keys = new List<(char Key, string Text)>();
        void Walk(Control c)
        {
            foreach (Control child in c.Controls)
            {
                if ((child is Label { UseMnemonic: true } or ButtonBase) && Mnemonics.Of(child.Text) is { } k)
                {
                    keys.Add((k, child.Text));
                }

                Walk(child);
            }
        }

        Walk(form);
        Assert.True(keys.Count > 15, "the rows were not added: the test does not look at what it should");
        Assert.Empty(NavigationRig.Duplicates(keys));
    });
}
