using DsmAccess.Core.Containers;

namespace DsmAccess.WinForms;

/// <summary>Images: list, download (pull) with a cancellable progress window, update, delete and prune.</summary>
internal sealed class ImagesPanel : ContainerPanel
{
    private readonly ListView _list;
    private readonly Button _pull;
    private readonly Button _update;
    private readonly Button _delete;
    private readonly Button _prune;
    private readonly Button _refresh;
    private readonly Button _details;
    private readonly Button _importNas;
    private readonly Button _importLocal;
    private readonly Button _export;
    private string? _activeRegistry;

    public ImagesPanel(AppSession session)
        : base(session)
    {
        _list = DialogUi.Table(
            Strings.CtImagesListName, null, false,
            (Strings.CtColImageName, 280), (Strings.CtColTag, 120), (Strings.CtColSize, 100), (Strings.CtColCreated, 170), (Strings.CtColUpdate, 150));
        ColumnSorter.SetNumeric(_list, 2, i => (i.Tag as DockerImage)?.SizeBytes);
        ColumnSorter.SetNumeric(_list, 3, i => (i.Tag as DockerImage)?.CreatedAt);
        _pull = DialogUi.Action(Strings.CtPull, Strings.CtPullName);
        _update = DialogUi.Action(Strings.CtImageUpdate, Strings.CtImageUpdateName, Strings.CtImageUpdateDescription);
        _delete = DialogUi.Action(Strings.CtDelete, Strings.CtImageDeleteName);
        _prune = DialogUi.Action(Strings.CtPrune, Strings.CtPruneName);
        _refresh = DialogUi.Action(Strings.CtRefresh, Strings.CtRefreshName);
        _details = DialogUi.Action(Strings.CtDetails, Strings.CtImageDetailsName);
        _importNas = DialogUi.Action(Strings.CtImportNas, Strings.CtImportNasName);
        _importLocal = DialogUi.Action(Strings.CtImportLocal, Strings.CtImportLocalName);
        _export = DialogUi.Action(Strings.CtExport, Strings.CtExportName);
        _details.Click += async (_, _) => await ShowDetailsAsync();
        _importNas.Click += async (_, _) => await ImportNasAsync();
        _importLocal.Click += async (_, _) => await ImportLocalAsync();
        _export.Click += async (_, _) => await ExportAsync();

        _pull.Click += async (_, _) => await PullAsync();
        _update.Click += async (_, _) => await UpdateAsync();
        _delete.Click += async (_, _) => await DeleteAsync();
        _prune.Click += async (_, _) => await PruneAsync();
        _refresh.Click += async (_, _) => await RefreshAsync(manual: true);
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.ContextMenuStrip = BuildContextMenu((Strings.CtDetails, _details), (Strings.CtImageUpdate, _update), (Strings.CtExport, _export), (Strings.CtDelete, _delete));

        Arrange(
            _list, DialogUi.Caption(Strings.CtImagesListLabel), _list, DialogUi.Caption(Strings.CtStatusLabel), StatusBox,
            DialogUi.ButtonRow(_pull, _details, _update, _importNas, _importLocal, _export, _delete, _prune, _refresh));
        UpdateButtons();
    }

    public override string Title => Strings.CtTabImages;

    public override bool ReloadOnActivate => true;

    public override void FocusMain() => _list.Select();

    private DockerImage? Selected() => _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as DockerImage : null;

    protected override void OnBusyChanged() => UpdateButtons();

    private void UpdateButtons()
    {
        var image = Selected();
        _pull.Enabled = !Busy;
        _update.Enabled = !Busy && image is { IsUpgradable: true };
        _delete.Enabled = !Busy && image is not null;
        _prune.Enabled = !Busy;
        _refresh.Enabled = !Busy;
        _details.Enabled = image is not null;
        _importNas.Enabled = !Busy;
        _importLocal.Enabled = !Busy;
        _export.Enabled = !Busy && image is not null;
    }

    protected override async Task RefreshAsync(bool manual)
    {
        if (manual)
        {
            SetStatus(Strings.CtLoading(Strings.CtTabImages));
        }

        var images = await TryLoadAsync(token => Service.ListImagesAsync(token));
        if (images is null || IsDisposed)
        {
            return;
        }

        try
        {
            if (Service.GetCapabilities().Registries)
            {
                _activeRegistry = (await Service.GetRegistriesAsync(Token)).Using;
            }
        }
        catch (Exception)
        {
            // Only a hint for the download dialog.
            _activeRegistry = null;
        }

        var rows = images.Select(i => new GridRow(
            i.Id + "|" + i.DisplayName,
            [
                i.Repository,
                i.Tags.Count > 0 ? string.Join(", ", i.Tags) : Formatters.Dash,
                Formatters.DecimalBytes(i.SizeBytes),
                i.CreatedAt is { } created ? Formatters.DateShort(DateTimeOffset.FromUnixTimeSeconds(created).LocalDateTime) : Formatters.Dash,
                i.IsUpgradable ? Strings.CtUpdateAvailable : Strings.CtUpToDate,
            ],
            i)).ToList();
        ListSync.Apply(_list, rows, reorder: true);
        if (manual)
        {
            ListSync.FocusInitial(_list);
        }

        UpdateButtons();
        SetStatus(images.Count == 0 ? Strings.CtNoImages : Strings.CtImagesSummary(images.Count, Formatters.DecimalBytes(images.Sum(i => i.SizeBytes ?? 0))));
    }

    private async Task PullAsync()
    {
        // The pull runs in its own progress window after this form closed, so what was typed is remembered when the pull does not finish:
        // the next "Pull" opens with the same name and tag instead of "nginx" and an empty tag.
        using var dialog = new FieldsDialog(
            Strings.CtPullTitle,
            [
                new TextField("name", Strings.CtPullNameLabel, Strings.CtPullNameName, _unfinishedPull?.Name ?? "nginx"),
                new TextField("tag", Strings.CtPullTagLabel, Strings.CtPullTagName, _unfinishedPull?.Tag ?? string.Empty, false, _activeRegistry is null ? null : Strings.CtPullRegistryNote(_activeRegistry)),
            ],
            Strings.CtPullButton,
            Strings.CtPullButtonName,
            values =>
            {
                var check = new FieldCheck();
                var typedName = ((string)values["name"]).Trim();
                var typedTag = ((string)values["tag"]).Trim();
                if (typedName.Length == 0)
                {
                    check.Add("name", Strings.CtPullNeedName);
                }
                else if (typedName.Any(char.IsWhiteSpace))
                {
                    check.Add("name", Strings.ImageReferenceNoSpaces(Strings.CtPullNameName));
                }

                if (typedTag.Any(c => char.IsWhiteSpace(c) || c == ':'))
                {
                    check.Add("tag", Strings.ImageTagNoSpaces);
                }

                return check;
            });
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        var name = dialog.GetText("name").Trim();
        var tag = dialog.GetText("tag").Trim();
        _unfinishedPull = (name, tag);
        var image = tag.Length == 0 ? name : name + ":" + tag;
        await RunLongAsync(
            Strings.CtPullProgress(image),
            async (form, token) =>
            {
                form.Report(Strings.CtPullProgress(image));
                var progress = new SyncProgress(bytes => form.Report(Strings.CtPullProgressBytes(image, Formatters.DecimalBytes(bytes))));
                await Service.PullImageAsync(name, tag, progress, token);
                return Strings.CtPullDone(image);
            },
            image);
    }

    private async Task UpdateAsync()
    {
        if (Selected() is not { IsUpgradable: true } selected)
        {
            return;
        }

        var image = selected.DisplayName;
        await RunLongAsync(
            Strings.CtUpgradeProgress(image),
            async (form, token) =>
            {
                form.Report(Strings.CtUpgradeProgress(image));
                var progress = new SyncProgress(bytes => form.Report(Strings.CtPullProgressBytes(image, Formatters.DecimalBytes(bytes))));
                await Service.UpgradeImageAsync(selected.Repository, progress, token);
                return Strings.CtUpgradeDone(image);
            },
            image);
    }

    /// <summary>Runs a pull or an update in a progress window with "Anuluj transfer"; the NAS keeps downloading after a cancel.</summary>
    private async Task RunLongAsync(string title, Func<LiveOperationForm, CancellationToken, Task<string>> work, string subject)
    {
        if (Busy || FindForm() is not { } owner)
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                var outcome = await LiveOperationForm.RunAsync(owner, title, work, ex => Strings.OperationFailedFor(subject, Err(ex)));
                if (outcome.Success)
                {
                    _unfinishedPull = null;
                }

                return outcome.Message;
            });
    }

    /// <summary>The name and tag of the last pull that did not finish (failed or stopped); null after a pull that did.</summary>
    private (string Name, string Tag)? _unfinishedPull;

    private async Task ShowDetailsAsync()
    {
        if (Selected() is not { } image)
        {
            SetStatus(Strings.CtNothingSelected);
            return;
        }

        SetStatus(Strings.CtImageDetailsLoading);
        var detail = await TryLoadAsync(token => Service.GetImageDetailAsync(image.Id, token));
        if (detail is null || IsDisposed)
        {
            return;
        }

        var text = new System.Text.StringBuilder();
        void Line(string label, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                text.Append(label).Append(": ").Append(value).Append("\r\n");
            }
        }

        Line(Strings.CtFieldName, image.DisplayName);
        Line(Strings.CtImageId, ContainerManagerShorten(detail.Id.Length > 0 ? detail.Id : image.Id));
        Line(Strings.CtColSize, Formatters.DecimalBytesExact(detail.Size ?? image.SizeBytes));
        Line(Strings.CtImageVirtualSize, Formatters.DecimalBytesExact(detail.VirtualSize));
        Line(Strings.CtColCreated, image.CreatedAt is { } created ? Formatters.Date(DateTimeOffset.FromUnixTimeSeconds(created).LocalDateTime) : null);
        Line(Strings.CtImageAuthor, detail.Author);
        Line(Strings.CtImageDockerVersion, detail.DockerVersion);
        Line(Strings.CtImageDigest, detail.Digest is null ? null : ContainerManagerShorten(detail.Digest));
        if (detail.EntryPoint.Count > 0 || detail.Command.Count > 0)
        {
            Line(Strings.CtImageEntryPoint, string.Join(' ', detail.EntryPoint));
            Line(Strings.CtColCommand, string.Join(' ', detail.Command));
        }

        text.Append(Strings.CtImagePorts).Append(": ").Append(detail.Ports.Count == 0 ? Strings.CtImageNoPorts : string.Join(", ", detail.Ports)).Append("\r\n");
        text.Append(Strings.CtImageVolumes).Append(": ").Append(detail.Volumes.Count == 0 ? Strings.CtImageNoVolumes : string.Join(", ", detail.Volumes)).Append("\r\n");
        text.Append(Strings.CtImageEnvironment).Append(":\r\n");
        text.Append(detail.Environment.Count == 0 ? Strings.CtImageNoEnvironment + "\r\n" : string.Join("\r\n", detail.Environment.Select(e => $"{e.Key} = {e.Value}")) + "\r\n");
        SetStatus(string.Empty);
        using var dialog = new InfoForm(image.DisplayName, Strings.CtImageDetailsLabel(image.DisplayName), text.ToString().TrimEnd());
        dialog.ShowDialog(FindForm());
    }

    private static string ContainerManagerShorten(string value) => DockerImageDetail.Shorten(value);

    private async Task ExportAsync()
    {
        if (Selected() is not { } image)
        {
            return;
        }

        using var dialog = new ImageArchiveForm(Session, image);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        var folder = dialog.Folder;
        var tag = image.Tags.FirstOrDefault() ?? "latest";
        await RunAsync(
            async () =>
            {
                await Service.ExportImageAsync(image.Repository, tag, folder, Token);
                return Strings.CtExportedImage(folder.TrimEnd('/') + "/" + ContainerService.ImageArchiveName(image.Repository, tag));
            },
            ex => Strings.CtExportImageFailed(image.DisplayName, Err(ex)));
    }

    private async Task ImportNasAsync()
    {
        using var dialog = new ImageArchiveForm(Session, null);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        var path = dialog.ArchivePath;
        await RunAsync(
            async () =>
            {
                await Service.ImportImageFromNasAsync(path, Token);
                return Strings.CtImported;
            },
            ex => Strings.CtImportFailed(Err(ex)));
    }

    private async Task ImportLocalAsync()
    {
        using var picker = new OpenFileDialog { Title = Strings.CtImportLocalTitle, CheckFileExists = true, Multiselect = false };
        if (picker.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        var path = picker.FileName;
        var file = Path.GetFileName(path);
        await RunLongAsync(
            Strings.CtUploadTitle(file),
            async (form, token) =>
            {
                form.Report(Strings.CtUploadStart(file));
                var progress = new UploadProgress(p => form.Report(Strings.CtUploadProgress(file, p.Fraction is { } f ? f.ToString("P0", System.Globalization.CultureInfo.CurrentCulture) : Formatters.DecimalBytes(p.CompletedBytes)), p.Fraction));
                await Service.ImportImageUploadAsync(path, progress, token);
                return Strings.CtImported;
            },
            file);
    }

    private sealed class UploadProgress(Action<DsmAccess.Core.Transfer.TransferProgress> handler) : IProgress<DsmAccess.Core.Transfer.TransferProgress>
    {
        public void Report(DsmAccess.Core.Transfer.TransferProgress value) => handler(value);
    }

    private async Task DeleteAsync()
    {
        if (Selected() is not { } image)
        {
            return;
        }

        if (!ConfirmDestructive(Strings.CtImageDeleteTitle(image.DisplayName), Strings.CtImageDeleteConfirm(image.DisplayName), Strings.CtDeleteButton))
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                await Service.DeleteImageAsync(image, Token);
                return Strings.CtImageDeleted(image.DisplayName);
            },
            ex => Strings.OperationFailedFor(image.DisplayName, Err(ex)));
    }

    private async Task PruneAsync()
    {
        if (!ConfirmDestructive(Strings.CtPruneTitle, Strings.CtPruneConfirm, Strings.CtDeleteButton))
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                await Service.PruneImagesAsync(Token);
                return Strings.CtPruned;
            });
    }

    private sealed class SyncProgress(Action<long> handler) : IProgress<long>
    {
        public void Report(long value) => handler(value);
    }
}
