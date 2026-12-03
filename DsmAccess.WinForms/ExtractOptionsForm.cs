using DsmAccess.Core.FileStation;

namespace DsmAccess.WinForms;

/// <summary>Destination choice for extracting an archive on the NAS.</summary>
internal sealed class ExtractOptionsForm : Form
{
    private readonly RadioButton _here;
    private readonly RadioButton _other;
    private readonly TextBox _path;
    private readonly CheckBox _subfolder;
    private readonly CheckBox _overwrite;
    private readonly string _currentFolder;

    public ExtractOptionsForm(string archiveName, string currentFolder)
    {
        _currentFolder = currentFolder;
        DialogUi.Setup(this, Strings.ExtractTitle(archiveName), new Size(540, 330));

        var group = new GroupBox { Text = Strings.ExtractGroup, AutoSize = true, Dock = DockStyle.Fill, TabStop = false };
        _here = new RadioButton { Text = Strings.ExtractHere, AccessibleName = Strings.ExtractHereName, UseMnemonic = true, Checked = true, AutoSize = true, TabStop = true, Dock = DockStyle.Top, TabIndex = 0 };
        _other = new RadioButton { Text = Strings.ExtractOther, AccessibleName = Strings.ExtractOtherName, UseMnemonic = true, AutoSize = true, TabStop = true, Dock = DockStyle.Top, TabIndex = 1 };
        group.Controls.Add(_other);
        group.Controls.Add(_here);

        var pathLabel = DialogUi.Caption(Strings.ExtractPathLabel);
        _path = DialogUi.Input(Strings.ExtractPathName, currentFolder);
        _path.Enabled = false;
        _subfolder = new CheckBox { Text = Strings.ExtractSubfolder, AccessibleName = Strings.ExtractSubfolderName, UseMnemonic = true, AutoSize = true, TabStop = true };
        _overwrite = new CheckBox { Text = Strings.ExtractOverwrite, AccessibleName = Strings.ExtractOverwriteName, UseMnemonic = true, AutoSize = true, TabStop = true };

        var start = DialogUi.Action(Strings.ExtractStart, Strings.ExtractStartName);
        var cancel = DialogUi.Action(Strings.PromptCancel, Strings.PromptCancelName);
        cancel.DialogResult = DialogResult.Cancel;
        start.Click += (_, _) =>
        {
            if (Destination.Length == 0 || !Destination.StartsWith('/'))
            {
                MessageBox.Show(this, Strings.ExtractNeedPath, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _path.Focus();
                return;
            }

            DialogResult = DialogResult.OK;
        };
        _other.CheckedChanged += (_, _) =>
        {
            _path.Enabled = _other.Checked;
            if (_other.Checked)
            {
                _path.Focus();
                _path.SelectAll();
            }
        };

        DialogUi.Stack(this, null, group, pathLabel, _path, _subfolder, _overwrite, DialogUi.ButtonRow(start, cancel));
        AcceptButton = start;
        CancelButton = cancel;
        ActiveControl = _here;
    }

    public string Destination => _here.Checked ? _currentFolder : _path.Text.Trim().TrimEnd('/');

    public bool CreateSubfolder => _subfolder.Checked;

    public FileConflictPolicy Policy => _overwrite.Checked ? FileConflictPolicy.Overwrite : FileConflictPolicy.Skip;
}
