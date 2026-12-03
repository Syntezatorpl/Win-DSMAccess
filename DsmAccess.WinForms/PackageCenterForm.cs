using DsmAccess.Core.Networking;
using DsmAccess.Core.Packages;
using DsmAccess.Core.Transfer;

namespace DsmAccess.WinForms;

/// <summary>
/// "Centrum pakietów": installed packages and the catalog (two tabs), start/stop, update, repair, install from the catalog with
/// dependency approval, manual SPK installation, package sources and a dynamic uninstall wizard.
/// Only one long operation runs at a time; its progress window offers "Anuluj transfer" and "Zamknij podgląd".
/// </summary>
internal sealed class PackageCenterForm : Form
{
    private enum InstalledFilter { All, Running, Stopped, Updates, Repair }

    private enum CatalogFilter { All, NotInstalled, Installed, Updates, Synology, Community, Beta }

    private readonly AppSession _session;
    private readonly PackageService _service;
    private readonly PackageCenterCapabilities _caps;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly HashSet<string> _busy = new(StringComparer.OrdinalIgnoreCase);

    private readonly TabControl _tabs = new();
    private readonly TextBox _installedSearch = new();
    private readonly ComboBox _installedFilter = new();
    private readonly ListView _installed;
    private readonly Button _start;
    private readonly Button _stop;
    private readonly Button _update;
    private readonly Button _repair;
    private readonly Button _uninstall;
    private readonly Button _installedDetails;

    private readonly TextBox _catalogSearch = new();
    private readonly ComboBox _catalogFilter = new();
    private readonly ListView _catalog;
    private readonly Button _install;
    private readonly Button _catalogUpdate;
    private readonly Button _catalogDetails;

    private readonly TextBox _status;
    private readonly Button _refresh;
    private readonly Button _sources;
    private readonly Button _manual;
    private readonly Button _settings;
    private readonly Button _updateAll;

    private IReadOnlyList<PackageInfo> _packages = [];
    private PackageCatalog _catalogData = PackageCatalog.Empty;
    private Dictionary<string, PackageUpdate> _updates = new(StringComparer.OrdinalIgnoreCase);
    private bool _loading;
    private bool _operating;
    private bool _loadedOnce;

    public PackageCenterForm(AppSession session)
    {
        _session = session;
        _service = new PackageService(session.Transport);
        _caps = _service.GetCapabilities();
        DialogUi.Setup(this, Strings.PkgTitle, new Size(1020, 700));
        KeyPreview = true;

        _tabs.AccessibleName = Strings.PkgTabsName;
        _tabs.Dock = DockStyle.Fill;
        _tabs.TabStop = true;

        // ---- installed tab
        var installedPage = new TabPage(Strings.PkgTabInstalled) { AccessibleName = Strings.PkgTabInstalled, UseVisualStyleBackColor = true };
        _installedSearch.AccessibleName = Strings.PkgSearchName;
        _installedSearch.AccessibleDescription = Strings.PkgSearchDescription;
        _installedSearch.Dock = DockStyle.Fill;
        FillCombo(_installedFilter, Strings.PkgFilterName, Strings.PkgFilterAll, Strings.PkgFilterRunning, Strings.PkgFilterStopped, Strings.PkgFilterUpdates, Strings.PkgFilterRepair);
        _installed = DialogUi.Table(
            Strings.PkgInstalledListName, null, false,
            (Strings.PkgColName, 200), (Strings.PkgColId, 170), (Strings.PkgColVersion, 110), (Strings.PkgColUpdate, 120), (Strings.PkgColStatus, 190), (Strings.PkgColUninstall, 120));
        _start = DialogUi.Action(Strings.PkgStart, Strings.PkgStartName);
        _stop = DialogUi.Action(Strings.PkgStop, Strings.PkgStopName);
        _update = DialogUi.Action(Strings.PkgUpdate, Strings.PkgUpdateName);
        _repair = DialogUi.Action(Strings.PkgRepair, Strings.PkgRepairName);
        _uninstall = DialogUi.Action(Strings.PkgUninstall, Strings.PkgUninstallName);
        _installedDetails = DialogUi.Action(Strings.PkgDetails, Strings.PkgDetailsName);
        BuildPage(
            installedPage, _installedSearch, _installedFilter, _installed, Strings.PkgInstalledListLabel,
            DialogUi.ButtonRow(_start, _stop, _update, _repair, _uninstall, _installedDetails));

        // ---- catalog tab
        var catalogPage = new TabPage(Strings.PkgTabCatalog) { AccessibleName = Strings.PkgTabCatalog, UseVisualStyleBackColor = true };
        _catalogSearch.AccessibleName = Strings.PkgSearchName;
        _catalogSearch.AccessibleDescription = Strings.PkgSearchDescription;
        _catalogSearch.Dock = DockStyle.Fill;
        FillCombo(
            _catalogFilter, Strings.PkgFilterName, Strings.PkgFilterAll, Strings.PkgFilterNotInstalled, Strings.PkgFilterInstalled, Strings.PkgFilterUpdates,
            Strings.PkgFilterSynology, Strings.PkgFilterCommunity, Strings.PkgFilterBeta);
        _catalog = DialogUi.Table(
            Strings.PkgCatalogListName, null, false,
            (Strings.PkgColName, 180), (Strings.PkgColId, 150), (Strings.PkgColVersion, 90), (Strings.PkgColPublisher, 130), (Strings.PkgColSize, 80),
            (Strings.PkgColSource, 110), (Strings.PkgColInstalledVersion, 120), (Strings.PkgColStatus, 200));
        ColumnSorter.SetNumeric(_catalog, 4, i => (i.Tag as PackageUpdate)?.FileSize);
        _install = DialogUi.Action(Strings.PkgInstall, Strings.PkgInstallName);
        _catalogUpdate = DialogUi.Action(Strings.PkgUpdate, Strings.PkgUpdateName);
        _catalogDetails = DialogUi.Action(Strings.PkgDetails, Strings.PkgDetailsName);
        BuildPage(catalogPage, _catalogSearch, _catalogFilter, _catalog, Strings.PkgCatalogListLabel, DialogUi.ButtonRow(_install, _catalogUpdate, _catalogDetails));

        _tabs.TabPages.Add(installedPage);
        _tabs.TabPages.Add(catalogPage);

        // ---- shared area
        var statusLabel = DialogUi.Caption(Strings.PkgStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.PkgStatusName, true, 64);
        _status.Dock = DockStyle.Fill;
        _status.Height = 64;
        _refresh = DialogUi.Action(Strings.PkgRefresh, Strings.PkgRefreshName, Strings.PkgRefreshDescription);
        _sources = DialogUi.Action(Strings.PkgSources, Strings.PkgSourcesName);
        _manual = DialogUi.Action(Strings.PkgManual, Strings.PkgManualName);
        _settings = DialogUi.Action(Strings.PkgSettings, Strings.PkgSettingsName);
        _updateAll = DialogUi.Action(Strings.PkgUpdateAll, Strings.PkgUpdateAllName);
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);

        WireEvents(close);
        BuildContextMenus();

        DialogUi.Stack(this, _tabs, _tabs, statusLabel, _status, DialogUi.ButtonRow(_refresh, _updateAll, _sources, _manual, _settings, close));
        AcceptButton = _refresh;
        CancelButton = close;
        ActiveControl = _tabs;
        UpdateButtons();

        Shown += async (_, _) => await LoadAsync(forceCatalog: false);
        FormClosing += (_, e) =>
        {
            if (_operating && !ConfirmDialog.YesNo(this, Text, Strings.PkgCloseBusy))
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

    // ---------------------------------------------------------------- construction helpers

    private static void FillCombo(ComboBox combo, string accessibleName, params string[] items)
    {
        combo.DropDownStyle = ComboBoxStyle.DropDownList;
        combo.AccessibleName = accessibleName;
        combo.Dock = DockStyle.Fill;
        combo.TabStop = true;
        combo.Items.AddRange(items);
        combo.SelectedIndex = 0;
    }

    private static void BuildPage(TabPage page, TextBox search, ComboBox filter, ListView list, string listLabel, Control buttons)
    {
        var layout = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Fill, Padding = new Padding(6) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var ordered = new Control[]
        {
            DialogUi.Caption(Strings.PkgSearchLabel), search, DialogUi.Caption(Strings.PkgFilterLabel), filter, DialogUi.Caption(listLabel), list, buttons,
        };
        layout.RowCount = ordered.Length;
        for (var i = 0; i < ordered.Length; i++)
        {
            layout.RowStyles.Add(ordered[i] == list ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            ordered[i].TabIndex = i;
            layout.Controls.Add(ordered[i], 0, i);
        }

        page.Controls.Add(layout);
    }

    private void WireEvents(Button close)
    {
        close.Click += (_, _) => Close();
        _refresh.Click += async (_, _) => await LoadAsync(forceCatalog: _tabs.SelectedIndex == 1, announce: true);
        _sources.Click += (_, _) => OpenSources();
        _manual.Click += async (_, _) => await ManualInstallAsync();
        _settings.Click += (_, _) => OpenSettings();
        _updateAll.Click += async (_, _) => await UpdateAllAsync();
        _start.Click += async (_, _) => await SetRunningAsync(true);
        _stop.Click += async (_, _) => await SetRunningAsync(false);
        _update.Click += async (_, _) => await UpdateSelectedAsync(SelectedInstalled());
        _repair.Click += async (_, _) => await RepairSelectedAsync();
        _uninstall.Click += async (_, _) => await UninstallSelectedAsync();
        _installedDetails.Click += (_, _) => ShowInstalledDetails();
        _install.Click += async (_, _) => await InstallSelectedAsync();
        _catalogUpdate.Click += async (_, _) => await UpdateSelectedAsync(SelectedCatalogInstalled());
        _catalogDetails.Click += (_, _) => ShowCatalogDetails();

        _installedSearch.TextChanged += (_, _) => PopulateInstalled();
        _installedFilter.SelectedIndexChanged += (_, _) => PopulateInstalled();
        _catalogSearch.TextChanged += (_, _) => PopulateCatalog();
        _catalogFilter.SelectedIndexChanged += (_, _) => PopulateCatalog();
        _installed.SelectedIndexChanged += (_, _) => UpdateButtons();
        _catalog.SelectedIndexChanged += (_, _) => UpdateButtons();
        _tabs.SelectedIndexChanged += (_, _) => UpdateButtons();
        _installed.ItemActivate += (_, _) => ShowInstalledDetails();
        _catalog.ItemActivate += (_, _) => ShowCatalogDetails();
        KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.F5)
            {
                e.Handled = true;
                await LoadAsync(forceCatalog: _tabs.SelectedIndex == 1, announce: true);
            }
        };
    }

    private void BuildContextMenus()
    {
        var installedMenu = new ListContextMenu();
        var items = new (string Text, Button Button)[]
        {
            (Strings.PkgDetails, _installedDetails), (Strings.PkgRepair, _repair), (Strings.PkgUpdate, _update),
            (Strings.PkgStart, _start), (Strings.PkgStop, _stop), (Strings.PkgUninstall, _uninstall),
        };
        foreach (var (text, button) in items)
        {
            var item = new ToolStripMenuItem(text) { AccessibleName = Strings.Plain(text) };
            item.Click += (_, _) => button.PerformClick();
            installedMenu.Items.Add(item);
        }

        installedMenu.Opening += (_, _) =>
        {
            for (var i = 0; i < items.Length; i++)
            {
                installedMenu.Items[i].Enabled = items[i].Button.Enabled;
            }
        };
        _installed.ContextMenuStrip = installedMenu;
        var auto = new ToolStripMenuItem(Strings.PkgAutoUpdate) { AccessibleName = Strings.Plain(Strings.PkgAutoUpdate) };
        foreach (var (choice, text) in new[] { (AutoUpdateChoice.None, Strings.PkgAutoNone), (AutoUpdateChoice.Important, Strings.PkgAutoImportant), (AutoUpdateChoice.Latest, Strings.PkgAutoLatest) })
        {
            var choiceItem = new ToolStripMenuItem(text) { AccessibleName = Strings.Plain(text) };
            choiceItem.Click += async (_, _) => await SetAutoUpdateAsync(choice);
            auto.DropDownItems.Add(choiceItem);
        }

        installedMenu.Items.Add(auto);
        installedMenu.Opening += (_, _) =>
            auto.Enabled = _caps.CanManageSettings && !_operating && !_loading && SelectedInstalled() is { } p && !_busy.Contains(p.Id);

        var catalogMenu = new ListContextMenu();
        var catalogItems = new (string Text, Button Button)[] { (Strings.PkgDetails, _catalogDetails), (Strings.PkgInstall, _install), (Strings.PkgUpdate, _catalogUpdate) };
        foreach (var (text, button) in catalogItems)
        {
            var item = new ToolStripMenuItem(text) { AccessibleName = Strings.Plain(text) };
            item.Click += (_, _) => button.PerformClick();
            catalogMenu.Items.Add(item);
        }

        catalogMenu.Opening += (_, _) =>
        {
            for (var i = 0; i < catalogItems.Length; i++)
            {
                catalogMenu.Items[i].Enabled = catalogItems[i].Button.Enabled;
            }
        };
        _catalog.ContextMenuStrip = catalogMenu;
    }

    // ---------------------------------------------------------------- state helpers

    private PackageInfo? SelectedInstalled() => _installed.SelectedItems.Count == 1 ? _installed.SelectedItems[0].Tag as PackageInfo : null;

    private PackageUpdate? SelectedCatalog() => _catalog.SelectedItems.Count == 1 ? _catalog.SelectedItems[0].Tag as PackageUpdate : null;

    private PackageInfo? InstalledFor(string id) => _packages.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private PackageInfo? SelectedCatalogInstalled() => SelectedCatalog() is { } item ? InstalledFor(item.PackageId) : null;

    /// <summary>An update exists only when the Synology catalog carries a strictly newer version than the installed one.</summary>
    private PackageUpdate? UpdateFor(PackageInfo package) =>
        package.Version is { } version && _updates.TryGetValue(package.Id, out var update) && PackageVersion.IsNewer(update.Version, version) ? update : null;

    /// <summary>The exact official entry a repair would use: the newer official version, or the installed version and channel exactly.</summary>
    private (PackageUpdate Entry, CatalogOperation Operation)? RepairTarget(PackageInfo package) =>
        PackageTargets.ForRepair(package, _catalogData.Entries, UpdateFor(package));

    private bool CanRepair(PackageInfo package) =>
        _caps.CanRepair && package.RequiresAttention && RepairTarget(package) is { } target && !target.Entry.Requirements.RequiresInteractiveInstaller;

    private bool CanInstall(PackageUpdate item) =>
        _caps.CanInstallFromCatalog && InstalledFor(item.PackageId) is null && !item.Requirements.RequiresInteractiveInstaller;

    private static string StateText(PackageInfo package) => package.State switch
    {
        PackageState.Running => Strings.PkgStateRunning,
        PackageState.Stopped => Strings.PkgStateStopped,
        PackageState.Unsupported => Strings.PkgStateUnsupported,
        PackageState.NeedsRepair => Strings.PkgStateRepair,
        PackageState.Other => Strings.PkgStateOther(package.Status!),
        _ => Formatters.Dash,
    };

    private static string OriginText(PackageUpdate item)
    {
        var origin = item.Origin == PackageOrigin.Synology ? Strings.PkgOriginSynology : Strings.PkgOriginCommunity;
        return item.IsBeta ? Strings.PkgOriginBeta(origin) : origin;
    }

    private void SetOperating(bool operating)
    {
        _operating = operating;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var idle = !_operating && !_loading;
        var pkg = SelectedInstalled();
        var pkgIdle = idle && pkg is not null && !_busy.Contains(pkg.Id);
        var item = SelectedCatalog();
        var installedOfItem = item is null ? null : InstalledFor(item.PackageId);
        (Control Control, bool Enabled)[] next =
        [
            (_start, pkgIdle && _caps.CanControl && pkg!.Startable && !pkg.IsRunning),
            (_stop, pkgIdle && _caps.CanControl && pkg!.Startable && pkg.IsRunning),
            (_update, pkgIdle && _caps.CanInstallUpdates && UpdateFor(pkg!) is not null),
            (_repair, pkgIdle && CanRepair(pkg!)),
            (_uninstall, pkgIdle && _caps.CanUninstall && pkg!.CtlUninstall),
            (_installedDetails, pkg is not null),
            (_install, idle && item is not null && CanInstall(item) && !_busy.Contains(item.PackageId)),
            (_catalogUpdate, idle && installedOfItem is not null && _caps.CanInstallUpdates && UpdateFor(installedOfItem) is not null && !_busy.Contains(installedOfItem.Id)),
            (_catalogDetails, item is not null),
            (_refresh, idle),
            (_sources, idle && _caps.CanManageSources),
            (_manual, idle && _caps.CanInstallManual),
            (_settings, idle && _caps.CanManageSettings),
            (_updateAll, idle && _caps.CanInstallUpdates && _packages.Any(p => UpdateFor(p) is not null)),
        ];

        // A pressed button that is disabled for the work hands the focus to the status, not to its neighbours.
        UiFocus.BeforeDisabling(_status, next);
        foreach (var (control, enabled) in next)
        {
            control.Enabled = enabled;
        }
    }

    private void SetStatus(string text) => _status.Text = text;

    // ---------------------------------------------------------------- loading and lists

    /// <summary>
    /// Loads the installed packages and the catalog. A refresh the user asked for (<paramref name="announce"/>: Odśwież, F5) is also announced: the
    /// status of the installed tab often reads the same after it, and NVDA said only "zaznaczenie usunięte".
    /// </summary>
    private async Task LoadAsync(bool forceCatalog, bool announce = false)
    {
        if (_loading || _operating)
        {
            return;
        }

        _loading = true;
        UpdateButtons();
        SetStatus(Strings.PkgLoading);
        try
        {
            if (!_caps.CanListInstalled)
            {
                throw new DsmException(DsmErrorKind.UnsupportedApi, "SYNO.Core.Package");
            }

            var packages = await _service.ListInstalledAsync(_lifetime.Token);
            var catalog = PackageCatalog.Empty;
            string? catalogError = null;
            if (_caps.CanBrowseCatalog)
            {
                try
                {
                    catalog = await _service.GetCatalogAsync(forceCatalog, _lifetime.Token);
                    catalogError = catalog.CommunityFailure;
                }
                catch (DsmException ex) when (ex.Kind is not (DsmErrorKind.Cancelled or DsmErrorKind.SessionExpired))
                {
                    catalogError = Strings.PkgError(ex);
                }
            }

            _packages = packages;
            _catalogData = catalog;
            _updates = ComputeUpdates(catalog);
            PopulateInstalled();
            PopulateCatalog();
            var summary = Strings.PkgSummary(packages.Count, packages.Count(p => UpdateFor(p) is not null));
            if (!_caps.CanBrowseCatalog)
            {
                summary += " " + Strings.PkgCatalogNotAvailable;
            }
            else if (catalogError is not null)
            {
                summary = Strings.PkgSummaryCatalogError(summary, catalogError);
            }
            else if (forceCatalog && _loadedOnce)
            {
                summary = Strings.PkgCatalogRefreshed(catalog.Entries.Count);
            }

            SetStatus(summary);
            if (announce)
            {
                DialogUi.Announce(_status, summary);
            }

            if (!_loadedOnce)
            {
                _loadedOnce = true;
                ListSync.Focus(_installed);
            }
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            var failure = Strings.PkgLoadFailed(Strings.PkgError(ex));
            SetStatus(failure);
            if (announce)
            {
                DialogUi.Announce(_status, failure, NoticeKind.Failure);
            }
        }
        catch (Exception)
        {
            return;
        }
        finally
        {
            if (!IsDisposed)
            {
                _loading = false;
                UpdateButtons();
            }
        }
    }

    /// <summary>Updates come from Synology-origin entries only, keeping the highest version per package id.</summary>
    private static Dictionary<string, PackageUpdate> ComputeUpdates(PackageCatalog catalog)
    {
        var result = new Dictionary<string, PackageUpdate>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in catalog.Entries.Where(e => e.Origin == PackageOrigin.Synology))
        {
            if (!result.TryGetValue(entry.PackageId, out var current) || PackageVersion.IsNewer(entry.Version, current.Version))
            {
                result[entry.PackageId] = entry;
            }
        }

        return result;
    }

    private static bool Matches(string text, string query) =>
        query.Length == 0 || System.Globalization.CultureInfo.CurrentCulture.CompareInfo.IndexOf(
            text, query, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;

    private void PopulateInstalled()
    {
        var query = _installedSearch.Text.Trim();
        var filter = (InstalledFilter)Math.Max(0, _installedFilter.SelectedIndex);
        var rows = new List<GridRow>();
        foreach (var package in _packages)
        {
            var update = UpdateFor(package);
            var include = filter switch
            {
                InstalledFilter.Running => package.IsRunning,
                InstalledFilter.Stopped => package.State == PackageState.Stopped,
                InstalledFilter.Updates => update is not null,
                InstalledFilter.Repair => package.NeedsAttention,
                _ => true,
            };
            if (!include || !(Matches(package.DisplayName, query) || Matches(package.Id, query)))
            {
                continue;
            }

            rows.Add(new GridRow(
                package.Id,
                [
                    package.DisplayName,
                    package.Id,
                    Formatters.OrDash(package.Version),
                    update?.Version ?? Formatters.Dash,
                    _busy.Contains(package.Id) ? Strings.PkgBusyFor(package.DisplayName) : StateText(package),
                    package.HasUninstallPages ? Strings.PkgAsksQuestions : Formatters.Dash,
                ],
                package));
        }

        ListSync.Apply(_installed, rows, reorder: false);
        if (_installed.SelectedItems.Count == 0 && _installed.Items.Count > 0 && _installed.FocusedItem is null)
        {
            // Keep keyboard focus meaningful without stealing it from another control.
            _installed.Items[0].Focused = true;
        }

        UpdateButtons();
    }

    private string CatalogStatusText(PackageUpdate item, PackageInfo? installed)
    {
        if (installed is not null)
        {
            return UpdateFor(installed) is not null && _updates.TryGetValue(item.PackageId, out var u) && u.Key == item.Key ? Strings.PkgUpdateAvailable : Strings.PkgUpToDate;
        }

        if (item.Requirements.RequiresInteractiveInstaller)
        {
            return Strings.PkgNeedsDsmWizard;
        }

        return _caps.CanInstallFromCatalog ? Strings.PkgNotInstalled : Strings.PkgInstallUnavailable;
    }

    private void PopulateCatalog()
    {
        var query = _catalogSearch.Text.Trim();
        var filter = (CatalogFilter)Math.Max(0, _catalogFilter.SelectedIndex);
        var rows = new List<GridRow>();
        foreach (var item in _catalogData.Entries)
        {
            var installed = InstalledFor(item.PackageId);
            var hasUpdate = installed is not null && UpdateFor(installed) is not null;
            var include = filter switch
            {
                CatalogFilter.NotInstalled => installed is null,
                CatalogFilter.Installed => installed is not null,
                CatalogFilter.Updates => hasUpdate,
                CatalogFilter.Synology => item.Origin == PackageOrigin.Synology,
                CatalogFilter.Community => item.Origin == PackageOrigin.Community,
                CatalogFilter.Beta => item.IsBeta,
                _ => true,
            };
            if (!include || !(Matches(item.DisplayName, query) || Matches(item.PackageId, query) || Matches(item.Version, query)
                || Matches(item.Maintainer ?? string.Empty, query) || Matches(item.Summary ?? string.Empty, query)))
            {
                continue;
            }

            rows.Add(new GridRow(
                item.Key,
                [
                    item.DisplayName,
                    item.PackageId,
                    item.Version,
                    Formatters.OrDash(item.Maintainer),
                    Formatters.DecimalBytes(item.FileSize),
                    OriginText(item),
                    installed is null ? Formatters.Dash : installed.Version ?? Strings.PkgInstalledUnknownVersion, // the state column says "not installed"
                    CatalogStatusText(item, installed),
                ],
                item));
        }

        ListSync.Apply(_catalog, rows, reorder: false);
        UpdateButtons();
    }

    // ---------------------------------------------------------------- simple operations

    /// <summary>Runs one short operation (start, stop, uninstall) with the busy guard; a failure is a modal message, then the lists reload.</summary>
    private async Task RunSimpleAsync(PackageInfo package, string progressText, Func<CancellationToken, Task> work, string successText)
    {
        if (_operating || !_busy.Add(package.Id))
        {
            SetStatus(Strings.PkgBusy);
            return;
        }

        SetOperating(true);
        SetStatus(progressText);
        PopulateInstalled();
        string message;
        var succeeded = false;
        try
        {
            await work(_lifetime.Token);
            message = successText;
            succeeded = true;
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            message = Strings.PkgOpFailedFor(package.DisplayName, Strings.PkgError(ex));
            DialogUi.ShowError(this, Text, message);
        }
        catch (Exception)
        {
            return;
        }
        finally
        {
            _busy.Remove(package.Id);
            if (!IsDisposed)
            {
                SetOperating(false);
            }
        }

        if (IsDisposed)
        {
            return;
        }

        await LoadAsync(forceCatalog: false);
        SetStatus(message);
        if (succeeded)
        {
            // A failure was a modal message already. The focus may be on the status, where the disabled button handed it.
            DialogUi.Announce(_status, message);
        }
    }

    private async Task SetRunningAsync(bool run)
    {
        if (SelectedInstalled() is not { } package)
        {
            SetStatus(Strings.PkgNothingSelected);
            return;
        }

        await RunSimpleAsync(
            package,
            run ? Strings.PkgOpStarting(package.DisplayName) : Strings.PkgOpStopping(package.DisplayName),
            token => _service.SetRunningAsync(package.Id, run, token),
            run ? Strings.PkgStarted(package.DisplayName) : Strings.PkgStopped(package.DisplayName));
    }

    /// <summary>
    /// Uninstall. The questions of the package are read and validated first; a package whose questions cannot
    /// be read, are drawn by DSM's own code or contain something this program does not support is refused with an explanation and the
    /// uninstall goes no further (nothing is sent). The request can only be made from an <see cref="UninstallApproval"/>, which the
    /// validated plan creates from the answers the user confirmed (or, for a package that genuinely asks nothing, from the plain
    /// confirmation).
    /// </summary>
    private async Task UninstallSelectedAsync()
    {
        if (SelectedInstalled() is not { } package)
        {
            SetStatus(Strings.PkgNothingSelected);
            return;
        }

        var reads = package.MayAskUninstallQuestions;
        if (reads)
        {
            SetStatus(Strings.PkgWizardLoading);
            SetOperating(true);
        }

        UninstallPlan plan;
        try
        {
            plan = await _service.PrepareUninstallAsync(package, _lifetime.Token);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            if (reads)
            {
                SetOperating(false);
            }

            ReportUninstallRefusal(package, ex);
            return;
        }
        catch (Exception)
        {
            return;
        }

        if (reads)
        {
            SetOperating(false);
        }

        UninstallApproval approval;
        try
        {
            if (plan.Wizard is { } wizard)
            {
                using var dialog = new UninstallWizardForm(package.DisplayName, wizard);
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    SetStatus(string.Empty);
                    RestoreUninstallFocus();
                    return;
                }

                approval = plan.Approve(dialog.Answers);
            }
            else
            {
                if (!ConfirmDialog.Confirm(this, Strings.PkgConfirmUninstallTitle, Strings.PkgConfirmUninstall(package.DisplayName), Strings.PkgUninstallButton, destructive: true))
                {
                    RestoreUninstallFocus();
                    return;
                }

                approval = plan.ApproveWithoutQuestions();
            }
        }
        catch (PackageCenterException ex)
        {
            ReportUninstallRefusal(package, ex);
            return;
        }

        await RunSimpleAsync(
            package,
            Strings.PkgOpUninstalling(package.DisplayName),
            token => _service.UninstallAsync(approval, token),
            Strings.PkgUninstalled(package.DisplayName));
    }

    /// <summary>An uninstall that was stopped before anything was sent: the reason as the status and as a modal message, then the focus back where the user started.</summary>
    private void ReportUninstallRefusal(PackageInfo package, Exception ex)
    {
        var message = Strings.PkgOpFailedFor(package.DisplayName, Strings.PkgError(ex));
        SetStatus(message);
        DialogUi.ShowError(this, Text, message);
        RestoreUninstallFocus();
    }

    /// <summary>Operations disable the buttons, which can take the focus away; after a refusal or a cancelled dialog the focus returns to the Uninstall button, else to the list.</summary>
    private void RestoreUninstallFocus()
    {
        if (IsDisposed)
        {
            return;
        }

        if (_uninstall.Enabled)
        {
            _uninstall.Focus();
        }
        else
        {
            _installed.Focus();
        }
    }

    // ---------------------------------------------------------------- catalog operations

    private async Task InstallSelectedAsync()
    {
        if (SelectedCatalog() is not { } item)
        {
            SetStatus(Strings.PkgNothingSelected);
            return;
        }

        if (InstalledFor(item.PackageId) is not null)
        {
            SetStatus(Strings.PkgAlreadyInstalled(item.DisplayName));
            return;
        }

        await RunCatalogOperationAsync(
            item, CatalogOperation.Install, busyId: item.PackageId, displayName: item.DisplayName,
            progressText: Strings.PkgOpInstalling(item.DisplayName), successText: Strings.PkgInstalled(item.DisplayName));
    }

    /// <summary>Updates to the one Synology entry that <see cref="UpdateFor"/> names; the plan and its confirmation show that exact entry.</summary>
    private async Task UpdateSelectedAsync(PackageInfo? package)
    {
        if (package is null)
        {
            SetStatus(Strings.PkgNothingSelected);
            return;
        }

        if (UpdateFor(package) is not { } update)
        {
            SetStatus(Strings.PkgNoUpdate(package.DisplayName));
            return;
        }

        await RunCatalogOperationAsync(
            update, CatalogOperation.Upgrade, busyId: package.Id, displayName: package.DisplayName,
            progressText: Strings.PkgOpUpdating(package.DisplayName), successText: Strings.PkgUpdated(package.DisplayName));
    }

    private async Task RepairSelectedAsync()
    {
        if (SelectedInstalled() is not { } package)
        {
            SetStatus(Strings.PkgNothingSelected);
            return;
        }

        if (RepairTarget(package) is not { } target)
        {
            SetStatus(Strings.PkgNoOfficialPackage(package.DisplayName));
            return;
        }

        var withUpdate = target.Operation == CatalogOperation.RepairWithNewerVersion;
        await RunCatalogOperationAsync(
            target.Entry, target.Operation, busyId: package.Id, displayName: package.DisplayName, progressText: Strings.PkgOpRepairing(package.DisplayName),
            successText: withUpdate ? Strings.PkgRepairedUpdated(package.DisplayName) : Strings.PkgRepaired(package.DisplayName));
    }

    /// <summary>
    /// The confirmation of a complete plan: the operation's sentence, then every step exactly as it will be sent (built from the plan's
    /// own values by <see cref="Strings.PkgPlanLine(PackagePlanNode, SignatureCheck)"/>), with DSM's signature check requested for every step.
    /// A plan with community packages also offers "Skip the signature check…" (never the default), which opens a separate consent naming each
    /// skipped package (Enter and Esc cancel). Returns the approval of exactly that plan, or null when the user cancels either dialog.
    /// </summary>
    private PackageInstallApproval? AskPlanApproval(PackageInstallPlan plan, string displayName)
    {
        var choice = ConfirmDialog.Ask(this, PackagePrompts.ForPlan(plan, displayName, out var waiverChoice));
        if (choice < 0)
        {
            return null;
        }

        if (choice != waiverChoice)
        {
            return PackagePrompts.ApprovalFor(plan, choice, waiver: null);
        }

        var waiver = plan.WaiveSignatureCheck();
        var consent = ConfirmDialog.Ask(this, PackagePrompts.ForCatalogWaiver(waiver));
        return consent < 0 ? null : PackagePrompts.ApprovalFor(plan, consent, waiver);
    }

    /// <summary>
    /// Makes the plan first (reads only), shows all of it for approval, then runs exactly the approved plan in a progress window that can be
    /// cancelled or closed independently. Nothing is installed that the confirmation did not list.
    /// </summary>
    private async Task RunCatalogOperationAsync(
        PackageUpdate entry, CatalogOperation operation, string busyId, string displayName, string progressText, string successText)
    {
        if (_operating || !_busy.Add(busyId))
        {
            SetStatus(Strings.PkgBusy);
            return;
        }

        // Planning and the confirmation now happen while the buttons are disabled; when nothing runs afterwards the focus goes back here.
        var startedFrom = ActiveControl;
        Control? returnFocus = null;
        SetOperating(true);
        PopulateInstalled();
        var reload = false;
        try
        {
            SetStatus(Strings.PkgOpPlanning(displayName));
            PackageInstallPlan plan;
            try
            {
                plan = await _service.PlanInstallationAsync(entry, operation, _lifetime.Token);
            }
            catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
            {
                var message = Strings.PkgOpFailedFor(entry.PackageId, Strings.PkgError(ex));
                SetStatus(message);
                DialogUi.ShowError(this, Text, message);
                returnFocus = startedFrom;
                return;
            }

            if (AskPlanApproval(plan, displayName) is not { } approval)
            {
                SetStatus(string.Empty);
                returnFocus = startedFrom;
                return;
            }

            SetStatus(progressText);
            var outcome = await LiveOperationForm.RunAsync(
                this,
                Strings.PkgOpTitle(displayName),
                async (form, token) =>
                {
                    form.Report(Strings.PkgOpPreparing(displayName));
                    var progress = new SyncProgress<PackageOperationProgress>(p =>
                        form.Report(p.StepCount > 1 && p.PackageName is not null
                            ? Strings.PkgOpDownloadingStep(p.PackageName, p.Step, p.StepCount, p.StatusChecks)
                            : Strings.PkgOpStatusCheck(displayName, p.StatusChecks)));
                    await _service.ExecutePlanAsync(approval, progress, token);
                    return approval.SignatureWaiver is { } waived
                        ? successText + " " + Strings.PkgSignatureSkippedNote(waived.Steps.Select(s => $"{s.DisplayName} {s.Version}"))
                        : successText;
                },
                ex => Strings.PkgOpFailedFor(entry.PackageId, Strings.PkgError(ex))
                    + (SignatureOutcome.MayBeSignatureRefusal(approval, ex) ? " " + Strings.PkgSignatureRefusalHint : string.Empty));
            reload = !outcome.Cancelled;
            if (!IsDisposed)
            {
                SetStatus(outcome.Message);
            }
        }
        catch (Exception) when (IsDisposed)
        {
            return;
        }
        finally
        {
            _busy.Remove(busyId);
            if (!IsDisposed)
            {
                SetOperating(false);
                if (returnFocus is not null)
                {
                    FocusBack(returnFocus);
                }
            }
        }

        if (reload && !IsDisposed)
        {
            var message = _status.Text;
            await LoadAsync(forceCatalog: true);
            SetStatus(message);
        }
    }

    /// <summary>Back to the control that started an operation when it can take the focus again, else to the list of the current tab.</summary>
    private void FocusBack(Control control)
    {
        if (control.CanFocus)
        {
            control.Focus();
        }
        else
        {
            (_tabs.SelectedIndex == 1 ? _catalog : _installed).Focus();
        }
    }

    // ---------------------------------------------------------------- manual installation

    private async Task ManualInstallAsync()
    {
        if (_operating)
        {
            return;
        }

        using var picker = new OpenFileDialog
        {
            Title = Strings.PkgSpkTitle,
            Filter = Strings.PkgSpkFilter,
            CheckFileExists = true,
            Multiselect = false,
        };
        if (picker.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var path = picker.FileName;
        var file = Path.GetFileName(path);
        if (!string.Equals(Path.GetExtension(path), ".spk", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, Strings.PkgSpkInvalid, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        // The default action installs with DSM's signature check requested; "Skip the signature check…" is never the default and only
        // leads to a separate consent after DSM has read the uploaded file's id and version.
        var choice = ConfirmDialog.Ask(this, PackagePrompts.ForManual(file, out var waiverChoice));
        if (choice < 0)
        {
            return;
        }

        var busyKey = "manual:" + file.ToLowerInvariant();
        if (!_busy.Add(busyKey))
        {
            SetStatus(Strings.PkgBusy);
            return;
        }

        SetOperating(true);
        var reload = false;
        try
        {
            var outcome = choice == waiverChoice ? await ManualInstallWithoutCheckAsync(path, file) : await ManualInstallCheckedAsync(path, file);
            reload = outcome is { Cancelled: false };
            if (outcome is { } done && !IsDisposed)
            {
                SetStatus(done.Message);
            }
        }
        finally
        {
            _busy.Remove(busyKey);
            if (!IsDisposed)
            {
                SetOperating(false);
            }
        }

        if (reload && !IsDisposed)
        {
            var message = _status.Text;
            await LoadAsync(forceCatalog: true);
            SetStatus(message);
        }
    }

    private SyncProgress<TransferProgress> UploadProgress(LiveOperationForm form, string file) => new(p =>
        form.Report(
            p.Fraction is { } f && f < 1 ? Strings.PkgOpUpload(file, f.ToString("P0", System.Globalization.CultureInfo.CurrentCulture)) : Strings.PkgOpInstallingOnNas(file),
            p.Fraction));

    /// <summary>Upload and installation in one progress window, with DSM's signature check requested (the default).</summary>
    private Task<OperationOutcome> ManualInstallCheckedAsync(string path, string file)
    {
        ManualInstallApproval? approval = null;
        return LiveOperationForm.RunAsync(
            this,
            Strings.PkgOpTitle(file),
            async (form, token) =>
            {
                var plan = await _service.UploadManualAsync(path, UploadProgress(form, file), token);
                form.Report(Strings.PkgOpInstallingOnNas(file));
                approval = plan.Approve();
                return Strings.PkgInstalled(await _service.InstallUploadedAsync(approval, token));
            },
            // Without an approval the failure ended the upload: its text says whether the file may already be on the NAS.
            ex => Strings.PkgOpFailedFor(file, approval is null ? Strings.PkgUploadError(ex) : Strings.PkgError(ex))
                + (approval is not null && SignatureOutcome.MayBeSignatureRefusal(approval, ex) ? " " + Strings.PkgSignatureRefusalHint : string.Empty));
    }

    /// <summary>
    /// The expert path: upload only, then the separate consent naming what DSM read from the file (id, version, local file, size, the
    /// skipped control; Enter and Esc cancel), then the installation without the check. A refused or cancelled consent removes the uploaded file
    /// and installs nothing. Returns null when no installation was attempted (the status is set here).
    /// </summary>
    private async Task<OperationOutcome?> ManualInstallWithoutCheckAsync(string path, string file)
    {
        ManualPackagePlan? uploaded = null;
        var upload = await LiveOperationForm.RunAsync(
            this,
            Strings.PkgOpTitle(file),
            async (form, token) =>
            {
                uploaded = await _service.UploadManualAsync(path, UploadProgress(form, file), token);
                return Strings.PkgManualUploaded(uploaded);
            },
            ex => Strings.PkgOpFailedFor(file, Strings.PkgUploadError(ex)));
        if (uploaded is null)
        {
            if (!IsDisposed)
            {
                SetStatus(upload.Message);
            }

            return null;
        }

        if (IsDisposed)
        {
            // The window closed while the file was uploaded: nobody can give the consent, so the upload is removed and nothing is installed.
            await _service.DiscardUploadAsync(uploaded);
            return null;
        }

        ManualSignatureWaiver waiver;
        try
        {
            waiver = uploaded.WaiveSignatureCheck();
        }
        catch (PackageCenterException ex)
        {
            var removed = await _service.DiscardUploadAsync(uploaded);
            var message = Strings.PkgOpFailedFor(file, Strings.PkgError(ex)) + " " + Strings.PkgManualDiscarded(file, removed);
            if (!IsDisposed)
            {
                SetStatus(message);
                DialogUi.ShowError(this, Text, message);
            }

            return null;
        }

        if (ConfirmDialog.Ask(this, PackagePrompts.ForManualWaiver(waiver)) < 0)
        {
            var removed = await _service.DiscardUploadAsync(uploaded);
            if (!IsDisposed)
            {
                SetStatus(Strings.PkgManualDiscarded(file, removed));
            }

            return null;
        }

        var approval = uploaded.Approve(waiver);
        return await LiveOperationForm.RunAsync(
            this,
            Strings.PkgOpTitle(file),
            async (form, token) =>
            {
                form.Report(Strings.PkgOpInstallingOnNas(file));
                var name = await _service.InstallUploadedAsync(approval, token);
                return Strings.PkgInstalled(name) + " " + Strings.PkgSignatureSkippedNote([$"{uploaded.DisplayName} {uploaded.Version}"]);
            },
            ex => Strings.PkgOpFailedFor(file, Strings.PkgError(ex)));
    }

    // ---------------------------------------------------------------- sources and details

    private void OpenSettings()
    {
        // The window passes no snapshot of the per-package choices; every save rebuilds them from a fresh read.
        using var dialog = new PackageSettingsForm(_session, _caps.CanManageSources);
        dialog.ShowDialog(this);
        _ = LoadAsync(forceCatalog: false);
    }

    private async Task SetAutoUpdateAsync(AutoUpdateChoice choice)
    {
        if (SelectedInstalled() is not { } package)
        {
            SetStatus(Strings.PkgNothingSelected);
            return;
        }

        var name = choice switch { AutoUpdateChoice.Latest => Strings.PkgAutoLatest, AutoUpdateChoice.Important => Strings.PkgAutoImportant, _ => Strings.PkgAutoNone };
        await RunSimpleAsync(
            package,
            Strings.PkgOpAutoUpdate(package.DisplayName),
            token => _service.SetPackageAutoUpdateAsync(_packages, package.Id, choice, token),
            Strings.PkgAutoUpdateDone(package.DisplayName, Strings.Plain(name)));
    }

    /// <summary>
    /// Updates every package that has a newer official version, one at a time, each to exactly the entry listed in the confirmation. The
    /// batch itself runs in Core (<see cref="PackageService.UpdateEachAsync"/>): a package that would need other packages is skipped, a failure
    /// is collected and the loop goes on, a cancellation stops at once; the summary names every package's outcome.
    /// </summary>
    private async Task UpdateAllAsync()
    {
        var pairs = _packages.Select(p => (Package: p, Update: UpdateFor(p))).Where(x => x.Update is not null && !_busy.Contains(x.Package.Id)).ToList();
        if (pairs.Count == 0)
        {
            SetStatus(Strings.PkgNoUpdates);
            return;
        }

        var lines = pairs.Select(x => Strings.PkgUpdateAllLine(x.Package.DisplayName, x.Package.Version, x.Update!)).ToList();
        var accepted = ConfirmDialog.Ask(
            this, Strings.PkgUpdateAllTitle, Strings.PkgUpdateAllConfirm(pairs.Count) + " " + Strings.PkgUpdateAllNote, [Strings.PkgUpdateAllButton],
            listLabel: Strings.PkgUpdateAllListLabel, listName: Strings.PkgUpdateAllListName, listItems: lines);
        if (accepted != 0 || _operating)
        {
            return;
        }

        foreach (var (package, _) in pairs)
        {
            _busy.Add(package.Id);
        }

        SetOperating(true);
        PopulateInstalled();
        var reload = false;
        var incomplete = false;
        try
        {
            var updates = pairs.Select(x => x.Update!).ToList();
            var outcome = await LiveOperationForm.RunAsync(
                this,
                Strings.PkgUpdateAllTitle,
                async (form, token) =>
                {
                    var progress = new SyncProgress<PackageBatchProgress>(p =>
                        form.Report(Strings.PkgUpdateAllStep(p.Update.DisplayName, p.Index, p.Count)
                            + (p.Step is { } step ? " " + Strings.PkgOpStatusCheck(p.Update.DisplayName, step.StatusChecks) : string.Empty)));
                    var result = await _service.UpdateEachAsync(updates, progress, token);
                    if (result.WasCancelled && result.Items.All(i => i.State is PackageBatchState.Cancelled or PackageBatchState.NotStarted))
                    {
                        // Nothing finished before the user stopped: the plain cancellation text says that the NAS may go on.
                        throw new OperationCanceledException(token);
                    }

                    incomplete = result.Items.Any(i => i.State != PackageBatchState.Updated);
                    return Strings.PkgBatchSummary(result);
                },
                ex => Strings.PkgOpFailedFor(Strings.PkgTitle, Strings.PkgError(ex)));
            reload = !outcome.Cancelled;
            if (!IsDisposed)
            {
                SetStatus(outcome.Message);
                if (incomplete)
                {
                    MessageBox.Show(this, outcome.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }
        finally
        {
            foreach (var (package, _) in pairs)
            {
                _busy.Remove(package.Id);
            }

            if (!IsDisposed)
            {
                SetOperating(false);
            }
        }

        if (reload && !IsDisposed)
        {
            var message = _status.Text;
            await LoadAsync(forceCatalog: true);
            SetStatus(message);
        }
    }

    private void OpenSources()
    {
        using var dialog = new PackageSourcesForm(_session);
        dialog.ShowDialog(this);
        _ = LoadAsync(forceCatalog: true);
    }

    /// <summary>One "label: value" line of the details; a value of several lines starts on its own line under the label.</summary>
    internal static string Line(string label, string? value) =>
        value is null ? string.Empty : value.Contains('\n') ? $"{label}:\r\n{value}\r\n" : $"{label}: {value}\r\n";

    private void ShowInstalledDetails()
    {
        if (SelectedInstalled() is not { } p)
        {
            SetStatus(Strings.PkgNothingSelected);
            return;
        }

        var text = new System.Text.StringBuilder();
        text.Append(Line(Strings.PkgFieldName, p.DisplayName)).Append(Line(Strings.PkgFieldId, p.Id));
        text.Append(Line(Strings.PkgFieldInstalledVersion, p.Version)).Append(Line(Strings.PkgFieldStatus, StateText(p)));
        if (p.IsUnsupported)
        {
            text.Append(Strings.PkgUnsupportedExplanation).Append("\r\n");
        }

        text.Append(Line(Strings.PkgFieldPublisher, p.Maintainer)).Append(Line(Strings.PkgFieldVolume, p.InstalledVolume));
        text.Append(Line(Strings.PkgFieldUpdatedOn, p.UpdatedAt));
        if (p.IsBeta)
        {
            text.Append(Line(Strings.PkgFieldBeta, Strings.PkgYes));
        }

        text.Append(Line(Strings.PkgFieldInstallType, Jx2.NonEmpty(p.InstallType))).Append(Line(Strings.PkgFieldSummary, PackageText.Readable(p.Summary)));
        foreach (var url in p.WebInterfaces)
        {
            text.Append(Line(Strings.PkgFieldWeb, url));
        }

        text.Append(Line(Strings.PkgFieldStartStop, YesNo(_caps.CanControl && p.Startable)));
        text.Append(Line(Strings.PkgFieldDirectUninstall, YesNo(_caps.CanUninstall && p.CtlUninstall)));
        if (p.HasUninstallPages)
        {
            text.Append(Line(Strings.PkgFieldUninstallAsks, Strings.PkgUninstallAsksText));
        }

        if (_catalogData.Entries.FirstOrDefault(e => e.PackageId.Equals(p.Id, StringComparison.OrdinalIgnoreCase)) is { } entry)
        {
            text.Append(Line(Strings.PkgFieldSource, OriginText(entry))).Append(Line(Strings.PkgFieldCatalogVersion, entry.Version));
            text.Append(Line(Strings.PkgFieldSize, Formatters.DecimalBytesExact(entry.FileSize))).Append(Line(Strings.PkgFieldChangelog, PackageText.Readable(entry.Changelog)));
        }
        else
        {
            text.Append(Strings.PkgNotInCatalog).Append("\r\n");
        }

        using var dialog = new InfoForm(Strings.PkgDetailsTitle(p.DisplayName), Strings.PkgDetailsLabel, text.ToString().TrimEnd());
        dialog.ShowDialog(this);
    }

    private void ShowCatalogDetails()
    {
        if (SelectedCatalog() is not { } item)
        {
            SetStatus(Strings.PkgNothingSelected);
            return;
        }

        var installed = InstalledFor(item.PackageId);
        var categories = _catalogData.Categories.Where(c => item.Categories.Contains(c.Id)).Select(c => c.Name).ToList();
        using var dialog = new InfoForm(Strings.PkgDetailsTitle(item.DisplayName), Strings.PkgDetailsLabel, CatalogDetailsText(item, categories, CatalogStatusText(item, installed)));
        dialog.ShowDialog(this);
    }

    /// <summary>
    /// The details of a catalog entry. The categories have their own label (not a second "Źródło" row next to the
    /// origin), and the description and "what's new" are plain lines (<see cref="PackageText.Readable"/>), not DSM's HTML.
    /// </summary>
    internal static string CatalogDetailsText(PackageUpdate item, IReadOnlyList<string> categories, string status)
    {
        var text = new System.Text.StringBuilder();
        text.Append(Line(Strings.PkgFieldName, item.DisplayName)).Append(Line(Strings.PkgFieldId, item.PackageId)).Append(Line(Strings.PkgFieldCatalogVersion, item.Version));
        text.Append(Line(Strings.PkgFieldSource, OriginText(item))).Append(Line(Strings.PkgFieldBeta, YesNo(item.IsBeta)));
        text.Append(Line(Strings.PkgFieldPublisher, item.Maintainer)).Append(Line(Strings.PkgFieldSize, Formatters.DecimalBytesExact(item.FileSize)));
        if (categories.Count > 0)
        {
            text.Append(Line(Strings.PkgFieldCategories, string.Join(", ", categories)));
        }

        text.Append(Line(Strings.PkgFieldStatus, status));
        text.Append(Line(Strings.PkgFieldSummary, PackageText.Readable(item.Summary))).Append(Line(Strings.PkgFieldChangelog, PackageText.Readable(item.Changelog)));
        return text.ToString().TrimEnd();
    }

    private static string YesNo(bool value) => value ? Strings.PkgYes : Strings.PkgNo;

    /// <summary>IProgress that runs the handler on the reporting thread (the live window is thread-safe).</summary>
    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}

internal static class Jx2
{
    public static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
