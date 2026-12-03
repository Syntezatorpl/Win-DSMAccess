using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// The Polish and English outcome texts claim only what the program knows. Built from snapshots like those the operations
/// produce; no window is created. The language is a process-wide setting of the string table, so every test sets it.
/// </summary>
[Collection(StringsLanguageCollection.Name)] // the string table's language is process-wide; classes that switch it must not overlap
public sealed class OperationTextTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);

    private static OperationSnapshot Snapshot(OperationKind kind, OperationState state, OperationReason reason = OperationReason.None,
        IReadOnlyList<OperationItemResult>? items = null, string? taskId = null, bool sent = true, bool cancelRequested = false, Exception? error = null)
    {
        var target = kind switch
        {
            OperationKind.Download => new OperationTarget(kind, ["/docs/report.pdf"], @"C:\Users\Test\report.pdf", []),
            OperationKind.Upload => new OperationTarget(kind, [@"C:\Users\Test\a.txt", @"C:\Users\Test\b.txt", @"C:\Users\Test\c.txt"], "/docs", []),
            _ => new OperationTarget(kind, ["/docs/a.txt"], kind == OperationKind.Delete ? null : "/backup", []),
        };
        return new OperationSnapshot
        {
            Id = 1,
            Target = target,
            State = state,
            Reason = reason,
            Items = items ?? [],
            ItemsReported = items is not null,
            TaskId = taskId,
            Sent = sent,
            CancelWasRequested = cancelRequested,
            Error = error,
            CreatedAt = Now,
            EndedAt = state is OperationState.Queued or OperationState.Running or OperationState.CancelRequested ? null : Now,
        };
    }

    private static (string Pl, string En) Both(Func<string> text)
    {
        try
        {
            Strings.SetLanguage("pl");
            var pl = text();
            Strings.SetLanguage("en");
            return (pl, text());
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }

    private static OperationItemResult[] UploadItems(params OperationItemOutcome[] outcomes) =>
        outcomes.Select((o, i) => new OperationItemResult($"/docs/{(char)('a' + i)}.txt", o)).ToArray();

    [Fact]
    public void A_requested_cancellation_is_called_requested_not_done()
    {
        var (pl, en) = Both(() => Strings.OpState(Snapshot(OperationKind.Copy, OperationState.CancelRequested)) + " | "
            + Strings.OpProgress(Snapshot(OperationKind.Copy, OperationState.CancelRequested)));

        Assert.Contains("Wysłano żądanie anulowania", pl);
        Assert.Contains("Oczekiwanie na potwierdzenie", pl);
        Assert.DoesNotContain("Anulowano", pl);
        Assert.Contains("Cancellation requested", en);
        Assert.DoesNotContain("Cancelled", en);
    }

    [Fact]
    public void A_stop_the_NAS_did_not_acknowledge_says_the_task_may_still_run()
    {
        var snapshot = Snapshot(OperationKind.Move, OperationState.OutcomeUnknown, OperationReason.StopNotConfirmed, taskId: "T5", cancelRequested: true,
            error: new DsmException(DsmErrorKind.Network, "reset"));
        var (pl, en) = Both(() => Strings.OpOutcome(snapshot));

        Assert.Contains("nie potwierdził", pl);
        Assert.Contains("może nadal trwać", pl);
        Assert.Contains("T5", pl);
        Assert.Contains("Sprawdź ponownie", pl);
        Assert.DoesNotContain("potwierdził zatrzymanie", pl);
        Assert.Contains("did not confirm it", en);
        Assert.Contains("may still be running", en);
    }

    [Fact]
    public void A_finished_NAS_task_does_not_claim_that_every_item_succeeded()
    {
        var (pl, en) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Delete, OperationState.Succeeded)));

        Assert.Contains("NAS zgłosił zakończenie bez błędu", pl);
        Assert.Contains("bez wyników poszczególnych elementów", pl);
        Assert.DoesNotContain("wszystkie", pl);
        Assert.Contains("without results of individual items", en);
        Assert.DoesNotContain("every item", en);
    }

    [Fact]
    public void Error_599_says_the_outcome_must_be_checked_and_never_success()
    {
        var (pl, en) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Compress, OperationState.OutcomeUnknown, OperationReason.TaskNoLongerAvailable, taskId: "Z1")));

        Assert.Contains("nie jest już dostępne", pl);
        Assert.Contains("wymaga sprawdzenia", pl);
        Assert.DoesNotContain("Zakończono", pl);
        Assert.Contains("needs to be checked", en);
        Assert.DoesNotContain("completed", en);
    }

    [Fact]
    public void A_cancelled_download_says_the_local_file_was_not_changed()
    {
        var (pl, en) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Download, OperationState.CancelledConfirmed, OperationReason.CancelledByUser,
            [new OperationItemResult(@"C:\Users\Test\report.pdf", OperationItemOutcome.Interrupted)], cancelRequested: true)));

        Assert.Equal(@"Pobieranie anulowane. Pliku lokalnego C:\Users\Test\report.pdf nie zmieniono.", pl);
        Assert.Equal(@"Download cancelled. The local file C:\Users\Test\report.pdf was not changed.", en);
    }

    [Fact]
    public void A_failed_download_names_the_reason_and_the_kept_file()
    {
        var stall = new DsmException(DsmErrorKind.Network, "stalled") { IsTimeout = true, Detail = "Idle" };
        var (pl, en) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Download, OperationState.Failed,
            items: [new OperationItemResult(@"C:\Users\Test\report.pdf", OperationItemOutcome.Failed, stall)], error: stall)));

        Assert.StartsWith("Pobieranie nie powiodło się.", pl);
        Assert.Contains("Przekroczono czas oczekiwania na NAS.", pl);
        Assert.EndsWith(@"Pliku lokalnego C:\Users\Test\report.pdf nie zmieniono.", pl);
        Assert.EndsWith(@"The local file C:\Users\Test\report.pdf was not changed.", en);
    }

    [Fact]
    public void A_cancelled_upload_counts_what_the_NAS_confirmed_instead_of_promising_nothing_changed()
    {
        var snapshot = Snapshot(OperationKind.Upload, OperationState.CancelledConfirmed, OperationReason.CancelledByUser,
            UploadItems(OperationItemOutcome.Succeeded, OperationItemOutcome.Succeeded, OperationItemOutcome.Interrupted), cancelRequested: true);
        var (pl, en) = Both(() => Strings.OpOutcome(snapshot));

        Assert.Contains("Wysyłanie anulowane.", pl);
        Assert.Contains("NAS potwierdził 2 z 3 elementów", pl);
        Assert.Contains("Wysyłanie pliku /docs/c.txt przerwano", pl);
        Assert.DoesNotContain("nie zmieniono", pl); // that is a download's promise, false for an upload
        Assert.Contains("confirmed 2 of 3 items", en);
    }

    [Fact]
    public void Skipped_sources_are_named_with_their_reason_apart_from_unconfirmed_items()
    {
        var items = new[]
        {
            new OperationItemResult("/docs/a.txt", OperationItemOutcome.Succeeded),
            new OperationItemResult("/docs/j", OperationItemOutcome.Skipped, new DsmAccess.Core.FileStation.UploadSourceException(DsmAccess.Core.FileStation.UploadSkipReason.Link, @"C:\x\j")),
            new OperationItemResult("/docs/b.txt", OperationItemOutcome.Skipped, new DsmAccess.Core.FileStation.UploadSourceException(DsmAccess.Core.FileStation.UploadSkipReason.InUse, @"C:\x\b.txt")),
        };
        var (pl, en) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Upload, OperationState.PartiallySucceeded, items: items)));

        Assert.Contains("NAS potwierdził 1 z 3 elementów", pl);
        Assert.Contains("Pominięto (2): /docs/j – dowiązanie lub punkt połączenia", pl);
        Assert.Contains("/docs/b.txt – plik otwarty do zapisu w innym programie", pl);
        Assert.DoesNotContain("Niepotwierdzone", pl); // skipped items were never sent: they are not "unconfirmed"
        Assert.Contains("Skipped (2): /docs/j – a link or junction", en);
    }

    [Fact]
    public void An_upload_where_everything_was_skipped_says_nothing_was_uploaded()
    {
        var items = new[] { new OperationItemResult("/docs/pick", OperationItemOutcome.Skipped, new DsmAccess.Core.FileStation.UploadSourceException(DsmAccess.Core.FileStation.UploadSkipReason.Link, @"C:\pick")) };
        var (pl, en) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Upload, OperationState.Failed, items: items, sent: false)));
        var (tooLarge, _) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Upload, OperationState.Failed, OperationReason.NotStarted, sent: false,
            error: new DsmAccess.Core.FileStation.UploadPlanTooLargeException(DsmAccess.Core.FileStation.UploadPlanLimit.Entries, 100_000))));
        var (tooDeep, tooDeepEn) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Upload, OperationState.Failed, OperationReason.NotStarted, sent: false,
            error: new DsmAccess.Core.FileStation.UploadPlanTooLargeException(DsmAccess.Core.FileStation.UploadPlanLimit.Depth, 256, @"C:\x\d\d"))));

        Assert.StartsWith("Nic nie wysłano do /docs: pominięto wszystkie wybrane elementy.", pl);
        Assert.Contains("Nothing was uploaded to /docs", en);
        Assert.Contains("Wybrano za dużo elementów naraz (limit: 100000). Nic nie wysłano", tooLarge);
        Assert.Contains(@"Folder C:\x\d\d jest zagnieżdżony głębiej niż 256 poziomów. Nic nie wysłano", tooDeep);
        Assert.Contains("nested deeper than 256 levels. Nothing was sent", tooDeepEn);
    }

    [Fact]
    public void A_partial_upload_names_what_was_not_confirmed()
    {
        var snapshot = Snapshot(OperationKind.Upload, OperationState.PartiallySucceeded,
            items: UploadItems(OperationItemOutcome.Succeeded, OperationItemOutcome.Failed, OperationItemOutcome.NotAttempted));
        var (pl, en) = Both(() => Strings.OpOutcome(snapshot));

        Assert.Contains("NAS potwierdził 1 z 3 elementów w /docs", pl);
        Assert.Contains("Niepotwierdzone: /docs/b.txt, /docs/c.txt", pl);
        Assert.Contains("Not confirmed: /docs/b.txt, /docs/c.txt", en);
    }

    [Fact]
    public void An_upload_whose_answer_was_lost_says_it_was_not_repeated_and_what_to_check()
    {
        var snapshot = Snapshot(OperationKind.Upload, OperationState.OutcomeUnknown, OperationReason.RequestUnconfirmed,
            UploadItems(OperationItemOutcome.Unknown, OperationItemOutcome.NotAttempted, OperationItemOutcome.NotAttempted));
        var (pl, en) = Both(() => Strings.OpOutcome(snapshot));

        Assert.Contains("Wynik wysyłania jest nieznany", pl);
        Assert.Contains("Wysyłania nie powtórzono", pl);
        Assert.Contains("Sprawdź folder /docs", pl);
        Assert.Contains("was not repeated", en);
    }

    [Fact]
    public void A_start_without_an_answer_is_unknown_and_not_repeated()
    {
        var (pl, en) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Copy, OperationState.OutcomeUnknown, OperationReason.RequestUnconfirmed,
            error: new DsmException(DsmErrorKind.Network, "reset"))));

        Assert.Contains("nie wiadomo, czy zadanie się rozpoczęło", pl);
        Assert.Contains("Polecenia nie powtórzono", pl);
        Assert.Contains("The request was not repeated", en);
    }

    // ------------------------------------------------------------ a refused redirect is an answer, not a lost one

    private static DsmException Redirect(bool outcomeUnknown = false)
    {
        var ex = new DsmException(DsmErrorKind.RedirectRefused, "HTTP 303 redirect refused.") { HttpStatus = 303, Detail = "https://proxy.example:8443" };
        return outcomeUnknown ? ex.WithOutcomeUnknown() : ex;
    }

    [Fact]
    public void A_redirected_start_says_the_NAS_answered_with_a_redirect_not_that_it_did_not_answer()
    {
        var (pl, en) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Copy, OperationState.OutcomeUnknown, OperationReason.RequestUnconfirmed,
            error: Redirect())));

        Assert.Contains(": wynik nieznany. Zamiast potwierdzenia NAS odpowiedział na polecenie rozpoczęcia przekierowaniem; "
            + "nie wiadomo, czy zadanie się rozpoczęło. Polecenia nie powtórzono. Sprawdź folder albo zadania w tle File Station. "
            + "NAS odpowiedział przekierowaniem do https://proxy.example:8443.", pl, StringComparison.Ordinal);
        Assert.Contains(": outcome unknown. Instead of a confirmation, the NAS answered the start request with a redirect; "
            + "it is unknown whether the task started. The request was not repeated. Check the folder or the File Station background tasks. "
            + "The NAS answered with a redirect to https://proxy.example:8443.", en, StringComparison.Ordinal);
        Assert.DoesNotContain("nie odpowiedział", pl, StringComparison.Ordinal);
        Assert.DoesNotContain("did not answer", en, StringComparison.Ordinal);
    }

    [Fact]
    public void A_redirected_item_request_says_the_NAS_answered_with_a_redirect()
    {
        var items = new[] { new OperationItemResult("/docs/a.txt", OperationItemOutcome.Unknown) with { Error = Redirect() } };
        var (pl, en) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Delete, OperationState.OutcomeUnknown, OperationReason.RequestUnconfirmed, items)));

        Assert.Contains("wynik nieznany. Zamiast potwierdzenia NAS odpowiedział na polecenie dla /docs/a.txt przekierowaniem; "
            + "nie wiadomo, czy zostało wykonane. Polecenia nie powtórzono.", pl, StringComparison.Ordinal);
        Assert.Contains("outcome unknown. Instead of a confirmation, the NAS answered the request for /docs/a.txt with a redirect; "
            + "it is unknown whether it was carried out. The request was not repeated.", en, StringComparison.Ordinal);
        Assert.DoesNotContain("nie odpowiedział", pl, StringComparison.Ordinal);
        Assert.DoesNotContain("did not answer", en, StringComparison.Ordinal);
    }

    [Fact]
    public void A_redirected_upload_never_claims_the_file_was_sent_completely()
    {
        var items = UploadItems(OperationItemOutcome.Unknown, OperationItemOutcome.NotAttempted, OperationItemOutcome.NotAttempted);
        items[0] = items[0] with { Error = Redirect(outcomeUnknown: true) };
        var (pl, en) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Upload, OperationState.OutcomeUnknown, OperationReason.RequestUnconfirmed, items)));

        Assert.StartsWith("Wynik wysyłania jest nieznany: na wysłanie pliku /docs/a.txt NAS odpowiedział przekierowaniem zamiast potwierdzenia.", pl, StringComparison.Ordinal);
        Assert.StartsWith("The upload outcome is unknown: the NAS answered the upload of /docs/a.txt with a redirect instead of a confirmation.", en, StringComparison.Ordinal);
        Assert.DoesNotContain("w całości", pl, StringComparison.Ordinal);
        Assert.DoesNotContain("completely", en, StringComparison.Ordinal);
        Assert.DoesNotContain("nie odpowiedział", pl, StringComparison.Ordinal);
        Assert.DoesNotContain("did not answer", en, StringComparison.Ordinal);
        Assert.Contains("Sprawdź folder /docs", pl, StringComparison.Ordinal);
    }

    [Fact]
    public void A_lost_answer_keeps_saying_the_NAS_did_not_answer()
    {
        var network = new DsmException(DsmErrorKind.Network, "reset");
        var upload = UploadItems(OperationItemOutcome.Unknown);
        upload[0] = upload[0] with { Error = network.WithOutcomeUnknown() };
        var item = new[] { new OperationItemResult("/docs/a.txt", OperationItemOutcome.Unknown) with { Error = network } };

        var (start, startEn) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Copy, OperationState.OutcomeUnknown, OperationReason.RequestUnconfirmed, error: network)));
        var (perItem, perItemEn) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Delete, OperationState.OutcomeUnknown, OperationReason.RequestUnconfirmed, item)));
        var (sent, sentEn) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Upload, OperationState.OutcomeUnknown, OperationReason.RequestUnconfirmed, upload)));

        Assert.Contains("NAS nie odpowiedział na polecenie rozpoczęcia; nie wiadomo, czy zadanie się rozpoczęło.", start, StringComparison.Ordinal);
        Assert.Contains("The NAS did not answer the start request; it is unknown whether the task started.", startEn, StringComparison.Ordinal);
        Assert.Contains("NAS nie odpowiedział na polecenie dla /docs/a.txt; nie wiadomo, czy zostało wykonane.", perItem, StringComparison.Ordinal);
        Assert.Contains("The NAS did not answer the request for /docs/a.txt; it is unknown whether it was carried out.", perItemEn, StringComparison.Ordinal);
        Assert.StartsWith("Wynik wysyłania jest nieznany: plik /docs/a.txt wysłano w całości, ale NAS nie odpowiedział.", sent, StringComparison.Ordinal);
        Assert.StartsWith("The upload outcome is unknown: the file /docs/a.txt was sent completely, but the NAS did not answer.", sentEn, StringComparison.Ordinal);
    }

    [Fact]
    public void Cancellation_confirmed_by_the_NAS_says_earlier_changes_remain()
    {
        var (pl, en) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Move, OperationState.CancelledConfirmed, OperationReason.CancelledByUser,
            taskId: "M1", cancelRequested: true)));

        Assert.Contains("NAS potwierdził zatrzymanie", pl);
        Assert.Contains("pozostają zmienione", pl);
        Assert.Contains("remain changed", en);
    }

    [Fact]
    public void Ending_the_session_explains_what_happens_to_each_kind_of_operation()
    {
        var active = new[]
        {
            Snapshot(OperationKind.Download, OperationState.Running),
            Snapshot(OperationKind.Copy, OperationState.Running, taskId: "T1"),
        };
        var (pl, en) = Both(() => Strings.OpExitQuestion(active));

        Assert.Contains("Trwają operacje (2)", pl);
        Assert.Contains("zatrzyma pobieranie i wysyłanie", pl);
        Assert.Contains("Zadania na NAS-ie trwają dalej", pl);
        Assert.Contains("NAS tasks go on", en);
    }

    [Fact]
    public void A_list_row_names_the_operation_its_item_and_its_state_in_the_first_column()
    {
        // NVDA reads only the first column of a row on the arrows (check of 2026-11-21).
        var (download, _) = Both(() => Strings.OpListItem(Snapshot(OperationKind.Download, OperationState.CancelledConfirmed, OperationReason.CancelledByUser)));
        var (upload, uploadEn) = Both(() => Strings.OpListItem(Snapshot(OperationKind.Upload, OperationState.Running)));
        var (unknown, _) = Both(() => Strings.OpListItem(Snapshot(OperationKind.Copy, OperationState.OutcomeUnknown, OperationReason.TaskNoLongerAvailable)));

        Assert.Equal("Pobieranie report.pdf: Anulowano", download);
        Assert.Equal("Wysyłanie a.txt (i jeszcze 2): Trwa", upload);
        Assert.Equal("Upload a.txt (and 2 more): Running", uploadEn);
        Assert.Equal("Kopiowanie a.txt: Wynik nieznany", unknown);
    }

    [Fact]
    public void A_list_row_and_a_history_line_say_the_kind_of_operation_once()
    {
        // The walk with NVDA of 2026-12-03 heard every column of a row, so the target column must not repeat the kind the first column says.
        var (delete, _) = Both(() => Strings.OpTargetCell(Snapshot(OperationKind.Delete, OperationState.Succeeded).Target));
        var (download, downloadEn) = Both(() => Strings.OpTargetCell(Snapshot(OperationKind.Download, OperationState.Succeeded).Target));
        var (upload, _) = Both(() => Strings.OpTargetCell(Snapshot(OperationKind.Upload, OperationState.Running).Target));

        Assert.Equal("/docs/a.txt", delete);
        Assert.Equal(@"/docs/report.pdf do C:\Users\Test\report.pdf", download);
        Assert.Equal(@"/docs/report.pdf to C:\Users\Test\report.pdf", downloadEn);
        Assert.Equal(@"C:\Users\Test\a.txt (i jeszcze 2) do /docs", upload);

        // A history line names its source only when the text does not start with it already.
        var at = new DateTimeOffset(2026, 12, 3, 10, 5, 7, TimeSpan.Zero);
        var (repeated, _) = Both(() => Strings.NoticeLine(new Notice(1, NoticeKind.BackgroundCompletion, "Usuwanie /docs/a.txt: gotowe.", "Usuwanie", at)));
        var (other, _) = Both(() => Strings.NoticeLine(new Notice(2, NoticeKind.BackgroundCompletion, "Pobrano report.pdf.", "Pobieranie", at)));

        Assert.EndsWith("zakończone w tle: Usuwanie /docs/a.txt: gotowe.", repeated);
        Assert.EndsWith("zakończone w tle – Pobieranie: Pobrano report.pdf.", other);
    }

    [Fact]
    public void A_finished_download_names_the_file_and_a_failed_one_keeps_the_full_local_path()
    {
        var (done, doneEn) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Download, OperationState.Succeeded)));
        var (failed, _) = Both(() => Strings.OpOutcome(Snapshot(OperationKind.Download, OperationState.Failed, error: new DsmException(DsmErrorKind.Network, "reset"))));

        Assert.Equal("Pobrano report.pdf.", done);
        Assert.Equal("Downloaded report.pdf.", doneEn);
        Assert.Contains(@"C:\Users\Test\report.pdf", failed);
    }

    [Fact]
    public void The_details_of_a_running_operation_do_not_call_its_progress_a_result()
    {
        var (pl, en) = Both(() => Strings.OpDetails(Snapshot(OperationKind.Download, OperationState.CancelRequested, cancelRequested: true)));

        Assert.DoesNotContain("Wynik:", pl);
        Assert.Contains("Teraz: Wysłano żądanie anulowania.", pl);
        Assert.DoesNotContain("Result:", en);
    }

    [Fact]
    public void The_details_list_every_item_and_say_when_the_NAS_reports_none()
    {
        var (withItems, _) = Both(() => Strings.OpDetails(Snapshot(OperationKind.Upload, OperationState.PartiallySucceeded,
            items: UploadItems(OperationItemOutcome.Succeeded, OperationItemOutcome.Failed, OperationItemOutcome.NotAttempted))));
        var (task, _) = Both(() => Strings.OpDetails(Snapshot(OperationKind.Copy, OperationState.Succeeded, taskId: "T1")));

        Assert.Contains("- /docs/a.txt: potwierdzono", withItems);
        Assert.Contains("- /docs/b.txt: niepowodzenie", withItems);
        Assert.Contains("- /docs/c.txt: nie podjęto", withItems);
        Assert.Contains("Identyfikator zadania NAS: T1", task);
        Assert.Contains("Wyniki poszczególnych elementów: NAS ich nie podaje.", task);
    }
}
