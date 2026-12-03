using DsmAccess.Core.Common;
using DsmAccess.Core.Containers;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// "Nowy kontener": image, name, command, behaviour, published ports, mounted folders and environment variables.
/// Dynamic rows get numbered accessible names ("Port kontenera 2") and every input has a preceding label with a contiguous tab index;
/// the whole form is re-laid out after each add or remove so the tab order stays logical. Failures stay inside the dialog.
/// </summary>
internal sealed class ContainerCreateForm : Form
{
    private sealed class PortRow
    {
        public NumericUpDown Container { get; } = new() { Minimum = 0, Maximum = 65535, Width = 120, TabStop = true };
        public NumericUpDown Host { get; } = new() { Minimum = 0, Maximum = 65535, Width = 120, TabStop = true };
        public ComboBox Protocol { get; } = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120, TabStop = true };
    }

    private sealed class FolderRow
    {
        public TextBox Host { get; } = new() { Width = 420, TabStop = true };
        public TextBox Mount { get; } = new() { Width = 420, TabStop = true };
        public CheckBox ReadOnly { get; } = new() { AutoSize = true, UseMnemonic = false, TabStop = true };
    }

    private sealed class VariableRow
    {
        public VariableRow()
        {
            // Explicit secret treatment: only the user's choice for this one variable turns the value into a password field.
            // Nothing assumes that a variable is secret, and the choice is not part of the request.
            Secret.CheckedChanged += (_, _) => Value.UseSystemPasswordChar = Secret.Checked;
        }

        public TextBox Key { get; } = new() { Width = 420, TabStop = true };
        public TextBox Value { get; } = new() { Width = 420, TabStop = true };
        public CheckBox Secret { get; } = new() { AutoSize = true, UseMnemonic = false, TabStop = true };
    }

    private readonly ContainerService _service;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ComboBox _image = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420, TabStop = true };
    private readonly TextBox _name = new() { Width = 420, TabStop = true };
    private readonly TextBox _command = new() { Width = 420, TabStop = true };
    private readonly CheckBox _restart = new() { AutoSize = true, TabStop = true };
    private readonly CheckBox _start = new() { AutoSize = true, Checked = true, TabStop = true };
    private readonly CheckBox _limit = new() { AutoSize = true, TabStop = true };
    private readonly NumericUpDown _megabytes = new() { Minimum = 1, Maximum = 1_048_576, Value = 512, Width = 160, TabStop = true, Enabled = false };
    private readonly List<PortRow> _ports = [];
    private readonly List<FolderRow> _folders = [];
    private readonly List<VariableRow> _variables = [];
    private readonly Button _addPort;
    private readonly Button _removePort;
    private readonly Button _addFolder;
    private readonly Button _removeFolder;
    private readonly Button _addVariable;
    private readonly Button _removeVariable;
    private readonly Button _create;
    private readonly Button _cancel;
    private readonly TableLayoutPanel _layout = new() { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8) };
    private readonly Label _summaryLabel = new() { Text = Strings.FormSummaryLabel, UseMnemonic = true, AutoSize = true, TabStop = false, Visible = false, Margin = new Padding(3, 8, 3, 2) };
    private readonly TextBox _summary = DialogUi.ReadOnlyText(Strings.FormSummaryName, true, 90);
    private readonly DirtyGuard _guard;
    private bool _creating;

    public ContainerCreateForm(AppSession session)
    {
        _service = new ContainerService(session.Transport);
        DialogUi.Setup(this, Strings.CtCreateTitle, new Size(720, 640));

        _image.AccessibleName = Strings.CtCreateImageName;
        _name.AccessibleName = Strings.CtCreateNameName;
        _command.AccessibleName = Strings.CtCreateCommandName;
        _command.AccessibleDescription = Strings.CtCreateCommandHint;
        Configure(_restart, Strings.CtCreateRestart, Strings.CtCreateRestartName, Strings.CtCreateRestartHint);
        Configure(_start, Strings.CtCreateStart, Strings.CtCreateStartName);
        Configure(_limit, Strings.CtCreateLimit, Strings.CtCreateLimitName);
        _megabytes.AccessibleName = Strings.CtCreateMegabytesName;
        _limit.CheckedChanged += (_, _) => _megabytes.Enabled = _limit.Checked;
        _image.Items.Add(Strings.CtCreateChooseImage);
        _image.SelectedIndex = 0;
        _summary.Dock = DockStyle.None;
        _summary.Width = 640;
        _summary.Visible = false;

        _addPort = Small(Strings.CtCreateAddPort, Strings.CtCreateAddPortName);
        _removePort = Small(Strings.CtCreateRemovePort, Strings.CtCreateRemovePortName);
        _addFolder = Small(Strings.CtCreateAddFolder, Strings.CtCreateAddFolderName);
        _removeFolder = Small(Strings.CtCreateRemoveFolder, Strings.CtCreateRemoveFolderName);
        _addVariable = Small(Strings.CtCreateAddVariable, Strings.CtCreateAddVariableName);
        _removeVariable = Small(Strings.CtCreateRemoveVariable, Strings.CtCreateRemoveVariableName);
        _addPort.Click += (_, _) => AddPort();
        _removePort.Click += (_, _) =>
        {
            _ports.RemoveAt(_ports.Count - 1);
            Rebuild(_addPort);
        };
        _addFolder.Click += (_, _) => AddFolder();
        _removeFolder.Click += (_, _) =>
        {
            _folders.RemoveAt(_folders.Count - 1);
            Rebuild(_addFolder);
        };
        _addVariable.Click += (_, _) => AddVariable();
        _removeVariable.Click += (_, _) =>
        {
            _variables.RemoveAt(_variables.Count - 1);
            Rebuild(_addVariable);
        };

        _create = DialogUi.Action(Strings.CtCreate, Strings.CtCreateName);
        _cancel = DialogUi.Action(Strings.CtCancel, Strings.CtCancelName);
        _cancel.DialogResult = DialogResult.Cancel;
        _create.Click += async (_, _) => await CreateAsync();

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, TabStop = false };
        scroll.Controls.Add(_layout);
        var row2 = DialogUi.ButtonRow(_create, _cancel);
        row2.Dock = DockStyle.Bottom;
        row2.Padding = new Padding(8);
        scroll.TabIndex = 0;
        row2.TabIndex = 1;
        Controls.Add(scroll);
        Controls.Add(row2);
        AcceptButton = _create;
        CancelButton = _cancel;
        Rebuild(_image);
        UpdateCreate();
        _guard = DirtyGuard.Attach(this, message: () => Strings.DiscardQuestion);

        Shown += async (_, _) => await LoadImagesAsync();
        FormClosing += (_, e) =>
        {
            if (_creating)
            {
                e.Cancel = true;
            }
        };
        FormClosed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
    }

    /// <summary>Adds a port mapping row (TCP) and puts the focus on its container port.</summary>
    internal void AddPort()
    {
        var row = new PortRow();
        row.Protocol.Items.AddRange(["TCP", "UDP"]);
        row.Protocol.SelectedIndex = 0;
        _ports.Add(row);
        Rebuild(row.Container);
    }

    /// <summary>Adds a folder row and puts the focus on its NAS folder.</summary>
    internal void AddFolder()
    {
        var row = new FolderRow();
        _folders.Add(row);
        Rebuild(row.Host);
    }

    /// <summary>Adds an environment variable row and puts the focus on its name.</summary>
    internal void AddVariable()
    {
        var row = new VariableRow();
        _variables.Add(row);
        Rebuild(row.Key);
    }

    /// <summary>The name field (tests fill the form through the controls, as a user would).</summary>
    internal TextBox NameBox => _name;

    internal ComboBox ImageBox => _image;

    internal (NumericUpDown Container, NumericUpDown Host, ComboBox Protocol) PortRowAt(int index) => (_ports[index].Container, _ports[index].Host, _ports[index].Protocol);

    internal (TextBox Host, TextBox Mount) FolderRowAt(int index) => (_folders[index].Host, _folders[index].Mount);

    internal (TextBox Key, TextBox Value) VariableRowAt(int index) => (_variables[index].Key, _variables[index].Value);

    /// <summary>The "value is secret" check box of a variable row (unchecked by default).</summary>
    internal CheckBox VariableSecretAt(int index) => _variables[index].Secret;

    /// <summary>Name of the container that was created (valid after DialogResult.OK).</summary>
    public string CreatedName { get; private set; } = string.Empty;

    private static void Configure(CheckBox box, string text, string name, string? description = null)
    {
        box.Text = text;
        box.UseMnemonic = true;
        box.AccessibleName = name;
        box.AccessibleDescription = description;
        box.Margin = new Padding(3, 8, 3, 2);
    }

    private static Button Small(string text, string name) => DialogUi.Action(text, name);

    private static Label Caption(string text) => new() { Text = text, UseMnemonic = true, AutoSize = true, TabStop = false, Margin = new Padding(3, 8, 3, 2) };

    private static Label Heading(string text) => new() { Text = text, UseMnemonic = false, AutoSize = true, TabStop = false, Margin = new Padding(3, 14, 3, 2), Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold) };

    /// <summary>Lays every control out again in order with contiguous tab indexes and puts the focus on <paramref name="focus"/>.</summary>
    private void Rebuild(Control focus)
    {
        _layout.SuspendLayout();
        _layout.Controls.Clear();
        var index = 0;
        void Add(Control c)
        {
            c.TabIndex = index++;
            _layout.Controls.Add(c);
        }

        Add(_summaryLabel);
        Add(_summary);
        Add(Heading(Strings.CtCreateSectionImage));
        Add(Caption(Strings.CtCreateImageLabel));
        Add(_image);
        Add(Caption(Strings.CtCreateNameLabel));
        Add(_name);
        Add(Caption(Strings.CtCreateCommandLabel));
        Add(_command);
        Add(Heading(Strings.CtCreateSectionBehavior));
        Add(_restart);
        Add(_start);
        Add(_limit);
        Add(Caption(Strings.CtCreateMegabytesLabel));
        Add(_megabytes);

        Add(Heading(Strings.CtCreateSectionPorts));
        for (var i = 0; i < _ports.Count; i++)
        {
            var n = i + 1;
            var row = _ports[i];
            row.Container.AccessibleName = Strings.CtCreatePortContainerName(n);
            row.Host.AccessibleName = Strings.CtCreatePortHostName(n);
            row.Protocol.AccessibleName = Strings.CtCreatePortProtocolName(n);
            Add(Caption(Strings.CtCreatePortContainerLabel(n)));
            Add(row.Container);
            Add(Caption(Strings.CtCreatePortHostLabel(n)));
            Add(row.Host);
            Add(Caption(Strings.CtCreatePortProtocolLabel(n)));
            Add(row.Protocol);
        }

        if (_ports.Count > 0)
        {
            Add(new Label { Text = Strings.CtCreatePortNote, AutoSize = true, TabStop = false, UseMnemonic = false, MaximumSize = new Size(640, 0) });
        }

        Add(_addPort);
        _removePort.Enabled = _ports.Count > 0;
        Add(_removePort);

        Add(Heading(Strings.CtCreateSectionFolders));
        for (var i = 0; i < _folders.Count; i++)
        {
            var n = i + 1;
            var row = _folders[i];
            row.Host.AccessibleName = Strings.CtCreateFolderHostName(n);
            row.Mount.AccessibleName = Strings.CtCreateFolderMountName(n);
            row.ReadOnly.Text = Strings.CtCreateReadOnly;
            row.ReadOnly.AccessibleName = Strings.CtCreateReadOnlyName(n);
            Add(Caption(Strings.CtCreateFolderHostLabel(n)));
            Add(row.Host);
            Add(Caption(Strings.CtCreateFolderMountLabel(n)));
            Add(row.Mount);
            Add(row.ReadOnly);
        }

        Add(_addFolder);
        _removeFolder.Enabled = _folders.Count > 0;
        Add(_removeFolder);

        Add(Heading(Strings.CtCreateSectionEnvironment));
        for (var i = 0; i < _variables.Count; i++)
        {
            var n = i + 1;
            var row = _variables[i];
            row.Key.AccessibleName = Strings.CtCreateVariableKeyName(n);
            row.Value.AccessibleName = Strings.CtCreateVariableValueName(n);
            row.Secret.Text = Strings.CtCreateVariableSecret;
            row.Secret.AccessibleName = Strings.CtCreateVariableSecretName(n);
            row.Secret.AccessibleDescription = Strings.CtCreateVariableSecretHint;
            Add(Caption(Strings.CtCreateVariableKeyLabel(n)));
            Add(row.Key);
            Add(Caption(Strings.CtCreateVariableValueLabel(n)));
            Add(row.Value);
            Add(row.Secret);
        }

        Add(_addVariable);
        _removeVariable.Enabled = _variables.Count > 0;
        Add(_removeVariable);
        _layout.ResumeLayout();
        AccessKeys.Resolve(this); // the captions of the rows added later repeat their mnemonic (one per row): only the first row keeps it
        focus.Focus();
    }

    /// <summary>
    /// "Utwórz" is available whenever nothing is being created: a button that stays disabled without saying why is no help to a screen
    /// reader user. Pressing it with something missing or wrong shows what, in the error summary and in a message, and moves the focus there.
    /// </summary>
    private void UpdateCreate() => _create.Enabled = !_creating;

    /// <summary>How the form asks its questions (tests replace it).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal IFormPrompts Prompts
    {
        get => _guard.Prompts;
        set => _guard.Prompts = value;
    }

    internal TextBox Summary => _summary;

    internal Button CreateButton => _create;

    /// <summary>The control a Core finding is about ("name", "image", "port.2.host", "folder.1.mount", "env.3.key").</summary>
    internal Control? ControlOf(string key)
    {
        if (key == "name")
        {
            return _name;
        }

        if (key == "image")
        {
            return _image;
        }

        var parts = key.Split('.');
        if (parts.Length != 3 || !int.TryParse(parts[1], out var number) || number < 1)
        {
            return null;
        }

        return (parts[0], parts[2]) switch
        {
            ("port", "container") when number <= _ports.Count => _ports[number - 1].Container,
            ("port", "host") when number <= _ports.Count => _ports[number - 1].Host,
            ("folder", "host") when number <= _folders.Count => _folders[number - 1].Host,
            ("folder", "mount") when number <= _folders.Count => _folders[number - 1].Mount,
            ("env", "key") when number <= _variables.Count => _variables[number - 1].Key,
            _ => null,
        };
    }

    /// <summary>Everything wrong with the form as typed, in screen order (the Core check lists the name, the image, then the ports, folders and variables in that order).</summary>
    internal IReadOnlyList<FieldProblem> Problems() => [.. Core.Common.ContainerDraftChecks.Check(BuildDraft())
        .Select(f => new FieldProblem(f.Key, f.Key switch { "name" => Strings.CtCreateNeedName, "image" => Strings.CtCreateNeedImage, _ => Strings.Input(f) },
            f.RelatedKey is { } related ? [related] : []))];

    /// <summary>Checks the form; true when nothing is wrong. Otherwise the problems are shown and the focus goes to the first faulty control.</summary>
    internal bool Check()
    {
        var problems = Problems();
        if (problems.Count == 0)
        {
            FieldProblems.Clear(_summary, _summaryLabel);
            return true;
        }

        return FieldProblems.Report(this, Prompts, problems, ControlOf, _summary, _summaryLabel);
    }

    private async Task LoadImagesAsync()
    {
        try
        {
            var images = await _service.ListImagesAsync(_lifetime.Token);
            var names = images.SelectMany(i => i.Tags.Select(t => $"{i.Repository}:{t}")).OrderBy(n => n, NaturalComparer.Instance).ToList();
            _image.Items.AddRange([.. names]);
        }
        catch (Exception)
        {
            // An empty picker is the documented fallback; the dialog stays usable.
        }
    }

    private ContainerDraft BuildDraft() => new(
        _name.Text.Trim(),
        _image.SelectedIndex > 0 ? (string)_image.SelectedItem! : string.Empty,
        _command.Text,
        _restart.Checked,
        _limit.Checked,
        (int)_megabytes.Value,
        _ports.Select(p => new PortBinding((int)p.Container.Value, (int)p.Host.Value, p.Protocol.SelectedIndex == 1)).ToList(),
        // Folders and mount points go to the NAS as typed: a path is neither trimmed nor otherwise rewritten; a mount point with a leading space is not "/..." and is reported.
        _folders.Select(f => new VolumeBinding(f.Host.Text, f.Mount.Text, f.ReadOnly.Checked)).ToList(),
        _variables.Select(v => new EnvironmentVariable(v.Key.Text, v.Value.Text)).ToList());

    /// <summary>Checks the form (<see cref="Check"/>) and creates the container while the form stays open; a failure keeps every typed row.</summary>
    internal async Task CreateAsync()
    {
        if (_creating || !Check())
        {
            return;
        }

        var draft = BuildDraft();
        _creating = true;
        _guard.Suppressed = true;
        _create.Enabled = false;
        _cancel.Enabled = false;
        try
        {
            await _service.CreateContainerAsync(draft, _start.Checked, _lifetime.Token);
            CreatedName = draft.Name;
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            // A refusal proves nothing was created; a lost answer does not, and the message says so. The rows stay either way.
            var outcome = SaveOutcome.FromFailure(ex, failure => Strings.CtCreateFailed(draft.Name, FileStationForm.ErrorText(failure)));
            DialogUi.ShowError(this, Text, outcome.Message);
        }
        catch (Exception)
        {
            return;
        }
        finally
        {
            _creating = false;
            _guard.Suppressed = false;
            if (!IsDisposed)
            {
                _cancel.Enabled = true;
                UpdateCreate();
            }
        }
    }
}
