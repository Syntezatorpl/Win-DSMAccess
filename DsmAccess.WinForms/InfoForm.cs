namespace DsmAccess.WinForms;

/// <summary>Small modal dialog with a read-only multi-line text (shortcut list, About).</summary>
internal sealed class InfoForm : Form
{
    public InfoForm(string title, string label, string text)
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

        var caption = new Label { Text = label, UseMnemonic = true, AutoSize = true, TabStop = false };
        var box = new ReadOnlyTextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            Width = 460,
            Height = 140,
            Text = text,
            AccessibleName = Strings.Plain(label).TrimEnd(':'),
        };
        var ok = new Button { Text = Strings.Ok, AccessibleName = Strings.OkName, AutoSize = true, UseMnemonic = true, TabStop = true, DialogResult = DialogResult.OK, Margin = new Padding(0, 12, 0, 0) };

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        Control[] ordered = [caption, box, ok];
        for (var i = 0; i < ordered.Length; i++)
        {
            ordered[i].TabIndex = i;
            layout.Controls.Add(ordered[i]);
        }

        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = ok;
        ActiveControl = box;
    }
}
