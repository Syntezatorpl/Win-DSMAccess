using System.Runtime.InteropServices;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Lists and deletes existing sharing links. Every action works on all selected links and says how many: the address box
/// shows the URL of every selected link (one per line), "Kopiuj" copies all of them and is named with their number, "Usuń" deletes all of them.
/// </summary>
internal sealed class SharingLinksForm : Form
{
    private readonly FileStationService _service;
    private readonly ListView _list;
    private readonly TextBox _url;
    private readonly TextBox _status;
    private readonly Button _copy;
    private readonly Button _delete;
    private readonly CancellationTokenSource _lifetime = new();

    public SharingLinksForm(FileStationService service)
    {
        _service = service;
        DialogUi.Setup(this, Strings.LinksTitle, new Size(780, 520));

        var label = DialogUi.Caption(Strings.LinksListLabel);
        _list = DialogUi.Table(Strings.LinksListName, Strings.LinksListDescription, true,
            (Strings.ColName, 200), (Strings.ColPath, 240), (Strings.ColExpires, 100), (Strings.ColPassword, 80), (Strings.ColStatus, 100));
        var urlLabel = DialogUi.Caption(Strings.LinksUrlLabel);
        _url = DialogUi.ReadOnlyText(Strings.LinksUrlName, true, 56);
        var statusLabel = DialogUi.Caption(Strings.ToolsStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);
        _copy = DialogUi.Action(Strings.LinksCopy(0), Strings.LinksCopyName(0));
        _delete = DialogUi.Action(Strings.LinksDeleteButton(0), Strings.LinksDeleteButtonName(0));
        var refresh = DialogUi.Action(Strings.ToolsRefresh, Strings.ToolsRefreshName);
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);
        _copy.Enabled = _delete.Enabled = false;

        _copy.Click += (_, _) => CopySelected();
        _delete.Click += (_, _) => _ = DeleteSelectedAsync();
        refresh.Click += (_, _) => _ = LoadAsync(true);
        close.Click += (_, _) => Close();
        _list.SelectedIndexChanged += (_, _) => ShowSelection();
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete)
            {
                e.Handled = e.SuppressKeyPress = true;
                _ = DeleteSelectedAsync();
            }
        };

        DialogUi.Stack(this, _list, label, _list, urlLabel, _url, statusLabel, _status, DialogUi.ButtonRow(_copy, _delete, refresh, close));
        AcceptButton = close;
        CancelButton = close;
        ActiveControl = _list;
        Shown += async (_, _) => await LoadAsync(false);
        FormClosing += (_, _) => _lifetime.Cancel();
        FormClosed += (_, _) => _lifetime.Dispose();
    }

    /// <summary>The text of the address box and of the copy: the URL of every selected link, one per line, in list order.</summary>
    internal static string UrlsText(IReadOnlyList<SharingLink> links) => string.Join("\r\n", links.Select(l => l.Url));

    /// <summary>The clipboard used by "Kopiuj" (tests give a fake; the real one is never touched by a test).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<string, SecretCopyResult> CopyText { get; set; } = PlainClipboard.Copy;

    internal IReadOnlyList<SharingLink> SelectedLinks => _list.SelectedItems.Cast<ListViewItem>().Select(i => (SharingLink)i.Tag!).ToList();

    internal string ShownUrls => _url.Text;

    internal string StatusText => _status.Text;

    internal ListView LinkList => _list;

    internal Button CopyButton => _copy;

    internal Button DeleteButton => _delete;

    /// <summary>
    /// Fills the list (also used by tests; the window loads the NAS's links when shown). Rows are updated in place by link id, so a
    /// refresh keeps the user's selection and focus; only the first display selects the first link. A deleted link disappears and the focus goes to
    /// its neighbour without selecting it (selecting the first link on every fill would make the next Delete target a link nobody chose).
    /// </summary>
    internal void Fill(IReadOnlyList<SharingLink> links)
    {
        var first = ListSync.RowCount(_list) == 0;
        ListSync.Apply(_list, links.Select(link => new GridRow(
            link.Id,
            [link.Name ?? link.Path ?? link.Id, link.Path ?? string.Empty, Strings.LinkExpiry(link.DateExpired), link.HasPassword ? Strings.Yes : Strings.No, link.Status ?? string.Empty],
            link)).ToList(), reorder: true);
        if (first)
        {
            ListSync.FocusInitial(_list);
        }

        ShowSelection();
    }

    /// <summary>The address box, the copy and the delete buttons always name the whole selection.</summary>
    internal void ShowSelection()
    {
        var links = SelectedLinks;
        _copy.Enabled = _delete.Enabled = links.Count > 0;
        _copy.Text = Strings.LinksCopy(links.Count);
        _copy.AccessibleName = Strings.LinksCopyName(links.Count);
        _delete.Text = Strings.LinksDeleteButton(links.Count);
        _delete.AccessibleName = Strings.LinksDeleteButtonName(links.Count);
        _url.Text = UrlsText(links);
    }

    internal void CopySelected()
    {
        var links = SelectedLinks;
        if (links.Count == 0)
        {
            return;
        }

        _status.Text = CopyText(UrlsText(links)) switch
        {
            SecretCopyResult.Copied => Strings.LinksCopied(links.Count),
            SecretCopyResult.Busy => Strings.ClipboardBusy,
            _ => Strings.ClipboardFailed,
        };
    }

    private async Task LoadAsync(bool force)
    {
        try
        {
            var links = await _service.ListSharingLinksAsync(force, _lifetime.Token);
            Fill(links);
            _status.Text = Strings.LinksCount(links.Count);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex))
        {
            _status.Text = Strings.OperationFailed(FileStationForm.ErrorText(ex));
        }
        catch (Exception)
        {
            // Closed while loading.
        }
    }

    private async Task DeleteSelectedAsync()
    {
        var links = SelectedLinks;
        if (links.Count == 0)
        {
            return;
        }

        if (!DialogUi.ConfirmDestructive(this, Strings.LinksDeleteConfirm(links.Count), Strings.FsConfirmDeleteTitle))
        {
            return;
        }

        try
        {
            await _service.DeleteSharingLinksAsync(links.Select(l => l.Id).ToList(), _lifetime.Token);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex))
        {
            _status.Text = Strings.OperationFailed(FileStationForm.ErrorText(ex));
            return;
        }
        catch (Exception)
        {
            return;
        }

        await LoadAsync(true);
        if (!IsDisposed)
        {
            _status.Text = Strings.LinksDeleted(links.Count);
            _list.Select();
        }
    }
}

/// <summary>Copies ordinary text (not a secret: no history opt-outs) and reports a clipboard held by another program instead of failing.</summary>
internal static class PlainClipboard
{
    /// <summary>CLIPBRD_E_CANT_OPEN: another program has the clipboard open.</summary>
    internal const int CantOpen = unchecked((int)0x800401D0);

    public static SecretCopyResult Copy(string text) => Copy(text, t => Clipboard.SetDataObject(t, true, 10, 100));

    internal static SecretCopyResult Copy(string text, Action<string> set)
    {
        if (string.IsNullOrEmpty(text))
        {
            return SecretCopyResult.Failed;
        }

        try
        {
            set(text);
            return SecretCopyResult.Copied;
        }
        catch (ExternalException ex) when (ex.HResult == CantOpen)
        {
            return SecretCopyResult.Busy;
        }
        catch (ExternalException)
        {
            return SecretCopyResult.Failed;
        }
    }
}
