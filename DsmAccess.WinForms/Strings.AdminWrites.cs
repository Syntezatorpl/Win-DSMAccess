using DsmAccess.Core.Administration;

namespace DsmAccess.WinForms;

/// <summary>Polish/English texts of administration write results, drafts, quotas and SMB warnings.</summary>
internal static partial class Strings
{
    /// <summary>A reason fragment as a sentence (the DSM texts end with a period, the short admin reasons do not).</summary>
    private static string Sentence(string reason) => reason.TrimEnd() is var r && (r.EndsWith('.') || r.EndsWith('!') || r.EndsWith('?')) ? r : r + ".";

    /// <summary>The end of a "could not ..." sentence: ": reason." when there is a reason, a bare period otherwise.</summary>
    private static string Because(string reason) => reason.Trim().Length == 0 ? "." : ": " + Sentence(reason);

    // ---------------------------------------------------------------- results of multi-step writes

    public static string AdmResultListLabel => T("&Kroki zapisu:", "Save &steps:");
    public static string AdmResultListName => NameOf(AdmResultListLabel);
    public static string AdmResultClose => T("Za&mknij", "&Close");
    public static string AdmRetryRemaining => T("&Ponów pozostałe zmiany", "&Retry the remaining changes");
    public static string AdmReviewRemaining => T("&Popraw i ponów pozostałe zmiany…", "&Review and retry the remaining changes…");

    public static string AdmStepAction(AdminWriteStep step) => step.Kind switch
    {
        AdminStepKind.CreateUser => T($"Utworzenie konta „{step.Target}”", $"Creating the account \"{step.Target}\""),
        AdminStepKind.JoinGroup => T($"Dodanie „{Objects(step)}” do grupy „{step.Target}”", $"Adding \"{Objects(step)}\" to the group \"{step.Target}\""),
        AdminStepKind.LeaveGroup => T($"Usunięcie „{Objects(step)}” z grupy „{step.Target}”", $"Removing \"{Objects(step)}\" from the group \"{step.Target}\""),
        AdminStepKind.FolderPermissions => T($"Uprawnienia do folderu „{step.Target}” dla: {Objects(step)}", $"Rights on the folder \"{step.Target}\" for: {Objects(step)}"),
        AdminStepKind.HolderPermissions => T($"Uprawnienia „{step.Target}” do folderów: {Objects(step)}", $"Rights of \"{step.Target}\" on the folders: {Objects(step)}"),
        AdminStepKind.SmbBasic => T("Podstawowe ustawienia SMB", "Basic SMB settings"),
        AdminStepKind.SmbAdvanced => T("Zaawansowane ustawienia SMB", "Advanced SMB settings"),
        _ => step.Target,
    };

    private static string Objects(AdminWriteStep step) => step.Objects.Count == 0 ? step.Target : string.Join(", ", step.Objects);

    public static string AdmStepState(AdminWriteStep step) => step.State switch
    {
        AdminStepState.Applied => T("zastosowano", "applied"),
        AdminStepState.Rejected => step.Error is { } rejected
            ? T($"NAS odrzucił: {AdminText.Reason(rejected)}", $"refused by the NAS: {AdminText.Reason(rejected)}")
            : T("NAS odrzucił", "refused by the NAS"),
        AdminStepState.NotAttempted => T("nie wysłano", "not sent"),
        AdminStepState.Unknown => step.Error is { } lost
            ? T($"nie wiadomo, czy zastosowano ({AdminText.Reason(lost)}); nie ponowiono", $"unknown whether applied ({AdminText.Reason(lost)}); not repeated")
            : T("nie wiadomo, czy zastosowano; nie ponowiono", "unknown whether applied; not repeated"),
        AdminStepState.SessionEnded => T("nie zastosowano: sesja wygasła", "not applied: the session ended"),
        _ => step.State.ToString(),
    };

    public static string AdmStepLine(AdminWriteStep step) => $"{AdmStepAction(step)}: {AdmStepState(step)}";

    public static string AdmConflictLine(IReadOnlyList<string> objects) =>
        T($"Nie wysłano, bo zmienił je ktoś inny: {string.Join(", ", objects)}",
            $"Not sent, changed by someone else: {string.Join(", ", objects)}");

    /// <summary>One sentence about the whole result; never says "saved" for a step that is not applied.</summary>
    public static string AdmResultSummary(AdminWriteResult result)
    {
        var applied = result.InState(AdminStepState.Applied).Count;
        var parts = new List<string>
        {
            result.IsComplete ? T("Zapisano wszystkie zmiany.", "All changes saved.")
            : applied == 0 ? T("Nie zapisano żadnej zmiany.", "No change saved.")
            : T($"Zapisano część zmian: {applied} z {result.Steps.Count} kroków. Zastosowanych nie cofnięto.",
                $"Part of the changes saved: {applied} of {result.Steps.Count} steps. Applied ones were not undone."),
        };
        if (result.AnyUnknown)
        {
            parts.Add(T("O co najmniej jednym kroku nie wiadomo, czy NAS go zastosował.",
                "For at least one step it is unknown whether the NAS applied it."));
        }

        if (result.Conflicts.Count > 0)
        {
            parts.Add(T("Części zmian nie wysłano, bo ktoś inny zmienił te dane na NAS-ie. Sprawdź je i zapisz ponownie.",
                "Some changes were not sent because someone else changed that data on the NAS. Check and save again."));
        }

        return string.Join(" ", parts);
    }

    public static string AdmStateReread => T("Odczytano stan NAS-a ponownie; niezapisane zmiany można ponowić.",
        "The NAS state was read again; unsaved changes can be retried.");

    public static string AdmStateNotReread(string reason) => T($"Nie udało się odczytać stanu NAS-a{Because(reason)} Nie wiadomo, które zmiany przyjął. Odśwież przed ponowieniem.",
        $"Could not read the NAS state{Because(reason)} It is unknown which changes it accepted. Refresh before retrying.");

    // ---------------------------------------------------------------- account creation

    public static string UsersCreateNotCreated(string name, string reason) =>
        T($"Nie utworzono konta „{name}”{Because(reason)} Popraw wartości i spróbuj ponownie.",
            $"The account \"{name}\" was not created{Because(reason)} Correct the values and try again.");

    public static string UsersCreateLostButAbsent(string name) =>
        T($"NAS nie odpowiedział, a konta „{name}” nie ma na liście. Spróbuj ponownie.",
            $"The NAS did not answer and the account \"{name}\" is not on the list. Try again.");

    public static string UsersCreateUnknown(string name) =>
        T($"Nie wiadomo, czy utworzono konto „{name}”. Odśwież listę kont, zanim spróbujesz ponownie.",
            $"It is unknown whether the account \"{name}\" was created. Refresh the account list before trying again.");

    public static string UsersCreatedMissingGroups(string name, string groups) =>
        T($"Utworzono konto „{name}”, ale bez grup: {groups}. Ponowienie doda tylko grupy.",
            $"The account \"{name}\" was created, but without the groups: {groups}. A retry adds only the groups.");

    public static string UsersExistsUnconfirmed(string name, string groups)
    {
        var text = T($"NAS nie odpowiedział, ale konto „{name}” istnieje. Nie wiadomo, czy utworzyło je to polecenie.",
            $"The NAS did not answer, but the account \"{name}\" exists. It is unknown whether this command created it.");
        return groups.Length == 0 ? text : text + " " + T($"Brakujące grupy: {groups}.", $"Missing groups: {groups}.");
    }

    public static string UsersJoinMissingGroups => T("&Dodaj do brakujących grup", "&Add to the missing groups");

    // ---------------------------------------------------------------- group members

    public static string GroupsMembersPartial(string group) =>
        T($"Grupa „{group}”: nie zapisano wszystkich zmian członków.", $"Group \"{group}\": not every member change was saved.");

    // ---------------------------------------------------------------- permissions

    public static string PermColEffectiveObserved => T("Efektywne na NAS-ie", "Effective on the NAS");
    public static string PermEffectiveBeforeChange => T(" (sprzed zmiany)", " (before the change)");
    public static string PermListDescriptionObserved => T(
        "Przyciski poziomów zmieniają zaznaczone wiersze; zapis dopiero po Zapisz.",
        "Level buttons change the selected rows; nothing is saved until Save.");
    public static string PermSaveNothingSent(string reason) => T($"Nie udało się zapisać uprawnień{Because(reason)} Niczego nie wysłano; zmiany zostały w oknie.",
        $"Could not save the rights{Because(reason)} Nothing was sent; the changes stay in the window.");
    public static string PermStillSaving => T("Trwa zapisywanie. Poczekaj na wynik przed zamknięciem okna.", "Saving. Wait for the result before closing the window.");
    public static string PermAlreadyOnNas(int n) => T($"NAS ma już te uprawnienia; niczego nie wysłano. Wiersze: {n}.",
        $"The NAS already has these rights; nothing was sent. Rows: {n}.");

    // ---------------------------------------------------------------- shared folder size limit

    public static string SharesFieldQuotaMode => T("&Limit rozmiaru folderu:", "Folder size &limit:");
    public static string SharesFieldQuotaModeName => NameOf(SharesFieldQuotaMode);
    public static string SharesQuotaNone => T("Bez limitu", "No limit");
    public static string SharesQuotaLimited => T("Limit podany poniżej", "Limit given below");
    public static string SharesQuotaKeepUnknown => T("Bez zmian, NAS nie podał limitu", "Unchanged, the NAS reported no limit");
    public static string SharesQuotaModeHint => T("Wielkość i jednostka obowiązują tylko przy limicie.", "Size and unit apply only with a limit.");
    public static string SharesFieldQuotaAmount => T("&Wielkość limitu:", "Limit si&ze:");
    public static string SharesFieldQuotaAmountName => NameOf(SharesFieldQuotaAmount);
    public static string SharesFieldQuotaUnit => T("&Jednostka limitu:", "Limit &unit:");
    public static string SharesFieldQuotaUnitName => NameOf(SharesFieldQuotaUnit);
    public static string SharesQuotaUnitHint => T("1 GB = 1024 MB, 1 TB = 1024 GB, jak w DSM.", "1 GB = 1024 MB, 1 TB = 1024 GB, as in DSM.");
    public static string SharesQuotaUnits(QuotaUnit unit) => unit switch
    {
        QuotaUnit.Megabytes => T("MB (megabajty)", "MB (megabytes)"),
        QuotaUnit.Gigabytes => T("GB (gigabajty)", "GB (gigabytes)"),
        _ => T("TB (terabajty)", "TB (terabytes)"),
    };

    public static string SharesQuotaNeedsAmount => T("Podaj limit większy od zera albo wybierz „Bez limitu”.",
        "Enter a limit greater than zero, or choose \"No limit\".");

    public static string SharesQuotaTooLarge => T("Limit jest za duży.", "The limit is too large.");
    public static string SharesQuotaUnknown => T("nieznany", "unknown");
    public static string SharesQuotaCurrent(string text) => T($"Bieżący limit: {text}.", $"Current limit: {text}.");
    public static string SharesQuotaNoneShown => T("bez limitu", "no limit");
    public static string SharesUnreadableLabel => T("Wartości nieczytelne:", "Unreadable values:");
    public static string SharesUnreadableName => NameOf(SharesUnreadableLabel);
    /// <summary>The fields DSM did not report clearly (<see cref="SharedFolder.UnreadableFields"/>), named by their labels in the edit window.</summary>
    public static string SharesUnreadableFieldNames(IEnumerable<string> keys) =>
        string.Join(", ", keys.Select(key => T($"„{SharesFlagName(key)}”", $"“{SharesFlagName(key)}”")));

    private static string SharesFlagName(string key) => key switch
    {
        "enable_recycle_bin" => SharesFieldRecycleName,
        "recycle_bin_admin_only" => SharesFieldRecycleAdminName,
        "hidden" => SharesFieldHiddenName,
        "hide_unreadable" => SharesFieldHideUnreadableName,
        "enable_share_compress" => SharesFieldCompressionName,
        _ => key,
    };

    public static string SharesUnreadableNote(string fields) =>
        T($"Pola: {fields}. Pokazane jako wyłączone; bez Twojej zmiany nie zostaną wysłane.",
            $"Fields: {fields}. Shown as off; not sent unless you change them.");
    public static string SharesSaveFailedKept(string reason) => T($"Nie udało się zapisać folderu{Because(reason)} Popraw wartości i zapisz ponownie.",
        $"Could not save the folder{Because(reason)} Correct the values and save again.");

    // ---------------------------------------------------------------- SMB

    public static string SmbWeakerTitle => T("Słabsza ochrona SMB", "Weaker SMB protection");
    public static string SmbWeakerMessage => T(
        "Te zmiany osłabiają ochronę NAS-a lub jego klientów. Zastosować mimo to?",
        "These changes weaken the protection of the NAS or its clients. Apply anyway?");
    public static string SmbWeakerListLabel => T("&Osłabiane zabezpieczenia:", "Weakened &protections:");
    public static string SmbWeakerListName => NameOf(SmbWeakerListLabel);
    public static string SmbWeakerApply => T("&Zastosuj mimo to", "&Apply anyway");

    public static string SmbWeakeningText(SmbWeakening weakening) => weakening switch
    {
        Core.Administration.SmbWeakening.MinimumProtocolLowered => T("Niższy minimalny protokół: NAS przyjmie starsze, słabiej chronione wersje SMB.",
            "Lower minimum protocol: the NAS accepts older, less protected SMB versions."),
        Core.Administration.SmbWeakening.MaximumProtocolLowered => T("Niższy maksymalny protokół: klienci nie użyją nowszych zabezpieczeń, takich jak szyfrowanie SMB3.",
            "Lower maximum protocol: clients cannot use newer protection such as SMB3 encryption."),
        Core.Administration.SmbWeakening.TransportEncryptionLowered => T("Słabsze szyfrowanie transmisji: dane mogą iść przez sieć bez szyfrowania.",
            "Weaker transport encryption: data may travel over the network unencrypted."),
        Core.Administration.SmbWeakening.ServerSigningLowered => T("Słabsze podpisywanie serwera: łatwiej podsłuchać lub zmienić ruch w sieci.",
            "Weaker server signing: traffic is easier to tamper with on the network."),
        Core.Administration.SmbWeakening.NtlmV1Allowed => T("NTLMv1: słabe, łatwe do złamania uwierzytelnianie starych klientów.",
            "NTLMv1: weak authentication of old clients that is easy to break."),
        Core.Administration.SmbWeakening.WideLinksAllowed => T("Dowiązania między folderami udostępnionymi: dowiązanie może odsłonić folder użytkownikom bez uprawnień.",
            "Links across shared folders: a link can expose a folder to users without rights on it."),
        Core.Administration.SmbWeakening.LocalMasterBrowserEnabled => T("Lokalna przeglądarka główna: według DSM wyłącza usypianie dysków i włącza konto gościa bez hasła.",
            "Local master browser: according to DSM it disables drive hibernation and enables the guest account without a password."),
        Core.Administration.SmbWeakening.TransferLoggingDisabled => T("Rejestrowanie transferów SMB wyłączone: operacje na plikach nie trafią do dziennika.",
            "SMB transfer logging off: file operations are no longer recorded in the log."),
        Core.Administration.SmbWeakening.UnauthorizedSharesShown => T("Pokazywanie folderów bez uprawnień: użytkownicy zobaczą nazwy folderów, których nie mogą otworzyć.",
            "Showing folders without rights: users see the names of folders they cannot open."),
        _ => weakening.ToString(),
    };

    public static string SmbNasValue(string label) => T($"{label} (z NAS-a)", $"{label} (from the NAS)");
    public static string SmbApplyNothingSent(string reason) => T($"Nie zastosowano ustawień SMB: {reason}", $"SMB settings not applied: {reason}");
}
