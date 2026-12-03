namespace DsmAccess.WinForms;

/// <summary>
/// The context menu of a list. Opened with Shift+F10 or the menu key, a WinForms context menu showed no
/// selected item, so NVDA said nothing until the first arrow key. When it opens without a selected item it now handles one Down key itself, the
/// same as the user's first arrow: the first available item is selected and reported to screen readers like any keyboard selection (a
/// programmatic <see cref="ToolStripItem.Select"/> selects without reporting). Without a name of its own it is the list menu ("Menu podręczne
/// listy").
/// </summary>
internal sealed class ListContextMenu : ContextMenuStrip
{
    public ListContextMenu()
    {
        AccessibleName = Strings.ModuleContextMenuName;
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (!Items.Cast<ToolStripItem>().Any(i => i.Selected))
        {
            // WinForms reports a selection only for accessibility objects that exist; on the first opening a reader has not asked for them yet,
            // so NVDA heard only the item's tooltip. Creating them first makes the first opening speak like the later ones.
            _ = AccessibilityObject;
            foreach (ToolStripItem item in Items)
            {
                _ = item.AccessibilityObject;
            }

            ProcessDialogKey(Keys.Down);
        }
    }
}
