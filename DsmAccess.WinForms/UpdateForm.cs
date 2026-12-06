using System.Diagnostics;
using System.Globalization;
using System.Text;
using DsmAccess.Core.Updates;

namespace DsmAccess.WinForms;

/// <summary>
/// "Aktualizacje programu": the answer of a check for a new version, the changes since the installed version and, after the user's consent,
/// the download of the release file. A finished, checked download closes the window with OK and <see cref="Prepared"/>; the caller then closes
/// the program, which installs it (<see cref="AppUpdates.LaunchPending"/>).
/// <para>
/// The window can open on its own at program start, while the user may be typing in the sign-in window, so Enter and Esc never start
/// the download: both answer "Nie teraz" (or "Zamknij"), as in a confirmation of a change that cannot be undone. The download starts only
/// with its own button. During the download Esc cancels it first, like a sign-in in progress; the next Esc closes the window.
/// </para>
/// <para>
/// The status box changes only when the stage changes (checking, downloading, extracting, a result), and every change is announced;
/// the progress of the download is shown by the progress bar alone, so nothing rewrites a text the user may be reading.
/// </para>
/// </summary>
internal sealed class UpdateForm : Form
{
    private readonly TextBox _summary;
    private readonly TextBox _changes;
    private readonly TextBox _status;
    private readonly ProgressBar _progress = new();
    private readonly Button _install;
    private readonly Button _page;
    private readonly Button _close;
    private readonly bool _checkOnShow;
    private UpdateOffer? _offer;
    private ReleaseAsset? _asset;
    private PackageKind _kind;
    private CancellationTokenSource? _cts;
    private bool _working;

    private UpdateForm(UpdateOffer? offer, bool checkOnShow)
    {
        _checkOnShow = checkOnShow;
        DialogUi.Setup(this, Strings.AppUpdTitle, new Size(660, 560));

        var summaryLabel = DialogUi.Caption(Strings.AppUpdSummaryLabel);
        _summary = DialogUi.ReadOnlyText(Strings.AppUpdSummaryName, true, 110);
        var changesLabel = DialogUi.Caption(Strings.AppUpdChangesLabel);
        _changes = DialogUi.ReadOnlyText(Strings.AppUpdChangesName, true, 200);
        var statusLabel = DialogUi.Caption(Strings.AppUpdStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.AppUpdStatusName, true, 60);
        _progress.Dock = DockStyle.Fill;
        _progress.Minimum = 0;
        _progress.Maximum = 100;
        _progress.TabStop = false;
        _progress.AccessibleName = Strings.AppUpdProgressName;

        _install = DialogUi.Action(Strings.AppUpdInstall, Strings.AppUpdInstallName);
        _page = DialogUi.Action(Strings.AppUpdOpenPage, Strings.AppUpdOpenPageName);
        _close = DialogUi.Action(Strings.AppUpdNotNow, Strings.AppUpdNotNowName);
        _install.Click += async (_, _) => await DownloadAsync();
        _page.Click += (_, _) => OpenReleasePage();
        _close.Click += (_, _) => CloseOrCancel();

        DialogUi.Stack(this, _changes, summaryLabel, _summary, changesLabel, _changes, statusLabel, _status, _progress, DialogUi.ButtonRow(_install, _page, _close));
        AcceptButton = _close;
        CancelButton = _close;

        // CancelButton gives the button DialogResult.Cancel, which would close the window on Esc during a download; the click handler decides.
        _close.DialogResult = DialogResult.None;

        if (offer is not null)
        {
            ShowOffer(offer);
            ActiveControl = _summary;
        }
        else
        {
            ShowChecking();
            ActiveControl = _status;
        }

        Shown += async (_, _) =>
        {
            if (_checkOnShow)
            {
                DialogUi.Announce(_status, _status.Text, NoticeKind.Progress);
                await CheckAsync();
            }
        };
        FormClosing += (_, e) =>
        {
            if (_working && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true; // the title bar's Close cancels the download first, like Esc
                _cts?.Cancel();
            }
        };
        FormClosed += (_, _) => _cts?.Cancel();
    }

    /// <summary>The update the user chose to install, downloaded and checked; set when the window closes with OK.</summary>
    public PreparedUpdate? Prepared { get; private set; }

    internal TextBox SummaryBox => _summary;

    internal TextBox ChangesBox => _changes;

    internal TextBox StatusBox => _status;

    internal Button InstallButton => _install;

    internal Button PageButton => _page;

    internal Button CloseButton => _close;

    /// <summary>The window for Help > Check for updates: it checks when it opens.</summary>
    public static UpdateForm ForCheck() => new(null, checkOnShow: true);

    /// <summary>The window for an update found by the check at program start.</summary>
    public static UpdateForm ForOffer(UpdateOffer offer) => new(offer, checkOnShow: false);

    /// <summary>The text of the "Informacje" box for an offer.</summary>
    internal static string SummaryText(UpdateOffer offer, PackageKind kind, string folder)
    {
        var lines = new List<string> { Strings.AppUpdSummaryAvailable(offer.Release.Version.ToString()) };
        if (!offer.Release.Version.IsStable || offer.Release.Prerelease)
        {
            lines.Add(Strings.AppUpdSummaryBeta);
        }

        if (offer.Release.PublishedAt is { } published)
        {
            lines.Add(Strings.AppUpdSummaryPublished(published.ToLocalTime().ToString("d", CultureInfo.CurrentCulture)));
        }

        lines.Add(Strings.AppUpdSummaryInstalled(offer.Installed.ToString()));
        lines.Add(Strings.AppUpdSummaryChannel(offer.Channel));
        lines.Add(Strings.AppUpdSummaryHow(kind, folder));
        return string.Join("\r\n", lines);
    }

    /// <summary>The text of the "Lista zmian" box: every version after the installed one, newest first, each under its own heading.</summary>
    internal static string ChangesText(IReadOnlyList<ChangelogSection> sections)
    {
        if (sections.Count == 0)
        {
            return Strings.AppUpdChangesNone;
        }

        var text = new StringBuilder();
        foreach (var section in sections)
        {
            if (text.Length > 0)
            {
                text.Append("\r\n\r\n");
            }

            text.Append(Strings.AppUpdChangesHeading(section.Version.ToString(), section.Date));
            if (section.Text.Length > 0)
            {
                text.Append("\r\n").Append(section.Text);
            }
        }

        return text.ToString();
    }

    /// <summary>Why the offer cannot be installed automatically, or null when it can.</summary>
    internal static string? BlockerText(UpdateOffer offer, PackageKind kind, string folder, Func<string, bool> canWrite)
    {
        var name = ReleaseFeed.AssetName(offer.Release.Version, kind);
        if (offer.Release.AssetFor(kind) is not { } asset)
        {
            return Strings.AppUpdBlockedNoAsset(name);
        }

        if (asset.Sha256 is null)
        {
            return Strings.AppUpdBlockedNoDigest(name);
        }

        return kind == PackageKind.Portable && !canWrite(folder) ? Strings.AppUpdBlockedReadOnly(folder) : null;
    }

    private void ShowChecking()
    {
        _summary.Text = string.Join("\r\n", Strings.AppUpdSummaryInstalled(AppUpdates.InstalledVersion.ToString()), Strings.AppUpdSummaryChannel(AppSettings.UpdateChannel));
        _changes.Text = Strings.AppUpdChangesPending;
        _status.Text = Strings.AppUpdChecking;
        _install.Enabled = false;
        _page.Enabled = false;
        SetCloseText(Strings.AppUpdClose, Strings.AppUpdCloseName);
    }

    private async Task CheckAsync()
    {
        if (AppUpdates.CreateSource() is not { } source)
        {
            ShowStatus(Strings.AppUpdDisabled(UpdateEndpoint.EnvironmentVariable), NoticeKind.Warning);
            return;
        }

        _cts = new CancellationTokenSource();
        try
        {
            var result = await UpdateCheck.RunAsync(source, AppUpdates.InstalledVersion, AppSettings.UpdateChannel, _cts.Token);
            if (IsDisposed)
            {
                return;
            }

            if (result.Offer is { } offer)
            {
                ShowOffer(offer);
                DialogUi.Announce(_status, Strings.AppUpdSummaryAvailable(offer.Release.Version.ToString()) + " " + _status.Text);
                return;
            }

            DialogUi.ReplaceText(_changes, Strings.AppUpdChangesNoUpdate);
            ShowStatus(Strings.AppUpdUpToDate(result.Channel, result.Installed.ToString()), NoticeKind.Result);
        }
        catch (UpdateException ex)
        {
            if (!IsDisposed)
            {
                DialogUi.ReplaceText(_changes, Strings.AppUpdChangesNoUpdate);
                ShowStatus(Strings.AppUpdCheckFailed(Strings.AppUpdProblem(ex)), NoticeKind.Failure);
            }
        }
        catch (OperationCanceledException)
        {
            // The window closed.
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void ShowOffer(UpdateOffer offer)
    {
        _offer = offer;
        _kind = AppUpdates.DetectKind();
        var folder = AppUpdates.AppDirectory;
        DialogUi.ReplaceText(_summary, SummaryText(offer, _kind, folder));
        DialogUi.ReplaceText(_changes, ChangesText(offer.Changes));
        var blocker = BlockerText(offer, _kind, folder, PortablePackage.CanWriteTo);
        _asset = blocker is null ? offer.Release.AssetFor(_kind) : null;
        _install.Enabled = _asset is not null;
        _page.Enabled = offer.Release.PageUrl is not null;
        SetCloseText(Strings.AppUpdNotNow, Strings.AppUpdNotNowName);
        DialogUi.ReplaceText(_status, blocker ?? Strings.AppUpdReady(offer.Release.Version.ToString()));
    }

    private async Task DownloadAsync()
    {
        if (_working || _offer is not { } offer || _asset is not { } asset || AppUpdates.CreateSource() is not { } source)
        {
            return;
        }

        _working = true;
        _cts = new CancellationTokenSource();
        var folder = AppUpdates.CreateFolder();
        var prepared = false;
        try
        {
            _progress.Value = 0;
            SetCloseText(Strings.AppUpdCancelDownload, Strings.AppUpdCancelDownloadName);
            UiFocus.Move(_status, FocusCause.FocusedControlDisabled);
            _install.Enabled = false;
            ShowStatus(Strings.AppUpdDownloading(asset.Name, Strings.FormatSize(asset.Size)), NoticeKind.Progress);

            var downloads = Path.Combine(folder, "download");
            Directory.CreateDirectory(downloads);
            var file = Path.Combine(downloads, asset.Name);
            var lastPercent = -1;
            var progress = new Progress<long>(received =>
            {
                var percent = (int)Math.Clamp(received * 100 / Math.Max(asset.Size, 1), 0, 100);
                if (percent != lastPercent && !_progress.IsDisposed)
                {
                    lastPercent = percent;
                    _progress.Value = percent;
                }
            });
            await source.DownloadAsync(asset, file, progress, _cts.Token);

            var package = file;
            if (_kind == PackageKind.Portable)
            {
                ShowStatus(Strings.AppUpdExtracting, NoticeKind.Progress);
                package = Path.Combine(folder, "package");
                await Task.Run(() => PortablePackage.Extract(file, package), _cts.Token);
                if (AppUpdates.VersionOfFile(Path.Combine(package, PortablePackage.ExecutableName)) is not { } version || !version.Equals(offer.Release.Version))
                {
                    throw new UpdateException(UpdateProblem.InvalidPackage);
                }
            }

            Prepared = new PreparedUpdate(_kind, offer.Release.Version, folder, package, _kind == PackageKind.Installer ? asset.Sha256 : null);
            prepared = true;
            ShowStatus(Strings.AppUpdClosingToInstall(offer.Release.Version.ToString()), NoticeKind.Result);
            _working = false;
            DialogResult = DialogResult.OK;
        }
        catch (UpdateException ex)
        {
            ShowFailure(Strings.AppUpdDownloadFailed(Strings.AppUpdProblem(ex)), NoticeKind.Failure);
        }
        catch (OperationCanceledException)
        {
            ShowFailure(Strings.AppUpdDownloadCancelled, NoticeKind.Result);
        }
        finally
        {
            _working = false;
            _cts?.Dispose();
            _cts = null;
            if (!prepared)
            {
                AppUpdates.DeleteFolder(folder);
            }
        }
    }

    private void ShowFailure(string text, NoticeKind kind)
    {
        if (IsDisposed)
        {
            return;
        }

        _progress.Value = 0;
        _install.Enabled = _asset is not null;
        SetCloseText(Strings.AppUpdNotNow, Strings.AppUpdNotNowName);
        ShowStatus(text, kind);
    }

    private void ShowStatus(string text, NoticeKind kind)
    {
        if (IsDisposed)
        {
            return;
        }

        DialogUi.ReplaceText(_status, text);
        DialogUi.Announce(_status, text, kind);
    }

    private void SetCloseText(string text, string name)
    {
        _close.Text = text;
        _close.AccessibleName = name;
    }

    private void CloseOrCancel()
    {
        if (_working)
        {
            _cts?.Cancel(); // Esc cancels the download first; the next Esc closes the window
            return;
        }

        DialogResult = DialogResult.Cancel;
    }

    private void OpenReleasePage()
    {
        if (_offer?.Release.PageUrl is not { } url || AppUpdates.Endpoint is not { } endpoint || !endpoint.AllowsPage(url))
        {
            return;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowStatus(Strings.AppUpdPageNotOpened(url.AbsoluteUri), NoticeKind.Failure);
        }
    }
}
