using DsmAccess.Core.Containers;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Base of one Container Manager tab: a details list, a read-only status box and a button row. Panels live as long as the form so
/// selection and scroll position survive tab switches. A live panel owns a 5 s timer and the mandatory pause/resume toggle;
/// refreshes update rows in place so a screen reader cursor does not jump.
/// </summary>
internal abstract class ContainerPanel : UserControl
{
    public const int RefreshSeconds = 5;

    private readonly CancellationTokenSource _lifetime = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = RefreshSeconds * 1000 };
    private bool _autoRefresh;
    private bool _hasAutoRefresh;
    private bool _ticking;

    protected ContainerPanel(AppSession session)
    {
        Session = session;
        Service = new ContainerService(session.Transport);
        Dock = DockStyle.Fill;
        StatusBox = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);
        _timer.Tick += async (_, _) => await TickAsync();
    }

    protected AppSession Session { get; }

    protected ContainerService Service { get; }

    protected TextBox StatusBox { get; }

    protected CancellationToken Token => _lifetime.Token;

    /// <summary>True while an operation runs; automatic refresh is skipped and buttons are disabled meanwhile.</summary>
    protected bool Busy { get; private set; }

    /// <summary>The pause/resume button of a live panel (null for panels without automatic refresh).</summary>
    protected Button? Toggle { get; private set; }

    public abstract string Title { get; }

    /// <summary>True for panels whose data can change elsewhere (images), so they reload every time their tab is shown.</summary>
    public virtual bool ReloadOnActivate => false;

    /// <summary>Loads the data. <paramref name="manual"/> false is the silent timer path: rows are updated in place.</summary>
    protected abstract Task RefreshAsync(bool manual);

    protected virtual void OnBusyChanged()
    {
    }

    public Task LoadAsync() => RefreshAsync(manual: true);

    public abstract void FocusMain();

    /// <summary>Called when the tab becomes (in)visible: the timer only runs while the tab is shown.</summary>
    public void SetActive(bool active) => _timer.Enabled = active && _autoRefresh && _hasAutoRefresh;

    protected void SetStatus(string text) => DialogUi.ReplaceText(StatusBox, text); // keeps the caret's line while the user reads it

    /// <summary>Creates the "Wstrzymaj odświeżanie" toggle; refreshing starts on.</summary>
    protected Button EnableAutoRefresh()
    {
        _hasAutoRefresh = true;
        _autoRefresh = true;
        Toggle = DialogUi.Action(Strings.CtPause, Strings.CtPauseName, Strings.DataPauseEffect);
        Toggle.Click += (_, _) => SetAutoRefresh(!_autoRefresh);
        return Toggle;
    }

    private void SetAutoRefresh(bool on)
    {
        _autoRefresh = on;
        _timer.Enabled = on && Visible;
        Toggle!.Text = on ? Strings.CtPause : Strings.CtResume;
        Toggle.AccessibleName = on ? Strings.CtPauseName : Strings.CtResumeName;
        SetStatus(on ? Strings.CtAutoOn : Strings.CtAutoOff);
    }

    private async Task TickAsync()
    {
        if (!_autoRefresh || Busy || _ticking || !Visible || IsDisposed)
        {
            return;
        }

        _ticking = true;
        try
        {
            await RefreshAsync(manual: false);
        }
        finally
        {
            _ticking = false;
        }
    }

    protected static string Err(Exception ex) => FileStationForm.ErrorText(ex);

    /// <summary>Stacks the controls top to bottom with contiguous tab indexes; <paramref name="fill"/> takes the remaining height.</summary>
    protected void Arrange(Control? fill, params Control[] ordered)
    {
        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = ordered.Length, Dock = DockStyle.Fill, Padding = new Padding(4) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < ordered.Length; i++)
        {
            layout.RowStyles.Add(ordered[i] == fill ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            ordered[i].TabIndex = i;
            layout.Controls.Add(ordered[i], 0, i);
        }

        Controls.Add(layout);
    }

    /// <summary>
    /// Runs a user-requested operation: failures are modal (they stay until dismissed), cancellation is silent, a closed form is ignored.
    /// Afterwards the list is reloaded and the outcome message stays in the status box. Returns true on success.
    /// </summary>
    protected async Task<bool> RunAsync(Func<Task<string>> operation, Func<Exception, string>? failure = null)
    {
        if (Busy)
        {
            return false;
        }

        SetBusy(true);
        string message;
        var ok = false;
        try
        {
            message = await operation();
            ok = true;
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            message = failure?.Invoke(ex) ?? Strings.OperationFailed(Err(ex));
            SetStatus(message);
            SessionWindows.NoticesOf(FindForm())?.Record(NoticeKind.Failure, message, Title); // kept in the session's history
            DialogUi.ShowError(FindForm(), Title, message);
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (!IsDisposed)
            {
                SetBusy(false);
            }
        }

        if (IsDisposed)
        {
            return ok;
        }

        await RefreshAsync(manual: false);
        if (ok)
        {
            Result(message);
        }
        else
        {
            SetStatus(message);
        }

        return ok;
    }

    /// <summary>A result the user asked for: status box, announcement and an entry of the session's history.</summary>
    private void Result(string message)
    {
        SetStatus(message);
        DialogUi.Announce(StatusBox, message, NoticeKind.Result);
        SessionWindows.NoticesOf(FindForm())?.Record(NoticeKind.Result, message, Title);
    }

    /// <summary>
    /// The commit of a form that stays open while the request runs: a failure leaves every typed value in the window and the message says
    /// whether the change certainly did not happen or may have.
    /// </summary>
    protected Func<IReadOnlyDictionary<string, object>, CancellationToken, Task<SaveOutcome>> Commit(
        Func<IReadOnlyDictionary<string, object>, CancellationToken, Task> mutation, Func<Exception, string>? failure = null, Func<Exception, string?>? focus = null) =>
        SaveOutcome.Commit(Token, mutation, ex => failure?.Invoke(ex) ?? Strings.OperationFailed(Err(ex)), focus);

    /// <summary>After a form saved its change: the list is read again and the message stays in the status box.</summary>
    protected async Task AfterSavedAsync(string message)
    {
        if (IsDisposed)
        {
            return;
        }

        await RefreshAsync(manual: false);
        Result(message);
    }

    private void SetBusy(bool busy)
    {
        Busy = busy;
        OnBusyChanged();
    }

    /// <summary>Loads data; failures are shown inline (a refresh is not an explicit operation). Returns null on failure or cancellation.</summary>
    protected async Task<T?> TryLoadAsync<T>(Func<CancellationToken, Task<T>> load)
        where T : class
    {
        try
        {
            return await load(Token);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            SetStatus(Strings.CtLoadFailed(Err(ex)));
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    protected bool ConfirmDestructive(string title, string message, string actionText) =>
        ConfirmDialog.Confirm(FindForm()!, title, message, actionText, destructive: true);

    protected static bool Matches(string text, string query) =>
        query.Length == 0 || System.Globalization.CultureInfo.CurrentCulture.CompareInfo.IndexOf(
            text, query, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;

    protected static ContextMenuStrip BuildContextMenu(params (string Text, Button Button)[] items)
    {
        var menu = new ListContextMenu();
        foreach (var (text, button) in items)
        {
            var item = new ToolStripMenuItem(text) { AccessibleName = Strings.Plain(text) };
            item.Click += (_, _) => button.PerformClick();
            menu.Items.Add(item);
        }

        menu.Opening += (_, _) =>
        {
            for (var i = 0; i < items.Length; i++)
            {
                menu.Items[i].Enabled = items[i].Button.Enabled;
            }
        };
        return menu;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _timer.Dispose();
            _lifetime.Cancel();
            _lifetime.Dispose();
        }

        base.Dispose(disposing);
    }
}
