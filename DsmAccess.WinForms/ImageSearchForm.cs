using DsmAccess.Core.Containers;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Searches the active registry for images and downloads a chosen version. Registries without a search API
/// (error 1052 or 1053) get a plain explanation. The download runs in a progress window with "Anuluj transfer"; on success the dialog
/// closes with DialogResult.OK so the caller can reload its image list.
/// </summary>
internal sealed class ImageSearchForm : Form
{
    private readonly ContainerService _service;
    private readonly string _registry;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TextBox _query = new();
    private readonly ListView _results;
    private readonly ComboBox _versions = new() { DropDownStyle = ComboBoxStyle.DropDownList, TabStop = true, Dock = DockStyle.Fill };
    private readonly TextBox _status;
    private readonly Button _search;
    private readonly Button _download;
    private readonly Button _close;
    private int _searchGeneration;
    private int _tagGeneration;
    private bool _searching;
    private bool _pulling;
    private string? _tagsFor;

    public ImageSearchForm(AppSession session, string? activeRegistry)
    {
        _service = new ContainerService(session.Transport);
        _registry = activeRegistry ?? string.Empty;
        DialogUi.Setup(this, Strings.CtSearchTitle, new Size(860, 640));

        _query.AccessibleName = Strings.CtSearchQueryName;
        _query.AccessibleDescription = Strings.CtSearchQueryHint;
        _query.Dock = DockStyle.Fill;
        _results = DialogUi.Table(
            Strings.CtSearchResultsName, null, false,
            (Strings.CtColImageName, 220), (Strings.CtSearchColDescription, 320), (Strings.CtSearchColDownloads, 90), (Strings.CtSearchColStars, 70), (Strings.CtSearchColOfficial, 90));
        ColumnSorter.SetNumeric(_results, 2, i => (i.Tag as RegistrySearchResult)?.Downloads);
        ColumnSorter.SetNumeric(_results, 3, i => (i.Tag as RegistrySearchResult)?.Stars);
        _versions.AccessibleName = Strings.CtSearchVersionName;
        var statusLabel = DialogUi.Caption(Strings.CtStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, true, 60);
        _status.Height = 60;
        _status.Text = Strings.CtSearchEnter;
        _search = DialogUi.Action(Strings.CtSearchButton, Strings.CtSearchButtonName);
        _download = DialogUi.Action(Strings.CtSearchDownload, Strings.CtSearchDownloadName, Strings.CtSearchDownloadHint);
        _close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);
        _close.DialogResult = DialogResult.Cancel;

        _search.Click += async (_, _) => await SearchAsync();
        _download.Click += async (_, _) => await DownloadAsync();
        _results.SelectedIndexChanged += async (_, _) => await LoadTagsAsync();
        _query.TextChanged += (_, _) => UpdateButtons();
        _versions.SelectedIndexChanged += (_, _) => UpdateButtons();

        var queryRow = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, AutoSize = true, TabStop = false };
        queryRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        queryRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _query.TabIndex = 0;
        _search.TabIndex = 1;
        queryRow.Controls.Add(_query, 0, 0);
        queryRow.Controls.Add(_search, 1, 0);

        DialogUi.Stack(
            this, _results,
            DialogUi.Caption(Strings.CtSearchQueryLabel), queryRow, DialogUi.Caption(Strings.CtSearchResultsLabel), _results,
            DialogUi.Caption(Strings.CtSearchVersionLabel), _versions, statusLabel, _status, DialogUi.ButtonRow(_download, _close));
        AcceptButton = _search;
        CancelButton = _close;
        ActiveControl = _query;
        ListSync.Apply(_results, [], reorder: true); // nothing is loading: before a search the empty list says "Brak pozycji." (AccessibleListView)
        UpdateButtons();

        FormClosing += (_, e) =>
        {
            if (_pulling)
            {
                e.Cancel = true;
            }
        };
        FormClosed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
    }

    private RegistrySearchResult? Selected() => _results.SelectedItems.Count == 1 ? _results.SelectedItems[0].Tag as RegistrySearchResult : null;

    private void UpdateButtons()
    {
        _search.Enabled = !_searching && !_pulling && _query.Text.Trim().Length > 0;
        _download.Enabled = !_pulling && Selected() is not null && _versions.Items.Count > 0 && _versions.SelectedIndex >= 0;
        _close.Enabled = !_pulling;
    }

    private async Task SearchAsync()
    {
        var keyword = _query.Text.Trim();
        if (keyword.Length == 0 || _searching)
        {
            return;
        }

        var generation = ++_searchGeneration;
        _searching = true;
        UpdateButtons();
        _status.Text = Strings.CtSearching;
        try
        {
            var page = await _service.SearchRegistryAsync(keyword, _lifetime.Token);
            if (generation != _searchGeneration || IsDisposed)
            {
                return;
            }

            ListSync.Apply(
                _results,
                page.Results.Select(r => new GridRow(
                    r.Name, [r.Name, Formatters.OrDash(r.Description), Formatters.Compact(r.Downloads), Formatters.Number(r.Stars), r.IsOfficial ? Strings.CtSearchOfficial : Formatters.Dash], r)).ToList(),
                reorder: true);
            _versions.Items.Clear();
            _tagsFor = null;
            _status.Text = page.Results.Count == 0 ? Strings.CtSearchNone(_registry)
                : page.Total > page.Results.Count ? Strings.CtSearchPartial(page.Results.Count, page.Total, _registry)
                : Strings.CtSearchFound(page.Results.Count, _registry);
            if (page.Results.Count > 0)
            {
                ListSync.Focus(_results);
            }
        }
        catch (DsmException ex) when (ex.Code is ContainerService.RegistrySearchUnsupportedCode1 or ContainerService.RegistrySearchUnsupportedCode2)
        {
            _status.Text = Strings.CtSearchUnsupported(_registry);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            _status.Text = Strings.CtSearchFailed(FileStationForm.ErrorText(ex));
        }
        catch (Exception)
        {
            return;
        }
        finally
        {
            _searching = false;
            if (!IsDisposed)
            {
                UpdateButtons();
            }
        }
    }

    private async Task LoadTagsAsync()
    {
        UpdateButtons();
        if (Selected() is not { } result || result.Name == _tagsFor)
        {
            return;
        }

        var generation = ++_tagGeneration;
        _versions.Items.Clear();
        _status.Text = Strings.CtSearchLoadingVersions;
        try
        {
            var tags = await _service.GetTagsAsync(result.Name, _lifetime.Token);
            if (generation != _tagGeneration || IsDisposed)
            {
                return;
            }

            _tagsFor = result.Name;
            _versions.Items.AddRange([.. tags]);
            if (tags.Count > 0)
            {
                var latest = tags.ToList().IndexOf("latest");
                _versions.SelectedIndex = latest >= 0 ? latest : 0;
                _status.Text = Strings.CtSearchVersionsReady(result.Name, tags.Count);
            }
            else
            {
                _status.Text = Strings.CtSearchNoVersions;
            }
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            _status.Text = Strings.CtSearchVersionsFailed(result.Name, FileStationForm.ErrorText(ex));
        }
        catch (Exception)
        {
            return;
        }

        UpdateButtons();
    }

    private async Task DownloadAsync()
    {
        if (Selected() is not { } result || _versions.SelectedItem is not string tag || _pulling)
        {
            return;
        }

        var image = $"{result.Name}:{tag}";
        _pulling = true;
        UpdateButtons();
        OperationOutcome outcome;
        try
        {
            outcome = await LiveOperationForm.RunAsync(
                this,
                Strings.CtPullProgress(image),
                async (form, token) =>
                {
                    form.Report(Strings.CtPullProgress(image));
                    var progress = new BytesProgress(bytes => form.Report(Strings.CtPullProgressBytes(image, Formatters.DecimalBytes(bytes))));
                    await _service.PullImageAsync(result.Name, tag, progress, token);
                    return Strings.CtPullDone(image);
                },
                ex => Strings.OperationFailedFor(image, FileStationForm.ErrorText(ex)));
        }
        finally
        {
            _pulling = false;
            if (!IsDisposed)
            {
                UpdateButtons();
            }
        }

        if (!IsDisposed)
        {
            _status.Text = outcome.Message;
            if (outcome.Success)
            {
                DialogResult = DialogResult.OK;
            }
        }
    }

    private sealed class BytesProgress(Action<long> handler) : IProgress<long>
    {
        public void Report(long value) => handler(value);
    }
}
