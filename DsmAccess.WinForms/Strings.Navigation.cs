namespace DsmAccess.WinForms;

/// <summary>Strings of the navigation and module layout: hub, session context, Actions menus, selection, reasons, preferences.</summary>
internal static partial class Strings
{
    // ---------------------------------------------------------------- session context

    /// <summary>"Moduł – NAS (konto)": every module window title names the NAS and the account.</summary>
    public static string WindowTitle(string title, SessionContext context) => $"{title} – {context.NasName} ({context.Account})";

    public static string HubTitle(SessionContext context) => $"DSM Access – {context.NasName} ({context.Account})";

    /// <summary>The address part: a direct address, or the QuickConnect ID and the route actually used (both, never one for the other).</summary>
    public static string ContextAddress(SessionContext context) => context.IsQuickConnect
        ? L("ContextAddress.1", ("target", context.Target), ("route", context.Route))
        : L("ContextAddress.2", ("route", context.Route));

    public static string ContextEncryption(SessionContext context) => context.IsEncrypted
        ? L("ContextEncryption.1")
        : L("ContextEncryption.2");

    /// <summary>The line every destructive confirmation of a session window ends with.</summary>
    public static string DestructiveTarget(SessionContext context) => context.IsEncrypted
        ? L("DestructiveTarget.1", ("nasName", context.NasName), ("address", ContextAddress(context)), ("account", context.Account))
        : L("DestructiveTarget.2", ("nasName", context.NasName), ("address", ContextAddress(context)), ("account", context.Account));

    // ---------------------------------------------------------------- hub

    public static string HubSections(IReadOnlyList<string> sections) => sections.Count == 0
        ? string.Empty
        : L("HubSections", ("sectionsCount", sections.Count), ("sections", string.Join(", ", sections)));

    public static string HubContextMenuName => L("HubContextMenuName");
    public static string HubSessionLabel => L("HubSessionLabel");
    public static string HubSessionName => NameOf(HubSessionLabel);

    /// <summary>The session box, with a line about new entries of the session's event history (<paramref name="unseenEvents"/>).</summary>
    public static string HubSessionText(SessionContext context, int activeOperations, string? upgrade, int unseenEvents = 0)
    {
        var lines = new List<string>
        {
            L("HubSessionText.1", ("nasName", context.NasName)),
            L("HubSessionText.2", ("account", context.Account)),
            context.IsQuickConnect
                ? L("HubSessionText.3", ("target", context.Target), ("route", context.Route))
                : L("HubSessionText.4", ("route", context.Route)),
            L("HubSessionText.5", ("encryption", ContextEncryption(context))),
            activeOperations == 0
                ? L("HubSessionText.6")
                : L("HubSessionText.7", ("activeOperations", activeOperations)),
            HubHistoryLine(unseenEvents),
        };
        if (upgrade is not null)
        {
            lines.Add(L("HubSessionText.8", ("upgrade", upgrade)));
        }

        return string.Join("\r\n", lines);
    }

    public static string HubExit => L("HubExit");
    public static string HubExitName => Plain(HubExit);
    public static string MenuPreferences => L("MenuPreferences");

    // ---------------------------------------------------------------- module windows

    public static string ModuleActionsMenu => L("ModuleActionsMenu");
    public static string ModuleMenuBarName => L("ModuleMenuBarName");
    public static string ModuleContextMenuName => L("ModuleContextMenuName");
    public static string ListNoRows => L("ListNoRows");
    public static string ModuleOperations => L("ModuleOperations");
    public static string ModuleOperationsName => NameOf(ModuleOperations);
    public static string ModuleShortcuts => L("ModuleShortcuts");
    public static string ModuleShortcutsName => NameOf(ModuleShortcuts);

    public static string ApSelectionLabel => L("ApSelectionLabel");
    public static string ApSelectionName => NameOf(ApSelectionLabel);

    /// <summary>How many of the listed rows the selection actions apply to.</summary>
    public static string ApSelection(int selected, int listed, string? single) => selected switch
    {
        0 => L("ApSelection.0", ("listed", listed)),
        1 => L("ApSelection.1", ("listed", listed), ("single", single)),
        _ => L("ApSelection.Other", ("selected", selected), ("listed", listed)),
    };

    public static string ApSkippedOfSelection(int skipped) => skipped <= 0
        ? string.Empty
        : L("ApSkippedOfSelection", ("skipped", skipped));

    public static string ActionUnavailable(string reason) => L("ActionUnavailable", ("reason", reason));
    public static string ActionUnavailableNow => L("ActionUnavailableNow");
    public static string ApReasonBusy => L("ApReasonBusy");
    public static string ApReasonSelectOne => L("ApReasonSelectOne");
    public static string ApReasonSelectAny => L("ApReasonSelectAny");

    public static string DsPauseDescription => L("DsPauseDescription");
    public static string DsResumeDescription => L("DsResumeDescription");
    public static string DsReasonNothingToPause => L("DsReasonNothingToPause");
    public static string DsReasonNothingToResume => L("DsReasonNothingToResume");
    public static string SvReasonAllEnabled => L("SvReasonAllEnabled");
    public static string SvReasonAllDisabled => L("SvReasonAllDisabled");
    public static string SvReasonCannotStart => L("SvReasonCannotStart");
    public static string SvReasonNotRecording => L("SvReasonNotRecording");
    public static string VmReasonCannotStart => L("VmReasonCannotStart");
    public static string VmReasonNotRunning => L("VmReasonNotRunning");
    public static string UsReasonCannotRun => L("UsReasonCannotRun");
    public static string UsReasonNotRunning => L("UsReasonNotRunning");
    public static string UsReasonCannotEnable => L("UsReasonCannotEnable");
    public static string UsReasonCannotDisable => L("UsReasonCannotDisable");
    public static string UsReasonCannotDelete => L("UsReasonCannotDelete");
    public static string HbReasonCannotBackUp => L("HbReasonCannotBackUp");
    public static string HbReasonCannotCancel => L("HbReasonCannotCancel");

    // ---------------------------------------------------------------- File Station

    public static string FsCloseWindow => L("FsCloseWindow");
    public static string FsContextMenuName => L("FsContextMenuName");
    public static string FsClipboardBusy => L("FsClipboardBusy");
    public static string FsClipboardUnreadable => L("FsClipboardUnreadable");

    // ---------------------------------------------------------------- search and sharing links

    public static string SearchGoToNeedsOne => L("SearchGoToNeedsOne");
    public static string LinksUrlLabel => L("LinksUrlLabel");
    public static string LinksUrlName => NameOf(LinksUrlLabel);
    public static string LinksCopy(int count) => count <= 1 ? L("LinksCopy.1") : L("LinksCopy.2", ("count", count));
    public static string LinksCopyName(int count) => count <= 1
        ? L("LinksCopyName.1")
        : L("LinksCopyName.2", ("count", count));
    public static string LinksDeleteButton(int count) => count <= 1 ? L("LinksDeleteButton.1") : L("LinksDeleteButton.2", ("count", count));
    public static string LinksDeleteButtonName(int count) => count <= 1
        ? L("LinksDeleteButtonName.1")
        : L("LinksDeleteButtonName.2", ("count", count));
    public static string LinksCopied(int count) => count == 1
        ? L("LinksCopied.1")
        : L("LinksCopied.2", ("count", count));
    public static string ClipboardBusy => L("ClipboardBusy");
    public static string ClipboardFailed => L("ClipboardFailed");

    // ---------------------------------------------------------------- application preferences

    public static string PrefsTitle => L("PrefsTitle");
    public static string PrefsLanguageLabel => L("PrefsLanguageLabel");
    public static string PrefsSavedDataLabel => L("PrefsSavedDataLabel");
    public static string PrefsSavedDataName => NameOf(PrefsSavedDataLabel);
    public static string PrefsSavedDataText => L("PrefsSavedDataText");
    public static string PrefsStatusName => L("PrefsStatusName");
    public static string PrefsScope => L("PrefsScope");
    public static string PrefsSaveName => L("PrefsSaveName");
}
