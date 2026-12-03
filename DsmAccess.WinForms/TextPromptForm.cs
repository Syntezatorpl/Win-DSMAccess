using DsmAccess.Core.Common;

namespace DsmAccess.WinForms;

/// <summary>
/// Single-line prompt for a name (rename, new folder, archive name). The name is judged as one path component of the NAS: a blank
/// name, a slash, a control character or "." / ".." is reported in a message, kept in a read-only summary box, and the focus returns to the
/// name with the typed text untouched.
/// </summary>
internal sealed class TextPromptForm : Form
{
    private readonly TextBox _input = new();
    private readonly Label _summaryLabel;
    private readonly TextBox _summary;
    private readonly Func<string, InputProblem?> _check;

    public TextPromptForm(string title, string label, string accessibleName, string initial, Func<string, InputProblem?>? check = null)
    {
        _check = check ?? (name => RemoteNames.Check(name, RemoteNameKind.FolderName));
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var caption = new Label { Text = label, UseMnemonic = true, AutoSize = true, TabStop = false };
        _input.Width = LogicalToDeviceUnits(380);
        _input.Text = initial;
        _input.TabStop = true;
        _input.AccessibleName = accessibleName;

        _summaryLabel = new Label { Text = Strings.FormSummaryLabel, UseMnemonic = true, AutoSize = true, TabStop = false, Visible = false };
        _summary = DialogUi.ReadOnlyText(Strings.FormSummaryName, true, LogicalToDeviceUnits(54));
        _summary.Dock = DockStyle.None;
        _summary.Width = _input.Width;
        _summary.Visible = false;

        var ok = new Button { Text = Strings.PromptOk, AccessibleName = Strings.PromptOkName, AutoSize = true, UseMnemonic = true, TabStop = true };
        ok.Click += (_, _) => Accept();
        var cancel = new Button { Text = Strings.PromptCancel, AccessibleName = Strings.PromptCancelName, AutoSize = true, UseMnemonic = true, TabStop = true, DialogResult = DialogResult.Cancel };

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Margin = new Padding(0, 12, 0, 0), TabStop = false };
        buttons.Controls.AddRange([ok, cancel]);

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        Control[] ordered = [_summaryLabel, _summary, caption, _input, buttons];
        for (var i = 0; i < ordered.Length; i++)
        {
            ordered[i].TabIndex = i;
            layout.Controls.Add(ordered[i]);
        }

        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;
        ActiveControl = _input;
        Shown += (_, _) => _input.SelectAll();
        DialogSizing.LimitAutoSized(this);
    }

    /// <summary>How the form shows a problem (tests replace it).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal IFormPrompts Prompts { get; set; } = MessageBoxPrompts.Instance;

    /// <summary>The name as it will be used: the typed text without the spaces around it.</summary>
    public string Value => _input.Text.Trim();

    internal TextBox Input => _input;

    internal TextBox Summary => _summary;

    /// <summary>OK: a faulty name stays in the box, is explained, and receives the focus; a good one closes the form with OK.</summary>
    internal void Accept()
    {
        if (_check(Value) is { } problem)
        {
            FieldProblems.Report(this, Prompts, [new FieldProblem("name", Strings.Input(problem))], _ => _input, _summary, _summaryLabel, () => PerformLayout());
            return;
        }

        DialogResult = DialogResult.OK;
    }
}
