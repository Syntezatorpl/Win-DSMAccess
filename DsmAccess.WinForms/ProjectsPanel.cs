using DsmAccess.Core.Containers;

namespace DsmAccess.WinForms;

/// <summary>Compose projects: list and run up (start), stop, restart, build and clean (down) with a readable report.</summary>
internal sealed class ProjectsPanel : ContainerPanel
{
    private readonly ListView _list;
    private readonly Button _start;
    private readonly Button _stop;
    private readonly Button _restart;
    private readonly Button _build;
    private readonly Button _clean;
    private readonly Button _delete;
    private readonly Button _details;
    private readonly Button _refresh;
    private readonly Button _create;
    private IReadOnlyList<DockerProject> _projects = [];

    public ProjectsPanel(AppSession session)
        : base(session)
    {
        _list = DialogUi.Table(
            Strings.CtProjectsListName, null, false,
            (Strings.CtColProject, 200), (Strings.CtColStatus, 150), (Strings.CtColContainers, 90), (Strings.CtColPath, 280), (Strings.CtColUpdated, 160));
        ColumnSorter.SetNumeric(_list, 2, i => (i.Tag as DockerProject)?.ContainerCount); // counts sort as numbers
        ColumnSorter.SetNumeric(_list, 4, i => (i.Tag as DockerProject)?.UpdatedAtLocal?.Ticks);
        _start = DialogUi.Action(Strings.CtProjectUp, Strings.CtProjectUpName);
        _stop = DialogUi.Action(Strings.CtProjectStop, Strings.CtProjectStopName);
        _restart = DialogUi.Action(Strings.CtProjectRestart, Strings.CtProjectRestartName);
        _build = DialogUi.Action(Strings.CtProjectBuild, Strings.CtProjectBuildName);
        _clean = DialogUi.Action(Strings.CtProjectDown, Strings.CtProjectDownName);
        _delete = DialogUi.Action(Strings.CtProjectDelete, Strings.CtProjectDeleteName);
        _details = DialogUi.Action(Strings.CtDetails, Strings.CtProjectDetailsName);
        _refresh = DialogUi.Action(Strings.CtRefresh, Strings.CtRefreshName);
        _create = DialogUi.Action(Strings.CtProjectCreate, Strings.CtProjectCreateName);
        _create.Click += async (_, _) => await CreateAsync();

        _start.Click += async (_, _) => await RunActionAsync(ProjectAction.Start);
        _stop.Click += async (_, _) => await RunActionAsync(ProjectAction.Stop);
        _restart.Click += async (_, _) => await RunActionAsync(ProjectAction.Restart);
        _build.Click += async (_, _) => await RunActionAsync(ProjectAction.Build);
        _clean.Click += async (_, _) => await RunActionAsync(ProjectAction.Clean);
        _delete.Click += async (_, _) => await DeleteAsync();
        _details.Click += async (_, _) => await ShowDetailsAsync();
        _refresh.Click += async (_, _) => await RefreshAsync(manual: true);
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.ItemActivate += async (_, _) => await ShowDetailsAsync();
        _list.ContextMenuStrip = BuildContextMenu(
            (Strings.CtProjectUp, _start), (Strings.CtProjectStop, _stop), (Strings.CtProjectRestart, _restart), (Strings.CtProjectBuild, _build),
            (Strings.CtProjectDown, _clean), (Strings.CtProjectDelete, _delete), (Strings.CtDetails, _details));

        Arrange(
            _list, DialogUi.Caption(Strings.CtProjectsListLabel), _list, DialogUi.Caption(Strings.CtStatusLabel), StatusBox,
            DialogUi.ButtonRow(_create, _start, _stop, _restart, _build, _clean, _delete, _details, _refresh));
        UpdateButtons();
    }

    public override string Title => Strings.CtTabProjects;

    public override void FocusMain() => _list.Select();

    private DockerProject? Selected() => _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as DockerProject : null;

    protected override void OnBusyChanged() => UpdateButtons();

    private void UpdateButtons()
    {
        var p = Selected();
        var ready = p is not null && !Busy;
        _start.Enabled = ready && !p!.IsRunning;
        _stop.Enabled = ready && p!.IsRunning;
        _restart.Enabled = ready && p!.IsRunning;
        _build.Enabled = ready;
        _clean.Enabled = ready;
        _delete.Enabled = ready;
        _details.Enabled = p is not null;
        _refresh.Enabled = !Busy;
        _create.Enabled = !Busy;
    }

    internal static string StatusText(DockerProject p) => p.Status switch
    {
        ProjectStatus.Running => Strings.CtProjectRunning,
        ProjectStatus.Stopped => Strings.CtProjectStopped,
        ProjectStatus.BuildFailed => Strings.CtProjectBuildFailed,
        _ => Strings.CtProjectUnknown(p.StatusRaw),
    };

    protected override async Task RefreshAsync(bool manual)
    {
        if (manual)
        {
            SetStatus(Strings.CtLoading(Strings.CtTabProjects));
        }

        var projects = await TryLoadAsync(token => Service.ListProjectsAsync(token));
        if (projects is null || IsDisposed)
        {
            return;
        }

        _projects = projects;
        var rows = projects.Select(p => new GridRow(
            p.Id, [p.Name, StatusText(p), p.ContainerCount.ToString(System.Globalization.CultureInfo.CurrentCulture), p.Path, Formatters.DateShort(p.UpdatedAtLocal)], p)).ToList();
        ListSync.Apply(_list, rows, reorder: manual);
        if (manual)
        {
            ListSync.FocusInitial(_list);
        }

        UpdateButtons();
        SetStatus(projects.Count == 0 ? Strings.CtNoProjects : Strings.CtProjectsSummary(projects.Count, projects.Count(p => p.IsRunning)));
    }

    private Task RunActionAsync(ProjectAction action) => Selected() is { } p ? RunActionAsync(p, action) : NothingSelected();

    private Task NothingSelected()
    {
        SetStatus(Strings.CtNothingSelected);
        return Task.CompletedTask;
    }

    private async Task RunActionAsync(DockerProject project, ProjectAction action)
    {
        if (action == ProjectAction.Clean
            && !ConfirmDestructive(Strings.CtProjectCleanTitle(project.Name), Strings.CtProjectCleanConfirm(project.Name), Strings.CtCleanButton))
        {
            return;
        }

        SetStatus(Strings.CtProjectInProgress(action, project.Name));
        DockerStreamResult? result = null;
        var ok = await RunAsync(
            async () =>
            {
                result = await Service.RunProjectActionAsync(project.Id, action, Token);
                return result.Succeeded
                    ? Strings.CtProjectOk(action, project.Name)
                    : result.ExitCode is { } code ? Strings.CtProjectFailedExit(action, project.Name, code) : Strings.CtProjectFailedNoExit(action, project.Name);
            },
            ex => Strings.OperationFailedFor(project.Name, Err(ex)));
        if (ok && result is not null && !IsDisposed)
        {
            var text = result.Lines.Count == 0 ? Strings.CtProjectReportEmpty : string.Join("\r\n", result.Lines);
            using var report = new InfoForm(Strings.CtProjectReportTitle(action, project.Name), Strings.CtProjectReportLabel(project.Name), StatusBox.Text + "\r\n\r\n" + text);
            report.ShowDialog(FindForm());
        }
    }

    private async Task DeleteAsync()
    {
        if (Selected() is not { } project)
        {
            return;
        }

        if (!ConfirmDestructive(Strings.CtProjectDeleteTitle(project.Name), Strings.CtProjectDeleteConfirm(project.Name), Strings.CtDeleteButton))
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                await Service.DeleteProjectAsync(project.Id, Token);
                return Strings.CtProjectDeleted(project.Name);
            },
            ex => Strings.OperationFailedFor(project.Name, Err(ex)));
    }

    private async Task ShowDetailsAsync()
    {
        if (Selected() is not { } project)
        {
            SetStatus(Strings.CtNothingSelected);
            return;
        }

        using var dialog = new ProjectDetailsForm(Session, project);
        var result = dialog.ShowDialog(FindForm());
        if (result == DialogResult.OK && dialog.RebuildRequested && !IsDisposed)
        {
            await RunActionAsync(project, ProjectAction.Build);
        }
    }

    private async Task CreateAsync()
    {
        if (Busy)
        {
            return;
        }

        using var dialog = new ProjectCreateForm(Session, _projects.Select(p => p.Name));
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK || IsDisposed)
        {
            return;
        }

        await RefreshAsync(manual: true);
        var name = dialog.CreatedName;
        var result = dialog.StartResult;
        if (result is null)
        {
            SetStatus(Strings.CtProjectCreated(name));
            return;
        }

        SetStatus(result.Succeeded ? Strings.CtProjectCreatedStarted(name) : Strings.CtProjectCreatedNotStarted(name));
        var text = result.Lines.Count == 0 ? Strings.CtProjectReportEmpty : string.Join("\r\n", result.Lines);
        using var report = new InfoForm(Strings.CtProjectReportTitle(ProjectAction.Build, name), Strings.CtProjectReportLabel(name), StatusBox.Text + "\r\n\r\n" + text);
        report.ShowDialog(FindForm());
    }
}
