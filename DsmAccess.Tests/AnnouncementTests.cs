using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using System.Windows.Forms.Automation;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Containers;
using DsmAccess.Core.HyperBackup;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// A sink that records what would be raised as a UIA notification, the manual clock of the progress pacing, the focus requests and
/// muted sounds, all for one STA thread. Forms are created with their handles but never shown, and no key is sent. These tests prove
/// which notifications are raised, with which processing, and what the boxes hold; they do not prove what a screen reader speaks.
/// </summary>
internal sealed class NoticeRig
{
    public List<(Control Control, AutomationNotificationKind Kind, AutomationNotificationProcessing Processing, string Text)> Raised { get; } = [];

    public List<(Control Target, FocusCause Cause)> FocusRequests { get; } = [];

    public ManualTimeProvider Time { get; } = new();

    /// <summary>What the sink answers (true = raised); <see cref="Throw"/> makes it fail like an old accessibility stack.</summary>
    public bool Answer { get; set; } = true;

    public Exception? Throw { get; set; }

    public IEnumerable<string> Texts => Raised.Select(r => r.Text);

    public static void Run(string language, Action<NoticeRig> work)
    {
        try
        {
            Strings.SetLanguage(language);
            Sta.Run(() =>
            {
                var rig = new NoticeRig();
                Announcer.Sink = new Sink(rig);
                Announcer.Time = rig.Time;
                UiFocus.Requests = rig.FocusRequests;
                CompletionSound.Muted = true;
                try
                {
                    work(rig);
                }
                finally
                {
                    Announcer.Sink = null!;
                    Announcer.Time = null!;
                    UiFocus.Requests = null;
                    CompletionSound.Muted = false;
                }
            });
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }

    /// <summary>A control and all its children with their handles (never shown), so announcements from inner boxes can be raised.</summary>
    public static T Live<T>(T control)
        where T : Control
    {
        _ = control.Handle;
        foreach (var child in NavigationRig.All(control))
        {
            _ = child.Handle;
        }

        return control;
    }

    public static OperationSnapshot Snap(OperationState state, bool cancelRequested = false) => new()
    {
        Id = 1,
        Target = Download("x"),
        State = state,
        CancelWasRequested = cancelRequested,
        CreatedAt = new DateTimeOffset(2026, 11, 21, 10, 0, 0, TimeSpan.Zero),
    };

    public static OperationTarget Download(string name) => new(OperationKind.Download, [$"/docs/{name}"], $@"C:\Temp\Downloads\{name}", []);

    /// <summary>An operation whose end the test decides.</summary>
    public static (TrackedOperation Operation, TaskCompletionSource<OperationResult> End) Start(OperationRegistry registry, string name)
    {
        var end = new TaskCompletionSource<OperationResult>(TaskCreationOptions.None);
        var operation = registry.TryStart(new OperationRequest(Download(name), OperationWork.FromDelegate(_ => end.Task))).Operation
            ?? throw new InvalidOperationException("Not started.");
        return (operation, end);
    }

    public static void Finish(TrackedOperation operation, TaskCompletionSource<OperationResult> end, OperationResult result)
    {
        end.SetResult(result);
        Assert.True(operation.WhenSettledAsync().Wait(TimeSpan.FromSeconds(5)), "the operation did not settle");
    }

    public static OperationResult Failed => new(OperationState.Failed, OperationReason.NotStarted, new DsmException(DsmErrorKind.Network, "refused"));

    public static OperationResult Succeeded => new(OperationState.Succeeded);

    private sealed class Sink(NoticeRig rig) : INoticeSink
    {
        public bool Raise(Control control, AutomationNotificationKind kind, AutomationNotificationProcessing processing, string text)
        {
            if (rig.Throw is { } error)
            {
                throw error;
            }

            rig.Raised.Add((control, kind, processing, text));
            return rig.Answer;
        }
    }
}

/// <summary>A module window without a NAS behind it: its user-requested results and its search box.</summary>
internal sealed class NoticeTestModule : ModuleFormBase
{
    public NoticeTestModule(AppSession session)
        : base(session, "Moduł testowy", new Size(600, 400), 5, "Wczytywanie", "Szukaj", "Szukaj", "Lista", "Lista", "Lista.", false, ("Nazwa", 100))
    {
        Compose([new ModuleAction("A", "A", () => Task.CompletedTask), new ModuleAction("B", "B", () => Task.CompletedTask)], []);
    }

    public TextBox SearchBox => Search;

    public TextBox Status => StatusBox;

    public Task<bool> Run(string message) => RunAsync(() => Task.FromResult(message), reload: false);

    protected override Task RefreshAsync(bool manual) => Task.CompletedTask;

    protected override void UpdateActionStates()
    {
    }
}

/// <summary>The categories, their UIA processing, and the session's event history.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class NoticeCategoryTests
{
    [Fact]
    public void Important_categories_are_never_raised_with_a_most_recent_processing_and_progress_never_interrupts()
    {
        foreach (var kind in Enum.GetValues<NoticeKind>().Where(k => k != NoticeKind.Progress))
        {
            Assert.Equal(AutomationNotificationProcessing.ImportantAll, Announcer.Map(kind).Processing);
        }

        Assert.Equal(AutomationNotificationProcessing.CurrentThenMostRecent, Announcer.Map(NoticeKind.Progress).Processing);
        Assert.Equal(AutomationNotificationKind.ActionAborted, Announcer.Map(NoticeKind.Failure).Kind);
        Assert.Equal(AutomationNotificationKind.ActionCompleted, Announcer.Map(NoticeKind.BackgroundCompletion).Kind);
        Assert.Equal(AutomationNotificationKind.ActionCompleted, Announcer.Map(NoticeKind.Result).Kind);
        Assert.Equal(AutomationNotificationKind.Other, Announcer.Map(NoticeKind.Warning).Kind);
    }

    [Fact]
    public void Two_important_announcements_in_one_turn_are_both_raised_in_order()
    {
        NoticeRig.Run("pl", rig =>
        {
            using var form = NoticeRig.Live(new Form());
            Assert.Equal(NoticeDelivery.Raised, Announcer.Say(form, NoticeKind.Failure, "Kopia A nie powiodła się."));
            Assert.Equal(NoticeDelivery.Raised, Announcer.Say(form, NoticeKind.BackgroundCompletion, "Kopia B zakończona powodzeniem."));
            Assert.Equal(["Kopia A nie powiodła się.", "Kopia B zakończona powodzeniem."], rig.Texts);
            Assert.All(rig.Raised, r => Assert.Equal(AutomationNotificationProcessing.ImportantAll, r.Processing));
        });
    }

    [Fact]
    public void The_history_keeps_every_outcome_once_never_progress_and_is_bounded()
    {
        var history = new NoticeHistory();
        var added = new List<Notice>();
        history.Added += (_, n) => added.Add(n);

        Assert.Null(history.Record(NoticeKind.Progress, "50%"));
        Assert.Null(history.Record(NoticeKind.Result, "  "));
        Assert.NotNull(history.Record(NoticeKind.Failure, "A", "Okno", key: "op:1:1"));
        Assert.Null(history.Record(NoticeKind.Failure, "A", "Okno", key: "op:1:1")); // one outcome shown by two windows is one entry
        Assert.NotNull(history.Record(NoticeKind.Failure, "A", "Okno", key: "op:1:2")); // the next settle of the same operation is another entry
        Assert.NotNull(history.Record(NoticeKind.Result, "A")); // same text without key: a second outcome, kept
        Assert.Equal(3, history.Entries.Count);
        Assert.Equal(3, added.Count);
        Assert.Equal(3, history.Unseen);

        history.MarkSeen();
        Assert.Equal(0, history.Unseen);
        for (var i = 0; i < NoticeHistory.Capacity + 7; i++)
        {
            history.Record(NoticeKind.Warning, $"w{i}");
        }

        Assert.Equal(NoticeHistory.Capacity, history.Entries.Count);
        Assert.Equal(10, history.Removed);
        Assert.Equal($"w{NoticeHistory.Capacity + 6}", history.Entries[^1].Text);
        Assert.Equal(NoticeHistory.Capacity, history.Unseen);
    }

    [Fact]
    public void Multiple_completions_in_one_refresh_are_each_announced_in_their_category_and_each_recorded()
    {
        NoticeRig.Run("pl", rig =>
        {
            var history = new NoticeHistory();
            using var registry = new OperationRegistry();
            using var ui = new OperationsUi(registry, history); // created before any control: no synchronization context, the test reports
            var (a, endA) = NoticeRig.Start(registry, "a.txt");
            var (b, endB) = NoticeRig.Start(registry, "b.txt");
            using var list = NoticeRig.Live(new OperationsForm(registry, history));
            list.RefreshRows(); // both seen running

            NoticeRig.Finish(a, endA, NoticeRig.Failed);
            NoticeRig.Finish(b, endB, NoticeRig.Succeeded);
            ui.Report(a);
            ui.Report(b);
            list.RefreshRows(); // one refresh sees both ends

            var failure = Strings.OpOutcome(a.Snapshot);
            var success = Strings.OpOutcome(b.Snapshot);
            Assert.Equal([failure, success], rig.Texts);
            Assert.Equal([AutomationNotificationKind.ActionAborted, AutomationNotificationKind.ActionCompleted], rig.Raised.Select(r => r.Kind));
            Assert.All(rig.Raised, r => Assert.Equal(AutomationNotificationProcessing.ImportantAll, r.Processing));
            Assert.Equal([(NoticeKind.Failure, failure), (NoticeKind.BackgroundCompletion, success)], history.Entries.Select(e => (e.Kind, e.Text)));
            Assert.Contains(failure, list.EventsBox.Text);
            Assert.Contains(success, list.EventsBox.Text);
            Assert.Empty(rig.FocusRequests);
        });
    }

    [Fact]
    public void Two_user_requested_results_of_a_module_window_both_stay_readable_in_the_history()
    {
        NoticeRig.Run("pl", rig =>
        {
            var session = NavigationRig.Session();
            using var form = NoticeRig.Live(new NoticeTestModule(session));
            DialogRig.Wait(form.Run("Wynik pierwszy."));
            DialogRig.Wait(form.Run("Wynik drugi."));

            Assert.Equal("Wynik drugi.", form.Status.Text); // the status box shows the latest
            Assert.Equal(
                [(NoticeKind.Result, "Wynik pierwszy.", "Moduł testowy"), (NoticeKind.Result, "Wynik drugi.", "Moduł testowy")],
                session.Notices.Entries.Select(e => (e.Kind, e.Text, e.Source!))); // the history keeps both
            Assert.Equal(["Wynik pierwszy.", "Wynik drugi."], rig.Texts);
        });
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Every_category_and_the_history_texts_exist_in_both_languages(string language)
    {
        NoticeRig.Run(language, _ =>
        {
            var words = Enum.GetValues<NoticeKind>().Select(Strings.NoticeKindWord).ToList();
            Assert.Equal(words.Count, words.Distinct().Count());
            var line = Strings.NoticeLine(new Notice(1, NoticeKind.Failure, "Tekst.", "Pliki", new DateTimeOffset(2026, 11, 21, 10, 5, 7, TimeSpan.Zero)));
            Assert.Contains(Strings.NoticeKindWord(NoticeKind.Failure), line);
            Assert.EndsWith("Pliki: Tekst.", line);
            foreach (var text in new[] { Strings.HistoryLabel, Strings.HistoryName, Strings.HistoryDescription, Strings.HistoryEmpty, Strings.HubHistoryLine(0), Strings.HubHistoryLine(3) })
            {
                Assert.False(string.IsNullOrWhiteSpace(text));
            }

            Assert.EndsWith(".", Strings.HistoryDescription);
            Assert.Contains("3", Strings.HubHistoryLine(3));
            Assert.Contains("Ctrl+Shift+T", Strings.HubHistoryLine(0));
        });
    }

    [Fact]
    public void The_hub_session_box_counts_history_entries_the_user_has_not_seen()
    {
        NoticeRig.Run("pl", _ =>
        {
            var session = NavigationRig.Session();
            var context = SessionContext.Of(session);
            Assert.Contains(Strings.HubHistoryLine(0), MainHubForm.SessionText(session, context));
            session.Notices.Record(NoticeKind.Failure, "x");
            session.Notices.Record(NoticeKind.Warning, "y");
            Assert.Contains(Strings.HubHistoryLine(2), MainHubForm.SessionText(session, context));
            session.Notices.MarkSeen();
            Assert.Contains(Strings.HubHistoryLine(0), MainHubForm.SessionText(session, context));
        });
    }

    [Fact]
    public void Outcomes_of_runs_updates_and_operations_get_their_category()
    {
        Assert.Equal(NoticeKind.BackgroundCompletion, HyperBackupForm.KindOf(HyperBackupRunOutcome.Succeeded));
        Assert.Equal(NoticeKind.Failure, HyperBackupForm.KindOf(HyperBackupRunOutcome.Failed));
        Assert.Equal(NoticeKind.Warning, HyperBackupForm.KindOf(HyperBackupRunOutcome.Unknown));
        Assert.Equal(NoticeKind.Warning, HyperBackupForm.KindOf(HyperBackupRunOutcome.Cancelled));
        Assert.Equal(NoticeKind.Failure, OperationsUi.KindOf(NoticeRig.Snap(OperationState.Failed)));
        Assert.Equal(NoticeKind.Warning, OperationsUi.KindOf(NoticeRig.Snap(OperationState.OutcomeUnknown)));
        Assert.Equal(NoticeKind.Warning, OperationsUi.KindOf(NoticeRig.Snap(OperationState.PartiallySucceeded)));
        Assert.Equal(NoticeKind.Warning, OperationsUi.KindOf(NoticeRig.Snap(OperationState.CancelledConfirmed))); // ended by the session, not asked for
        Assert.Equal(NoticeKind.Result, OperationsUi.KindOf(NoticeRig.Snap(OperationState.CancelledConfirmed, cancelRequested: true)));
        Assert.Equal(NoticeKind.BackgroundCompletion, OperationsUi.KindOf(NoticeRig.Snap(OperationState.Succeeded)));
        Assert.Equal(NoticeKind.Warning, UpdatePanel.StateChangeKind(DsmUpgradeState.Disconnected));
        Assert.Equal(NoticeKind.Warning, UpdatePanel.StateChangeKind(DsmUpgradeState.Reachable)); // answering again is not success
        Assert.Equal(NoticeKind.Progress, UpdatePanel.StateChangeKind(DsmUpgradeState.Installing));
        Assert.Equal(NoticeKind.BackgroundCompletion, UpgradeTrackingUi.KindOf(DsmUpgradeState.Verified));
        Assert.Equal(NoticeKind.Failure, UpgradeTrackingUi.KindOf(DsmUpgradeState.Failed));
        Assert.Equal(NoticeKind.Warning, UpgradeTrackingUi.KindOf(DsmUpgradeState.VerificationRequired));
        Assert.Equal(NoticeKind.Warning, UpgradeTrackingUi.KindOf(DsmUpgradeState.OutcomeUnknown));
    }
}

/// <summary>Transient progress is coalesced and bounded; a result is never delayed and drops a pending "loading".</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class ProgressPacingTests
{
    [Fact]
    public void Frequent_unchanged_progress_is_raised_once()
    {
        NoticeRig.Run("pl", rig =>
        {
            using var form = NoticeRig.Live(new Form());
            Assert.Equal(NoticeDelivery.Deferred, Announcer.Say(form, NoticeKind.Progress, "Postęp: 10%"));
            for (var i = 0; i < 200; i++)
            {
                Assert.Equal(NoticeDelivery.Coalesced, Announcer.Say(form, NoticeKind.Progress, "Postęp: 10%"));
                rig.Time.Advance(TimeSpan.FromMilliseconds(50));
            }

            Assert.Equal(["Postęp: 10%"], rig.Texts);
            Assert.Equal(AutomationNotificationProcessing.CurrentThenMostRecent, rig.Raised[0].Processing);
            Assert.Equal(NoticeDelivery.Coalesced, Announcer.Say(form, NoticeKind.Progress, "Postęp: 10%"));
            rig.Time.Advance(TimeSpan.FromSeconds(10));
            Assert.Single(rig.Raised);
        });
    }

    [Fact]
    public void Changing_progress_is_bounded_and_the_latest_value_wins()
    {
        NoticeRig.Run("pl", rig =>
        {
            using var form = NoticeRig.Live(new Form());
            for (var i = 0; i <= 100; i++) // one step every 100 ms for 10 s
            {
                Announcer.Say(form, NoticeKind.Progress, $"Postęp: {i}%");
                rig.Time.Advance(TimeSpan.FromMilliseconds(100));
            }

            rig.Time.Advance(TimeSpan.FromSeconds(5));
            // 10 s of updates: at most one announcement per interval, the last one is the final value.
            Assert.InRange(rig.Raised.Count, 2, (int)(10.1 / Announcer.ProgressInterval.TotalSeconds) + 2);
            Assert.Equal("Postęp: 100%", rig.Raised[^1].Text);
        });
    }

    [Fact]
    public void A_short_loading_is_not_spoken_when_its_result_comes_first_and_a_result_is_never_delayed()
    {
        NoticeRig.Run("pl", rig =>
        {
            using var form = NoticeRig.Live(new Form());
            var status = NoticeRig.Live(new TextBox());
            form.Controls.Add(status);
            Announcer.Say(status, NoticeKind.Progress, "Wczytywanie…");
            rig.Time.Advance(TimeSpan.FromMilliseconds(200));
            Assert.Equal(NoticeDelivery.Raised, Announcer.Say(status, NoticeKind.Result, "12 pozycji.")); // at once, not after a delay
            Assert.Equal(["12 pozycji."], rig.Texts);

            // A progress right after a result waits for the shield, so it does not talk over the result.
            Announcer.Say(status, NoticeKind.Progress, "Odświeżanie…");
            rig.Time.Advance(Announcer.ProgressDelay);
            Assert.Single(rig.Raised);
            rig.Time.Advance(Announcer.ImportantShield);
            Assert.Equal(["12 pozycji.", "Odświeżanie…"], rig.Texts);

            rig.Time.Advance(TimeSpan.FromSeconds(10));
            Assert.Equal(2, rig.Raised.Count); // the dropped "Wczytywanie…" never comes back
        });
    }

    [Fact]
    public void Each_window_is_paced_on_its_own()
    {
        NoticeRig.Run("pl", rig =>
        {
            using var first = NoticeRig.Live(new Form());
            using var second = NoticeRig.Live(new Form());
            Announcer.Say(first, NoticeKind.Progress, "A");
            Announcer.Say(second, NoticeKind.Progress, "B");
            Announcer.Say(second, NoticeKind.Failure, "B nie powiodło się.");
            rig.Time.Advance(TimeSpan.FromSeconds(5));
            Assert.Equal(["B nie powiodło się.", "A"], rig.Texts);
        });
    }
}

/// <summary>A pause names its effect; an outcome reached while paused is stored without moving the reader.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class PauseSemanticsTests
{
    [Theory]
    [InlineData("pl", "Wstrzymaj odświeżanie", "Wznów odświeżanie")]
    [InlineData("en", "Pause refresh", "Resume refresh")]
    public void Data_polling_pauses_keep_the_required_names_and_presentation_pauses_say_they_pause_the_view(string language, string dataPause, string dataResume)
    {
        NoticeRig.Run(language, _ =>
        {
            using var module = NoticeRig.Live(new NoticeTestModule(NavigationRig.Session()));
            var toggle = module.WindowActions[1];
            Assert.Equal(dataPause, toggle.AccessibleName); // the same pair in every view that reads data from the NAS on a timer
            Assert.Contains(Strings.DataPauseEffect.Trim(), toggle.Description);
            Assert.Equal(dataPause, Strings.TaskPauseName);
            Assert.Equal(dataResume, Strings.CtResumeName);
            if (language == "pl")
            {
                Assert.StartsWith(dataPause, Strings.ViewPauseName); // the required phrase plus its effect: "…widoku"
            }

            Assert.Contains(language == "pl" ? "widoku" : "view", Strings.ViewPauseName);
            Assert.NotEqual(dataPause, Strings.ViewPauseName);

            using var cts = new CancellationTokenSource();
            using var registry = new OperationRegistry();
            var (operation, end) = NoticeRig.Start(registry, "p.txt");
            using var transfer = NoticeRig.Live(new TransferProgressForm("t", cts));
            using var live = NoticeRig.Live(new LiveOperationForm("t", cts));
            using var preview = NoticeRig.Live(new OperationPreviewForm(operation));
            using var list = NoticeRig.Live(new OperationsForm(registry));
            foreach (var pause in new[] { transfer.PauseButton, live.PauseButton, list.PauseButton })
            {
                Assert.Equal(Strings.ViewPauseName, pause.AccessibleName);
                Assert.Equal(Strings.ViewPauseDescription, pause.AccessibleDescription);
            }

            preview.TogglePause();
            list.TogglePause();
            Assert.True(preview.Paused);
            Assert.Equal(Strings.ViewResumeName, list.PauseButton.AccessibleName);
            NoticeRig.Finish(operation, end, NoticeRig.Succeeded);
        });
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void A_data_pause_in_a_window_without_f5_names_the_refresh_button_instead(string language)
    {
        NoticeRig.Run(language, _ =>
        {
            using var session = NavigationRig.Session();
            using var tasks = NavigationRig.Created(new BackgroundTasksForm(new DsmAccess.Core.FileStation.FileStationService(session.Transport)));
            using var details = NavigationRig.Created(new ContainerDetailsForm(session, new ContainerItem("web", "c1", "nginx", "running", null, null, null, false, null, null)));
            var pauses = new[]
            {
                (Button)typeof(BackgroundTasksForm).GetField("_pause", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(tasks)!,
                (Button)typeof(ContainerDetailsForm).GetField("_toggle", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(details)!,
            };
            foreach (var pause in pauses)
            {
                Assert.Equal(Strings.DataPauseEffectButton, pause.AccessibleDescription);
                Assert.DoesNotContain("F5", pause.AccessibleDescription);
            }

            Assert.Contains("F5", Strings.DataPauseEffect); // the windows that do refresh on F5 keep saying so
        });
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Pause_cancel_stop_and_close_preview_are_four_differently_named_commands_with_unique_access_keys(string language)
    {
        NoticeRig.Run(language, _ =>
        {
            using var cts = new CancellationTokenSource();
            using var transfer = NoticeRig.Live(new TransferProgressForm("t", cts));
            using var live = NoticeRig.Live(new LiveOperationForm("t", cts));
            Assert.Equal(Strings.LiveStopName, live.StopButton.AccessibleName);
            Assert.NotEqual(Strings.TransferCancelName, live.StopButton.AccessibleName); // stopping the following is not a transfer cancellation
            Assert.Equal(Strings.LiveStopDescription, live.StopButton.AccessibleDescription);
            var names = new[] { Strings.ViewPauseName, Strings.TransferCancelName, Strings.LiveStopName, Strings.TransferCloseName, Strings.CtPauseName };
            Assert.Equal(names.Length, names.Distinct().Count());
            foreach (Form form in new Form[] { transfer, live })
            {
                Assert.Empty(NavigationRig.Duplicates(NavigationRig.FormAccessKeys(form)));
                (form as TransferProgressForm)?.TogglePause();
                (form as LiveOperationForm)?.TogglePause();
                Assert.Empty(NavigationRig.Duplicates(NavigationRig.FormAccessKeys(form)));
            }

            using var registry = new OperationRegistry();
            var (operation, end) = NoticeRig.Start(registry, "k.txt");
            using var preview = NoticeRig.Live(new OperationPreviewForm(operation));
            Assert.Empty(NavigationRig.Duplicates(NavigationRig.FormAccessKeys(preview)));
            using var list = NoticeRig.Live(new OperationsForm(registry, new NoticeHistory()));
            var keys = NavigationRig.FormAccessKeys(list);
            foreach (var added in new[] { Strings.HistoryLabel, Strings.OpsMessageLabel, Strings.ViewPause })
            {
                Assert.Single(keys, k => k.Key == Mnemonics.Of(added)); // the new history, message and pause keys are not shared
            }

            NoticeRig.Finish(operation, end, NoticeRig.Succeeded);
        });
    }

    [Fact]
    public void An_important_failure_during_a_paused_preview_is_stored_at_the_end_announced_and_recorded_without_moving_the_reader()
    {
        NoticeRig.Run("pl", rig =>
        {
            var history = new NoticeHistory();
            using var registry = new OperationRegistry();
            using var ui = new OperationsUi(registry, history);
            var (operation, end) = NoticeRig.Start(registry, "raport.pdf");
            using var preview = NoticeRig.Live(new OperationPreviewForm(operation));
            preview.Tick();
            preview.TogglePause();
            var status = preview.StatusBox;
            var paused = status.Text;
            var line = status.GetFirstCharIndexFromLine(1);
            status.Select(line, 4);

            NoticeRig.Finish(operation, end, NoticeRig.Failed);
            preview.Tick();
            ui.Report(operation);

            var outcome = Strings.OpOutcome(operation.Snapshot);
            Assert.StartsWith(paused, status.Text, StringComparison.Ordinal);
            Assert.EndsWith(outcome, status.Text, StringComparison.Ordinal);
            Assert.Equal((line, 4), (status.SelectionStart, status.SelectionLength));
            Assert.Equal([outcome], rig.Texts);
            Assert.Equal(AutomationNotificationKind.ActionAborted, rig.Raised[0].Kind);
            Assert.Equal((NoticeKind.Failure, outcome), (history.Entries.Single().Kind, history.Entries.Single().Text));
            Assert.Empty(rig.FocusRequests);
        });
    }

    [Fact]
    public void A_paused_operation_list_still_announces_an_ended_operation_but_keeps_its_rows_and_details()
    {
        NoticeRig.Run("pl", rig =>
        {
            using var registry = new OperationRegistry();
            var (operation, end) = NoticeRig.Start(registry, "c.txt");
            using var list = NoticeRig.Live(new OperationsForm(registry, new NoticeHistory()));
            list.RefreshRows();
            var rows = list.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<ListView>().Single();
            var before = rows.Items[0].SubItems[2].Text;
            list.TogglePause();

            NoticeRig.Finish(operation, end, NoticeRig.Failed);
            list.RefreshRows();

            Assert.Equal(before, rows.Items[0].SubItems[2].Text); // the view is paused
            Assert.Equal([Strings.OpOutcome(operation.Snapshot)], rig.Texts); // the outcome is not lost
        });
    }

    [Fact]
    public void A_paused_transfer_and_package_window_keep_the_reading_position_when_the_outcome_arrives()
    {
        NoticeRig.Run("en", rig =>
        {
            using var cts = new CancellationTokenSource();
            using var transfer = NoticeRig.Live(new TransferProgressForm("t", cts));
            using var live = NoticeRig.Live(new LiveOperationForm("t", cts));
            foreach (var (status, pause, complete) in new (TextBox, Action, Action<string>)[]
            {
                (transfer.StatusBox, transfer.TogglePause, m => transfer.Complete(m, false)),
                (live.StatusBox, live.TogglePause, m => live.Complete(m, false)),
            })
            {
                status.Text = "File 1 of 2" + Environment.NewLine + "10 MB of 20 MB";
                pause();
                var before = status.Text;
                status.Select(3, 2);
                complete("It failed.");
                Assert.Equal(before + Environment.NewLine + "It failed.", status.Text);
                Assert.Equal((3, 2), (status.SelectionStart, status.SelectionLength));
            }

            // Not paused and not being read: the outcome replaces the progress text.
            using var other = NoticeRig.Live(new TransferProgressForm("t", cts));
            other.Complete("Done.", true);
            Assert.Equal("Done.", other.StatusBox.Text);
            Assert.Empty(rig.FocusRequests);
        });
    }
}

/// <summary>Automatic results never take the focus; a closed preview is no reason for a modal message.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class NonStealingFocusTests
{
    [Fact]
    public void User_typing_while_another_operation_finishes_keeps_focus_text_and_selection_and_no_message_box_opens()
    {
        NoticeRig.Run("pl", rig =>
        {
            var session = NavigationRig.Session();
            var (operation, end) = NoticeRig.Start(session.Operations, "d.txt");
            using var module = NoticeRig.Live(new NoticeTestModule(session));
            module.SearchBox.Text = "rapo";
            module.SearchBox.Select(2, 1);
            var status = module.Status.Text;

            NoticeRig.Finish(operation, end, NoticeRig.Failed);
            Assert.Equal(OutcomePresenter.Background, session.OperationsUi.Presenter(operation));
            session.OperationsUi.Report(operation); // a modal message here would block this test thread

            Assert.Equal(("rapo", 2, 1), (module.SearchBox.Text, module.SearchBox.SelectionStart, module.SearchBox.SelectionLength));
            Assert.Equal(status, module.Status.Text);
            Assert.Empty(rig.FocusRequests);
            Assert.Equal(NoticeKind.Failure, session.Notices.Entries.Single().Kind);
            Assert.Equal(Strings.OpKind(OperationKind.Download), session.Notices.Entries.Single().Source);
        });
    }

    [Fact]
    public void Completing_a_transfer_a_package_operation_or_a_preview_requests_no_focus()
    {
        NoticeRig.Run("pl", rig =>
        {
            using var cts = new CancellationTokenSource();
            using var transfer = NoticeRig.Live(new TransferProgressForm("t", cts));
            using var live = NoticeRig.Live(new LiveOperationForm("t", cts));
            transfer.Complete("Gotowe.", true);
            live.Complete("Nie powiodło się.", false);
            using var registry = new OperationRegistry();
            var (operation, end) = NoticeRig.Start(registry, "e.txt");
            using var preview = NoticeRig.Live(new OperationPreviewForm(operation));
            preview.Tick();
            NoticeRig.Finish(operation, end, NoticeRig.Succeeded);
            preview.Tick();

            Assert.Empty(rig.FocusRequests);
            Assert.False(transfer.CancelButtonControl.Enabled);
            Assert.False(live.StopButton.Enabled);
            Assert.Equal([Strings.OpOutcome(operation.Snapshot)], rig.Texts); // the preview announces its outcome
        });
    }

    [Fact]
    public void Initial_focus_is_skipped_when_the_user_moved_it_and_given_otherwise()
    {
        Sta.Run(() =>
        {
            using var form = new Form();
            var list = new ListView();
            var search = new TextBox();
            var panel = new Panel();
            var inner = new TextBox();
            panel.Controls.Add(inner);
            form.Controls.AddRange([list, search, panel]);

            Assert.False(UiFocus.UserMoved(null, list, list));
            Assert.False(UiFocus.UserMoved(list, list, list));
            Assert.True(UiFocus.UserMoved(search, list, list));
            Assert.False(UiFocus.UserMoved(inner, panel, list)); // still inside where the view put the focus
            Assert.False(UiFocus.UserMoved(search, list, search));
        });
    }

    [Fact]
    public void A_package_window_closed_before_the_failure_gets_an_announcement_and_a_history_entry_instead_of_a_message()
    {
        NoticeRig.Run("pl", rig =>
        {
            var session = NavigationRig.Session();
            using var owner = NoticeRig.Live(ModuleWindow.Prepare(new Form { Text = "Centrum pakietów" }, session));
            using var cts = new CancellationTokenSource();
            var progress = NoticeRig.Live(new LiveOperationForm("Instalacja", cts));
            progress.Dispose(); // "Zamknij podgląd" before the end

            var shown = LiveOperationForm.Present(progress, owner, "Instalacja", new OperationOutcome(false, "Instalacja nie powiodła się.", false));

            Assert.Equal(LiveOutcomeShown.Announced, shown);
            Assert.Equal(["Instalacja nie powiodła się."], rig.Texts);
            Assert.Equal(AutomationNotificationKind.ActionAborted, rig.Raised[0].Kind);
            Assert.Same(owner, rig.Raised[0].Control);
            Assert.Equal((NoticeKind.Failure, "Instalacja"), (session.Notices.Entries.Single().Kind, session.Notices.Entries.Single().Source!));
            Assert.Empty(rig.FocusRequests);
        });
    }

    [Fact]
    public void A_package_window_that_is_open_but_not_focused_announces_the_failure_in_its_status_box()
    {
        NoticeRig.Run("pl", rig =>
        {
            var session = NavigationRig.Session();
            using var owner = NoticeRig.Live(ModuleWindow.Prepare(new Form(), session));
            using var cts = new CancellationTokenSource();
            using var progress = NoticeRig.Live(new LiveOperationForm("Pobieranie obrazu", cts));

            // Never shown: not visible, so it is treated like a closed preview; the text is still stored in its status box.
            var shown = LiveOperationForm.Present(progress, owner, "Pobieranie obrazu", new OperationOutcome(false, "Pobieranie nie powiodło się.", false));

            Assert.Equal(LiveOutcomeShown.Announced, shown);
            Assert.EndsWith("Pobieranie nie powiodło się.", progress.StatusBox.Text);
            Assert.Single(session.Notices.Entries);
        });
    }

    [Fact]
    public void An_operation_whose_preview_was_closed_before_its_failure_is_a_background_outcome_recorded_once()
    {
        NoticeRig.Run("en", rig =>
        {
            var history = new NoticeHistory();
            using var registry = new OperationRegistry();
            using var ui = new OperationsUi(registry, history);
            var (operation, end) = NoticeRig.Start(registry, "f.txt");
            var preview = NoticeRig.Live(new OperationPreviewForm(operation)); // never shown; closed before the end
            preview.Dispose();
            Assert.False(ui.IsPreviewVisible(operation));

            NoticeRig.Finish(operation, end, NoticeRig.Failed);
            Assert.Equal(OutcomePresenter.Background, ui.Presenter(operation));
            ui.Report(operation); // a modal message here would block this test thread
            ui.Report(operation); // a repeated report of the same end is the same entry

            var entry = Assert.Single(history.Entries);
            Assert.Equal((NoticeKind.Failure, Strings.OpOutcome(operation.Snapshot)), (entry.Kind, entry.Text));
            Assert.Empty(rig.FocusRequests);
        });
    }
}

/// <summary>Nothing depends on whether a screen reader runs or the notification API exists.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class NotificationFallbackTests
{
    [Fact]
    public void An_unsupported_notification_api_leaves_the_text_in_the_focusable_status_box_and_the_history()
    {
        NoticeRig.Run("pl", rig =>
        {
            rig.Throw = new NotSupportedException();
            var session = NavigationRig.Session();
            using var form = NoticeRig.Live(new NoticeTestModule(session));
            DialogRig.Wait(form.Run("Zapisano."));

            Assert.Equal("Zapisano.", form.Status.Text);
            Assert.True(form.Status is { ReadOnly: true, TabStop: true });
            Assert.Equal("Zapisano.", session.Notices.Entries.Single().Text);
            Assert.Equal(NoticeDelivery.Unsupported, Announcer.Say(form.Status, NoticeKind.Failure, "x"));
            rig.Throw = new EntryPointNotFoundException();
            Assert.Equal(NoticeDelivery.Unsupported, Announcer.Say(form.Status, NoticeKind.Failure, "y"));
        });
    }

    [Fact]
    public void With_no_screen_reader_listening_names_statuses_and_the_history_are_the_same()
    {
        NoticeRig.Run("pl", rig =>
        {
            rig.Answer = false; // the framework raised nothing (no UIA client)
            var session = NavigationRig.Session();
            using var form = NoticeRig.Live(new NoticeTestModule(session));
            var names = NavigationRig.All(form).Select(c => c.AccessibleName).ToList();
            DialogRig.Wait(form.Run("Zapisano."));

            Assert.Equal(NoticeDelivery.NotDelivered, Announcer.Say(form.Status, NoticeKind.Result, "z"));
            Assert.Equal("Zapisano.", form.Status.Text);
            Assert.Single(session.Notices.Entries);
            Assert.Equal(names, NavigationRig.All(form).Select(c => c.AccessibleName));
            Assert.Equal(Strings.ToolsStatusName, form.Status.AccessibleName);
        });
    }

    [Fact]
    public void The_real_notification_api_without_a_listener_does_not_throw()
    {
        Sta.Run(() =>
        {
            using var form = NoticeRig.Live(new Form());
            var delivery = Announcer.Say(form, NoticeKind.Failure, "Bez czytnika ekranu.");
            Assert.Contains(delivery, new[] { NoticeDelivery.Raised, NoticeDelivery.NotDelivered, NoticeDelivery.Unsupported });
        });
    }

    [Fact]
    public void Appending_to_a_history_box_keeps_the_caret_and_the_selection()
    {
        Sta.Run(() =>
        {
            using var form = new Form();
            var box = NoticeRig.Live(DialogUi.ReadOnlyText("h", true, 100));
            form.Controls.Add(box);
            box.MaxLength = 0;
            box.Text = "a" + Environment.NewLine + "b";
            box.Select(1, 2);
            for (var i = 0; i < 300; i++)
            {
                DialogUi.AppendLine(box, new string('x', 120));
            }

            Assert.Equal((1, 2), (box.SelectionStart, box.SelectionLength));
            Assert.Equal(302, box.Lines.Length);
            Assert.True(box.TextLength > short.MaxValue); // MaxLength 0: nothing was cut at 32,767
        });
    }
}

/// <summary>A flood of terminal output raises no notification and moves no focus; the end of the session is said once.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class TerminalAnnouncementTests
{
    private static readonly TerminalSessionInfo Main = new("web", "web");

    /// <summary>Opens on this (STA) thread, as the scripted sockets answer synchronously; outside the test method (xUnit1031).</summary>
    private static void OpenNow(ContainerTerminalSession session) => session.OpenAsync().GetAwaiter().GetResult();

    [Fact]
    public async Task A_terminal_output_flood_raises_no_notification_and_the_remote_end_is_announced_once_without_moving_the_focus()
    {
        var time = new ManualTimeProvider();
        var transport = new DsmTransport(new DsmEndpoint(true, "nas.local", 5001), new FakeNas());
        transport.AdoptSession("sid", null);
        var monitors = new List<ScriptedTerminalSocket>();
        var terminals = new List<ScriptedTerminalSocket>();
        var terminal = new ContainerTerminalSession(transport, "web",
            new TerminalTexts(l => "You: " + l, "Terminal:", "Control-C") { HistoryTrimmed = "[trimmed]", FrameDropped = b => $"[dropped {b}]" },
            new TerminalTimings { CorrelationSettle = TimeSpan.Zero },
            (role, _, emit) =>
            {
                var socket = new ScriptedTerminalSocket(role, emit);
                (role == TerminalRole.Monitor ? monitors : terminals).Add(socket);
                return socket;
            },
            time);
        try
        {
            NoticeRig.Run("pl", rig =>
            {
                var session = NavigationRig.Session();
                using var form = NoticeRig.Live(new ContainerTerminalForm(session, "web", terminal));
                // Awaits inside the session must not wait for this thread's message loop (nobody pumps it here); the window's own updates
                // are applied by the test.
                SynchronizationContext.SetSynchronizationContext(null);
                OpenNow(terminal);
                monitors[^1].Emit(new TerminalSessions([Main]));
                monitors[^1].Emit(new TerminalCreated(true));
                monitors[^1].Emit(new TerminalSessions([Main, new TerminalSessionInfo("x1", "sh")]));
                terminals[^1].Emit(new TerminalEntered(true));
                terminals[^1].Emit(new TerminalAttached(TerminalCodes.AttachSucceeded));
                terminals[^1].Emit(new TerminalOutput(terminal.CurrentReadyMarker + "\r\n"));
                form.ApplyLatestForTests();
                Assert.Equal(TerminalPhase.Running, terminal.Snapshot.Phase);

                var line = new string('o', 180) + "\r\n";
                for (var i = 0; i < 10_000; i++)
                {
                    terminals[^1].Emit(new TerminalOutput(line));
                    if (i % 500 == 0)
                    {
                        form.ApplyLatestForTests();
                    }
                }

                form.ApplyLatestForTests();
                Assert.Empty(rig.Raised); // output itself is never announced
                Assert.Empty(rig.FocusRequests); // the session was not opened by the window here, so not even the initial focus
                Assert.InRange(form.HistoryBox.TextLength, 1, TerminalOutputLimits.Default.MaximumCharacters + 200);
                Assert.Equal(Strings.CtTermHistoryDescription, form.HistoryBox.AccessibleDescription); // the follow rule is stated

                // The view is paused; then the session ends elsewhere: the end is still stored in the state box, announced once and recorded,
                // while the history box the user may be reading does not change.
                Assert.Equal(Strings.ViewPauseName, form.PauseButton.AccessibleName);
                form.TogglePause();
                Assert.Equal(Strings.ViewResumeName, form.PauseButton.AccessibleName);
                var history = form.HistoryBox.Text;
                terminals[^1].Emit(new TerminalOutput("more output\r\n"));
                monitors[^1].Emit(new TerminalSessions([Main])); // the session left the list: ended elsewhere
                form.ApplyLatestForTests();
                form.ApplyLatestForTests();

                Assert.Equal(TerminalPhase.Ended, terminal.Snapshot.Phase);
                var said = Assert.Single(rig.Raised);
                Assert.Equal(form.StateBox.Text, said.Text);
                Assert.Equal(AutomationNotificationProcessing.ImportantAll, said.Processing);
                Assert.Equal((NoticeKind.Warning, said.Text), (session.Notices.Entries.Single().Kind, session.Notices.Entries.Single().Text));
                Assert.Equal(history, form.HistoryBox.Text);
                Assert.Empty(rig.FocusRequests);
            });
        }
        finally
        {
            var disposing = terminal.DisposeAsync().AsTask();
            for (var i = 0; i < 500 && !disposing.IsCompleted; i++)
            {
                time.Advance(TimeSpan.FromSeconds(5));
                await Task.Delay(10);
            }

            Assert.True(disposing.IsCompleted, "the terminal cleanup did not finish although the clock was advanced");
            await disposing;
            transport.Dispose();
        }
    }
}
