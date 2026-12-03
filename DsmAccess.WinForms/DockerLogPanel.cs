using DsmAccess.Core.Containers;

namespace DsmAccess.WinForms;

/// <summary>
/// Container Manager event log: level filter, server-side search (debounced), live refresh with a pause toggle, export as CSV or HTML
/// (atomic download) and clearing.
/// </summary>
internal sealed class DockerLogPanel : ContainerPanel
{
    private readonly ComboBox _level = new();
    private readonly TextBox _search = new();
    private readonly ListView _list;
    private readonly TextBox _detail;
    private readonly Button _exportCsv;
    private readonly Button _exportHtml;
    private readonly Button _clear;
    private readonly Button _refresh;
    private readonly System.Windows.Forms.Timer _debounce = new() { Interval = 350 };
    private int _count;

    public DockerLogPanel(AppSession session)
        : base(session)
    {
        _level.DropDownStyle = ComboBoxStyle.DropDownList;
        _level.AccessibleName = Strings.CtLogLevelName;
        _level.Dock = DockStyle.Fill;
        _level.Items.AddRange([Strings.CtLogAll, Strings.CtLogInfo, Strings.CtLogWarning, Strings.CtLogError]);
        _level.SelectedIndex = 0;
        _search.AccessibleName = Strings.CtLogSearchName;
        _search.AccessibleDescription = Strings.CtLogSearchDescription;
        _search.Dock = DockStyle.Fill;
        _list = DialogUi.Table(
            Strings.CtLogListName, null, false,
            (Strings.CtColTime, 160), (Strings.CtColLevel, 110), (Strings.CtColUser, 120), (Strings.CtColEvent, 460));
        _detail = DialogUi.ReadOnlyText(Strings.CtLogDetailName, true, 80);
        _detail.Height = 80;
        _exportCsv = DialogUi.Action(Strings.CtLogExportCsv, Strings.CtLogExportCsvName, Strings.CtLogExportNote);
        _exportHtml = DialogUi.Action(Strings.CtLogExportHtml, Strings.CtLogExportHtmlName, Strings.CtLogExportNote);
        _clear = DialogUi.Action(Strings.CtLogClear, Strings.CtLogClearName);
        _refresh = DialogUi.Action(Strings.CtRefresh, Strings.CtRefreshName);
        var toggle = EnableAutoRefresh();

        _level.SelectedIndexChanged += async (_, _) => await RefreshAsync(manual: true);
        _search.TextChanged += (_, _) =>
        {
            _debounce.Stop();
            _debounce.Start();
        };
        _search.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = e.SuppressKeyPress = true;
                _debounce.Stop();
                await RefreshAsync(manual: true);
            }
        };
        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            await RefreshAsync(manual: false);
        };
        _list.SelectedIndexChanged += (_, _) => ShowDetail();
        _exportCsv.Click += async (_, _) => await ExportAsync("csv");
        _exportHtml.Click += async (_, _) => await ExportAsync("html");
        _clear.Click += async (_, _) => await ClearAsync();
        _refresh.Click += async (_, _) => await RefreshAsync(manual: true);

        Arrange(
            _list,
            DialogUi.Caption(Strings.CtLogLevelLabel), _level, DialogUi.Caption(Strings.CtSearchLabel), _search, DialogUi.Caption(Strings.CtLogListLabel), _list,
            DialogUi.Caption(Strings.CtLogDetailLabel), _detail, DialogUi.Caption(Strings.CtStatusLabel), StatusBox,
            DialogUi.ButtonRow(_exportCsv, _exportHtml, _clear, _refresh, toggle));
        UpdateButtons();
    }

    public override string Title => Strings.CtTabLog;

    public override void FocusMain() => _list.Select();

    protected override void OnBusyChanged() => UpdateButtons();

    private void UpdateButtons()
    {
        _exportCsv.Enabled = !Busy;
        _exportHtml.Enabled = !Busy;
        _clear.Enabled = !Busy && _count > 0;
        _refresh.Enabled = !Busy;
    }

    private DockerLogLevel Level() => (DockerLogLevel)Math.Max(0, _level.SelectedIndex);

    protected override async Task RefreshAsync(bool manual)
    {
        if (manual)
        {
            SetStatus(Strings.CtLoading(Strings.CtTabLog));
        }

        var level = Level();
        var keyword = _search.Text.Trim();
        var page = await TryLoadAsync(token => Service.ListLogAsync(level, keyword, token));
        if (page is null || IsDisposed)
        {
            return;
        }

        _count = page.Entries.Count;
        var rows = page.Entries.Select((e, i) => new GridRow(
            $"{e.Time}|{e.Level}|{e.Event.GetHashCode()}", [e.Time, Strings.CtLogLevelText(e.Level), Formatters.OrDash(e.User), e.Event.ReplaceLineEndings(" ")], e)).ToList();
        ListSync.Apply(_list, rows, reorder: manual);
        if (manual)
        {
            ListSync.FocusInitial(_list);
        }

        UpdateButtons();
        ShowDetail();
        SetStatus(
            page.Entries.Count == 0 ? Strings.CtLogEmpty
            : page.Total > page.Entries.Count ? Strings.CtLogSummaryPartial(page.Entries.Count, page.Total)
            : Strings.CtLogSummary(page.Entries.Count));
    }

    private void ShowDetail()
    {
        var text = _list.SelectedItems.Count == 1 && _list.SelectedItems[0].Tag is DockerLogEntry entry ? entry.Event.ReplaceLineEndings("\r\n") : string.Empty;
        if (_detail.Text != text)
        {
            _detail.Text = text;
        }
    }

    private async Task ExportAsync(string format)
    {
        using var dialog = new SaveFileDialog
        {
            FileName = "container-manager-log." + format,
            Filter = format == "csv" ? "CSV (*.csv)|*.csv" : "HTML (*.html)|*.html",
            DefaultExt = format,
            OverwritePrompt = true,
            Title = Strings.CtLogExportNote,
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK || !SaveTargets.Accept(FindForm(), dialog.FileName))
        {
            return;
        }

        var path = dialog.FileName;
        SetStatus(Strings.CtLogExporting);
        await RunAsync(
            async () =>
            {
                await Service.ExportLogAsync(format, path, Token);
                return Strings.CtLogExported(Path.GetFileName(path));
            },
            ex => Strings.CtLogExportFailed(Err(ex)));
    }

    private async Task ClearAsync()
    {
        if (!ConfirmDestructive(Strings.CtLogClearTitle, Strings.CtLogClearConfirm, Strings.CtLogClearButton))
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                await Service.ClearLogAsync(Token);
                return Strings.CtLogCleared;
            });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _debounce.Dispose();
        }

        base.Dispose(disposing);
    }
}
