using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Modal confirmation before credentials are sent over plain HTTP. Enter and Esc both map to "Anuluj" on purpose, like the
/// certificate dialog: an unencrypted connection must never be accepted by an accidental Enter. Connecting needs Alt+P (Polish) /
/// Alt+C (English) or Tab and Space. The warning is a focusable read-only text box so screen readers can review it line by line.
/// Storing secrets for the HTTP endpoint is a separate, unchecked-by-default choice, offered only when "remember" was requested.
/// </summary>
internal sealed class InsecureHttpPromptForm : Form
{
    private readonly CheckBox? _rememberSecrets;

    public InsecureHttpPromptForm(DsmEndpoint endpoint, bool rememberRequested)
    {
        Text = Strings.HttpTitle;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var warningLabel = new Label { Text = Strings.HttpWarningLabel, UseMnemonic = true, AutoSize = true, TabStop = false };
        var warning = new ReadOnlyTextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            Width = 520,
            Height = 12 * 18 + 8,
            Text = Strings.HttpWarning(endpoint.ToString()),
            AccessibleName = Strings.HttpWarningName,
        };

        var connect = new Button
        {
            Text = Strings.HttpConnect,
            AccessibleName = Strings.HttpConnectName,
            AutoSize = true,
            DialogResult = DialogResult.OK,
            UseMnemonic = true,
            TabStop = true,
        };
        var cancel = new Button
        {
            Text = Strings.HttpCancel,
            AccessibleName = Strings.HttpCancelName,
            AutoSize = true,
            DialogResult = DialogResult.Cancel,
            UseMnemonic = true,
            TabStop = true,
        };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Margin = new Padding(0, 12, 0, 0), TabStop = false };
        buttons.Controls.AddRange([connect, cancel]);

        var ordered = new List<Control> { warningLabel, warning };
        if (rememberRequested)
        {
            _rememberSecrets = new CheckBox
            {
                Text = Strings.HttpRemember,
                AccessibleName = Strings.HttpRememberName,
                AccessibleDescription = Strings.HttpRememberHint,
                AutoSize = true,
                UseMnemonic = true,
                TabStop = true,
                Checked = false,
                Margin = new Padding(0, 8, 0, 0),
            };
            ordered.Add(_rememberSecrets);
        }

        ordered.Add(buttons);

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        for (var i = 0; i < ordered.Count; i++)
        {
            ordered[i].TabIndex = i;
            layout.Controls.Add(ordered[i]);
        }

        Controls.Add(layout);
        AcceptButton = cancel;
        CancelButton = cancel;
        ActiveControl = warning;
    }

    /// <summary>The decision after <see cref="Form.ShowDialog()"/>; anything but "connect" is a refusal.</summary>
    public InsecureHttpDecision Decision => DialogResult != DialogResult.OK
        ? InsecureHttpDecision.Refuse
        : _rememberSecrets?.Checked == true ? InsecureHttpDecision.ConnectAndRemember : InsecureHttpDecision.ConnectWithoutRemembering;
}
