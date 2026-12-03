using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Forced password change (login answered 410). Collects the new password twice, masked, and validates it locally; the change itself is
/// sent by the networking core after the dialog closes, and only the NAS answer counts as success. A refusal of the NAS reopens this
/// dialog with the reason in the read-only status field. Passwords are passed on exactly as typed.
/// </summary>
internal sealed class PasswordChangeForm : Form
{
    private readonly TextBox _newPassword = new();
    private readonly TextBox _confirm = new();
    private readonly TextBox _status = new ReadOnlyTextBox();
    private readonly string _currentPassword;
    private readonly bool _announceStatus;

    public PasswordChangeForm(string account, string currentPassword, string? previousError)
    {
        _currentPassword = currentPassword;
        _announceStatus = previousError is not null;

        Text = Strings.PwChangeTitle;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var intro = new Label
        {
            Text = Strings.PwChangeIntro(account),
            AutoSize = true,
            MaximumSize = new Size(400, 0),
            UseMnemonic = false,
            TabStop = false,
            Margin = new Padding(0, 0, 0, 8),
        };

        // No description: the introduction label above is read when the dialog opens, and a description would repeat it at every focus.
        ConfigurePassword(_newPassword, Strings.PwChangeNewName);
        ConfigurePassword(_confirm, Strings.PwChangeConfirmName);

        _status.Multiline = true;
        _status.ReadOnly = true;
        _status.TabStop = true;
        _status.ScrollBars = ScrollBars.Vertical;
        _status.WordWrap = true;
        _status.Width = 400;
        _status.Height = 60;
        _status.AccessibleName = Strings.PwChangeStatusName;
        _status.Text = previousError ?? Strings.PwChangeReady;

        var ok = DialogUi.Action(Strings.PwChangeOk, Strings.PwChangeOkName);
        ok.Click += (_, _) => TryAccept();
        var cancel = DialogUi.Action(Strings.PwChangeCancel, Strings.PwChangeCancelName);
        cancel.DialogResult = DialogResult.Cancel;

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Margin = new Padding(0, 12, 0, 0), TabStop = false };
        buttons.Controls.AddRange([ok, cancel]);
        ok.TabIndex = 0;
        cancel.TabIndex = 1;

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        Control[] ordered =
        [
            intro,
            Caption(Strings.PwChangeNewLabel), _newPassword,
            Caption(Strings.PwChangeConfirmLabel), _confirm,
            Caption(Strings.PwChangeStatusLabel), _status,
            buttons,
        ];
        for (var i = 0; i < ordered.Length; i++)
        {
            ordered[i].TabIndex = i;
            layout.Controls.Add(ordered[i]);
        }

        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;
        ActiveControl = _newPassword;
    }

    /// <summary>The validated new password, exactly as typed. Empty unless the dialog closed with OK.</summary>
    public string NewPassword { get; private set; } = string.Empty;

    private static Label Caption(string text) =>
        new() { Text = text, UseMnemonic = true, AutoSize = true, TabStop = false, Margin = new Padding(0, 8, 0, 2) };

    private static void ConfigurePassword(TextBox box, string name)
    {
        box.Width = 400;
        box.UseSystemPasswordChar = true;
        box.TabStop = true;
        box.AutoCompleteMode = AutoCompleteMode.None;
        box.AccessibleName = name;
    }

    private void TryAccept()
    {
        var problem = PasswordChangeRules.Validate(_currentPassword, _newPassword.Text, _confirm.Text);
        if (problem == PasswordChangeProblem.None)
        {
            NewPassword = _newPassword.Text;
            DialogResult = DialogResult.OK;
            return;
        }

        var (message, field) = problem switch
        {
            PasswordChangeProblem.NewPasswordEmpty => (Strings.PwChangeEmpty, _newPassword),
            PasswordChangeProblem.ConfirmationMismatch => (Strings.PwChangeMismatch, _confirm),
            _ => (Strings.PwChangeSame, _newPassword),
        };

        if (problem == PasswordChangeProblem.ConfirmationMismatch)
        {
            _confirm.Clear();
        }

        _status.Text = message;
        DialogUi.Announce(_status, message, NoticeKind.Warning);
        field.Focus();
        field.SelectAll();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_announceStatus)
        {
            DialogUi.Announce(_status, _status.Text, NoticeKind.Warning);
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // The typed values are no longer needed in the controls once the dialog is closed.
        _newPassword.Clear();
        _confirm.Clear();
        base.OnFormClosed(e);
    }
}
