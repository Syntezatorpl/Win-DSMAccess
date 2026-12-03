using DsmAccess.Core.Networking;
using DsmAccess.Core.Packages;

namespace DsmAccess.WinForms;

/// <summary>Strings of "Centrum pakietów".</summary>
internal static partial class Strings
{
    public static string PkgTitle => T("Centrum pakietów", "Package Center");
    public static string PkgTabsName => T("Sekcje", "Sections");
    public static string PkgTabInstalled => T("Zainstalowane", "Installed");
    public static string PkgTabCatalog => T("Katalog pakietów", "Package catalog");

    public static string PkgSearchLabel => T("&Szukaj:", "&Search:");
    public static string PkgSearchName => NameOf(PkgSearchLabel);
    public static string PkgSearchDescription => T("Po nazwie lub identyfikatorze.", "By name or identifier.");
    public static string PkgFilterLabel => T("&Filtr:", "&Filter:");
    public static string PkgFilterName => NameOf(PkgFilterLabel);

    public static string PkgFilterAll => T("Wszystkie", "All");
    public static string PkgFilterRunning => T("Uruchomione", "Running");
    public static string PkgFilterStopped => T("Zatrzymane", "Stopped");
    public static string PkgFilterUpdates => T("Z dostępną aktualizacją", "With an update available");
    public static string PkgFilterRepair => T("Wymagające naprawy", "Needing repair");
    public static string PkgFilterNotInstalled => T("Niezainstalowane", "Not installed");
    public static string PkgFilterInstalled => T("Zainstalowane", "Installed");
    public static string PkgFilterSynology => "Synology";
    public static string PkgFilterCommunity => T("Społeczność", "Community");
    public static string PkgFilterBeta => T("Wersje beta", "Beta versions");

    public static string PkgInstalledListLabel => T("Zainstalowane &pakiety:", "Installed &packages:");
    public static string PkgInstalledListName => NameOf(PkgInstalledListLabel);
    public static string PkgCatalogListLabel => T("&Pakiety w katalogu:", "Packages in the &catalog:");
    public static string PkgCatalogListName => NameOf(PkgCatalogListLabel);

    public static string PkgColName => T("Nazwa", "Name");
    public static string PkgColId => T("Identyfikator", "Identifier");
    public static string PkgColVersion => T("Wersja", "Version");
    public static string PkgColUpdate => T("Aktualizacja", "Update");
    public static string PkgColStatus => T("Stan", "Status");
    public static string PkgColUninstall => T("Odinstalowanie", "Uninstall");
    public static string PkgColPublisher => T("Wydawca", "Publisher");
    public static string PkgColSize => T("Rozmiar", "Size");
    public static string PkgColSource => T("Źródło", "Source");
    public static string PkgColInstalledVersion => T("Wersja zainstalowana", "Installed version");

    public static string PkgStart => T("&Uruchom", "&Start");
    public static string PkgStartName => Plain(PkgStart);
    public static string PkgStop => T("Za&trzymaj", "S&top");
    public static string PkgStopName => Plain(PkgStop);
    public static string PkgUpdate => T("&Aktualizuj…", "&Update…");
    public static string PkgUpdateName => NameOf(PkgUpdate);
    public static string PkgRepair => T("&Napraw…", "&Repair…");
    public static string PkgRepairName => NameOf(PkgRepair);
    public static string PkgUninstall => T("Odin&staluj…", "Uni&nstall…");
    public static string PkgUninstallName => NameOf(PkgUninstall);
    public static string PkgDetails => T("&Szczegóły…", "&Details…");
    public static string PkgDetailsName => NameOf(PkgDetails);
    public static string PkgInstall => T("&Zainstaluj…", "&Install…");
    public static string PkgInstallName => NameOf(PkgInstall);
    public static string PkgRefresh => T("&Odśwież", "&Refresh");
    public static string PkgRefreshName => Plain(PkgRefresh);
    public static string PkgRefreshDescription => T("Zainstalowane pakiety i katalog.", "Installed packages and the catalog.");
    public static string PkgSources => T("Ź&ródła pakietów…", "Package so&urces…");
    public static string PkgSourcesName => NameOf(PkgSources);
    public static string PkgManual => T("&Instaluj z pliku SPK…", "&Install from an SPK file…");
    public static string PkgManualName => NameOf(PkgManual);
    public static string PkgStatusLabel => T("S&tan:", "S&tatus:");
    public static string PkgStatusName => NameOf(PkgStatusLabel);

    // Status texts
    public static string PkgStateRunning => T("Uruchomiony", "Running");
    public static string PkgStateStopped => T("Zatrzymany", "Stopped");
    public static string PkgStateUnsupported => T("Nieobsługiwany już przez DSM", "No longer supported");
    public static string PkgStateRepair => T("Wymaga naprawy", "Repair required");
    public static string PkgStateOther(string raw) => T($"Stan DSM: {raw}", $"DSM status: {raw}");
    public static string PkgBusyFor(string name) => T($"Trwa operacja dla pakietu {name}", $"Operation in progress for {name}");
    public static string PkgAsksQuestions => T("Zadaje pytania", "Asks questions");
    public static string PkgNotInstalled => T("Niezainstalowany", "Not installed");
    public static string PkgInstalledUnknownVersion => T("Zainstalowany, wersja nieznana", "Installed, unknown version");
    public static string PkgUpdateAvailable => T("Dostępna aktualizacja", "Update available");
    public static string PkgUpToDate => T("Aktualny", "Up to date");
    public static string PkgNeedsDsmWizard => T("Wymaga licencji lub kreatora DSM", "Requires a DSM licence or wizard");
    public static string PkgInstallUnavailable => T("Instalacja z katalogu niedostępna na tym NAS-ie", "Installation from the catalog is not available on this NAS");
    public static string PkgOriginSynology => "Synology";
    public static string PkgOriginCommunity => T("Społeczność", "Community");
    public static string PkgOriginBeta(string origin) => T($"{origin}, beta", $"{origin}, beta");

    // Summaries and progress
    public static string PkgSummary(int installed, int updates) => updates > 0
        ? T($"Pakiety: {installed}, aktualizacje: {updates}.", $"Packages: {installed}, updates: {updates}.")
        : T($"Zainstalowane pakiety: {installed}.", $"Installed packages: {installed}.");
    public static string PkgSummaryCatalogError(string summary, string error) => T($"{summary} Katalog niedostępny: {error}", $"{summary} Catalog unavailable: {error}");
    public static string PkgLoading => T("Wczytywanie pakietów…", "Loading packages…");
    public static string PkgLoadFailed(string reason) => T($"Nie udało się wczytać pakietów: {reason}", $"Could not load the packages: {reason}");
    public static string PkgCatalogNotAvailable => T("Katalog niedostępny dla tego konta. Zaloguj się kontem administratora.",
        "The catalog is not available to this account. Sign in with an administrator account.");
    public static string PkgCatalogRefreshed(int count) => T($"Odświeżono katalog. Pakiety: {count}.", $"Catalog refreshed. Packages: {count}.");

    // Operations
    public static string PkgOpTitle(string name) => T($"Centrum pakietów – {name}", $"Package Center – {name}");
    public static string PkgOpStarting(string name) => T($"Uruchamianie pakietu {name}…", $"Starting {name}…");
    public static string PkgOpStopping(string name) => T($"Zatrzymywanie pakietu {name}…", $"Stopping {name}…");
    public static string PkgOpUninstalling(string name) => T($"Odinstalowywanie pakietu {name}…", $"Uninstalling {name}…");
    public static string PkgOpUpdating(string name) => T($"Aktualizowanie pakietu {name}…", $"Updating {name}…");
    public static string PkgOpRepairing(string name) => T($"Naprawianie pakietu {name}…", $"Repairing {name}…");
    public static string PkgOpInstalling(string name) => T($"Instalowanie pakietu {name}…", $"Installing {name}…");
    public static string PkgOpPreparing(string name) => T($"{name}: przygotowanie na NAS-ie…", $"{name}: preparing on the NAS…");
    public static string PkgOpPlanning(string name) => T($"Przygotowywanie planu dla pakietu {name}…", $"Preparing the plan for {name}…");
    public static string PkgOpStatusCheck(string name, int check) => T($"{name}: sprawdzenie stanu nr {check}.", $"{name}: status check {check}.");
    public static string PkgOpDownloadingStep(string name, int step, int count, int check) =>
        T($"Pobieranie pakietu {name}, krok {step} z {count}, sprawdzenie stanu nr {check}.", $"Downloading {name}, step {step} of {count}, status check {check}.");
    public static string PkgOpUpload(string file, string percent) => T($"Wysyłanie pliku {file}: {percent}", $"Uploading {file}: {percent}");
    public static string PkgOpInstallingOnNas(string file) => T($"{file}: instalowanie na NAS-ie…", $"{file}: installing on the NAS…");
    public static string PkgStarted(string name) => T($"Uruchomiono pakiet {name}.", $"{name} started.");
    public static string PkgStopped(string name) => T($"Zatrzymano pakiet {name}.", $"{name} stopped.");
    public static string PkgUninstalled(string name) => T($"Odinstalowano pakiet {name}.", $"{name} uninstalled.");
    public static string PkgUpdated(string name) => T($"Zaktualizowano pakiet {name}.", $"{name} updated.");
    public static string PkgInstalled(string name) => T($"Zainstalowano pakiet {name}.", $"{name} installed.");
    public static string PkgRepaired(string name) => T($"Naprawiono pakiet {name}.", $"{name} repaired.");
    public static string PkgRepairedUpdated(string name) => T($"Naprawiono i zaktualizowano pakiet {name}.", $"{name} repaired and updated.");
    public static string PkgOpFailedFor(string name, string reason) => T($"Nie udało się wykonać operacji na pakiecie {name}: {reason}", $"Could not complete the operation on {name}: {reason}");
    public static string PkgOpCancelled => T("Zatrzymano śledzenie. Operacja wysłana do NAS-a może trwać dalej.",
        "Tracking stopped. An operation already sent to the NAS may continue.");
    public static string PkgBusy => T("Dla tego pakietu trwa już operacja.", "An operation is already in progress for this package.");
    public static string PkgCloseBusy => T(
        "Zamknięcie okna przerwie śledzenie trwającej operacji na pakietach i nie wyśle dalszych kroków; to, co NAS już przyjął, może trwać dalej. Zamknąć?",
        "Closing the window stops following the running package operation and sends no further steps; what the NAS has already accepted may go on. Close?");
    public static string PkgNothingSelected => T("Najpierw zaznacz pakiet na liście.", "Select a package in the list first.");
    public static string PkgNoUpdate(string name) => T($"Pakiet {name} nie ma aktualizacji.", $"{name} has no update.");
    public static string PkgAlreadyInstalled(string name) => T($"Pakiet {name} jest już zainstalowany.", $"{name} is already installed.");
    public static string PkgNoOfficialPackage(string name) => T($"Brak oficjalnego pakietu do naprawy {name}.", $"No official package is available to repair {name}.");

    // Confirmations
    public static string PkgConfirmUninstallTitle => T("Odinstalować pakiet?", "Uninstall this package?");
    public static string PkgConfirmUninstall(string name) => T(
        $"Pakiet „{name}” zostanie odinstalowany. Jego dane w folderach udostępnionych mogą zostać.",
        $"\"{name}\" will be uninstalled. Its data in shared folders may stay.");
    public static string PkgConfirmUpdateTitle => T("Zaktualizować pakiet?", "Update this package?");
    public static string PkgConfirmUpdate(string name, string version) => T(
        $"Pakiet „{name}” zostanie zaktualizowany do wersji {version} i uruchomiony ponownie. Może to potrwać kilka minut.",
        $"\"{name}\" will be updated to version {version} and restarted. This may take several minutes.");
    public static string PkgConfirmRepairTitle => T("Naprawić pakiet?", "Repair this package?");
    public static string PkgConfirmRepairWithUpdate(string name, string version) => T(
        $"Pakiet „{name}” zostanie naprawiony wersją {version} z oficjalnego katalogu, czyli też zaktualizowany. Może zostać uruchomiony ponownie.",
        $"\"{name}\" will be repaired with version {version} from the official catalog, which also updates it. It may be restarted.");
    public static string PkgConfirmRepair(string name) => T(
        $"Pakiet „{name}” zostanie zainstalowany ponownie z oficjalnego katalogu. Może zostać uruchomiony ponownie.",
        $"\"{name}\" will be reinstalled from the official catalog. It may be restarted.");
    public static string PkgConfirmManualTitle => T("Zainstalować plik SPK?", "Install this SPK file?");
    public static string PkgConfirmManual(string file) => T(
        $"Plik „{file}” zostanie wysłany na NAS i zainstalowany. DSM ma sprawdzić podpis kodu i może odrzucić pakiet bez podpisu. Kontynuuj tylko, jeśli ufasz źródłu.",
        $"\"{file}\" is sent to the NAS and installed. DSM is asked to check the code signature and may refuse unsigned packages. Continue only if you trust the source.");
    public static string PkgConfirmInstallTitle => T("Zainstalować pakiet?", "Install this package?");
    public static string PkgConfirmInstall(string name, string version) => T(
        $"Pakiet „{name}” {version} zostanie pobrany z katalogu i zainstalowany.",
        $"\"{name}\" {version} will be downloaded from the catalog and installed.");
    public static string PkgCommunityWarning(string maintainer) => T(
        $"Wydawca: {maintainer}. Synology nie weryfikuje tego pakietu.",
        $"Publisher: {maintainer}. Synology does not verify this package.");
    public static string PkgDependenciesIntro => T(
        "Najpierw zostaną zainstalowane i uruchomione pakiety wymagane z listy.",
        "The required packages on the list are installed and started first.");

    // Installation plan: one line per step, built from the same values the requests are built from.
    public static string PkgPlanLabel => T("&Plan instalacji:", "Installation &plan:");
    public static string PkgPlanName => NameOf(PkgPlanLabel);
    public static string PkgPlanNote => T(
        "Kroki z listy są wykonywane po kolei. Po nieudanym kroku wcześniej zainstalowane pakiety zostają.",
        "The steps on the list run in order. If a step fails, packages installed before it stay installed.");
    public static string PkgCommunityStepsWarning => T(
        "Co najmniej jeden pakiet z planu pochodzi ze źródła zewnętrznego; Synology go nie weryfikuje.",
        "At least one package in the plan comes from a third-party source; Synology does not verify it.");
    public static string PkgChannel(bool beta) => beta ? T("kanał beta", "beta channel") : T("kanał stabilny", "stable channel");
    public static string PkgSourceText(PackageOrigin origin, Uri address) =>
        (origin == PackageOrigin.Synology ? PkgOriginSynology : PkgOriginCommunity) + " (" + address.Host + ")";

    /// <summary>One plan step, ending with the signature policy its installation request carries (<c>check_codesign</c>).</summary>
    public static string PkgPlanLine(PackagePlanNode node) => PkgPlanLine(node, SignatureCheck.Requested);

    public static string PkgPlanLine(PackagePlanNode node, SignatureCheck signature) => PkgPlanStep(node) + "; " + PkgSignaturePart(signature);

    private static string PkgPlanStep(PackagePlanNode node)
    {
        var action = node.Action switch
        {
            CatalogOperation.Install when !node.IsTarget => T("pakiet wymagany, zostanie zainstalowany", "required package, will be installed"),
            CatalogOperation.Install => T("zostanie zainstalowany", "will be installed"),
            CatalogOperation.Upgrade => T($"aktualizacja z wersji {node.InstalledVersion}", $"update from version {node.InstalledVersion}"),
            CatalogOperation.RepairWithNewerVersion => T($"naprawa z aktualizacją z wersji {node.InstalledVersion}", $"repair and update from version {node.InstalledVersion}"),
            _ => T("naprawa: ta sama wersja zostanie zainstalowana ponownie", "repair: the same version is installed again"),
        };
        var source = node.VersionSource switch
        {
            PlanVersionSource.NamedByDsm => T(" (wersję wskazał DSM)", " (version named by DSM)"),
            PlanVersionSource.OnlyCatalogEntry => T(" (DSM nie podał wersji; jedyny wpis w katalogu)", " (DSM named no version; the only catalog entry)"),
            _ => string.Empty,
        };
        return T(
            $"{node.DisplayName} {node.Version}: {action}; {PkgChannel(node.IsBeta)}; źródło: {PkgSourceText(node.Origin, node.DownloadUrl)}; rozmiar {Formatters.DecimalBytes(node.FileSize)}{source}",
            $"{node.DisplayName} {node.Version}: {action}; {PkgChannel(node.IsBeta)}; source: {PkgSourceText(node.Origin, node.DownloadUrl)}; size {Formatters.DecimalBytes(node.FileSize)}{source}");
    }

    private static string PlanSteps(IEnumerable<PackagePlanNode> nodes) => string.Join(", ", nodes.Select(n => $"{n.DisplayName} {n.Version}"));

    /// <summary>What a plan that stopped part-way left behind (installed, interrupted and how, not started). A one-step refusal keeps its plain reason.</summary>
    public static string PkgPlanStopped(PackagePlanException ex)
    {
        if (!ex.WasCancelled && ex.Completed.Count == 0 && ex.NotStarted.Count == 0 && ex.InterruptedState == PackageStepState.NotInstalled && ex.InnerException is { } only)
        {
            return PkgError(only);
        }

        var parts = new List<string>
        {
            ex.WasCancelled ? T("Plan zatrzymano na Twoje żądanie.", "The plan was stopped at your request.") : T("Planu nie wykonano do końca.", "The plan did not finish."),
            ex.Completed.Count > 0
                ? T($"Zainstalowano: {PlanSteps(ex.Completed)}.", $"Installed: {PlanSteps(ex.Completed)}.")
                : T("Nie zainstalowano żadnego pakietu z planu.", "No package of the plan was installed."),
            PkgStepStopped(ex.Interrupted, ex.InterruptedState, ex.WasCancelled ? null : ex.InnerException),
        };
        if (ex.NotStarted.Count > 0)
        {
            parts.Add(T($"Nie rozpoczęto: {PlanSteps(ex.NotStarted)}.", $"Not started: {PlanSteps(ex.NotStarted)}."));
        }

        if (ex.Completed.Count > 0)
        {
            parts.Add(T("Zainstalowane pakiety zostają na NAS-ie.", "The installed packages stay on the NAS."));
        }

        return string.Join(" ", parts);
    }

    private static string PkgStepStopped(PackagePlanNode node, PackageStepState state, Exception? cause)
    {
        var name = $"{node.DisplayName} {node.Version}";
        var reason = cause is null ? string.Empty : " " + T($"Powód: {PkgError(cause)}", $"Reason: {PkgError(cause)}");
        return state switch
        {
            PackageStepState.NotStarted => T($"Dla pakietu {name} niczego nie wysłano.", $"Nothing was sent for {name}."),
            PackageStepState.NotInstalled => T($"Nie zainstalowano pakietu {name}.", $"{name} was not installed.") + reason,
            PackageStepState.OutcomeUnknown => T(
                $"Wynik dla pakietu {name} jest nieznany: NAS nie odpowiedział. Polecenia nie powtórzono. Sprawdź stan pakietu w Centrum pakietów DSM.",
                $"The outcome for {name} is unknown: the NAS did not answer. The request was not repeated. Check the package in DSM Package Center.") + reason,
            PackageStepState.TrackingStopped => T(
                $"Zatrzymano śledzenie pakietu {name}. Pobieranie może trwać na NAS-ie, ale pakiet nie zostanie zainstalowany.",
                $"Tracking of {name} stopped. The download may continue on the NAS, but the package will not be installed.") + reason,
            _ => T($"Zainstalowano pakiet {name}.", $"{name} was installed."),
        };
    }

    // Package authenticity policy. The texts say what DSM is asked to check; they never call a package authentic,
    // and MD5 is named only as a transfer check.
    public static string PkgSignaturePart(SignatureCheck signature) => signature == SignatureCheck.Waived
        ? T("kontrola podpisu kodu przez DSM: pominięta za Twoją zgodą, tylko dla tej operacji",
            "DSM code-signature check: skipped with your consent, for this operation only")
        : T("kontrola podpisu kodu przez DSM: żądana", "DSM code-signature check: requested");

    public static string PkgSignatureNote => T(
        "DSM dostanie prośbę o sprawdzenie podpisu kodu każdego pakietu i może odrzucić pakiet bez podpisu. Pominięcie tej kontroli wymaga osobnego potwierdzenia.",
        "DSM is asked to check the code signature of every package and may refuse an unsigned one. Skipping that check needs a separate confirmation.");

    public static string PkgWaiveButton => T("Pomiń &weryfikację podpisu…", "Skip the &signature check…");
    public static string PkgWaiveTitle => T("Pominąć kontrolę podpisu kodu?", "Skip the code-signature check?");
    public static string PkgWaiveListLabel => T("&Pakiety bez kontroli podpisu:", "&Packages without the signature check:");
    public static string PkgWaiveListName => NameOf(PkgWaiveListLabel);
    public static string PkgWaiveInstallStart => T("Zainstaluj bez kontroli i &uruchom", "Install without the check and &start");
    public static string PkgWaiveInstallNoStart => T("Zainstaluj bez kontroli, &nie uruchamiaj", "Install without the check, do &not start");
    public static string PkgWaiveContinue => T("Kontynuuj &bez kontroli podpisu", "Continue &without the signature check");
    public static string PkgWaiveManualInstall => T("&Zainstaluj bez kontroli podpisu", "&Install without the signature check");

    private static string PkgSkippedControl => T(
        "Nikt nie sprawdzi, czy plik pochodzi od wydawcy i czy nie został podmieniony.",
        "Nothing confirms that the file comes from its publisher and was not replaced.");

    private static string PkgWaiveClosing => T(
        "Pakiet może uruchamiać oprogramowanie z dostępem do zasobów NAS-a. Zgoda dotyczy tylko tej jednej operacji i nie jest zapamiętywana. Enter i Esc anulują.",
        "A package can run software with access to NAS resources. The consent covers this one operation only and is not remembered. Enter and Esc cancel.");

    public static string PkgWaiveMessage(bool officialStepsRemain) => T(
        "Pakiety z listy zostaną zainstalowane bez kontroli podpisu kodu. ", "The packages on the list will be installed without the code-signature check. ")
        + PkgSkippedControl + " "
        + T("Suma MD5 wykrywa uszkodzenie pliku i nie jest dowodem autentyczności. ",
            "The MD5 checksum detects a damaged file and is not proof of authenticity. ")
        + (officialStepsRemain ? T("Pakiety Synology z planu są nadal sprawdzane. ", "The Synology packages of the plan are still checked. ") : string.Empty)
        + PkgWaiveClosing;

    /// <summary>One package of the waiver, identified completely: name, version, id, channel, full download address, size, MD5 and the skipped control.</summary>
    public static string PkgWaiveLine(PackagePlanNode node) => T(
        $"{node.DisplayName} {node.Version} (identyfikator {node.PackageId}); {PkgChannel(node.IsBeta)}; źródło: {PkgSourceText(node.Origin, node.DownloadUrl)}, adres {node.DownloadUrl.AbsoluteUri}; rozmiar {Formatters.DecimalBytes(node.FileSize)}; MD5 {node.Checksum} (nie potwierdza autentyczności); bez kontroli podpisu kodu",
        $"{node.DisplayName} {node.Version} (identifier {node.PackageId}); {PkgChannel(node.IsBeta)}; source: {PkgSourceText(node.Origin, node.DownloadUrl)}, address {node.DownloadUrl.AbsoluteUri}; size {Formatters.DecimalBytes(node.FileSize)}; MD5 {node.Checksum} (does not confirm authenticity); without the code-signature check");

    public static string PkgWaiveManualMessage => T(
        "DSM odczytał z pliku pakiet podany poniżej. Zostanie zainstalowany bez kontroli podpisu kodu. ", "DSM read the package below from the file. It will be installed without the code-signature check. ")
        + PkgSkippedControl + " "
        + T("Jeśli anulujesz, wysłany plik zostanie usunięty z NAS-a. ", "If you cancel, the uploaded file is removed from the NAS. ")
        + PkgWaiveClosing;

    public static string PkgWaiveManualLine(ManualPackagePlan plan) => T(
        $"{plan.DisplayName} {plan.Version} (identyfikator {plan.PackageId}); {(plan.ReplacesInstalled ? "zastąpi zainstalowany pakiet" : "nowa instalacja")}; plik: {plan.FilePath}; rozmiar {Formatters.DecimalBytes(plan.FileSize)}; bez kontroli podpisu kodu",
        $"{plan.DisplayName} {plan.Version} (identifier {plan.PackageId}); {(plan.ReplacesInstalled ? "replaces the installed package" : "new installation")}; file: {plan.FilePath}; size {Formatters.DecimalBytes(plan.FileSize)}; without the code-signature check");

    public static string PkgManualUploaded(ManualPackagePlan plan) => T(
        $"Wysłano plik {plan.FileName}. DSM odczytał pakiet {plan.DisplayName} {plan.Version ?? "(bez wersji)"}. Niczego jeszcze nie zainstalowano.",
        $"{plan.FileName} uploaded. DSM read the package {plan.DisplayName} {plan.Version ?? "(no version)"}. Nothing is installed yet.");

    public static string PkgManualDiscarded(string file, bool removed) => removed
        ? T($"Anulowano. Niczego nie zainstalowano; plik {file} usunięto z NAS-a.", $"Cancelled. Nothing was installed; the file {file} was removed from the NAS.")
        : T($"Anulowano. Niczego nie zainstalowano, ale nie potwierdzono usunięcia pliku {file} z NAS-a.", $"Cancelled. Nothing was installed, but removing the file {file} from the NAS was not confirmed.");

    public static string PkgSignatureSkippedNote(IEnumerable<string> packages) => T(
        $"Bez kontroli podpisu kodu, za Twoją zgodą: {string.Join(", ", packages)}.",
        $"Without the code-signature check, with your consent: {string.Join(", ", packages)}.");

    /// <summary>
    /// Added to a refusal when the check was requested for a package whose check could have been waived. Which DSM codes mean "unsigned" is not
    /// measured, so the text says it is only one possible reason and that nothing was repeated.
    /// </summary>
    public static string PkgSignatureRefusalHint => T(
        "Jeśli DSM odmówił, bo pakiet nie ma podpisu, powtórz operację i wybierz „Pomiń weryfikację podpisu…”. Niczego nie powtórzono.",
        "If DSM refused because the package is unsigned, repeat the operation and choose \"Skip the signature check…\". Nothing was repeated.");

    // Update of several packages
    public static string PkgUpdateAllNote => T(
        "Pakiet wymagający dodatkowych pakietów zostanie pominięty; zaktualizuj go osobno.",
        "A package that needs additional packages is skipped; update it on its own.");
    public static string PkgUpdateAllListLabel => T("&Pakiety do zaktualizowania:", "&Packages to update:");
    public static string PkgUpdateAllListName => NameOf(PkgUpdateAllListLabel);
    public static string PkgUpdateAllLine(string name, string? installed, PackageUpdate update) => T(
        $"{name}: z wersji {installed} do {update.Version}; {PkgChannel(update.IsBeta)}; źródło: {PkgSourceText(update.Origin, update.DownloadUrl)}; rozmiar {Formatters.DecimalBytes(update.FileSize)}",
        $"{name}: from version {installed} to {update.Version}; {PkgChannel(update.IsBeta)}; source: {PkgSourceText(update.Origin, update.DownloadUrl)}; size {Formatters.DecimalBytes(update.FileSize)}");

    /// <summary>The outcome of every package of an update of several packages; nothing is called updated that DSM did not confirm.</summary>
    public static string PkgBatchSummary(PackageBatchResult result)
    {
        static string Names(IEnumerable<PackageBatchItemResult> items) => string.Join(", ", items.Select(i => $"{i.Update.DisplayName} {i.Update.Version}"));
        var parts = new List<string> { PkgUpdateAllDone(result.UpdatedCount) };
        var failed = result.Items.Where(i => i.State == PackageBatchState.Failed).ToList();
        if (failed.Count > 0)
        {
            var details = string.Join("; ", failed.Select(f => $"{f.Update.DisplayName} {f.Update.Version}: {(f.Error is null ? string.Empty : PkgError(f.Error))}"));
            parts.Add(T($"Nie udało się: {details}", $"Failed: {details}"));
        }

        var review = result.Items.Where(i => i.State == PackageBatchState.NeedsReview).ToList();
        if (review.Count > 0)
        {
            parts.Add(T(
                $"Pominięto, bo wymagają dodatkowych pakietów: {Names(review)}. Zaktualizuj je osobno.",
                $"Skipped because they need additional packages: {Names(review)}. Update them on their own."));
        }

        var cancelled = result.Items.Where(i => i.State == PackageBatchState.Cancelled).ToList();
        if (cancelled.Count > 0)
        {
            parts.Add(T(
                $"Zatrzymano na Twoje żądanie: {Names(cancelled)}; operacja może trwać na NAS-ie.",
                $"Stopped at your request: {Names(cancelled)}; the operation may continue on the NAS."));
        }

        var notStarted = result.Items.Where(i => i.State == PackageBatchState.NotStarted).ToList();
        if (notStarted.Count > 0)
        {
            parts.Add(T($"Nie rozpoczęto: {Names(notStarted)}.", $"Not started: {Names(notStarted)}."));
        }

        return string.Join(" ", parts);
    }

    public static string PkgInstallStart => T("&Zainstaluj i uruchom", "&Install and start");
    public static string PkgInstallNoStart => T("Zainstaluj &bez uruchamiania", "Install &without starting");
    public static string PkgMessageLabel => T("&Komunikat:", "&Message:");
    public static string PkgMessageName => NameOf(PkgMessageLabel);
    public static string PkgCancel => T("&Anuluj", "&Cancel");
    public static string PkgCancelName => Plain(PkgCancel);
    public static string PkgUpdateButton => T("&Aktualizuj", "&Update");
    public static string PkgRepairButton => T("&Napraw", "&Repair");
    public static string PkgUninstallButton => T("Odin&staluj", "Uni&nstall");
    public static string PkgManualButton => T("&Zainstaluj plik", "&Install the file");

    public static string PkgSpkFilter => T("Pakiet Synology (*.spk)|*.spk", "Synology package (*.spk)|*.spk");
    public static string PkgSpkTitle => T("Wybierz plik pakietu SPK", "Select an SPK package file");
    public static string PkgSpkInvalid => T("Wybierz plik pakietu z rozszerzeniem .spk.", "Select a package file with the .spk extension.");

    // Issues
    public static string PkgIssue(PackageCenterException ex) => ex.Issue switch
    {
        PackageIssue.ExtraOperationsRequired => T("DSM wymaga dodatkowych operacji na innych pakietach. Dokończ instalację w Centrum pakietów DSM.",
            "DSM requires additional operations on other packages. Complete the installation in DSM Package Center."),
        PackageIssue.DependencyMissing => T($"Wymaganego pakietu {ex.Subject} nie ma w katalogu.", $"The required package {ex.Subject} is not in the catalog."),
        PackageIssue.DependencyRequiresDsm => T($"Wymagany pakiet {ex.Subject} pyta o licencję lub ma kreator konfiguracji. Zainstaluj go w Centrum pakietów DSM.",
            $"The required package {ex.Subject} asks for a licence or has a configuration wizard. Install it in DSM Package Center."),
        PackageIssue.EulaRequired => T($"Pakiet {ex.Subject} ma umowę licencyjną do zaakceptowania. Zainstaluj go w Centrum pakietów DSM.",
            $"The package {ex.Subject} has a licence agreement to accept. Install it in DSM Package Center."),
        PackageIssue.DownloadFailed => T("DSM nie mógł pobrać pakietu.", "DSM could not download the package."),
        PackageIssue.InstallTimeout => T("Instalacja przekroczyła limit czasu.", "The installation timed out."),
        PackageIssue.InvalidSpk => T("Wybierz prawidłowy plik pakietu SPK.", "Select a valid SPK package file."),
        PackageIssue.RequiresDsmWizard => T($"Pakiet {ex.Subject} wymaga licencji lub kreatora konfiguracji DSM. Zainstaluj go w Centrum pakietów DSM.",
            $"The package {ex.Subject} requires a DSM licence or configuration wizard. Install it in DSM Package Center."),
        PackageIssue.WizardUnreadable => T("Nie udało się odczytać pytań o odinstalowanie tego pakietu. Odinstaluj go w Centrum pakietów DSM.",
            "The uninstall questions of this package could not be read. Uninstall it in DSM Package Center."),
        PackageIssue.WizardCustomRender => T("Pytania o odinstalowanie tego pakietu wyświetla tylko DSM. Odinstaluj go w Centrum pakietów DSM.",
            "Only DSM can show the uninstall questions of this package. Uninstall it in DSM Package Center."),
        PackageIssue.WizardUnsupported => T(
            ex.Subject is null
                ? "Pytania o odinstalowanie zawierają nieobsługiwany element, więc odinstalowanie zablokowano. Odinstaluj pakiet w Centrum pakietów DSM."
                : $"Pytania o odinstalowanie zawierają nieobsługiwany element „{ex.Subject}”, więc odinstalowanie zablokowano. Odinstaluj pakiet w Centrum pakietów DSM.",
            ex.Subject is null
                ? "The uninstall questions contain an unsupported element, so the uninstall is blocked. Uninstall the package in DSM Package Center."
                : $"The uninstall questions contain an unsupported element \"{ex.Subject}\", so the uninstall is blocked. Uninstall the package in DSM Package Center."),
        PackageIssue.WizardInconsistent => T(
            ex.Subject is null
                ? "Pytania o odinstalowanie są sprzeczne. Nic nie wysłano. Odinstaluj pakiet w Centrum pakietów DSM."
                : $"Pytania o odinstalowanie są sprzeczne: klucz „{ex.Subject}”. Nic nie wysłano. Odinstaluj pakiet w Centrum pakietów DSM.",
            ex.Subject is null
                ? "The uninstall questions contradict each other. Nothing was sent. Uninstall the package in DSM Package Center."
                : $"The uninstall questions contradict each other: key \"{ex.Subject}\". Nothing was sent. Uninstall the package in DSM Package Center."),
        PackageIssue.WizardIncomplete => T(
            ex.Subject is null
                ? "Nie wszystkie pytania o odinstalowanie mają odpowiedź. Nic nie wysłano."
                : $"Pytanie „{ex.Subject}” nie ma odpowiedzi. Nic nie wysłano.",
            ex.Subject is null
                ? "Not every uninstall question has an answer. Nothing was sent."
                : $"The question \"{ex.Subject}\" has no answer. Nothing was sent."),
        PackageIssue.InvalidSource => T("Wpisz poprawną nazwę i adres HTTPS źródła.", "Enter a valid name and HTTPS address for the source."),

        // Installation plans bound to exact identities.
        PackageIssue.QueueUnreadable => T(
            ex.Subject is null
                ? "Nie udało się odczytać planu instalacji z DSM. Niczego nie zainstalowano. Zainstaluj pakiet w Centrum pakietów DSM."
                : $"Nie udało się odczytać planu instalacji z DSM: pole „{ex.Subject}”. Niczego nie zainstalowano. Zainstaluj pakiet w Centrum pakietów DSM.",
            ex.Subject is null
                ? "Could not read DSM's installation plan. Nothing was installed. Install the package in DSM Package Center."
                : $"Could not read DSM's installation plan: field \"{ex.Subject}\". Nothing was installed. Install the package in DSM Package Center."),
        PackageIssue.QueueUnsupportedOperation => T(
            $"Plan DSM zawiera operację „{ex.Found}” dla pakietu {ex.Subject}; obsługiwana jest tylko instalacja. Niczego nie zmieniono. Dokończ w Centrum pakietów DSM.",
            $"DSM's plan contains the operation \"{ex.Found}\" for {ex.Subject}; only installation is supported. Nothing was changed. Finish in DSM Package Center."),
        PackageIssue.QueueMismatch => ex.Found is not null
            ? T($"DSM zaplanował pakiet {ex.Subject} w wersji {ex.Found}, a zatwierdzono {ex.Planned}. Niczego nie zmieniono. Odśwież listę i spróbuj ponownie.",
                $"DSM planned {ex.Subject} in version {ex.Found}, but {ex.Planned} was approved. Nothing was changed. Refresh the list and try again.")
            : T($"DSM zaplanował pakiet {ex.Subject} z innego kanału niż zatwierdzony ({PkgChannel(ex.PlannedBeta == true)}). Niczego nie zmieniono. Odśwież listę i spróbuj ponownie.",
                $"DSM planned {ex.Subject} from another channel than the approved one ({PkgChannel(ex.PlannedBeta == true)}). Nothing was changed. Refresh the list and try again."),
        PackageIssue.DependencyCycle => T(
            $"Pakiet {ex.Subject} występuje w planie DSM więcej niż raz. Niczego nie zainstalowano. Zainstaluj pakiet w Centrum pakietów DSM.",
            $"{ex.Subject} appears more than once in DSM's plan. Nothing was installed. Install the package in DSM Package Center."),
        PackageIssue.DependencyAmbiguous => T(
            $"Pakietowi {ex.Subject} odpowiada kilka wpisów katalogu, a DSM nie wskazał jednego. Niczego nie zainstalowano. Zainstaluj pakiet w Centrum pakietów DSM.",
            $"Several catalog entries match the required package {ex.Subject}, and DSM named none. Nothing was installed. Install the package in DSM Package Center."),
        PackageIssue.DependencyVersionMissing => ex.Planned is not null
            ? T($"Katalog nie zawiera pakietu {ex.Subject} w wersji {ex.Planned}{(ex.PlannedBeta is { } b ? " (" + PkgChannel(b) + ")" : string.Empty)}, której wymaga DSM. Niczego nie zainstalowano. Odśwież katalog.",
                $"The catalog does not offer version {ex.Planned}{(ex.PlannedBeta is { } b2 ? " (" + PkgChannel(b2) + ")" : string.Empty)} of {ex.Subject}, which DSM requires. Nothing was installed. Refresh the catalog.")
            : T($"Katalog nie zawiera pakietu {ex.Subject} z kanału, którego wymaga DSM ({PkgChannel(ex.PlannedBeta == true)}). Niczego nie zainstalowano. Odśwież katalog.",
                $"The catalog does not offer {ex.Subject} from the channel DSM requires ({PkgChannel(ex.PlannedBeta == true)}). Nothing was installed. Refresh the catalog."),
        PackageIssue.DependencyInstalled => T(
            $"Plan DSM obejmuje zainstalowany już pakiet {ex.Subject} (wersja zainstalowana: {ex.Found ?? "nieznana"}, wersja w planie: {ex.Planned}). Niczego nie zainstalowano. Najpierw zaktualizuj lub napraw pakiet {ex.Subject}.",
            $"DSM's plan includes {ex.Subject}, which is already installed (installed version: {ex.Found ?? "unknown"}, version in the plan: {ex.Planned}). Nothing was installed. Update or repair {ex.Subject} first."),
        PackageIssue.Downgrade => T(
            $"Wersja {ex.Planned} pakietu {ex.Subject} nie jest nowsza od zainstalowanej {ex.Found}. Niczego nie zmieniono. Odśwież listę pakietów.",
            $"Version {ex.Planned} of {ex.Subject} is not newer than the installed {ex.Found}. Nothing was changed. Refresh the package list."),
        PackageIssue.TargetStateChanged => T(
            $"Stan pakietu {ex.Subject} na NAS-ie zmienił się od wczytania listy{(ex.Found is null ? string.Empty : $"; zainstalowana wersja: {ex.Found}")}. Niczego nie zmieniono. Odśwież listę pakietów i spróbuj ponownie.",
            $"The state of {ex.Subject} on the NAS changed since the list was loaded{(ex.Found is null ? string.Empty : $"; installed version: {ex.Found}")}. Nothing was changed. Refresh the package list and try again."),
        PackageIssue.SourceChanged => T(
            $"Katalog nie oferuje już pakietu {ex.Subject} {ex.Planned} w zatwierdzonej postaci. Niczego nie zainstalowano. Odśwież katalog i przejrzyj plan ponownie.",
            $"The catalog no longer offers {ex.Subject} {ex.Planned} as approved. Nothing was installed. Refresh the catalog and review the plan again."),
        PackageIssue.CatalogIncomplete => T(
            "Nie udało się odczytać jednego ze źródeł pakietów, więc zależności są nieznane. Niczego nie zainstalowano. Spróbuj ponownie później.",
            "A package source could not be read, so the dependencies are unknown. Nothing was installed. Try again later."),
        PackageIssue.DownloadMismatch => T(
            $"DSM przygotował dla pakietu {ex.Subject} plik inny niż zatwierdzona wersja {ex.Planned} (DSM podał: {ex.Found ?? "brak wersji"}). Niczego nie zainstalowano; plik pozostawiono. Zakończ inną operację na tym pakiecie w Centrum pakietów DSM i spróbuj ponownie.",
            $"DSM prepared a file for {ex.Subject} that is not the approved version {ex.Planned} (DSM reported: {ex.Found ?? "no version"}). Nothing was installed; the file was left untouched. Finish the other operation on this package in DSM Package Center, then try again."),
        PackageIssue.PackageBusy => T(
            $"Trwa już inna operacja na pakiecie {ex.Subject}. Poczekaj, aż się zakończy.",
            $"Another operation on {ex.Subject} is already running. Wait until it ends."),
        PackageIssue.DependenciesNeedReview => T(
            $"Pakiet {ex.Subject} wymaga dodatkowych pakietów. Niczego nie zmieniono. Zaktualizuj go osobno, aby zobaczyć pełny plan.",
            $"{ex.Subject} needs additional packages. Nothing was changed. Update it on its own to see the complete plan."),

        // Explicit package authenticity policy.
        PackageIssue.SignatureWaiverUnidentified => T(
            $"DSM nie podał wersji pakietu {ex.Subject}, więc kontroli podpisu nie można pominąć. Niczego nie zainstalowano. Zainstaluj plik z kontrolą podpisu.",
            $"DSM did not report the version of {ex.Subject}, so the signature check cannot be skipped. Nothing was installed. Install the file with the signature check."),
        _ => T("Pakiet ma niebezpieczne metadane i nie zostanie zainstalowany.", "The package has unsafe metadata and will not be installed."),
    };

    /// <summary>
    /// The failure of a manual SPK upload. After the NAS may have received the file (an answer lost or refused once data
    /// was sent) the text says so: the file may be on the NAS, nothing was repeated or installed, and the user should check DSM. Every other
    /// failure is described as by <see cref="PkgError"/>.
    /// </summary>
    public static string PkgUploadError(Exception ex) => ex is DsmException { OutcomeUnknown: true } dsm
        ? T("Plik mógł zostać przesłany na NAS, ale NAS tego nie potwierdził: ", "The file may have been uploaded to the NAS, but the NAS did not confirm it: ")
            + PkgUploadUnconfirmedReason(dsm) + " "
            + T("Wysyłania nie powtórzono i niczego nie zainstalowano. Sprawdź Centrum pakietów w DSM, zanim spróbujesz ponownie.",
                "The upload was not repeated and nothing was installed. Check Package Center in DSM before you try again.")
        : PkgError(ex);

    private static string PkgUploadUnconfirmedReason(DsmException ex) => ex switch
    {
        { Kind: DsmErrorKind.RedirectRefused, Detail: { Length: > 0 } target } =>
            T($"serwer odpowiedział przekierowaniem do {target}, a przekierowania nie są wykonywane.", $"the server answered with a redirect to {target}, and redirects are not followed."),
        { Kind: DsmErrorKind.RedirectRefused } =>
            T("serwer odpowiedział przekierowaniem, a przekierowania nie są wykonywane.", "the server answered with a redirect, and redirects are not followed."),
        { Kind: DsmErrorKind.Cancelled } => T("wysyłanie anulowano po przesłaniu pliku.", "the upload was cancelled after the file was sent."),
        { IsTimeout: true } => T("NAS nie odpowiedział w wyznaczonym czasie.", "the NAS did not answer in time."),
        { Kind: DsmErrorKind.Network } => T("połączenie zostało przerwane, zanim nadeszła odpowiedź.", "the connection was lost before the answer arrived."),
        _ => T("odpowiedź NAS-a nie dotarła albo była nieczytelna.", "the NAS answer was lost or unreadable."),
    };

    public static string PkgError(Exception ex) => ex switch
    {
        PackageCenterException pkg => PkgIssue(pkg),
        PackagePlanException plan => PkgPlanStopped(plan),
        DsmException { Kind: DsmErrorKind.InvalidResponse } => T("NAS zwrócił nieoczekiwaną odpowiedź.", "The NAS returned an unexpected response."),
        _ => FileStationForm.ErrorText(ex),
    };

    // Details
    public static string PkgDetailsTitle(string name) => T($"Szczegóły pakietu {name}", $"Details of {name}");
    public static string PkgDetailsLabel => T("&Informacje o pakiecie:", "Package &information:");
    public static string PkgFieldName => T("Nazwa", "Name");
    public static string PkgFieldId => T("Identyfikator", "Identifier");
    public static string PkgFieldInstalledVersion => T("Zainstalowana wersja", "Installed version");
    public static string PkgFieldStatus => T("Stan", "Status");
    public static string PkgFieldPublisher => T("Wydawca", "Publisher");
    public static string PkgFieldVolume => T("Wolumen instalacji", "Installed volume");
    public static string PkgFieldUpdatedOn => T("Zaktualizowano", "Updated on");
    public static string PkgFieldBeta => T("Wersja beta", "Beta version");
    public static string PkgFieldInstallType => T("Typ instalacji", "Installation type");
    public static string PkgFieldSummary => T("Opis", "Description");
    public static string PkgFieldWeb => T("Interfejs WWW", "Web interface");
    public static string PkgFieldStartStop => T("Uruchamianie i zatrzymywanie", "Start and stop");
    public static string PkgFieldDirectUninstall => T("Bezpośrednie odinstalowanie", "Direct uninstall");
    public static string PkgFieldUninstallAsks => T("Odinstalowanie", "Uninstall");
    public static string PkgUninstallAsksText => T("Przed odinstalowaniem pakiet pyta, co zrobić z jego danymi.", "Before uninstalling, the package asks what to do with its data.");
    public static string PkgFieldCatalogVersion => T("Wersja w katalogu", "Catalog version");
    public static string PkgFieldSource => T("Źródło", "Source");
    public static string PkgFieldCategories => T("Kategorie", "Categories");
    public static string PkgFieldSize => T("Rozmiar", "Size");
    public static string PkgFieldChangelog => T("Co nowego", "What's new");
    public static string PkgUnsupportedExplanation => T("Ta wersja DSM nie obsługuje już tego pakietu. Odinstaluj go albo poszukaj wersji dla Twojego DSM.",
        "This DSM version no longer supports this package. Uninstall it or look for a version for your DSM.");
    public static string PkgYes => T("Tak", "Yes");
    public static string PkgNo => T("Nie", "No");
    public static string PkgNotInCatalog => T("Pakietu nie ma we wczytanym katalogu.", "The package is not in the loaded catalog.");

    // Uninstall wizard
    public static string PkgWizardTitle(string name) => T($"Odinstaluj {name}", $"Uninstall {name}");
    public static string PkgWizardIntro => T(
        "Odpowiedz na pytania pakietu i wybierz Odinstaluj. Wstępnie zaznaczone są tylko odpowiedzi domyślne DSM. Enter i Esc anulują.",
        "Answer the package's questions and choose Uninstall. Only DSM's default answers are preselected. Enter and Esc cancel.");
    public static string PkgWizardNoDefaultNote => T(
        "DSM nie wskazał odpowiedzi domyślnej. Wybierz jedną.",
        "DSM named no default answer. Choose one.");
    public static string PkgWizardAmbiguousDefaultNote => T(
        "DSM oznaczył kilka odpowiedzi jako domyślne albo nieczytelnie. Wybierz jedną.",
        "DSM marked several answers as default, or unreadably. Choose one.");
    public static string PkgWizardStatusLabel => T("S&tan:", "S&tatus:");
    public static string PkgWizardStatusName => NameOf(PkgWizardStatusLabel);
    public static string PkgWizardStatusReady => T("Każde pytanie ma odpowiedź.", "Every question has an answer.");
    public static string PkgWizardStatusPending(int open) => T($"Pytania bez odpowiedzi: {open}.", $"Questions without an answer: {open}.");
    public static string PkgWizardStatusMissing(string questions) => T(
        $"Brak odpowiedzi: {questions}. Nic nie wysłano.",
        $"No answer for: {questions}. Nothing was sent.");
    public static string PkgWizardConfirmTitle(string name) => T($"Odinstalować {name}?", $"Uninstall {name}?");
    public static string PkgWizardConfirmMessage(string name) => T(
        $"Pakiet {name} zostanie odinstalowany z odpowiedziami z listy. Odpowiedzi mogą oznaczać trwałe usunięcie danych pakietu. Enter i Esc anulują.",
        $"{name} will be uninstalled with the answers on the list. The answers may mean permanently removing the package data. Enter and Esc cancel.");
    public static string PkgWizardConfirmListLabel => T("Wy&brane odpowiedzi:", "Selected &answers:");
    public static string PkgWizardConfirmListName => NameOf(PkgWizardConfirmListLabel);
    public static string PkgWizardSummaryChoice(string question, string? label) =>
        label is null ? T($"{question}: brak wyboru", $"{question}: nothing chosen") : T($"{question}: wybrano „{label}”", $"{question}: chose \"{label}\"");
    public static string PkgWizardSummaryCheck(string? question, string label, bool on) =>
        (question is null ? label : question + " – " + label) + (on ? T(": zaznaczone", ": checked") : T(": niezaznaczone", ": not checked"));
    public static string PkgWizardStepName(int index, int count, string? title) => title is null
        ? T($"Krok {index} z {count}", $"Step {index} of {count}")
        : T($"Krok {index} z {count}: {title}", $"Step {index} of {count}: {title}");
    public static string PkgWizardExplanationLabel => T("Informacja:", "Information:");
    public static string PkgWizardChoice => T("Wybór", "Choice");
    public static string PkgWizardChoiceGroupName(string prompt) => T($"Wybór: {prompt}", $"Choice: {prompt}");
    public static string PkgWizardUninstall => T("Odin&staluj", "Uni&nstall");
    public static string PkgWizardUninstallName => Plain(PkgWizardUninstall);
    public static string PkgWizardUndescribedOption(string key) => T($"Opcja bez opisu, klucz DSM: {key}", $"Option without a description, DSM key: {key}");
    public static string PkgWizardLoading => T("Wczytywanie pytań o odinstalowanie…", "Loading the uninstall questions…");

    // Sources
    public static string PkgSourcesTitle => T("Źródła pakietów", "Package sources");
    public static string PkgSourcesListLabel => T("&Skonfigurowane źródła:", "Configured &sources:");
    public static string PkgSourcesListName => NameOf(PkgSourcesListLabel);
    public static string PkgSourcesColName => T("Nazwa", "Name");
    public static string PkgSourcesColAddress => T("Adres HTTPS", "HTTPS address");
    public static string PkgSourceAdd => T("&Dodaj…", "&Add…");
    public static string PkgSourceAddName => NameOf(PkgSourceAdd);
    public static string PkgSourceEdit => T("&Edytuj…", "&Edit…");
    public static string PkgSourceEditName => NameOf(PkgSourceEdit);
    public static string PkgSourceRemove => T("&Usuń…", "&Remove…");
    public static string PkgSourceRemoveName => NameOf(PkgSourceRemove);
    public static string PkgSourceAddTitle => T("Dodaj źródło", "Add source");
    public static string PkgSourceEditTitle => T("Edytuj źródło", "Edit source");
    public static string PkgSourceNameLabel => T("&Nazwa:", "&Name:");
    public static string PkgSourceNameName => NameOf(PkgSourceNameLabel);
    public static string PkgSourceAddressLabel => T("&Adres HTTPS:", "&HTTPS address:");
    public static string PkgSourceAddressName => NameOf(PkgSourceAddressLabel);
    public static string PkgSourceNoteLabel => T("&Ostrzeżenie:", "&Warning:");
    public static string PkgSourceNoteName => NameOf(PkgSourceNoteLabel);
    public static string PkgSourceNote => T("Dodawaj tylko źródła, którym ufasz. Dodanie źródła nie instaluje pakietów.",
        "Add only sources you trust. Adding a source does not install packages.");
    public static string PkgSourceSave => T("&Zapisz", "&Save");
    public static string PkgSourceSaveName => Plain(PkgSourceSave);
    public static string PkgSourceRemoveConfirmTitle => T("Usunąć to źródło?", "Remove this source?");
    public static string PkgSourceRemoveConfirm(string name) => T(
        $"Źródło „{name}” zostanie usunięte z Centrum pakietów. Zainstalowane pakiety zostaną.",
        $"The source \"{name}\" will be removed from Package Center. Installed packages stay.");
    public static string PkgSourcesCount(int count) => T($"Źródła pakietów: {count}.", $"Package sources: {count}.");
    public static string PkgSourcesEmpty => T("Brak źródeł zewnętrznych. Dodaj źródło HTTPS, aby zobaczyć jego pakiety.", "No third-party sources. Add an HTTPS source to see its packages.");
    public static string PkgSourceAdded(string name) => T($"Dodano źródło {name}.", $"Source {name} added.");
    public static string PkgSourceUpdated(string name) => T($"Zaktualizowano źródło {name}.", $"Source {name} updated.");
    public static string PkgSourceRemoved(string name) => T($"Usunięto źródło {name}.", $"Source {name} removed.");
    public static string PkgSourceFailed(string reason) => T($"Nie udało się zmienić źródeł: {reason}", $"Could not change the sources: {reason}");
    public static string PkgSourcesLoading => T("Wczytywanie źródeł pakietów…", "Loading package sources…");
}
