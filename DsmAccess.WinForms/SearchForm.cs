using DsmAccess.Core.FileStation;

namespace DsmAccess.WinForms;

internal enum SearchOutcome
{
    None,
    GoToLocation,
    Download,
}

/// <summary>Modal search below the current folder (SYNO.FileStation.Search).</summary>
internal sealed class SearchForm : Form
{
    private readonly FileStationService _service;
    private readonly string _folder;
    private readonly TextBox _pattern;
    private readonly Button _start;
    private readonly Button _stop;
    private readonly Button _goTo;
    private readonly Button _download;
    private readonly ListView _results;
    private readonly TextBox _status;
    private CancellationTokenSource? _cts;

    public SearchForm(FileStationService service, string folder)
    {
        _service = service;
        _folder = folder;
        DialogUi.Setup(this, Strings.SearchTitle(folder), new Size(760, 480));

        var patternLabel = DialogUi.Caption(Strings.SearchPatternLabel);
        _pattern = DialogUi.Input(Strings.SearchPatternName);
        _start = DialogUi.Action(Strings.SearchStart, Strings.SearchStartName);
        _stop = DialogUi.Action(Strings.SearchStop, Strings.SearchStopName);
        _stop.Enabled = false;
        var resultsLabel = DialogUi.Caption(Strings.SearchResultsLabel);
        _results = DialogUi.Table(
            Strings.SearchResultsName, Strings.SearchResultsDescription, true,
            (Strings.ColName, 220), (Strings.ColLocation, 260), (Strings.ColSize, 90), (Strings.ColModified, 150));
        _results.Columns[2].TextAlign = HorizontalAlignment.Right;
        var statusLabel = DialogUi.Caption(Strings.ToolsStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);
        _goTo = DialogUi.Action(Strings.SearchGoTo, Strings.SearchGoToName);
        _download = DialogUi.Action(Strings.SearchDownload, Strings.SearchDownloadName);
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);
        _goTo.Enabled = _download.Enabled = false;

        _start.Click += (_, _) => _ = RunSearchAsync();
        _stop.Click += (_, _) => _cts?.Cancel();
        _goTo.Click += (_, _) => Finish(SearchOutcome.GoToLocation);
        _download.Click += (_, _) => Finish(SearchOutcome.Download);
        close.Click += (_, _) => Close();
        _results.ItemActivate += (_, _) => Finish(SearchOutcome.GoToLocation);
        _results.SelectedIndexChanged += (_, _) => UpdateButtons();

        var searchRow = DialogUi.ButtonRow(_start, _stop);
        var actionRow = DialogUi.ButtonRow(_goTo, _download, close);
        DialogUi.Stack(this, _results, patternLabel, _pattern, searchRow, resultsLabel, _results, statusLabel, _status, actionRow);

        AcceptButton = _start;
        CancelButton = close;
        ActiveControl = _pattern;
        ListSync.Apply(_results, [], reorder: true); // nothing is loading: before a search the empty list says "Brak pozycji." (AccessibleListView)
        FormClosing += (_, _) => _cts?.Cancel();
    }

    public SearchOutcome Outcome { get; private set; }

    public IReadOnlyList<FileStationItem> SelectedItems =>
        _results.SelectedItems.Cast<ListViewItem>().Select(i => (FileStationItem)i.Tag!).ToList();

    /// <summary>
    /// "Przejdź do lokalizacji" opens one folder, so it needs exactly one result; with several selected it is disabled and says why
    /// instead of silently going to the first. Downloading takes every selected result.
    /// </summary>
    internal static bool CanFinish(SearchOutcome outcome, int selected) => outcome == SearchOutcome.GoToLocation ? selected == 1 : selected > 0;

    private void UpdateButtons()
    {
        var selected = _results.SelectedItems.Count;
        _goTo.Enabled = CanFinish(SearchOutcome.GoToLocation, selected);
        _download.Enabled = CanFinish(SearchOutcome.Download, selected);
        _goTo.AccessibleDescription = _goTo.Enabled || selected == 0 ? null : Strings.ActionUnavailable(Strings.ApReasonSelectOne);
    }

    private void Finish(SearchOutcome outcome)
    {
        if (!CanFinish(outcome, _results.SelectedItems.Count))
        {
            if (outcome == SearchOutcome.GoToLocation && _results.SelectedItems.Count > 1)
            {
                _status.Text = Strings.SearchGoToNeedsOne;
            }

            return;
        }

        Outcome = outcome;
        DialogResult = DialogResult.OK;
    }

    private async Task RunSearchAsync()
    {
        var pattern = _pattern.Text.Trim();
        if (pattern.Length == 0)
        {
            _status.Text = Strings.SearchNeedPattern;
            _pattern.Focus();
            return;
        }

        if (_cts is not null)
        {
            return;
        }

        // DSM matches the pattern against the whole name, so plain words get wildcards around them.
        var dsmPattern = pattern.Contains('*') || pattern.Contains('?') ? pattern : "*" + pattern + "*";
        using var cts = new CancellationTokenSource();
        _cts = cts;
        _start.Enabled = false;
        _stop.Enabled = true;
        _status.Text = Strings.SearchRunning;
        try
        {
            var found = await _service.SearchAsync(_folder, dsmPattern, null, cts.Token);
            if (IsDisposed)
            {
                return;
            }

            Fill(found);
            _status.Text = Strings.SearchDone(found.Count);
        }
        catch (Exception ex) when (DsmAccess.Core.Networking.DsmException.IsCancellation(ex))
        {
            if (!IsDisposed)
            {
                _status.Text = Strings.SearchStopped;
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _status.Text = Strings.OperationFailed(FileStationForm.ErrorText(ex));
            }
        }
        finally
        {
            _cts = null;
            if (!IsDisposed)
            {
                _start.Enabled = true;
                _stop.Enabled = false;
                if (_results.Items.Count > 0)
                {
                    _results.Select();
                }
            }
        }
    }

    /// <summary>
    /// A new search is a new result set (navigation): its rows replace the earlier ones, the chosen sort is applied (the sorter does not
    /// re-sort on Add, so the rows go through <see cref="ListSync"/>), and the first result is selected.
    /// </summary>
    private void Fill(IReadOnlyList<FileStationItem> items)
    {
        _results.SelectedItems.Clear();
        ListSync.Apply(_results, items.Select(item =>
        {
            var slash = item.Path.LastIndexOf('/');
            var location = slash <= 0 ? "/" : item.Path[..slash];
            return new GridRow(item.Path, [
                item.Name,
                location,
                item.IsDirectory || item.Size is null ? string.Empty : Strings.FormatSize(item.Size.Value),
                item.Modified is { } m ? m.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture) : string.Empty,
            ], item);
        }).ToList(), reorder: true);
        ListSync.Focus(_results);
    }
}
