using System.Globalization;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;

namespace DsmAccess.WinForms;

/// <summary>
/// Texts of session operations. Every outcome sentence says only what the program knows: a requested cancellation is never
/// called a confirmed one, a finished NAS task is not called a success of every item, and an unknown outcome says what to check.
/// </summary>
internal static partial class Strings
{
    private const int ListedItems = 10;

    // ---------------------------------------------------------------- names

    public static string OpKind(OperationKind kind) => kind switch
    {
        OperationKind.Download => T("Pobieranie", "Download"),
        OperationKind.Upload => T("Wysyłanie", "Upload"),
        OperationKind.Copy => T("Kopiowanie", "Copy"),
        OperationKind.Move => T("Przenoszenie", "Move"),
        OperationKind.Delete => T("Usuwanie", "Delete"),
        OperationKind.Compress => T("Kompresja", "Compression"),
        OperationKind.MoveFromComputer => T("Przenoszenie z komputera", "Move from this computer"),
        OperationKind.CopyToComputer => T("Kopiowanie na komputer", "Copy to this computer"),
        OperationKind.MoveToComputer => T("Przenoszenie na komputer", "Move to this computer"),
        _ => T("Rozpakowywanie", "Extraction"),
    };

    public static string OpState(OperationSnapshot s) => s.Checking ? T("Sprawdzanie stanu", "Checking") : s.State switch
    {
        OperationState.Queued => T("W kolejce", "Queued"),
        OperationState.Running => T("Trwa", "Running"),
        OperationState.CancelRequested => T("Wysłano żądanie anulowania", "Cancellation requested"),
        OperationState.Succeeded => T("Zakończono", "Completed"),
        OperationState.PartiallySucceeded => T("Zakończono częściowo", "Partially completed"),
        OperationState.Failed when OperationsUi.KeptAllExisting(s) => T("Pominięto", "Skipped"),
        OperationState.Failed => T("Niepowodzenie", "Failed"),
        OperationState.CancelledConfirmed => T("Anulowano", "Cancelled"),
        _ => T("Wynik nieznany", "Outcome unknown"),
    };

    public static string OpItemOutcome(OperationItemOutcome outcome) => outcome switch
    {
        OperationItemOutcome.Succeeded => T("potwierdzono", "confirmed"),
        OperationItemOutcome.Failed => T("niepowodzenie", "failed"),
        OperationItemOutcome.Interrupted => T("przerwano w trakcie przesyłania", "interrupted during the transfer"),
        OperationItemOutcome.NotAttempted => T("nie podjęto", "not attempted"),
        OperationItemOutcome.Skipped => T("pominięto", "skipped"),
        _ => T("wynik nieznany", "outcome unknown"),
    };

    /// <summary>"Kopiowanie do /dest" – the operation and its frozen target in a few words.</summary>
    public static string OpPhrase(OperationTarget t)
    {
        var first = t.Sources.Count > 0 ? t.Sources[0] : string.Empty;
        var more = t.Sources.Count > 1 ? T($" (i jeszcze {t.Sources.Count - 1})", $" (and {t.Sources.Count - 1} more)") : string.Empty;
        return t.Kind switch
        {
            OperationKind.Download => T($"Pobieranie {first}{more} do {t.Destination}", $"Download of {first}{more} to {t.Destination}"),
            OperationKind.Upload => T($"Wysyłanie {first}{more} do {t.Destination}", $"Upload of {first}{more} to {t.Destination}"),
            OperationKind.Copy => T($"Kopiowanie {first}{more} do {t.Destination}", $"Copy of {first}{more} to {t.Destination}"),
            OperationKind.Move => T($"Przenoszenie {first}{more} do {t.Destination}", $"Move of {first}{more} to {t.Destination}"),
            OperationKind.Delete => T($"Usuwanie {first}{more}", $"Deletion of {first}{more}"),
            OperationKind.Compress => T($"Kompresja {first}{more} do {t.Destination}", $"Compression of {first}{more} into {t.Destination}"),
            OperationKind.MoveFromComputer => T($"Przenoszenie {first}{more} do {t.Destination}", $"Move of {first}{more} to {t.Destination}"),
            OperationKind.CopyToComputer => T($"Kopiowanie {first}{more} na komputer (wklejanie w Windows)",
                $"Copy of {first}{more} to this computer (paste in Windows)"),
            OperationKind.MoveToComputer => T($"Przenoszenie {first}{more} na komputer (wklejanie w Windows)",
                $"Move of {first}{more} to this computer (paste in Windows)"),
            _ => T($"Rozpakowywanie {first} do {t.Destination}", $"Extraction of {first} to {t.Destination}"),
        };
    }

    /// <summary>
    /// The "Target" column of the operation list: what and where to, without the kind of operation, which the first column of the row
    /// already says ("/docs/a.txt do /backup").
    /// </summary>
    public static string OpTargetCell(OperationTarget t)
    {
        var first = t.Sources.Count > 0 ? t.Sources[0] : string.Empty;
        var more = t.Sources.Count > 1 ? T($" (i jeszcze {t.Sources.Count - 1})", $" (and {t.Sources.Count - 1} more)") : string.Empty;
        return t.Kind == OperationKind.Delete || string.IsNullOrEmpty(t.Destination)
            ? first + more
            : T($"{first}{more} do {t.Destination}", $"{first}{more} to {t.Destination}");
    }

    public static string OpTitle(OperationSnapshot s) => OpKind(s.Target.Kind) + " – " + OpState(s);

    /// <summary>
    /// The first column of the operation list, the only one a screen reader reads on the arrows: kind, item and state
    /// ("Pobieranie notatki.txt: Trwa"). No percentage: a name changing every second would be announced again and again.
    /// </summary>
    public static string OpListItem(OperationSnapshot s)
    {
        var sources = s.Target.Sources;
        var name = sources.Count > 0 ? ShortName(sources[0]) : string.Empty;
        var more = sources.Count > 1 ? T($" (i jeszcze {sources.Count - 1})", $" (and {sources.Count - 1} more)") : string.Empty;
        return $"{OpKind(s.Target.Kind)} {name}{more}: {OpState(s)}";
    }

    private static string ShortName(string path)
    {
        var trimmed = path.TrimEnd('/', '\\');
        var slash = trimmed.LastIndexOfAny(['/', '\\']);
        return slash >= 0 && slash < trimmed.Length - 1 ? trimmed[(slash + 1)..] : trimmed;
    }

    // ---------------------------------------------------------------- progress

    /// <summary>The last measured progress, or what the operation is waiting for.</summary>
    public static string OpProgress(OperationSnapshot s)
    {
        if (s.Checking)
        {
            return T("Sprawdzanie stanu zadania…", "Checking the task status…");
        }

        switch (s.State)
        {
            case OperationState.Queued:
                return T("Oczekiwanie na rozpoczęcie…", "Waiting to start…");
            case OperationState.CancelRequested:
                return !s.Target.IsTransfer
                    ? T("Wysłano żądanie anulowania. Oczekiwanie na potwierdzenie NAS-a…", "Cancellation requested. Waiting for the NAS to confirm…")
                    : T("Wysłano żądanie anulowania. Zatrzymywanie transferu…", "Cancellation requested. Stopping the transfer…");
        }

        return MeasuredProgress(s.Progress) ?? T("Trwa. NAS nie podaje postępu.", "Running. The NAS reports no progress.");
    }

    private static string? MeasuredProgress(OperationProgress? p)
    {
        if (p is null)
        {
            return null;
        }

        var parts = new List<string>();
        if (p.Fraction is { } fraction)
        {
            parts.Add(T($"Postęp: {Percent(fraction)}", $"Progress: {Percent(fraction)}"));
        }

        if (p.ProcessedBytes is { } bytes)
        {
            parts.Add(p.TotalBytes is { } total and > 0
                ? T($"{FormatSize(bytes)} z {FormatSize(total)}", $"{FormatSize(bytes)} of {FormatSize(total)}")
                : T($"przesłano {FormatSize(bytes)}", $"{FormatSize(bytes)} transferred"));
        }

        if (p.ProcessedItems is { } items)
        {
            parts.Add(p.TotalItems is { } count and > 0
                ? T($"elementy: {items} z {count}", $"items: {items} of {count}")
                : T($"elementy: {items}", $"items: {items}"));
        }

        if (!string.IsNullOrEmpty(p.CurrentItem))
        {
            parts.Add(T($"bieżący element: {p.CurrentItem}", $"current item: {p.CurrentItem}"));
        }

        return parts.Count == 0 ? null : string.Join(", ", parts) + ".";
    }

    private static string Percent(double fraction) => string.Create(CultureInfo.CurrentCulture, $"{Math.Round(fraction * 100):0}%");

    // ---------------------------------------------------------------- outcome

    /// <summary>The final, truthful sentence of an ended operation (or its progress while active).</summary>
    public static string OpOutcome(OperationSnapshot s)
    {
        if (s.IsActive)
        {
            return OpPhrase(s.Target) + ": " + OpProgress(s);
        }

        var text = s.Target.Kind switch
        {
            OperationKind.Download => DownloadOutcome(s),
            OperationKind.Upload => UploadOutcome(s),
            OperationKind.MoveFromComputer => UploadOutcome(s) + RemovalText(s),
            OperationKind.CopyToComputer or OperationKind.MoveToComputer => ExportOutcome(s) + RemovalText(s),
            _ => TaskOutcome(s),
        };
        if (s.State == OperationState.Succeeded && s.CancelWasRequested)
        {
            text = T("Anulowanie nie zdążyło przed końcem operacji. ", "The cancellation came after the operation had ended. ") + text;
        }

        return text;
    }

    private static string Why(Exception? error) => error is null ? string.Empty : " " + FileStationForm.ErrorText(error);

    /// <summary>
    /// The request was answered with a refused redirect: the NAS or a proxy did answer, just not with a confirmation, so an
    /// unknown outcome must not be described as "the NAS did not answer".
    /// </summary>
    private static bool Redirected(Exception? error) => error is DsmException { Kind: DsmErrorKind.RedirectRefused };

    private static string DownloadOutcome(OperationSnapshot s)
    {
        var file = s.Target.Destination;
        var name = ShortName(file ?? string.Empty); // the success names the file only: the user has just chosen the folder, and the details keep the full path
        var unchanged = T($" Pliku lokalnego {file} nie zmieniono.", $" The local file {file} was not changed.");
        return s.State switch
        {
            OperationState.Succeeded => s.Progress?.ProcessedBytes is { } bytes
                ? T($"Pobrano {name} ({FormatSize(bytes)}).", $"Downloaded {name} ({FormatSize(bytes)}).")
                : T($"Pobrano {name}.", $"Downloaded {name}."),
            OperationState.CancelledConfirmed when s.Reason == OperationReason.SessionEnded =>
                T("Pobieranie zatrzymano, bo sesja się zakończyła.", "The download was stopped because the session ended.") + unchanged,
            OperationState.CancelledConfirmed => T("Pobieranie anulowane.", "Download cancelled.") + unchanged,
            OperationState.Failed => T("Pobieranie nie powiodło się.", "The download failed.") + Why(s.Error) + unchanged,
            _ => Unknown(s),
        };
    }

    private static string UploadOutcome(OperationSnapshot s)
    {
        var target = s.Target.Destination;
        var total = s.Items.Count;
        var confirmed = s.CountItems(OperationItemOutcome.Succeeded);
        var skipped = s.CountItems(OperationItemOutcome.Skipped);
        var interrupted = s.Items.FirstOrDefault(i => i.Outcome == OperationItemOutcome.Interrupted);
        var interruptedText = interrupted is null ? string.Empty
            : T($" Wysyłanie pliku {interrupted.Name} przerwano; NAS nie ma go w całości.",
                $" Sending {interrupted.Name} was interrupted; the NAS does not have all of it.");
        switch (s.State)
        {
            case OperationState.Succeeded:
                return T($"Wysłano do {target}; NAS potwierdził wszystkie elementy: {confirmed}.",
                    $"Uploaded to {target}; the NAS confirmed every item: {confirmed}.");
            case OperationState.PartiallySucceeded:
                return T($"Wysyłanie zakończone częściowo: NAS potwierdził {confirmed} z {total} elementów w {target}.",
                        $"Upload partially completed: the NAS confirmed {confirmed} of {total} items in {target}.")
                    + SkippedText(s) + NotDone(s) + Why(s.Error) + interruptedText;
            case OperationState.Failed when s.Reason != OperationReason.NotStarted && total > 0 && skipped == total:
                return T($"Nic nie wysłano do {target}: pominięto wszystkie wybrane elementy.", $"Nothing was uploaded to {target}: every selected item was skipped.")
                    + SkippedText(s);
            case OperationState.Failed when s.Reason == OperationReason.NotStarted || total == 0:
                return T($"Nie rozpoczęto wysyłania do {target}. Nic nie wysłano.", $"The upload to {target} did not start. Nothing was sent.") + Why(s.Error);
            case OperationState.Failed:
                return T($"Wysyłanie do {target} nie powiodło się. NAS nie potwierdził żadnego elementu.",
                    $"The upload to {target} failed. The NAS confirmed no item.") + Why(s.Error) + interruptedText + SkippedText(s);
            case OperationState.CancelledConfirmed when !s.Sent:
                return T("Wysyłanie anulowane, zanim cokolwiek wysłano.", "Upload cancelled before anything was sent.");
            case OperationState.CancelledConfirmed:
                var why = s.Reason == OperationReason.SessionEnded
                    ? T("Wysyłanie zatrzymano, bo sesja się zakończyła.", "The upload was stopped because the session ended.")
                    : T("Wysyłanie anulowane.", "Upload cancelled.");
                return why + T($" Wcześniej NAS potwierdził {confirmed} z {total} elementów; pozostają w {target}.",
                    $" Before that the NAS confirmed {confirmed} of {total} items; they remain in {target}.") + interruptedText + SkippedText(s);
            default:
                var unknown = s.Items.FirstOrDefault(i => i.Outcome == OperationItemOutcome.Unknown);
                return unknown is null
                    ? Unknown(s)
                    : (Redirected(unknown.Error ?? s.Error)
                        // A redirect may come before the whole file was read, so this text never says the file was sent completely.
                        ? T($"Wynik wysyłania jest nieznany: na wysłanie pliku {unknown.Name} NAS odpowiedział przekierowaniem zamiast potwierdzenia.",
                            $"The upload outcome is unknown: the NAS answered the upload of {unknown.Name} with a redirect instead of a confirmation.")
                        : T($"Wynik wysyłania jest nieznany: plik {unknown.Name} wysłano w całości, ale NAS nie odpowiedział.",
                            $"The upload outcome is unknown: the file {unknown.Name} was sent completely, but the NAS did not answer."))
                        + Why(unknown.Error ?? s.Error)
                        + T($" Wysyłania nie powtórzono. NAS potwierdził {confirmed} z {total} elementów. Sprawdź folder {target}.",
                            $" The upload was not repeated. The NAS confirmed {confirmed} of {total} items. Check the folder {target}.")
                        + SkippedText(s);
        }
    }

    /// <summary>
    /// A paste in Windows. The program knows what it handed over (every byte of a file, checked against its size on the NAS), not
    /// what Windows wrote, so the texts say "handed over".
    /// </summary>
    private static string ExportOutcome(OperationSnapshot s)
    {
        var files = s.Items.Count(i => i.Outcome != OperationItemOutcome.Skipped);
        var handed = s.CountItems(OperationItemOutcome.Succeeded);
        var bytes = s.Progress?.ProcessedBytes is { } b ? " (" + FormatSize(b) + ")" : string.Empty;
        var before = T($" Wcześniej przekazano {handed} z {files} plików.", $" Before that {handed} of {files} files were handed over.");
        return s.State switch
        {
            OperationState.Succeeded => T($"Wklejono w Windows: przekazano wszystkie pliki ({handed}){bytes}.",
                $"Pasted in Windows: every file was handed over ({handed}){bytes}."),
            OperationState.PartiallySucceeded => T($"Wklejono w Windows częściowo: przekazano {handed} z {files} plików{bytes}.",
                $"Partly pasted in Windows: {handed} of {files} files were handed over{bytes}.") + NotHandedOver(s) + SkippedText(s),
            OperationState.Failed when s.Items.All(i => i.Outcome is OperationItemOutcome.NotAttempted or OperationItemOutcome.Skipped) =>
                T("Windows nie pobrał żadnego pliku: wklejanie anulowano tam albo pominięto pliki.",
                    "Windows took no file: the paste was cancelled there or the files were skipped.") + SkippedText(s),
            OperationState.Failed => T("Wklejanie w Windows nie powiodło się.", "The paste in Windows failed.") + Why(s.Error) + NotHandedOver(s) + SkippedText(s),
            OperationState.CancelledConfirmed when s.Reason == OperationReason.SessionEnded =>
                T("Wklejanie w Windows przerwano, bo sesja się zakończyła.", "The paste in Windows was stopped because the session ended.") + before,
            OperationState.CancelledConfirmed => T("Wklejanie w Windows anulowano.", "The paste in Windows was cancelled.") + before,
            _ => Unknown(s),
        };
    }

    /// <summary>Files Windows did not receive completely: not asked for, interrupted, or failed with the reason.</summary>
    private static string NotHandedOver(OperationSnapshot s)
    {
        var missing = s.Items.Where(i => i.Outcome is not (OperationItemOutcome.Succeeded or OperationItemOutcome.Skipped)).ToList();
        if (missing.Count == 0)
        {
            return string.Empty;
        }

        var listed = string.Join("; ", missing.Take(ListedItems).Select(i => i.Name + " – " + (i.Error is null ? OpItemOutcome(i.Outcome) : FileStationForm.ErrorText(i.Error))));
        var rest = missing.Count > ListedItems ? T($"; i jeszcze {missing.Count - ListedItems}", $"; and {missing.Count - ListedItems} more") : string.Empty;
        return T($" Nie przekazano ({missing.Count}): {listed}{rest}.", $" Not handed over ({missing.Count}): {listed}{rest}.");
    }

    /// <summary>What a move did with the originals: deleted, kept (each with its reason) or unknown.</summary>
    private static string RemovalText(OperationSnapshot s)
    {
        if (s.Removal is not { } removal)
        {
            return string.Empty;
        }

        var local = s.Target.Kind == OperationKind.MoveFromComputer;
        var kept = removal.Kept;
        var listed = string.Join("; ", kept.Take(ListedItems).Select(i => i.Name + " – " + (i.Error is null ? OpItemOutcome(i.Outcome) : FileStationForm.ErrorText(i.Error))));
        var rest = kept.Count > ListedItems ? T($"; i jeszcze {kept.Count - ListedItems}", $"; and {kept.Count - ListedItems} more") : string.Empty;
        var keptText = kept.Count == 0 ? "." : T($". Zachowano ({kept.Count}): {listed}{rest}.", $". Kept ({kept.Count}): {listed}{rest}.");
        return removal.Outcome switch
        {
            RemovalOutcome.Removed or RemovalOutcome.PartlyRemoved => (local
                ? T($" Usunięto oryginały z tego komputera: {removal.Removed}", $" Originals deleted from this computer: {removal.Removed}")
                : T($" Usunięto oryginały z NAS-a: {removal.Removed}", $" Originals deleted from the NAS: {removal.Removed}")) + keptText,
            RemovalOutcome.Unknown => T(" Usuwanie oryginałów z NAS-a ma nieznany wynik; sprawdź folder na NAS-ie.",
                " The deletion of the originals from the NAS has an unknown outcome; check the folder on the NAS.") + Why(removal.Error),
            _ => (local
                ? T(" Oryginałów na tym komputerze nie usunięto", " The originals on this computer were not deleted")
                : T(" Oryginałów na NAS-ie nie usunięto", " The originals on the NAS were not deleted")) + keptText + (kept.Count == 0 ? Why(removal.Error) : string.Empty),
        };
    }

    /// <summary>The items not sent because of their local source, each with its reason.</summary>
    private static string SkippedText(OperationSnapshot s)
    {
        var skipped = s.Items.Where(i => i.Outcome == OperationItemOutcome.Skipped).ToList();
        if (skipped.Count == 0)
        {
            return string.Empty;
        }

        var listed = string.Join("; ", skipped.Take(ListedItems).Select(i => i.Error is null ? i.Name : i.Name + " – " + FileStationForm.ErrorText(i.Error)));
        var rest = skipped.Count > ListedItems ? T($"; i jeszcze {skipped.Count - ListedItems}", $"; and {skipped.Count - ListedItems} more") : string.Empty;
        return T($" Pominięto ({skipped.Count}): {listed}{rest}.", $" Skipped ({skipped.Count}): {listed}{rest}.");
    }

    // ---------------------------------------------------------------- upload sources

    public static string UploadSkipReasonText(UploadSkipReason reason) => reason switch
    {
        UploadSkipReason.Link => T("dowiązanie lub punkt połączenia; nie jest wysyłane",
            "a link or junction; it is not uploaded"),
        UploadSkipReason.Missing => T("nie istnieje", "does not exist"),
        UploadSkipReason.Disappeared => T("zniknął w trakcie przygotowania lub wysyłania", "disappeared while being prepared or sent"),
        UploadSkipReason.AccessDenied => T("brak dostępu", "access denied"),
        UploadSkipReason.InUse => T("plik otwarty do zapisu w innym programie",
            "the file is open for writing in another program"),
        UploadSkipReason.OutsideSelection => T("wskazuje poza wybrany folder; folder zastąpiono dowiązaniem",
            "points outside the selected folder; a folder was replaced by a link"),
        UploadSkipReason.NotAFile => T("nie jest już zwykłym plikiem", "is no longer a regular file"),
        UploadSkipReason.KeptExisting => T("zachowano istniejący plik o tej nazwie",
            "the existing file of that name was kept"),
        _ => T("nie można odczytać", "cannot be read"),
    };

    /// <summary>A plan refused as a whole: why, and that nothing was sent (no part of the selection is uploaded on its own).</summary>
    public static string UploadPlanTooLarge(UploadPlanTooLargeException ex) => ex.Kind switch
    {
        UploadPlanLimit.TotalBytes => T("Łączny rozmiar wybranych plików przekracza obsługiwany zakres. Nic nie wysłano.",
            "The total size of the selected files is beyond the supported range. Nothing was sent."),
        UploadPlanLimit.Depth => T($"Folder {ex.Path} jest zagnieżdżony głębiej niż {ex.Limit} poziomów. Nic nie wysłano; wyślij głębszą część osobno.",
            $"The folder {ex.Path} is nested deeper than {ex.Limit} levels. Nothing was sent; upload the deeper part separately."),
        _ => T($"Wybrano za dużo elementów naraz (limit: {ex.Limit}). Nic nie wysłano; wyślij mniejsze części.",
            $"Too many items were selected at once (limit: {ex.Limit}). Nothing was sent; upload smaller parts."),
    };

    private static string NotDone(OperationSnapshot s)
    {
        var missing = s.Items.Where(i => i.Outcome is not (OperationItemOutcome.Succeeded or OperationItemOutcome.Skipped)).Select(i => i.Name).ToList();
        if (missing.Count == 0)
        {
            return string.Empty;
        }

        var listed = string.Join(", ", missing.Take(ListedItems));
        var rest = missing.Count > ListedItems ? T($" i jeszcze {missing.Count - ListedItems}", $" and {missing.Count - ListedItems} more") : string.Empty;
        return T($" Niepotwierdzone: {listed}{rest}.", $" Not confirmed: {listed}{rest}.");
    }

    private static string TaskOutcome(OperationSnapshot s)
    {
        var phrase = OpPhrase(s.Target);
        var total = s.Items.Count;
        var confirmed = s.CountItems(OperationItemOutcome.Succeeded);
        return s.State switch
        {
            OperationState.Succeeded when s.ItemsReported =>
                T($"{phrase}: NAS potwierdził wszystkie elementy ({confirmed}).", $"{phrase}: the NAS confirmed every item ({confirmed})."),
            OperationState.Succeeded => T($"{phrase}: NAS zgłosił zakończenie bez błędu, bez wyników poszczególnych elementów.",
                $"{phrase}: the NAS reported the task finished without an error, without results of individual items."),
            OperationState.PartiallySucceeded => T($"{phrase}: NAS potwierdził {confirmed} z {total} elementów.", $"{phrase}: the NAS confirmed {confirmed} of {total} items.")
                + NotDone(s) + Why(s.Error),
            OperationState.Failed when s.Reason == OperationReason.NotStarted || !s.ItemsReported =>
                T($"{phrase}: nie rozpoczęto.", $"{phrase}: did not start.") + Why(s.Error),
            OperationState.Failed => T($"{phrase}: NAS nie potwierdził żadnego elementu.", $"{phrase}: the NAS confirmed no item.") + Why(s.Error),
            OperationState.CancelledConfirmed when !s.Sent =>
                T($"{phrase}: anulowano przed wysłaniem do NAS-a. Nic nie zmieniono.", $"{phrase}: cancelled before anything was sent to the NAS. Nothing was changed."),
            OperationState.CancelledConfirmed when s.ItemsReported =>
                T($"{phrase}: anulowano. Wcześniej NAS potwierdził {confirmed} z {total} elementów.", $"{phrase}: cancelled. Before that the NAS confirmed {confirmed} of {total} items."),
            OperationState.CancelledConfirmed =>
                T($"{phrase}: NAS potwierdził zatrzymanie. Elementy przetworzone wcześniej pozostają zmienione.",
                    $"{phrase}: the NAS confirmed the stop. Items processed before it remain changed."),
            _ => Unknown(s),
        };
    }

    /// <summary>An unknown outcome: why it is unknown, that nothing was repeated, and what to check.</summary>
    private static string Unknown(OperationSnapshot s)
    {
        var phrase = OpPhrase(s.Target);
        var mayRun = T(" Zadanie może nadal trwać na NAS-ie.", " The task may still be running on the NAS.");
        var text = s.Reason switch
        {
            OperationReason.RequestUnconfirmed when s.Items.FirstOrDefault(i => i.Outcome == OperationItemOutcome.Unknown) is { } item =>
                (Redirected(item.Error ?? s.Error)
                    ? T($"{phrase}: wynik nieznany. Zamiast potwierdzenia NAS odpowiedział na polecenie dla {item.Name} przekierowaniem; ",
                        $"{phrase}: outcome unknown. Instead of a confirmation, the NAS answered the request for {item.Name} with a redirect; ")
                    : T($"{phrase}: wynik nieznany. NAS nie odpowiedział na polecenie dla {item.Name}; ",
                        $"{phrase}: outcome unknown. The NAS did not answer the request for {item.Name}; "))
                + T("nie wiadomo, czy zostało wykonane. Polecenia nie powtórzono.", "it is unknown whether it was carried out. The request was not repeated.")
                + Why(item.Error ?? s.Error),
            OperationReason.RequestUnconfirmed =>
                (Redirected(s.Error)
                    ? T($"{phrase}: wynik nieznany. Zamiast potwierdzenia NAS odpowiedział na polecenie rozpoczęcia przekierowaniem; ",
                        $"{phrase}: outcome unknown. Instead of a confirmation, the NAS answered the start request with a redirect; ")
                    : T($"{phrase}: wynik nieznany. NAS nie odpowiedział na polecenie rozpoczęcia; ",
                        $"{phrase}: outcome unknown. The NAS did not answer the start request; "))
                + T("nie wiadomo, czy zadanie się rozpoczęło. Polecenia nie powtórzono. Sprawdź folder albo zadania w tle File Station.",
                    "it is unknown whether the task started. The request was not repeated. Check the folder or the File Station background tasks.")
                + Why(s.Error),
            OperationReason.TaskIdMissing =>
                T($"{phrase}: wynik nieznany. NAS przyjął polecenie bez identyfikatora zadania, więc nie da się go śledzić.",
                    $"{phrase}: outcome unknown. The NAS accepted the request but returned no task id, so the task cannot be followed."),
            OperationReason.TaskNoLongerAvailable =>
                T($"{phrase}: zadanie nie jest już dostępne na NAS-ie; wynik wymaga sprawdzenia.",
                    $"{phrase}: the task is no longer available on the NAS; its outcome needs to be checked.")
                + (s.CancelWasRequested ? T(" Zatrzymanie nie zostało potwierdzone.", " The stop was not confirmed.") : string.Empty),
            OperationReason.StatusUnavailable =>
                T($"{phrase}: nie udało się odczytać stanu zadania.", $"{phrase}: the task status could not be read.") + Why(s.Error) + mayRun,
            OperationReason.StatusError =>
                T($"{phrase}: NAS odpowiedział błędem przy odczycie stanu zadania.", $"{phrase}: the NAS answered the status request with an error.")
                + Why(s.Error) + T(" Zadanie mogło się nie powieść albo nadal trwać.", " The task may have failed or may still be running."),
            OperationReason.StopNotConfirmed =>
                T($"{phrase}: wysłano żądanie zatrzymania, ale NAS go nie potwierdził.", $"{phrase}: a stop request was sent, but the NAS did not confirm it.")
                + Why(s.Error) + mayRun,
            OperationReason.EndedAfterStopRequest =>
                T($"{phrase}: zadanie zakończyło się po żądaniu zatrzymania. NAS nie podaje, czy zostało zatrzymane, czy dokończone.",
                    $"{phrase}: the task ended after the stop request. The NAS does not say whether it was stopped or completed."),
            OperationReason.NoProgress =>
                T($"{phrase}: brak postępu przez {Duration(TaskTrackingPolicy.Default.NoProgressLimit)}; śledzenie przerwano.",
                    $"{phrase}: no progress for {Duration(TaskTrackingPolicy.Default.NoProgressLimit)}; following stopped.") + mayRun,
            OperationReason.TrackingDeadline =>
                T($"{phrase}: śledzenie przerwano po {Duration(TaskTrackingPolicy.Default.Deadline)}.",
                    $"{phrase}: following stopped after {Duration(TaskTrackingPolicy.Default.Deadline)}.") + mayRun,
            OperationReason.SessionEnded =>
                T($"{phrase}: sesja zakończyła się przed poznaniem wyniku. Zadanie na NAS-ie mogło być kontynuowane.",
                    $"{phrase}: the session ended before the outcome was known. The NAS task may have continued."),
            _ => T($"{phrase}: wystąpił nieoczekiwany błąd programu; wynik nieznany.", $"{phrase}: an unexpected program error occurred; outcome unknown.") + Why(s.Error),
        };

        if (s.TaskId is { } id)
        {
            text += T($" Identyfikator zadania: {id}.", $" Task id: {id}.");
            if (s.Reason is OperationReason.StatusUnavailable or OperationReason.StatusError or OperationReason.StopNotConfirmed
                or OperationReason.NoProgress or OperationReason.TrackingDeadline or OperationReason.InternalError)
            {
                text += T(" Użyj „Sprawdź ponownie”.", " Use \"Check again\".");
            }
        }

        return text;
    }

    private static string Duration(TimeSpan span) => span.TotalHours >= 1
        ? T($"{span.TotalHours:0} godz.", $"{span.TotalHours:0} h")
        : T($"{span.TotalMinutes:0} min", $"{span.TotalMinutes:0} min");

    // ---------------------------------------------------------------- details (inspect)

    public static string OpDetails(OperationSnapshot s)
    {
        var lines = new List<string>
        {
            T($"Operacja: {OpKind(s.Target.Kind)}", $"Operation: {OpKind(s.Target.Kind)}"),
            T($"Źródło: {string.Join(", ", s.Target.Sources.Take(ListedItems))}", $"Source: {string.Join(", ", s.Target.Sources.Take(ListedItems))}")
                + (s.Target.Sources.Count > ListedItems ? T($" i jeszcze {s.Target.Sources.Count - ListedItems}", $" and {s.Target.Sources.Count - ListedItems} more") : string.Empty),
        };
        if (s.Target.Destination is { } destination)
        {
            lines.Add(T($"Cel: {destination}", $"Target: {destination}"));
        }

        lines.Add(T($"Stan: {OpState(s)}", $"State: {OpState(s)}"));
        if (s.TaskId is { } id)
        {
            lines.Add(T($"Identyfikator zadania NAS: {id}", $"NAS task id: {id}"));
        }

        if (MeasuredProgress(s.Progress) is { } progress)
        {
            var at = s.ProgressAt is { } when ? when.ToLocalTime().ToString("T", CultureInfo.CurrentCulture) : string.Empty;
            lines.Add(T($"Ostatni zmierzony postęp ({at}): {progress}", $"Last measured progress ({at}): {progress}"));
        }

        lines.Add(s.IsActive
            ? T($"Teraz: {OpProgress(s)}", $"Now: {OpProgress(s)}") // no result yet
            : T($"Wynik: {OpOutcome(s)}", $"Result: {OpOutcome(s)}"));
        if (s.Items.Count > 0)
        {
            lines.Add(T("Elementy:", "Items:"));
            lines.AddRange(s.Items.Take(50).Select(i => $"- {i.Name}: {OpItemOutcome(i.Outcome)}" + (i.Error is null ? string.Empty : " (" + FileStationForm.ErrorText(i.Error) + ")")));
            if (s.Items.Count > 50)
            {
                lines.Add(T($"… i jeszcze {s.Items.Count - 50}", $"… and {s.Items.Count - 50} more"));
            }
        }
        else if (!s.ItemsReported && !s.Target.IsTransfer)
        {
            lines.Add(T("Wyniki poszczególnych elementów: NAS ich nie podaje.", "Results of individual items: not reported by the NAS."));
        }

        lines.Add(T($"Rozpoczęto: {s.CreatedAt.ToLocalTime().ToString("G", CultureInfo.CurrentCulture)}", $"Started: {s.CreatedAt.ToLocalTime().ToString("G", CultureInfo.CurrentCulture)}"));
        if (s.EndedAt is { } ended)
        {
            lines.Add(T($"Zakończono: {ended.ToLocalTime().ToString("G", CultureInfo.CurrentCulture)}", $"Ended: {ended.ToLocalTime().ToString("G", CultureInfo.CurrentCulture)}"));
        }

        return string.Join(Environment.NewLine, lines);
    }

    // ---------------------------------------------------------------- starts, conflicts, exit

    public static string OpStartedOnNas(OperationTarget t) => T(
        $"{OpPhrase(t)}: trwa na NAS-ie. Lista operacji: Ctrl+Shift+T.",
        $"{OpPhrase(t)}: running on the NAS. Operation list: Ctrl+Shift+T.");

    public static string OpConflictActive(OperationSnapshot other) => T(
        $"Nie uruchomiono: trwa już operacja na tych samych elementach ({OpPhrase(other.Target)}). Lista operacji: Ctrl+Shift+T.",
        $"Not started: an operation on the same items is already running ({OpPhrase(other.Target)}). Operation list: Ctrl+Shift+T.");

    public static string OpConflictUncertainTitle => T("Wynik wcześniejszej operacji jest nieznany", "Outcome of an earlier operation is unknown");

    public static string OpConflictUncertainQuestion(OperationSnapshot other) => T(
        $"Wcześniejsza operacja na tych samych elementach ma nieznany wynik i może nadal trwać na NAS-ie:{Environment.NewLine}{OpOutcome(other)}{Environment.NewLine}{Environment.NewLine}Uruchomić nową operację mimo to?",
        $"An earlier operation on these items has an unknown outcome and may still be running on the NAS:{Environment.NewLine}{OpOutcome(other)}{Environment.NewLine}{Environment.NewLine}Start the new operation anyway?");

    public static string OpShuttingDown => T("Sesja się kończy; nowej operacji nie uruchomiono.", "The session is ending; no new operation was started.");

    public static string OpExitTitle => T("Trwające operacje", "Operations in progress");

    public static string OpExitQuestion(IReadOnlyList<OperationSnapshot> active) => T(
        $"Trwają operacje ({active.Count}):{Environment.NewLine}{List(active)}{Environment.NewLine}{Environment.NewLine}" +
        "Zakończenie sesji zatrzyma pobieranie i wysyłanie; wysyłany właśnie plik może nie dotrzeć na NAS. " +
        "Zadania na NAS-ie trwają dalej, bez śledzenia." +
        $"{Environment.NewLine}{Environment.NewLine}Zakończyć sesję?",
        $"Operations in progress ({active.Count}):{Environment.NewLine}{List(active)}{Environment.NewLine}{Environment.NewLine}" +
        "Ending the session stops downloads and uploads; a file being uploaded right now may not reach the NAS. " +
        "NAS tasks go on, without being followed." +
        $"{Environment.NewLine}{Environment.NewLine}End the session?");

    private static string List(IReadOnlyList<OperationSnapshot> operations) =>
        string.Join(Environment.NewLine, operations.Take(ListedItems).Select(o => "- " + OpPhrase(o.Target) + " (" + OpState(o) + ")"));

    public static string OpModuleClosedNotice(int count) => T(
        $"Operacje nadal trwają: {count}. Lista operacji: Ctrl+Shift+T.",
        $"Operations are still running: {count}. Operation list: Ctrl+Shift+T.");

    // ---------------------------------------------------------------- operation list and preview

    public static string MenuOperations => T("Op&eracje", "O&perations");
    public static string MenuOperationList => T("&Lista operacji…", "Operation &list…");
    public static string FsOperations => T("Operacje &programu…", "Program &operations…");

    public static string OpsTitle => T("Operacje programu", "Program operations");
    public static string OpsListLabel => T("&Operacje tej sesji:", "&Operations of this session:");
    public static string OpsListName => NameOf(OpsListLabel);
    public static string OpsListDescription => T(
        "Także operacje uruchomione w zamkniętych oknach.",
        "Also operations started from closed windows.");
    public static string OpsColOperation => T("Operacja", "Operation");
    public static string OpsColTarget => T("Cel", "Target");
    public static string OpsColState => T("Stan", "State");
    public static string OpsColProgress => T("Postęp", "Progress");
    public static string OpsDetailsLabel => T("&Szczegóły operacji:", "Operation &details:");
    public static string OpsDetailsName => NameOf(OpsDetailsLabel);
    public static string OpsShowPreview => T("&Pokaż podgląd", "Show &preview");
    public static string OpsShowPreviewName => Plain(OpsShowPreview);
    public static string OpsCancel => T("&Anuluj operację", "&Cancel operation");
    public static string OpsCancelName => Plain(OpsCancel);
    public static string OpsReconcile => T("Sprawdź &ponownie", "Check &again");
    public static string OpsReconcileName => Plain(OpsReconcile);
    public static string OpsReconcileDescription => T("Odczytuje stan zadania; nie powtarza polecenia.", "Reads the task status; does not repeat the request.");
    public static string OpsEmpty => T("Brak operacji w tej sesji.", "No operations in this session yet.");
    public static string OpsNothingSelected => T("Najpierw wybierz operację z listy.", "Select an operation in the list first.");
    public static string OpsCancelSent => T("Wysłano żądanie anulowania.", "Cancellation requested.");
    public static string OpsCannotCancel => T("Tej operacji nie można już anulować.", "This operation can no longer be cancelled.");
    public static string OpsReconcileStarted => T("Sprawdzanie stanu zadania…", "Checking the task status…");
    public static string OpsCannotReconcile => T("Stanu tej operacji nie można sprawdzić ponownie.", "The state of this operation cannot be checked again.");

    public static string OpStatusLabel => T("&Stan operacji:", "Operation &status:");
    public static string OpStatusName => NameOf(OpStatusLabel);
    public static string OpProgressName => T("Postęp operacji", "Operation progress");
    public static string OpCancelTask => T("&Anuluj zadanie", "&Cancel task");
    public static string OpCancelTaskName => Plain(OpCancelTask);
}
