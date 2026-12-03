namespace DsmAccess.WinForms;

/// <summary>Challenge 2FA dialog shown when the NAS demands a verification code after the credentials were accepted.</summary>
internal sealed class TwoFactorForm : Form
{
    private readonly TextBox _code = new();

    public TwoFactorForm(bool previousCodeWasWrong)
    {
        Text = Strings.TfaTitle;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var message = new Label
        {
            Text = previousCodeWasWrong ? Strings.TfaWrong : Strings.TfaIntro,
            AutoSize = true,
            MaximumSize = new Size(380, 0),
            UseMnemonic = false,
            TabStop = false,
            // No AccessibleName: it would replace the explanation for screen readers (NVDA read "Komunikat" instead of the text).
            Margin = new Padding(0, 0, 0, 8),
        };

        var label = new Label { Text = Strings.TfaCodeLabel, UseMnemonic = true, AutoSize = true, TabStop = false };
        _code.Width = 380;
        _code.MaxLength = 32;
        _code.TabStop = true;
        _code.AccessibleName = Strings.TfaCodeName;
        _code.AutoCompleteMode = AutoCompleteMode.None;

        var ok = new Button { Text = Strings.TfaOk, AccessibleName = Strings.TfaOkName, AutoSize = true, UseMnemonic = true, TabStop = true, DialogResult = DialogResult.None };
        ok.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_code.Text))
            {
                _code.Focus();
                return;
            }

            DialogResult = DialogResult.OK;
        };
        var cancel = new Button { Text = Strings.TfaCancel, AccessibleName = Strings.TfaCancelName, AutoSize = true, UseMnemonic = true, TabStop = true, DialogResult = DialogResult.Cancel };

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Margin = new Padding(0, 12, 0, 0), TabStop = false };
        buttons.Controls.AddRange([ok, cancel]);

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        Control[] ordered = [message, label, _code, buttons];
        for (var i = 0; i < ordered.Length; i++)
        {
            ordered[i].TabIndex = i;
            layout.Controls.Add(ordered[i]);
        }

        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;
        ActiveControl = _code;
    }

    public string Code => _code.Text.Trim();
}
