using System.Globalization;
using DsmAccess.Core.Security;

namespace DsmAccess.WinForms;

/// <summary>
/// Modal certificate verification dialog. Enter and Esc both map to "Odrzuć" (reject) on purpose: an
/// untrusted certificate must never be accepted by an accidental Enter key press. Accepting needs Alt+A or Tab and Space.
/// It shows the reasons and the certificate of the handshake that was actually refused, not a second probe.
/// </summary>
internal sealed class CertificatePromptForm : Form
{
    public CertificatePromptForm(CertificateTrustRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var rejection = request.Certificate;
        var certificate = rejection.Certificate;

        Text = Strings.CertTitle;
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
            Text = Strings.CertIntro + " " + Strings.CertExceptionScope(rejection.Host, rejection.Port),
            AutoSize = true,
            MaximumSize = new Size(520, 0),
            UseMnemonic = false,
            TabStop = false,
            Margin = new Padding(0, 0, 0, 8),
        };

        var problemsLabel = new Label { Text = Strings.CertProblemsLabel, UseMnemonic = true, AutoSize = true, TabStop = false };
        var problems = ReadOnlyBox(Strings.CertProblemsName, 4,
            string.Join("\r\n", Strings.CertProblemLines(rejection.Problems, certificate, rejection.Host)));

        var detailsLabel = new Label { Text = Strings.CertDetailsLabel, UseMnemonic = true, AutoSize = true, TabStop = false, Margin = new Padding(0, 8, 0, 0) };
        var details = ReadOnlyBox(Strings.CertDetailsName, 6,
            string.Join("\r\n",
                $"{Strings.CertHost}: {rejection.Host}",
                $"{Strings.CertPort}: {rejection.Port.ToString(CultureInfo.InvariantCulture)}",
                $"{Strings.CertSubject}: {certificate?.Subject ?? Strings.CertUnavailable}",
                $"{Strings.CertIssuer}: {certificate?.Issuer ?? Strings.CertUnavailable}",
                $"{Strings.CertValidFrom}: {(certificate is null ? Strings.CertUnavailable : Strings.FormatDate(certificate.NotBefore))}",
                $"{Strings.CertValidTo}: {(certificate is null ? Strings.CertUnavailable : Strings.FormatDate(certificate.NotAfter))}"));

        var fingerprintLabel = new Label { Text = Strings.CertFingerprintLabel, UseMnemonic = true, AutoSize = true, TabStop = false, Margin = new Padding(0, 8, 0, 0) };
        var fingerprintBox = ReadOnlyBox(Strings.CertFingerprint, 3, request.Fingerprint);

        var accept = new Button
        {
            Text = Strings.CertAccept,
            AccessibleName = Strings.CertAcceptName,
            AutoSize = true,
            DialogResult = DialogResult.OK,
            UseMnemonic = true,
            TabStop = true,
        };
        var reject = new Button
        {
            Text = Strings.CertReject,
            AccessibleName = Strings.CertRejectName,
            AutoSize = true,
            DialogResult = DialogResult.Cancel,
            UseMnemonic = true,
            TabStop = true,
        };
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            Margin = new Padding(0, 12, 0, 0),
            TabStop = false,
        };
        buttons.Controls.AddRange([accept, reject]);

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        Control[] ordered = [intro, problemsLabel, problems, detailsLabel, details, fingerprintLabel, fingerprintBox, buttons];
        for (var i = 0; i < ordered.Length; i++)
        {
            ordered[i].TabIndex = i;
            layout.Controls.Add(ordered[i]);
        }

        Controls.Add(layout);
        AcceptButton = reject;
        CancelButton = reject;
        ActiveControl = problems;
    }

    private static TextBox ReadOnlyBox(string accessibleName, int lines, string text) => new ReadOnlyTextBox
    {
        Multiline = true,
        ScrollBars = ScrollBars.Vertical,
        WordWrap = true,
        Width = 520,
        Height = lines * 22 + 8,
        Text = text,
        AccessibleName = accessibleName,
    };
}
