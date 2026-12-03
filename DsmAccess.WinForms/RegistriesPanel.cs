using DsmAccess.Core.Containers;

namespace DsmAccess.WinForms;

/// <summary>Registries: list, add, edit, use and delete. Docker Hub cannot be deleted; passwords are never shown.</summary>
internal sealed class RegistriesPanel : ContainerPanel
{
    private readonly ListView _list;
    private readonly Button _add;
    private readonly Button _edit;
    private readonly Button _use;
    private readonly Button _delete;
    private readonly Button _refresh;
    private readonly Button _search;
    private DockerRegistryList _data = new(null, []);

    public RegistriesPanel(AppSession session)
        : base(session)
    {
        _list = DialogUi.Table(
            Strings.CtRegistriesListName, null, false,
            (Strings.CtColRegistry, 180), (Strings.CtColUrl, 320), (Strings.CtColInUse, 110), (Strings.CtColAccount, 160));
        _add = DialogUi.Action(Strings.CtRegistryAdd, Strings.CtRegistryAddName);
        _edit = DialogUi.Action(Strings.CtEdit, Strings.CtRegistryEditName);
        _use = DialogUi.Action(Strings.CtUse, Strings.CtRegistryUseName, Strings.CtRegistryUseDescription);
        _delete = DialogUi.Action(Strings.CtDelete, Strings.CtRegistryDeleteName);
        _refresh = DialogUi.Action(Strings.CtRefresh, Strings.CtRefreshName);
        _search = DialogUi.Action(Strings.CtSearchImage, Strings.CtSearchImageName, Strings.CtSearchImageDescription);
        _search.Click += (_, _) => SearchImages();

        _add.Click += async (_, _) => await AddOrEditAsync(null);
        _edit.Click += async (_, _) => await AddOrEditAsync(Selected());
        _use.Click += async (_, _) => await UseAsync();
        _delete.Click += async (_, _) => await DeleteAsync();
        _refresh.Click += async (_, _) => await RefreshAsync(manual: true);
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.ItemActivate += async (_, _) => await AddOrEditAsync(Selected());
        _list.ContextMenuStrip = BuildContextMenu((Strings.CtEdit, _edit), (Strings.CtUse, _use), (Strings.CtDelete, _delete));

        Arrange(
            _list, DialogUi.Caption(Strings.CtRegistriesListLabel), _list, DialogUi.Caption(Strings.CtStatusLabel), StatusBox,
            DialogUi.ButtonRow(_search, _add, _edit, _use, _delete, _refresh));
        UpdateButtons();
    }

    public override string Title => Strings.CtTabRegistries;

    public override void FocusMain() => _list.Select();

    private DockerRegistry? Selected() => _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as DockerRegistry : null;

    private bool IsActive(DockerRegistry r) => string.Equals(r.Name, _data.Using, StringComparison.OrdinalIgnoreCase);

    protected override void OnBusyChanged() => UpdateButtons();

    private void UpdateButtons()
    {
        var r = Selected();
        _add.Enabled = !Busy;
        _search.Enabled = !Busy;
        _edit.Enabled = !Busy && r is not null;
        _use.Enabled = !Busy && r is not null && !IsActive(r);
        _delete.Enabled = !Busy && r is { IsDockerHub: false };
        _refresh.Enabled = !Busy;
    }

    protected override async Task RefreshAsync(bool manual)
    {
        if (manual)
        {
            SetStatus(Strings.CtLoading(Strings.CtTabRegistries));
        }

        var data = await TryLoadAsync(token => Service.GetRegistriesAsync(token));
        if (data is null || IsDisposed)
        {
            return;
        }

        _data = data;
        var rows = data.Registries.Select(r => new GridRow(
            r.Name, [r.Name, r.Url, IsActive(r) ? Strings.CtInUse : Strings.CtNotInUse, r.Username.Length > 0 ? r.Username : Strings.CtNone], r)).ToList();
        ListSync.Apply(_list, rows, reorder: true);
        if (manual)
        {
            ListSync.FocusInitial(_list);
        }

        UpdateButtons();
        SetStatus(data.Using is { Length: > 0 } active ? Strings.CtRegistriesSummaryUsing(data.Registries.Count, active) : Strings.CtRegistriesSummary(data.Registries.Count));
    }

    private async Task AddOrEditAsync(DockerRegistry? existing)
    {
        if (Busy)
        {
            return;
        }

        var others = _data.Registries.Where(r => existing is null || r.Name != existing.Name).Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var attempted = string.Empty;
        using var dialog = new FieldsDialog(
            existing is null ? Strings.CtRegistryTitleAdd : Strings.CtRegistryTitleEdit,
            [
                new TextField("name", Strings.CtRegistryNameLabel, Strings.CtRegistryNameName, existing?.Name ?? string.Empty),
                new TextField("url", Strings.CtRegistryUrlLabel, Strings.CtRegistryUrlName, existing?.Url ?? "https://"),
                new TextField("user", Strings.CtRegistryUserLabel, Strings.CtRegistryUserName, existing?.Username ?? string.Empty, false, Strings.CtRegistryUserHint),
                new TextField("password", Strings.CtRegistryPasswordLabel, Strings.CtRegistryPasswordName, string.Empty, true, existing is null ? Strings.CtRegistryUserHint : Strings.CtRegistryPasswordHintEdit),
                new CheckField("trust", Strings.CtRegistryTrust, Strings.CtRegistryTrustName, existing?.TrustSelfSigned ?? false),
            ],
            Strings.CtSave,
            Strings.CtSaveName,
            values =>
            {
                var check = new FieldCheck();
                var name = ((string)values["name"]).Trim();
                var url = ((string)values["url"]).Trim();
                if (name.Length == 0)
                {
                    check.Add("name", Strings.CtRegistryNeedFields);
                }
                else if (others.Contains(name))
                {
                    check.Add("name", Strings.CtRegistryNameTaken);
                }

                if (url.Length == 0)
                {
                    check.Add("url", Strings.CtRegistryNeedFields);
                }

                return check;
            },
            commit: Commit(
                (v, token) =>
                {
                    attempted = ((string)v["name"]).Trim();
                    var url = ((string)v["url"]).Trim();
                    var trust = (bool)v["trust"];
                    // The user name and the password are sent exactly as typed (no trimming of a secret).
                    return existing is null
                        ? Service.CreateRegistryAsync(attempted, url, trust, (string)v["user"], (string)v["password"], token)
                        : Service.SaveRegistryAsync(existing.Name, attempted, url, trust, (string)v["user"], (string)v["password"], token);
                },
                ex => Strings.OperationFailedFor(attempted, Err(ex)),
                _ => "name"));
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        await AfterSavedAsync(existing is null ? Strings.CtRegistryAdded(attempted) : Strings.CtRegistrySaved(attempted));
    }

    private void SearchImages()
    {
        using var dialog = new ImageSearchForm(Session, _data.Using);
        dialog.ShowDialog(FindForm());
    }

    private async Task UseAsync()
    {
        if (Selected() is not { } r || IsActive(r))
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                await Service.UseRegistryAsync(r.Name, Token);
                return Strings.CtRegistryNowUsing(r.Name);
            },
            ex => Strings.OperationFailedFor(r.Name, Err(ex)));
    }

    private async Task DeleteAsync()
    {
        if (Selected() is not { IsDockerHub: false } r)
        {
            return;
        }

        var message = IsActive(r) ? Strings.CtRegistryDeleteConfirmActive(r.Name) : Strings.CtRegistryDeleteConfirm(r.Name);
        if (!ConfirmDestructive(Strings.CtRegistryDeleteTitle(r.Name), message, Strings.CtDeleteButton))
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                await Service.DeleteRegistryAsync(r.Name, Token);
                return Strings.CtRegistryRemoved(r.Name);
            },
            ex => Strings.OperationFailedFor(r.Name, Err(ex)));
    }
}
