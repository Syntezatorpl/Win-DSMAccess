using System.Drawing;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Operations;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// A window disposed without being closed (for example after an exception between its creation and ShowDialog) releases what it holds, as a
/// closed one does: a module window stops its refresh timer and cancels its operations, the hub unsubscribes from the session, and nothing keeps
/// the window alive (a running refresh timer kept every such module window, and the session's events kept the hub). The
/// progress windows (operation, transfer, operation preview) start their timer with their first handle, so one whose Show failed before it got a
/// handle, and that nobody disposes, is not kept alive either. The windows get their handles but are never shown.
/// </summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class WindowDisposalTests
{
    [Fact]
    public void The_hub_and_every_module_window_disposed_without_being_closed_can_be_collected()
    {
        NoticeRig.Run("pl", rig =>
        {
            using var session = NavigationRig.Session();
            var windows = new List<(string Name, WeakReference Window)> { CreateAndDispose(() => new MainHubForm(session)) };
            foreach (var item in HubCatalog.Available(session.Capabilities))
            {
                windows.Add(CreateAndDispose(() => MainHubForm.CreateWindow(item.Entry, session)));
            }

            Assert.True(windows.Count > 10, $"only {windows.Count} windows");
            rig.Raised.Clear(); // the rig's own records must not be what keeps a window
            rig.FocusRequests.Clear();
            Collect();

            // The session is still alive, as it is after a hub or a module window closes.
            Assert.Empty(windows.Where(w => w.Window.IsAlive).Select(w => w.Name));
            GC.KeepAlive(session);
        });
    }

    [Fact]
    public void A_module_window_cancels_its_operations_when_it_is_closed_and_when_it_is_only_disposed()
    {
        NoticeRig.Run("pl", _ =>
        {
            using var session = NavigationRig.Session();

            CancellationToken closedToken;
            using (var closed = NoticeRig.Live(new ProbeWindow(session)))
            {
                closedToken = closed.Lifetime;
                closed.Close();
                Assert.True(closedToken.IsCancellationRequested, "cancelled when the window closes");
            } // disposed after it closed: released once, nothing is thrown

            var disposed = NoticeRig.Live(new ProbeWindow(session));
            var disposedToken = disposed.Lifetime;
            disposed.Dispose();
            Assert.True(disposedToken.IsCancellationRequested, "cancelled when the window is disposed without being closed");
            disposed.Dispose(); // a second Dispose is harmless
        });
    }

    [Fact]
    public void A_progress_window_that_was_never_shown_or_was_disposed_without_being_closed_can_be_collected()
    {
        NoticeRig.Run("pl", rig =>
        {
            using var cts = new CancellationTokenSource();
            using var registry = new OperationRegistry();
            var (operation, end) = NoticeRig.Start(registry, "p.txt");
            var factories = new Func<Form>[]
            {
                () => new LiveOperationForm("t", cts),
                () => new TransferProgressForm("t", cts),
                () => new OperationPreviewForm(operation),
            };

            var neverShown = new List<(string Name, bool HadHandle, WeakReference Window)>();
            var disposed = new List<(string Name, WeakReference Window)>();
            foreach (var create in factories)
            {
                neverShown.Add(CreateOnly(create));
                disposed.Add(CreateAndDispose(create));
            }

            // The state after a Show that failed before the window got a handle (for example with a disposed owner): nothing disposes the window.
            Assert.All(neverShown, w => Assert.False(w.HadHandle, w.Name + " has a handle before it is shown"));
            rig.Raised.Clear();
            rig.FocusRequests.Clear();
            Collect();

            // The operation and the token source are still alive, as they are while their work runs.
            var alive = neverShown.Where(w => w.Window.IsAlive).Select(w => w.Name + " (never shown)")
                .Concat(disposed.Where(w => w.Window.IsAlive).Select(w => w.Name + " (disposed without being closed)"))
                .ToList();
            Assert.True(alive.Count == 0, "still alive: " + string.Join(", ", alive));
            NoticeRig.Finish(operation, end, NoticeRig.Succeeded);
        });
    }

    [Fact]
    public void A_progress_window_with_a_handle_still_applies_its_updates_through_the_timer()
    {
        NoticeRig.Run("pl", _ =>
        {
            using var cts = new CancellationTokenSource();
            using var registry = new OperationRegistry();
            var (operation, end) = NoticeRig.Start(registry, "p.txt");
            using var live = NoticeRig.Live(new LiveOperationForm("t", cts));
            using var transfer = NoticeRig.Live(new TransferProgressForm("t", cts));
            using var preview = NoticeRig.Live(new OperationPreviewForm(operation));
            var transferBefore = transfer.StatusBox.Text;
            var previewBefore = preview.StatusBox.Text;

            live.Report("Krok 2 z 3", 0.5);
            transfer.Report(new FileTransferStatus("a.txt", 10, 100, 10, 100, 1, 1));
            NoticeRig.Finish(operation, end, NoticeRig.Succeeded);

            // Nothing calls the refresh methods here: only the 500 ms timers, dispatched by the message loop of this thread.
            Assert.True(
                PumpUntil(() => live.StatusBox.Text == "Krok 2 z 3" && transfer.StatusBox.Text != transferBefore && preview.StatusBox.Text != previewBefore,
                    TimeSpan.FromSeconds(10)),
                $"live: '{live.StatusBox.Text}', transfer: '{transfer.StatusBox.Text}', preview: '{preview.StatusBox.Text}'");
        });
    }

    /// <summary>Creates the window with its handles, disposes it without closing it and keeps only a weak reference (never inlined, so no local keeps it).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (string Name, WeakReference Window) CreateAndDispose(Func<Form> create)
    {
        var window = NoticeRig.Live(create());
        var name = window.GetType().Name;
        window.Dispose();
        return (name, new WeakReference(window));
    }

    /// <summary>Creates the window without a handle and neither shows nor disposes it; keeps only a weak reference.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (string Name, bool HadHandle, WeakReference Window) CreateOnly(Func<Form> create)
    {
        var window = create();
        return (window.GetType().Name, window.IsHandleCreated, new WeakReference(window));
    }

    private static void Collect()
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        GC.Collect();
    }

    /// <summary>Runs this thread's message loop (no window is shown, no input is sent) until <paramref name="condition"/> holds.</summary>
    private static bool PumpUntil(Func<bool> condition, TimeSpan limit)
    {
        var stop = Environment.TickCount64 + (long)limit.TotalMilliseconds;
        while (!condition())
        {
            if (Environment.TickCount64 > stop)
            {
                return false;
            }

            Application.DoEvents();
            Thread.Sleep(20);
        }

        return true;
    }

    /// <summary>The smallest module window with a refresh timer (5 s); its lifetime token is captured before it is closed or disposed.</summary>
    private sealed class ProbeWindow(AppSession session) : ModuleFormBase(
        session, "Probe", new Size(480, 360), 5, "Wczytywanie…", "&Szukaj:", "Szukaj", "&Lista:", "Lista", "Lista testowa", false, ("Nazwa", 200))
    {
        public CancellationToken Lifetime => Token;

        protected override Task RefreshAsync(bool manual) => Task.CompletedTask;

        protected override void UpdateActionStates()
        {
        }
    }
}
