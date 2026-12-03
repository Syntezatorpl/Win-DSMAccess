using DsmAccess.Core.Common;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Creates a GoFile sharing link and shows its URL in a read-only, copyable text box. The expiration is a calendar day (the NAS takes yyyy-MM-dd):
/// it must be a later day than today on this computer, a fault is reported on the date control, and the date control's description says what is
/// and is not known about the hour and the time zone at which the NAS ends the day.
/// </summary>
internal sealed class ShareCreateForm : Form
{
    private readonly FileStationService _service;
    private readonly FileStationItem _item;
    private readonly TextBox _password;
    private readonly CheckBox _expireCheck;
    private readonly DateTimePicker _expire;
    private readonly Button _create;
    private readonly Button _copy;
    private readonly TextBox _url;
    private readonly TextBox _status;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Func<DateTime> _today;

    /// <param name="today">The current day (null is the clock of this computer); tests pass a fixed day.</param>
    public ShareCreateForm(FileStationService service, FileStationItem item, Func<DateTime>? today = null)
    {
        _service = service;
        _item = item;
        _today = today ?? (() => DateTime.Today);
        DialogUi.Setup(this, Strings.ShareTitle(item.Name), new Size(560, 400));

        var passwordLabel = DialogUi.Caption(Strings.SharePasswordLabel);
        _password = DialogUi.Input(Strings.SharePasswordName);
        _password.UseSystemPasswordChar = true;
        _expireCheck = new CheckBox { Text = Strings.ShareExpireCheck, AccessibleName = Strings.ShareExpireCheckName, UseMnemonic = true, AutoSize = true, TabStop = true };
        var expireLabel = DialogUi.Caption(Strings.ShareExpireLabel);
        _expire = new DateTimePicker
        {
            Format = DateTimePickerFormat.Short,
            MinDate = _today().AddDays(1),
            Value = _today().AddDays(7),
            Enabled = false,
            AccessibleName = Strings.ShareExpireName,
            AccessibleDescription = Strings.ShareExpireHint,
            TabStop = true,
            Dock = DockStyle.Left,
        };
        _expireCheck.CheckedChanged += (_, _) => _expire.Enabled = _expireCheck.Checked;

        _create = DialogUi.Action(Strings.ShareCreate, Strings.ShareCreateName);
        _copy = DialogUi.Action(Strings.ShareCopy, Strings.ShareCopyName);
        _copy.Enabled = false;
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);
        var urlLabel = DialogUi.Caption(Strings.ShareUrlLabel);
        _url = DialogUi.ReadOnlyText(Strings.ShareUrlName, true, 70);
        var statusLabel = DialogUi.Caption(Strings.ToolsStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);

        _create.Click += (_, _) => _ = CreateAsync();
        _copy.Click += (_, _) => CopyUrl();
        close.Click += (_, _) => Close();

        DialogUi.Stack(
            this, null, passwordLabel, _password, _expireCheck, expireLabel, _expire,
            urlLabel, _url, statusLabel, _status, DialogUi.ButtonRow(_create, _copy, close));
        AcceptButton = _create;
        CancelButton = close;
        ActiveControl = _password;
        FormClosing += (_, _) => _lifetime.Cancel();
        FormClosed += (_, _) => _lifetime.Dispose();
    }

    /// <summary>How the form shows a problem (tests replace it).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal IFormPrompts Prompts { get; set; } = MessageBoxPrompts.Instance;

    internal DateTimePicker ExpirePicker => _expire;

    internal CheckBox ExpireCheck => _expireCheck;

    internal TextBox Status => _status;

    internal TextBox UrlBox => _url;

    /// <summary>Puts text on the clipboard (tests replace it so that the real clipboard is never touched).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<string, SecretCopyResult> CopyText { get; set; } = PlainClipboard.Copy;

    /// <summary>
    /// "Copy address": a clipboard held by another program is reported in the status box instead of escaping as an unhandled exception
    /// (otherwise the .NET exception dialog appears and the status still says "copied").
    /// </summary>
    internal void CopyUrl()
    {
        _status.Text = CopyText(_url.Text) switch
        {
            SecretCopyResult.Copied => Strings.ShareCopied,
            SecretCopyResult.Busy => Strings.ClipboardBusy,
            _ => Strings.ClipboardFailed,
        };
    }

    /// <summary>The problems of the form as it is: an expiry day that is not later than today (the status box and the focus go to the date).</summary>
    internal IReadOnlyList<FieldProblem> Problems() =>
        _expireCheck.Checked && SharingLinkExpiry.Check(_expire.Value.Date, _today()) is { } problem ? [new FieldProblem("expire", Strings.Input(problem), ["expireCheck"])] : [];

    private Control? ControlOf(string key) => key switch { "expire" => _expire, "expireCheck" => _expireCheck, _ => null };

    internal async Task CreateAsync()
    {
        var problems = Problems();
        if (problems.Count > 0)
        {
            // Nothing is sent. The message is also kept in the status box (read-only, focusable) and the focus goes to the date.
            _status.Text = problems[0].Message;
            FieldProblems.Report(this, Prompts, problems, ControlOf);
            return;
        }

        _create.Enabled = false;
        _status.Text = Strings.ShareCreating;
        try
        {
            var link = await _service.CreateSharingLinkAsync(
                _item.Path, _password.Text, _expireCheck.Checked ? _expire.Value.Date : null, _lifetime.Token, _today());
            _url.Text = link.Url;
            _copy.Enabled = true;
            _status.Text = Strings.ShareCreated;
            _url.Focus();
            _url.SelectAll();
            AcceptButton = _copy;
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex))
        {
            // A refusal proves that no link was made; a lost answer does not, and the text says so.
            _status.Text = SaveOutcome.FromFailure(ex, failure => Strings.OperationFailed(FileStationForm.ErrorText(failure))).Message;
            _create.Enabled = true;
            _create.Focus();
        }
        catch (Exception)
        {
            // Closed while creating.
        }
    }
}
