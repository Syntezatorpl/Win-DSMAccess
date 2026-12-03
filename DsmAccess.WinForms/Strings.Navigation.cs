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
        ? T($"QuickConnect {context.Target} przez {context.Route}", $"QuickConnect {context.Target} through {context.Route}")
        : T($"adres {context.Route}", $"address {context.Route}");

    public static string ContextEncryption(SessionContext context) => context.IsEncrypted
        ? T("HTTPS, szyfrowane", "HTTPS, encrypted")
        : T("HTTP, bez szyfrowania", "HTTP, unencrypted");

    /// <summary>The line every destructive confirmation of a session window ends with.</summary>
    public static string DestructiveTarget(SessionContext context) => T(
        $"Dotyczy NAS-a „{context.NasName}” ({ContextAddress(context)}{(context.IsEncrypted ? string.Empty : ", bez szyfrowania")}), konto {context.Account}.",
        $"This applies to the NAS \"{context.NasName}\" ({ContextAddress(context)}{(context.IsEncrypted ? string.Empty : ", unencrypted")}), account {context.Account}.");

    // ---------------------------------------------------------------- hub

    public static string HubSections(IReadOnlyList<string> sections) => sections.Count == 0
        ? string.Empty
        : T($"{sections.Count}: {string.Join(", ", sections)}", $"{sections.Count}: {string.Join(", ", sections)}");

    public static string HubContextMenuName => T("Menu podręczne listy modułów", "Module list context menu");
    public static string HubSessionLabel => T("Stan &sesji:", "&Session status:");
    public static string HubSessionName => NameOf(HubSessionLabel);

    /// <summary>The session box, with a line about new entries of the session's event history (<paramref name="unseenEvents"/>).</summary>
    public static string HubSessionText(SessionContext context, int activeOperations, string? upgrade, int unseenEvents = 0)
    {
        var lines = new List<string>
        {
            T($"NAS: {context.NasName}", $"NAS: {context.NasName}"),
            T($"Konto: {context.Account}", $"Account: {context.Account}"),
            context.IsQuickConnect
                ? T($"Adres: QuickConnect {context.Target} przez {context.Route}", $"Address: QuickConnect {context.Target} through {context.Route}")
                : T($"Adres: {context.Route}", $"Address: {context.Route}"),
            T($"Połączenie: {ContextEncryption(context)}", $"Connection: {ContextEncryption(context)}"),
            activeOperations == 0
                ? T("Trwające operacje: brak (Ctrl+Shift+T).", "Running operations: none (Ctrl+Shift+T).")
                : T($"Trwające operacje: {activeOperations} (Ctrl+Shift+T).",
                    $"Running operations: {activeOperations} (Ctrl+Shift+T)."),
            HubHistoryLine(unseenEvents),
        };
        if (upgrade is not null)
        {
            lines.Add(T($"Aktualizacja DSM: {upgrade}", $"DSM update: {upgrade}"));
        }

        return string.Join("\r\n", lines);
    }

    public static string HubExit => T("Za&kończ", "E&xit");
    public static string HubExitName => Plain(HubExit);
    public static string MenuPreferences => T("&Ustawienia programu…", "Program &settings…");

    // ---------------------------------------------------------------- module windows

    public static string ModuleActionsMenu => T("&Akcje", "&Actions");
    public static string ModuleMenuBarName => T("Menu okna modułu", "Module window menu");
    public static string ModuleContextMenuName => T("Menu podręczne listy", "List context menu");
    public static string ListNoRows => T("Brak pozycji.", "No items.");
    public static string ModuleOperations => T("Lista &operacji programu…", "Program &operation list…");
    public static string ModuleOperationsName => NameOf(ModuleOperations);
    public static string ModuleShortcuts => T("&Skróty klawiszowe…", "&Keyboard shortcuts…");
    public static string ModuleShortcutsName => NameOf(ModuleShortcuts);

    public static string ApSelectionLabel => T("Zazna&czenie:", "Se&lection:");
    public static string ApSelectionName => NameOf(ApSelectionLabel);

    /// <summary>How many of the listed rows the selection actions apply to.</summary>
    public static string ApSelection(int selected, int listed, string? single) => selected switch
    {
        0 => T($"Nic nie zaznaczono; pozycje na liście: {listed}.", $"Nothing selected; rows in the list: {listed}."),
        1 => T($"Zaznaczono 1 z {listed}: {single}.", $"1 of {listed} selected: {single}."),
        _ => T($"Zaznaczono {selected} z {listed}.",
            $"{selected} of {listed} selected."),
    };

    public static string ApSkippedOfSelection(int skipped) => skipped <= 0
        ? string.Empty
        : T($" Pominięto niepasujące pozycje: {skipped}.", $" Rows the command does not apply to were skipped: {skipped}.");

    public static string ActionUnavailable(string reason) => T($"Niedostępne: {reason}", $"Unavailable: {reason}");
    public static string ActionUnavailableNow => T("teraz niedostępne.", "not available now.");
    public static string ApReasonBusy => T("trwa inne polecenie w tym oknie.", "another command of this window is running.");
    public static string ApReasonSelectOne => T("zaznacz dokładnie jedną pozycję.", "select exactly one row.");
    public static string ApReasonSelectAny => T("zaznacz co najmniej jedną pozycję.", "select at least one row.");

    public static string DsPauseDescription => T("Dotyczy tylko trwających pobrań.", "Applies only to running downloads.");
    public static string DsResumeDescription => T("Dotyczy tylko wstrzymanych pobrań.", "Applies only to paused downloads.");
    public static string DsReasonNothingToPause => T("żadnego z zaznaczonych pobrań nie można wstrzymać.", "none of the selected downloads can be paused.");
    public static string DsReasonNothingToResume => T("żadne z zaznaczonych pobrań nie jest wstrzymane.", "none of the selected downloads is paused.");
    public static string SvReasonAllEnabled => T("wszystkie zaznaczone kamery są już włączone.", "all selected cameras are already enabled.");
    public static string SvReasonAllDisabled => T("wszystkie zaznaczone kamery są już wyłączone.", "all selected cameras are already disabled.");
    public static string SvReasonCannotStart => T("zaznaczona kamera jest wyłączona albo już nagrywa.", "the selected camera is disabled or already recording.");
    public static string SvReasonNotRecording => T("zaznaczona kamera nie nagrywa.", "the selected camera is not recording.");
    public static string VmReasonCannotStart => T("maszyna jest uruchomiona albo zmienia stan.", "the machine is running or changing state.");
    public static string VmReasonNotRunning => T("maszyna nie jest uruchomiona.", "the machine is not running.");
    public static string UsReasonCannotRun => T("zadanie trwa albo jest wyłączone.", "the task is running or disabled.");
    public static string UsReasonNotRunning => T("zadanie nie kopiuje teraz danych.", "the task is not copying now.");
    public static string UsReasonCannotEnable => T("włączyć można tylko wyłączone zadanie.", "only a disabled task can be enabled.");
    public static string UsReasonCannotDisable => T("wyłączyć można tylko zadanie domyślne, które nie jest już wyłączone ani anulowane.", "only the default task can be disabled, when it is not already disabled or being cancelled.");
    public static string UsReasonCannotDelete => T("nie można usunąć zadania domyślnego ani właśnie anulowanego.", "the default task or a task being cancelled cannot be deleted.");
    public static string HbReasonCannotBackUp => T("kopię można uruchomić tylko dla bezczynnego zadania o znanym stanie.", "a backup can start only for an idle task whose state is known.");
    public static string HbReasonCannotCancel => T("zadanie nie tworzy teraz kopii albo jego stan jest nieznany.", "the task is not backing up now, or its state is unknown.");

    // ---------------------------------------------------------------- File Station

    public static string FsCloseWindow => T("Za&mknij okno", "C&lose window");
    public static string FsContextMenuName => T("Menu podręczne listy plików", "File list context menu");
    public static string FsClipboardBusy => T("Schowek jest zajęty przez inny program. Nic nie wysłano; spróbuj ponownie.",
        "The clipboard is held by another program. Nothing was sent; try again.");
    public static string FsClipboardUnreadable => T(
        "Nie udało się odczytać plików ze schowka; zwykle zajmuje go inny program. Nic nie wysłano; spróbuj ponownie.",
        "Could not read the files on the clipboard; usually another program is holding it. Nothing was sent; try again.");

    // ---------------------------------------------------------------- search and sharing links

    public static string SearchGoToNeedsOne => T("Zaznacz dokładnie jeden wynik, aby przejść do jego lokalizacji.",
        "Select exactly one result to go to its location.");
    public static string LinksUrlLabel => T("Adresy zaznacz&onych linków:", "&URLs of the selected links:");
    public static string LinksUrlName => NameOf(LinksUrlLabel);
    public static string LinksCopy(int count) => count <= 1 ? T("&Kopiuj adres", "Co&py URL") : T($"&Kopiuj adresy ({count})", $"Co&py {count} URLs");
    public static string LinksCopyName(int count) => count <= 1
        ? T("Kopiuj adres", "Copy URL")
        : T($"Kopiuj adresy ({count})", $"Copy {count} URLs");
    public static string LinksDeleteButton(int count) => count <= 1 ? T("&Usuń link", "&Delete link") : T($"&Usuń linki ({count})", $"&Delete {count} links");
    public static string LinksDeleteButtonName(int count) => count <= 1
        ? T("Usuń link", "Delete link")
        : T($"Usuń linki ({count})", $"Delete {count} links");
    public static string LinksCopied(int count) => count == 1
        ? T("Skopiowano adres.", "URL copied.")
        : T($"Skopiowano adresy: {count}.", $"URLs copied: {count}.");
    public static string ClipboardBusy => T("Schowek jest zajęty przez inny program. Nic nie skopiowano; spróbuj ponownie.", "The clipboard is held by another program. Nothing was copied; try again.");
    public static string ClipboardFailed => T("Nie udało się skopiować do schowka.", "Could not copy to the clipboard.");

    // ---------------------------------------------------------------- application preferences

    public static string PrefsTitle => T("Ustawienia programu", "Program settings");
    public static string PrefsLanguageLabel => T("&Język interfejsu:", "Interface &language:");
    public static string PrefsSavedDataLabel => T("&Zapisane dane logowania:", "Saved &sign-in data:");
    public static string PrefsSavedDataName => NameOf(PrefsSavedDataLabel);
    public static string PrefsSavedDataText => T(
        "Profile, hasła, sesje, zaufanie urządzenia i wyjątki certyfikatów są zapisane tylko na tym komputerze, dla bieżącego użytkownika Windows.\r\nZarządzasz nimi w oknie logowania: Plik > Zmień profil, potem „Zapomnij dane logowania” albo „Usuń profil”.\r\nUstawienia NAS-a są w module „Administracja NAS”.",
        "Profiles, passwords, sessions, device trust and certificate exceptions are saved only on this computer, for the current Windows user.\r\nYou manage them in the sign-in window: File > Change profile, then \"Forget sign-in data\" or \"Delete profile\".\r\nNAS settings are in the \"NAS administration\" module.");
    public static string PrefsStatusName => T("Stan", "Status");
    public static string PrefsScope => T("Te ustawienia dotyczą programu na tym komputerze, nie NAS-a.", "These settings apply to the program on this computer, not to the NAS.");
    public static string PrefsSaveName => T("Zapisz", "Save");
}
