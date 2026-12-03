using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>Modal properties dialog with asynchronous folder size (DirSize) and MD5 calculation.</summary>
internal sealed class PropertiesForm : Form
{
    private readonly FileStationService _service;
    private readonly FileStationItem _item;
    private readonly TextBox _details;
    private readonly TextBox _sizeBox;
    private readonly TextBox _md5Box;
    private readonly Button _calcSize;
    private readonly Button _calcMd5;
    private readonly Button _cancelCalc;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _calc;

    public PropertiesForm(FileStationService service, FileStationItem item)
    {
        _service = service;
        _item = item;
        DialogUi.Setup(this, Strings.PropTitle(item.Name), new Size(640, 520));

        var detailsLabel = DialogUi.Caption(Strings.PropDetailsLabel);
        _details = DialogUi.ReadOnlyText(Strings.PropDetailsName, true, 240);
        _details.Text = Strings.FsLoading;
        var sizeLabel = DialogUi.Caption(Strings.PropSizeLabel);
        _sizeBox = DialogUi.ReadOnlyText(Strings.PropSizeName, false);
        var md5Label = DialogUi.Caption(Strings.PropMd5Label);
        _md5Box = DialogUi.ReadOnlyText(Strings.PropMd5Name, false);
        _sizeBox.Text = item.IsDirectory ? string.Empty : Strings.PropNotApplicable;
        _md5Box.Text = item.IsDirectory ? Strings.PropNotApplicable : string.Empty;

        _calcSize = DialogUi.Action(Strings.PropCalcSize, Strings.PropCalcSizeName);
        _calcMd5 = DialogUi.Action(Strings.PropCalcMd5, Strings.PropCalcMd5Name);
        _cancelCalc = DialogUi.Action(Strings.PropCancelCalc, Strings.PropCancelCalcName);
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);
        _calcSize.Enabled = item.IsDirectory;
        _calcMd5.Enabled = !item.IsDirectory;
        _cancelCalc.Enabled = false;

        _calcSize.Click += (_, _) => _ = CalculateAsync(
            _sizeBox, async token => Strings.PropSizeResult(await _service.CalculateDirectorySizeAsync([_item.Path], token)));
        _calcMd5.Click += (_, _) => _ = CalculateAsync(_md5Box, token => _service.CalculateMd5Async(_item.Path, token));
        _cancelCalc.Click += (_, _) => _calc?.Cancel();
        close.Click += (_, _) => Close();

        var row = DialogUi.ButtonRow(_calcSize, _calcMd5, _cancelCalc, close);
        DialogUi.Stack(this, _details, detailsLabel, _details, sizeLabel, _sizeBox, md5Label, _md5Box, row);

        AcceptButton = close;
        CancelButton = close;
        ActiveControl = _details;
        Shown += async (_, _) => await LoadDetailsAsync();
        FormClosing += (_, _) =>
        {
            _calc?.Cancel();
            _lifetime.Cancel();
        };
        FormClosed += (_, _) => _lifetime.Dispose();
    }

    private async Task LoadDetailsAsync()
    {
        try
        {
            var details = await _service.GetDetailsAsync(_item.Path, _lifetime.Token);
            _details.Text = Strings.PropDetails(details);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex))
        {
            _details.Text = Strings.OperationFailed(FileStationForm.ErrorText(ex));
        }
        catch (Exception)
        {
            return;
        }

        _details.SelectionStart = 0;
        _details.SelectionLength = 0;
    }

    private async Task CalculateAsync(TextBox target, Func<CancellationToken, Task<string>> work)
    {
        if (_calc is not null)
        {
            return;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _calc = cts;
        _calcSize.Enabled = _calcMd5.Enabled = false;
        _cancelCalc.Enabled = true;
        target.Text = Strings.PropCalculating;
        try
        {
            var result = await work(cts.Token);
            target.Text = result;
            target.Focus();
        }
        catch (Exception ex) when (DsmException.IsCancellation(ex))
        {
            if (!IsDisposed)
            {
                target.Text = Strings.PropCancelled;
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                target.Text = Strings.OperationFailed(FileStationForm.ErrorText(ex));
            }
        }
        finally
        {
            _calc = null;
            if (!IsDisposed)
            {
                _calcSize.Enabled = _item.IsDirectory;
                _calcMd5.Enabled = !_item.IsDirectory;
                _cancelCalc.Enabled = false;
            }
        }
    }
}
