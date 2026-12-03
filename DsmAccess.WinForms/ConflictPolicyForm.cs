using DsmAccess.Core.FileStation;

namespace DsmAccess.WinForms;

/// <summary>
/// Asks whether existing NAS items are kept (skip) or replaced (overwrite); lists every conflicting name found. When the check of the target
/// folder was not complete, <paramref name="scopeNote"/> says how much was checked and what each choice then means, in a focusable
/// read-only box right after the summary, so the list is never presented as all conflicts.
/// </summary>
internal sealed class ConflictPolicyForm : Form
{
    private readonly RadioButton _skip = new();
    private readonly RadioButton _overwrite = new();

    public ConflictPolicyForm(string title, IReadOnlyList<string> names, string confirmText, string confirmName, string? scopeNote = null)
    {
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

        var summary = new Label
        {
            Text = Strings.ConflictSummary(names.Count),
            AutoSize = true,
            MaximumSize = new Size(440, 0),
            UseMnemonic = false,
            TabStop = false,
        };

        var listLabel = new Label { Text = Strings.ConflictListLabel, UseMnemonic = true, AutoSize = true, TabStop = false };
        var list = new ReadOnlyTextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Width = 440,
            Height = 110,
            AccessibleName = Strings.ConflictListName,
            Text = names.Count == 0 ? Strings.ConflictNoneFound : string.Join(Environment.NewLine, names),
        };

        _skip.Text = Strings.ConflictKeep;
        _skip.AccessibleName = Strings.ConflictKeepName;
        _skip.Checked = true;
        _skip.AutoSize = true;
        _skip.TabStop = true;
        _overwrite.Text = Strings.ConflictReplace;
        _overwrite.AccessibleName = Strings.ConflictReplaceName;
        _overwrite.AutoSize = true;
        _overwrite.TabStop = true;

        var group = new GroupBox { Text = Strings.ConflictGroup, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, TabStop = false };
        var groupLayout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill, TabStop = false };
        groupLayout.Controls.AddRange([_skip, _overwrite]);
        _skip.TabIndex = 0;
        _overwrite.TabIndex = 1;
        group.Controls.Add(groupLayout);

        var ok = new Button { Text = confirmText, AccessibleName = confirmName, AutoSize = true, UseMnemonic = true, TabStop = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = Strings.PromptCancel, AccessibleName = Strings.PromptCancelName, AutoSize = true, UseMnemonic = true, TabStop = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Margin = new Padding(0, 12, 0, 0), TabStop = false };
        buttons.Controls.AddRange([ok, cancel]);

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        Control[] ordered = [summary, listLabel, list, group, buttons];
        if (scopeNote is not null)
        {
            ScopeNote = new ReadOnlyTextBox
            {
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                Width = 440,
                Height = 90,
                AccessibleName = Strings.ConflictScanName,
                Text = scopeNote,
            };
            var noteLabel = new Label { Text = Strings.ConflictScanLabel, UseMnemonic = true, AutoSize = true, TabStop = false };
            ordered = [summary, noteLabel, ScopeNote, listLabel, list, group, buttons];
        }
        for (var i = 0; i < ordered.Length; i++)
        {
            ordered[i].TabIndex = i;
            layout.Controls.Add(ordered[i]);
        }

        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;
        ActiveControl = _skip;
    }

    public FileConflictPolicy Policy => _overwrite.Checked ? FileConflictPolicy.Overwrite : FileConflictPolicy.Skip;

    /// <summary>The scope note box (null when the check was complete); exposed for tests.</summary>
    internal TextBox? ScopeNote { get; }
}
