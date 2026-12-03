namespace DsmAccess.WinForms;

/// <summary>The keyboard sort command of every table, the sort state read by screen readers, and the permission draft wording.</summary>
internal static partial class Strings
{
    // ---------------------------------------------------------------- sort command (context menu, module "Akcje" menu)
    public static string SortMenu => T("&Sortuj według", "&Sort by");
    public static string SortMenuName => Plain(SortMenu);
    public static string SortMenuDescription => T("Automatyczne odświeżanie nie zmienia kolejności wierszy.", "Automatic refreshing does not change the row order.");
    public static string SortContextMenuName => T("Menu podręczne listy", "List context menu");
    /// <summary>The accessible name of a column entry of the "Sort by" submenu: the column's own header.</summary>
    public static string SortColumnName(string column) => column;
    public static string SortAscending => T("&Rosnąco", "&Ascending");
    public static string SortAscendingName => Plain(SortAscending);
    public static string SortDescending => T("&Malejąco", "&Descending");
    public static string SortDescendingName => Plain(SortDescending);
    public static string SortLoadedOrder => T("Kolejność &wczytania", "&Loaded order");
    public static string SortLoadedOrderName => Plain(SortLoadedOrder);
    public static string SortAgain => T("Sortuj &ponownie", "Sort &again");
    public static string SortAgainName => Plain(SortAgain);
    public static string SortAgainCurrent => T("Kolejność odpowiada sortowaniu.", "The order matches the sorting.");
    public static string SortAgainStale => T("Wartości zmieniły się od ostatniego sortowania.", "Values changed since the last sort.");
    public static string SortDynamic => T("Sortuj na &bieżąco", "Keep so&rted");
    public static string SortDynamicName => Plain(SortDynamic);
    public static string SortDynamicDescription => T(
        "Każde odświeżenie przestawia wiersze; czytnik ekranu może stracić pozycję.",
        "Every refresh moves rows; a screen reader may lose its place.");
    public static string SortNeedsColumn => T("Najpierw wybierz kolumnę sortowania.", "Choose a sort column first.");

    /// <summary>The suffix written into the sorted column's header (what a screen reader reads with the cell).</summary>
    public static string SortHeaderSuffix(bool ascending, bool dynamic) => (ascending, dynamic) switch
    {
        (true, false) => SortAscendingSuffix,
        (false, false) => SortDescendingSuffix,
        (true, true) => T(" (rosnąco, na bieżąco)", " (ascending, kept sorted)"),
        _ => T(" (malejąco, na bieżąco)", " (descending, kept sorted)"),
    };

    /// <summary>The sort state as one sentence (announced after a sort command).</summary>
    public static string SortState(string? column, bool ascending, bool dynamic, bool inOrder) => column is null
        ? T("Kolejność wczytania, bez sortowania.", "Loaded order, not sorted.")
        : T($"Posortowano: {column}, {(ascending ? "rosnąco" : "malejąco")}.", $"Sorted: {column}, {(ascending ? "ascending" : "descending")}.")
          + (dynamic ? T(" Na bieżąco.", " Kept sorted.") : string.Empty)
          + (inOrder ? string.Empty : T(" Wartości zmieniły się od sortowania.", " Values changed since sorting."));

    // ---------------------------------------------------------------- permissions: pending edits versus the last read
    public static string PermLastReadOwn(string level) => T($"; ostatni odczyt z NAS-a: {level}", $"; as last read from the NAS: {level}");
    public static string PermNoOwnRight => T("brak jawnego prawa", "no explicit right");
    public static string PermPendingCount(int rows) => rows == 0
        ? T("Brak niezapisanych zmian.", "No unsaved changes.")
        : T($"Niezapisane zmiany w wierszach: {rows}.", $"Unsaved changes in rows: {rows}.");
}
