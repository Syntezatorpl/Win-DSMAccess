namespace DsmAccess.WinForms;

/// <summary>The keyboard sort command of every table, the sort state read by screen readers, and the permission draft wording.</summary>
internal static partial class Strings
{
    // ---------------------------------------------------------------- sort command (context menu, module "Akcje" menu)
    public static string SortMenu => L("SortMenu");
    public static string SortMenuName => Plain(SortMenu);
    public static string SortMenuDescription => L("SortMenuDescription");
    public static string SortContextMenuName => L("SortContextMenuName");
    /// <summary>The accessible name of a column entry of the "Sort by" submenu: the column's own header.</summary>
    public static string SortColumnName(string column) => column;
    public static string SortAscending => L("SortAscending");
    public static string SortAscendingName => Plain(SortAscending);
    public static string SortDescending => L("SortDescending");
    public static string SortDescendingName => Plain(SortDescending);
    public static string SortLoadedOrder => L("SortLoadedOrder");
    public static string SortLoadedOrderName => Plain(SortLoadedOrder);
    public static string SortAgain => L("SortAgain");
    public static string SortAgainName => Plain(SortAgain);
    public static string SortAgainCurrent => L("SortAgainCurrent");
    public static string SortAgainStale => L("SortAgainStale");
    public static string SortDynamic => L("SortDynamic");
    public static string SortDynamicName => Plain(SortDynamic);
    public static string SortDynamicDescription => L("SortDynamicDescription");
    public static string SortNeedsColumn => L("SortNeedsColumn");

    /// <summary>The suffix written into the sorted column's header (what a screen reader reads with the cell).</summary>
    public static string SortHeaderSuffix(bool ascending, bool dynamic) => (ascending, dynamic) switch
    {
        (true, false) => SortAscendingSuffix,
        (false, false) => SortDescendingSuffix,
        (true, true) => L("SortHeaderSuffix.true_true"),
        _ => L("SortHeaderSuffix.Other"),
    };

    /// <summary>The sort state as one sentence (announced after a sort command).</summary>
    public static string SortState(string? column, bool ascending, bool dynamic, bool inOrder) => column is null
        ? L("SortState.1")
        : (ascending ? L("SortState.2", ("column", column)) : L("SortState.3", ("column", column)))
          + (dynamic ? L("SortState.4") : string.Empty)
          + (inOrder ? string.Empty : L("SortState.5"));

    // ---------------------------------------------------------------- permissions: pending edits versus the last read
    public static string PermLastReadOwn(string level) => L("PermLastReadOwn", ("level", level));
    public static string PermNoOwnRight => L("PermNoOwnRight");
    public static string PermPendingCount(int rows) => rows == 0
        ? L("PermPendingCount.1")
        : L("PermPendingCount.2", ("rows", rows));
}
