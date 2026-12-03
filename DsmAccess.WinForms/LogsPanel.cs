using DsmAccess.Core.Administration;

namespace DsmAccess.WinForms;

/// <summary>"Dzienniki systemowe": log viewer with kind, keyword and level filters, paging and export.</summary>
internal sealed class LogsPanel : AdminPanel
{
    private readonly ComboBox _kind = new();
    private readonly TextBox _keyword = new();
    private readonly ComboBox _level = new();
    private readonly ListView _list;
    private readonly Button _search;
    private readonly Button _more;
    private readonly Button _export;
    private readonly List<string> _kinds = ["system", "connection"];
    private readonly List<SystemLogEntry> _entries = [];
    private int _total;
    private bool _loading;
    private bool _suppress;
    private int _generation;
    private bool _transferColumns;

    public LogsPanel(AppSession session)
        : base(session)
    {
        var kindLabel = DialogUi.Caption(Strings.LogsKindLabel);
        _kind.DropDownStyle = ComboBoxStyle.DropDownList;
        _kind.AccessibleName = Strings.LogsKindName;
        _kind.Dock = DockStyle.Fill;
        var keywordLabel = DialogUi.Caption(Strings.LogsKeywordLabel);
        _keyword.AccessibleName = Strings.LogsKeywordName;
        _keyword.AccessibleDescription = Strings.LogsKeywordDescription;
        _keyword.Dock = DockStyle.Fill;
        var levelLabel = DialogUi.Caption(Strings.LogsLevelLabel);
        _level.DropDownStyle = ComboBoxStyle.DropDownList;
        _level.AccessibleName = Strings.LogsLevelName;
        _level.Dock = DockStyle.Fill;
        _level.Items.AddRange([Strings.LogsLevelAll, Strings.LogsLevelError, Strings.LogsLevelWarning, Strings.LogsLevelInfo]);
        _level.SelectedIndex = 0;
        var listLabel = DialogUi.Caption(Strings.LogsListLabel);
        _list = Table(Strings.LogsListName, Strings.LogsListDescription, false, (Strings.LogsColTime, 150));
        ColumnSorter.SetNumeric(_list, 0, i => (i.Tag as SystemLogEntry)?.Date?.Ticks); // the time column sorts by time, not by its text
        var statusLabel = DialogUi.Caption(Strings.ToolsStatusLabel);
        _search = DialogUi.Action(Strings.LogsSearch, Strings.LogsSearchName);
        _more = DialogUi.Action(Strings.LogsMore, Strings.LogsMoreName, Strings.LogsMoreDescription);
        _export = DialogUi.Action(Strings.LogsExport, Strings.LogsExportName, Strings.LogsExportDescription);
        _more.Enabled = false;

        _search.Click += (_, _) => _ = ReloadAsync();
        _more.Click += (_, _) => _ = LoadMoreAsync();
        _export.Click += (_, _) => _ = ExportAsync();
        _kind.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppress)
            {
                _ = ReloadAsync();
            }
        };
        _level.SelectedIndexChanged += (_, _) => Render();
        _keyword.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = e.SuppressKeyPress = true;
                _ = ReloadAsync();
            }
        };

        FillKinds();
        Arrange(_list, kindLabel, _kind, keywordLabel, _keyword, levelLabel, _level, listLabel, _list, statusLabel, StatusBox, DialogUi.ButtonRow(_search, _more, _export));
    }

    public override string Title => Strings.AdminSecLogs;

    public override void FocusMain() => _list.Select();

    private string CurrentKind => _kinds[Math.Max(0, _kind.SelectedIndex)];

    private bool IsTransfer => _kinds.IndexOf(CurrentKind) >= 2;

    private void FillKinds()
    {
        _suppress = true;
        var previous = _kind.SelectedIndex >= 0 && _kind.SelectedIndex < _kinds.Count ? _kinds[_kind.SelectedIndex] : "system";
        _kind.Items.Clear();
        foreach (var k in _kinds)
        {
            _kind.Items.Add(Strings.LogsKindTitle(k));
        }

        _kind.SelectedIndex = Math.Max(0, _kinds.IndexOf(previous));
        _suppress = false;
    }

    public override async Task LoadAsync()
    {
        // Transfer logs are offered only while their protocol logging is on; a failure here is not an error.
        var enabled = await TryLoadAsync(async t => (await Service.GetTransferLoggingAsync(t)).ToList());
        if (enabled is not null)
        {
            var kinds = new List<string> { "system", "connection" };
            kinds.AddRange(AdministrationService.TransferLogKinds.Where(enabled.Contains));
            if (!kinds.SequenceEqual(_kinds))
            {
                _kinds.Clear();
                _kinds.AddRange(kinds);
                FillKinds();
            }
        }

        await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        var generation = ++_generation;
        _loading = true;
        SetStatus(Strings.LogsLoading(Strings.LogsKindTitle(CurrentKind)));
        var page = await TryLoadAsync(t => Service.ListLogAsync(CurrentKind, 0, AdministrationService.LogPageSize, _keyword.Text, t));
        if (generation != _generation)
        {
            return;
        }

        _loading = false;
        if (page is null)
        {
            return;
        }

        _entries.Clear();
        _entries.AddRange(page.Entries);
        _total = page.Total;
        Render();
        ListSync.Focus(_list);
    }

    private async Task LoadMoreAsync()
    {
        if (_loading || _total <= _entries.Count)
        {
            return;
        }

        var generation = _generation;
        _loading = true;
        var page = await TryLoadAsync(t => Service.ListLogAsync(CurrentKind, _entries.Count, AdministrationService.LogPageSize, _keyword.Text, t));
        _loading = false;
        if (page is null || generation != _generation)
        {
            return;
        }

        if (page.Entries.Count == 0)
        {
            _total = _entries.Count;
        }
        else
        {
            _entries.AddRange(page.Entries);
            _total = Math.Max(page.Total, _entries.Count);
        }

        Render(appendedFrom: _entries.Count - page.Entries.Count);
    }

    private static string? LevelClass(string? level) => level switch
    {
        null => null,
        "info" or "information" => "info",
        "warn" or "warning" => "warning",
        "err" or "error" or "crit" or "critical" => "error",
        _ => "other",
    };

    private IEnumerable<SystemLogEntry> Filtered() => _level.SelectedIndex switch
    {
        1 => _entries.Where(e => LevelClass(e.Level) == "error"),
        2 => _entries.Where(e => LevelClass(e.Level) == "warning"),
        3 => _entries.Where(e => LevelClass(e.Level) == "info"),
        _ => _entries,
    };

    private void EnsureColumns()
    {
        var transfer = IsTransfer;
        if (_list.Columns.Count > 1 && transfer == _transferColumns)
        {
            return;
        }

        _transferColumns = transfer;
        _list.Items.Clear();
        _list.Columns.Clear();
        (string, int)[] columns = transfer
            ? [(Strings.LogsColTime, 150), (Strings.UsersColAccount, 110), (Strings.SysColAddress, 120), (Strings.LogsColOperation, 100), (Strings.LogsColSize, 90), (Strings.SysColFile, 300)]
            : [(Strings.LogsColTime, 150), (Strings.LogsColLevel, 90), (Strings.LogsColCategory, 110), (Strings.UsersColAccount, 110), (Strings.LogsColEvent, 420)];
        foreach (var (title, width) in columns)
        {
            _list.Columns.Add(title, width);
        }
    }

    private void Render(int? appendedFrom = null)
    {
        EnsureColumns();
        var visible = Filtered().ToList();
        var rows = visible.Select(e =>
        {
            var index = _entries.IndexOf(e);
            string[] cells = _transferColumns
                ? [Formatters.Date(e.Date), Formatters.OrDash(e.Account), Formatters.OrDash(e.Address), OperationText(e.Operation), e.IsDirectory ? Strings.LogsFolder : Formatters.DecimalBytes(e.FileSize), e.Message]
                : [Formatters.Date(e.Date), LevelText(e.Level), CategoryText(e.Category), Formatters.OrDash(e.Account), e.Message];
            return new GridRow(index.ToString(), cells, e);
        }).ToList();
        // Appending keeps the cursor where it is; a new query or filter rebuilds the list.
        ListSync.Apply(_list, rows, reorder: appendedFrom is null);
        _more.Enabled = _total > _entries.Count;
        var errors = visible.Count(e => LevelClass(e.Level) == "error");
        var warnings = visible.Count(e => LevelClass(e.Level) == "warning");
        SetStatus(_transferColumns
            ? (_total > _entries.Count ? Strings.LogsSummaryTransferTruncated(visible.Count, _total) : Strings.LogsSummaryTransfer(visible.Count))
            : (_total > _entries.Count ? Strings.LogsSummaryTruncated(visible.Count, _total, errors, warnings) : Strings.LogsSummary(visible.Count, errors, warnings)));
    }

    private static string LevelText(string? level) => LevelClass(level) switch
    {
        null => Formatters.Dash,
        "info" => Strings.LogsLevelInfo,
        "warning" => Strings.LogsLevelWarningText,
        "error" => Strings.LogsLevelErrorText,
        _ => string.IsNullOrEmpty(level) ? Strings.LogsLevelUnknown : level,
    };

    private static string CategoryText(string? category) => category?.ToLowerInvariant() switch
    {
        null or "" => Formatters.Dash,
        "system" => Strings.LogsCatSystem,
        "connection" => Strings.LogsCatConnection,
        "filetransfer" => Strings.LogsCatTransfer,
        _ => category,
    };

    private static string OperationText(string? op) => op?.ToLowerInvariant() switch
    {
        null or "" => Formatters.Dash,
        "read" => Strings.LogsOpRead,
        "write" => Strings.LogsOpWrite,
        "delete" => Strings.LogsOpDelete,
        "rename" => Strings.LogsOpRename,
        "move" => Strings.LogsOpMove,
        "copy" => Strings.LogsOpCopy,
        "create" => Strings.LogsOpCreate,
        "mkdir" => Strings.LogsOpMkdir,
        _ => op,
    };

    private async Task ExportAsync()
    {
        using var dialog = new SaveFileDialog
        {
            Title = Strings.LogsExportTitle,
            Filter = Strings.LogsExportFilter,
            FileName = SaveTargets.Suggest($"{Strings.LogsKindTitle(CurrentKind)} {DateTime.Now:yyyy-MM-dd}"),
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK || !SaveTargets.Accept(FindForm(), dialog.FileName))
        {
            return;
        }

        var format = dialog.FilterIndex == 2 ? "html" : "csv";
        var path = dialog.FileName;
        _export.Enabled = false;
        SetStatus(Strings.LogsExporting);
        try
        {
            // The NAS exports the whole log; the file replaces the target only after a complete transfer.
            if (await RunAsync(() => Service.ExportLogAsync(CurrentKind, format, path, Token), ex => Strings.LogsExportFailed(AdminText.Reason(ex))))
            {
                ReportResult(Strings.LogsExported(Path.GetFileName(path)));
            }
        }
        finally
        {
            _export.Enabled = true;
        }
    }
}
