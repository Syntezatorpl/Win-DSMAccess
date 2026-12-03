using DsmAccess.Core.Networking;
using DsmAccess.Core.Packages;

namespace DsmAccess.WinForms;

/// <summary>
/// Third-party package sources: list, add, edit and remove (SYNO.Core.Package.Feed). Removing asks for confirmation with Cancel as the
/// default; failures are modal and the list is reloaded after every change.
/// </summary>
internal sealed class PackageSourcesForm : Form
{
    private readonly PackageService _service;
    private readonly ListView _list;
    private readonly TextBox _status;
    private readonly Button _add;
    private readonly Button _edit;
    private readonly Button _remove;
    private readonly CancellationTokenSource _lifetime = new();
    private bool _busy;

    public PackageSourcesForm(AppSession session)
    {
        _service = new PackageService(session.Transport);
        DialogUi.Setup(this, Strings.PkgSourcesTitle, new Size(680, 460));

        var listLabel = DialogUi.Caption(Strings.PkgSourcesListLabel);
        _list = DialogUi.Table(Strings.PkgSourcesListName, null, false, (Strings.PkgSourcesColName, 220), (Strings.PkgSourcesColAddress, 400));
        var statusLabel = DialogUi.Caption(Strings.ToolsStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);
        _add = DialogUi.Action(Strings.PkgSourceAdd, Strings.PkgSourceAddName);
        _edit = DialogUi.Action(Strings.PkgSourceEdit, Strings.PkgSourceEditName);
        _remove = DialogUi.Action(Strings.PkgSourceRemove, Strings.PkgSourceRemoveName);
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);

        _add.Click += async (_, _) => await AddOrEditAsync(null);
        _edit.Click += async (_, _) => await AddOrEditAsync(Selected());
        _remove.Click += async (_, _) => await RemoveAsync();
        close.Click += (_, _) => Close();
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.ItemActivate += async (_, _) => await AddOrEditAsync(Selected());

        DialogUi.Stack(this, _list, listLabel, _list, statusLabel, _status, DialogUi.ButtonRow(_add, _edit, _remove, close));
        AcceptButton = _add;
        CancelButton = close;
        ActiveControl = _list;
        UpdateButtons();

        Shown += async (_, _) => await LoadAsync(null);
        FormClosing += (e, a) =>
        {
            if (_busy)
            {
                a.Cancel = true;
            }
        };
        FormClosed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
    }

    private PackageSource? Selected() => _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as PackageSource : null;

    private void UpdateButtons()
    {
        var has = Selected() is not null;
        _add.Enabled = !_busy;
        _edit.Enabled = has && !_busy;
        _remove.Enabled = has && !_busy;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        UpdateButtons();
    }

    private async Task LoadAsync(string? focusFeed)
    {
        SetBusy(true);
        _status.Text = Strings.PkgSourcesLoading;
        try
        {
            var sources = await _service.ListSourcesAsync(_lifetime.Token);
            ListSync.Apply(_list, sources.Select(s => new GridRow(s.Feed, [s.Name, s.Feed], s)).ToList(), reorder: true);
            ListSync.Focus(_list, focusFeed);
            _status.Text = sources.Count == 0 ? Strings.PkgSourcesEmpty : Strings.PkgSourcesCount(sources.Count);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            _status.Text = Strings.PkgLoadFailed(Strings.PkgError(ex));
        }
        catch (Exception)
        {
            return;
        }
        finally
        {
            if (!IsDisposed)
            {
                SetBusy(false);
            }
        }
    }

    private async Task AddOrEditAsync(PackageSource? existing)
    {
        if (_busy)
        {
            return;
        }

        using var dialog = new FieldsDialog(
            existing is null ? Strings.PkgSourceAddTitle : Strings.PkgSourceEditTitle,
            [
                new TextField("name", Strings.PkgSourceNameLabel, Strings.PkgSourceNameName, existing?.Name ?? string.Empty),
                new TextField("feed", Strings.PkgSourceAddressLabel, Strings.PkgSourceAddressName, existing?.Feed ?? string.Empty),
                new NoteField("note", Strings.PkgSourceNoteLabel, Strings.PkgSourceNoteName, Strings.PkgSourceNote),
            ],
            Strings.PkgSourceSave,
            Strings.PkgSourceSaveName,
            values =>
            {
                // The name and the address are told apart: one message says which of them DSM Package Center cannot use.
                var check = new FieldCheck();
                if (((string)values["name"]).Trim().Length == 0)
                {
                    check.Add("name", Strings.PkgIssue(new PackageCenterException(PackageIssue.InvalidSource)));
                }

                // IsValidSource also wants a name; asking with a stand-in name judges the address alone.
                if (!PackageService.IsValidSource("name", (string)values["feed"]))
                {
                    check.Add("feed", Strings.PkgIssue(new PackageCenterException(PackageIssue.InvalidSource)));
                }

                return check;
            },
            commit: SaveOutcome.Commit(
                _lifetime.Token,
                (v, token) => existing is null
                    ? _service.AddSourceAsync(((string)v["name"]).Trim(), ((string)v["feed"]).Trim(), token)
                    : _service.EditSourceAsync(((string)v["name"]).Trim(), ((string)v["feed"]).Trim(), existing.Feed, token),
                ex => Strings.PkgSourceFailed(Strings.PkgError(ex)),
                _ => "feed"));
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var name = dialog.GetText("name").Trim();
        var feed = dialog.GetText("feed").Trim();
        _status.Text = existing is null ? Strings.PkgSourceAdded(name) : Strings.PkgSourceUpdated(name);
        if (!IsDisposed)
        {
            await LoadAsync(feed);
        }
    }

    private async Task RemoveAsync()
    {
        if (Selected() is not { } source || _busy)
        {
            return;
        }

        if (!ConfirmDialog.Confirm(this, Strings.PkgSourceRemoveConfirmTitle, Strings.PkgSourceRemoveConfirm(source.Name), Strings.PkgSourceRemove, destructive: true))
        {
            return;
        }

        SetBusy(true);
        try
        {
            await _service.DeleteSourcesAsync([source.Feed], _lifetime.Token);
            _status.Text = Strings.PkgSourceRemoved(source.Name);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            var message = Strings.PkgSourceFailed(Strings.PkgError(ex));
            _status.Text = message;
            DialogUi.ShowError(this, Text, message);
        }
        catch (Exception)
        {
            return;
        }
        finally
        {
            if (!IsDisposed)
            {
                SetBusy(false);
            }
        }

        if (!IsDisposed)
        {
            await LoadAsync(null);
        }
    }
}
