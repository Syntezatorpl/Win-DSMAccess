using DsmAccess.Core.Networking;
using DsmAccess.Core.UsbCopy;

namespace DsmAccess.WinForms;

/// <summary>Trigger editor shared by the task editor (create mode) and the "Wyzwalacz" button.</summary>
internal static class UsbCopyTriggerDialog
{
    /// <summary>Returns the edited trigger, or null when cancelled. The default task hides "run on plug-in" and the schedule; only eject remains.</summary>
    public static UsbCopyTrigger? Edit(IWin32Window owner, string taskName, UsbCopyTrigger current, bool showRunWhenPlugIn, bool showSchedule)
    {
        var days = Strings.UsWeekdays;
        var fields = new List<DialogField>();
        if (showRunWhenPlugIn)
        {
            fields.Add(new CheckField("plug", Strings.UsRunOnPlugLabel, Strings.UsRunOnPlugName, current.RunWhenPlugIn));
        }

        fields.Add(new CheckField("eject", Strings.UsEjectLabel, Strings.UsEjectName, current.EjectWhenTaskDone));
        if (showSchedule)
        {
            var schedule = current.Schedule;
            fields.Add(new CheckField("schedule", Strings.UsScheduleLabel, Strings.UsScheduleName, current.ScheduleEnabled));
            fields.Add(new CheckListField("days", Strings.UsDaysLabel, Strings.UsDaysName, days, schedule.Weekdays.Where(d => d is >= 0 and <= 6).Select(d => days[d]).ToHashSet()));
            fields.Add(new TextField("date", Strings.UsDateLabel, Strings.UsDateName, schedule.Date));
            fields.Add(new NumberField("hour", Strings.UsHourLabel, Strings.UsHourName, 0, 23, schedule.Hour));
            fields.Add(new NumberField("minute", Strings.UsMinuteLabel, Strings.UsMinuteName, 0, 59, schedule.Minute));
            fields.Add(new NumberField("repeatDate", Strings.UsRepeatDaysLabel, Strings.UsRepeatDaysName, 0, 365, schedule.RepeatDate));
            fields.Add(new NumberField("repeatHour", Strings.UsRepeatHoursLabel, Strings.UsRepeatHoursName, 0, 23, schedule.RepeatHour));
            fields.Add(new NumberField("lastHour", Strings.UsLastHourLabel, Strings.UsLastHourName, 0, 23, schedule.LastWorkHour));
        }

        UsbCopySchedule Build(IReadOnlyDictionary<string, object> v)
        {
            var baseSchedule = current.Schedule;
            var selected = ((List<string>)v["days"]).Select(name => Array.IndexOf(days, name)).Where(i => i >= 0);
            return baseSchedule.WithWeekdays(selected) with
            {
                Date = ((string)v["date"]).Trim(),
                Hour = (int)v["hour"],
                Minute = (int)v["minute"],
                RepeatDate = (int)v["repeatDate"],
                RepeatHour = (int)v["repeatHour"],
                LastWorkHour = (int)v["lastHour"],
            };
        }

        using var dialog = new FieldsDialog(
            Strings.UsTriggerTitle(taskName),
            fields,
            Strings.ApSave,
            Strings.ApSaveName,
            v =>
            {
                // A schedule that is switched off is not judged; one that is on must name a day and a real reference date. Each finding belongs to
                // its field ("days", "date"), so the focus goes where the fault is (the same rules guard the service).
                if (!showSchedule || !(bool)v["schedule"])
                {
                    return null;
                }

                return FieldCheck.From(Build(v).Problems());
            });
        if (dialog.ShowDialog(owner) != DialogResult.OK)
        {
            return null;
        }

        var values = dialog.Values;
        var scheduleOn = showSchedule && (bool)values["schedule"];
        return new UsbCopyTrigger(
            showRunWhenPlugIn ? (bool)values["plug"] : current.RunWhenPlugIn,
            (bool)values["eject"],
            scheduleOn,
            showSchedule ? Build(values) : current.Schedule);
    }
}

/// <summary>File filter editor: built-in categories, "other files" and custom rules.</summary>
internal sealed class UsbCopyFilterForm : Form
{
    private readonly UsbCopyFilterSelection _selection;
    private readonly CheckBox _other;
    private readonly Dictionary<UsbCopyFileCategory, (CheckBox All, CheckedListBox List, List<string> Extensions)> _categories = [];
    private readonly TextBox _rule;
    private readonly ListView _custom;
    private readonly Button _remove;
    private bool _syncing;

    public UsbCopyFilterForm(string taskName, UsbCopyFilter filter)
    {
        _selection = UsbCopyFilterSelection.FromFilter(filter);
        DialogUi.Setup(this, Strings.UsFilterTitle(taskName), new Size(640, 720));

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8) };
        var index = 0;
        void Add(Control control)
        {
            control.TabIndex = index++;
            layout.Controls.Add(control);
        }

        _other = new CheckBox
        {
            Text = Strings.UsOtherFiles,
            AccessibleName = Strings.UsOtherFilesName,
            AccessibleDescription = Strings.UsOtherFilesHint,
            Checked = _selection.IncludesOtherFiles,
            AutoSize = true,
            UseMnemonic = true,
            TabStop = true,
        };
        Add(_other);

        foreach (var category in UsbCopyFileCategory.All)
        {
            Add(new Label { Text = Strings.UsCategoryLabel(category.Id), UseMnemonic = true, AutoSize = true, TabStop = false, Margin = new Padding(3, 10, 3, 2) });
            var all = new CheckBox
            {
                Text = Strings.UsCategoryAll(category.Id),
                AccessibleName = Strings.UsCategoryAll(category.Id),
                AutoSize = true,
                TabStop = true,
            };
            var extensions = category.Extensions.OrderBy(e => e, StringComparer.Ordinal).ToList();
            var list = new CheckedListBox
            {
                CheckOnClick = true,
                IntegralHeight = false,
                Width = 560,
                Height = 110,
                AccessibleName = Strings.UsCategoryName(category.Id),
                TabStop = true,
            };
            foreach (var extension in extensions)
            {
                list.Items.Add("*." + extension, _selection.SelectedExtensions.Contains(extension));
            }

            all.Checked = extensions.All(_selection.SelectedExtensions.Contains);
            all.CheckedChanged += (_, _) =>
            {
                if (_syncing)
                {
                    return;
                }

                _syncing = true;
                for (var i = 0; i < list.Items.Count; i++)
                {
                    list.SetItemChecked(i, all.Checked);
                }

                _syncing = false;
            };
            list.ItemCheck += (_, e) => BeginInvoke(() =>
            {
                if (_syncing)
                {
                    return;
                }

                _syncing = true;
                all.Checked = list.CheckedItems.Count == list.Items.Count;
                _syncing = false;
            });
            _categories[category] = (all, list, extensions);
            Add(all);
            Add(list);
        }

        Add(new Label { Text = Strings.UsCustomLabel, UseMnemonic = true, AutoSize = true, TabStop = false, Margin = new Padding(3, 12, 3, 2) });
        var hint = DialogUi.ReadOnlyText(Strings.UsCustomName, false);
        hint.Dock = DockStyle.None;
        hint.Width = 560;
        hint.Text = Strings.UsCustomHint;
        Add(hint);
        Add(new Label { Text = Strings.UsRuleLabel, UseMnemonic = true, AutoSize = true, TabStop = false, Margin = new Padding(3, 8, 3, 2) });
        _rule = new TextBox { Width = 560, AccessibleName = Strings.UsRuleName, TabStop = true };
        Add(_rule);
        var add = DialogUi.Action(Strings.UsRuleAdd, Strings.UsRuleAddName);
        add.Enabled = false;
        Add(add);
        Add(new Label { Text = Strings.UsRuleListLabel, UseMnemonic = true, AutoSize = true, TabStop = false, Margin = new Padding(3, 8, 3, 2) });
        _custom = DialogUi.Table(Strings.UsRuleListName, null, false, (Strings.UsRuleColumn, 520));
        _custom.Dock = DockStyle.None;
        _custom.Width = 560;
        _custom.Height = 110;
        Add(_custom);
        _remove = DialogUi.Action(Strings.UsRuleRemove, Strings.UsRuleRemoveName);
        _remove.Enabled = false;
        Add(_remove);

        _rule.TextChanged += (_, _) => add.Enabled = _rule.Text.Trim().Length > 0;
        _rule.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                AddRule();
            }
        };
        add.Click += (_, _) => AddRule();
        _remove.Click += (_, _) => RemoveRule();
        _custom.SelectedIndexChanged += (_, _) => _remove.Enabled = _custom.SelectedItems.Count == 1;
        _custom.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete)
            {
                e.Handled = true;
                RemoveRule();
            }
        };
        RefreshRules();

        var ok = DialogUi.Action(Strings.ApSave, Strings.ApSaveName);
        ok.Click += (_, _) =>
        {
            Apply();
            DialogResult = DialogResult.OK;
        };
        var cancel = DialogUi.Action(Strings.ApCancelButton, Strings.ApCancelButtonName);
        cancel.DialogResult = DialogResult.Cancel;
        var buttons = DialogUi.ButtonRow(ok, cancel);
        buttons.Dock = DockStyle.Bottom;
        buttons.Padding = new Padding(8);
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, TabStop = false };
        scroll.Controls.Add(layout);
        Controls.Add(scroll);
        Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;
        ActiveControl = _other;

        // Cancel asks first when a category or a custom rule was changed (the rules live in the selection, not in a control).
        _guard = DirtyGuard.Attach(this, () => string.Join(',', _selection.CustomExtensions) + "|" + string.Join(',', _selection.CustomNames));
    }

    private readonly DirtyGuard _guard;

    /// <summary>How the form asks its question (tests replace it).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal IFormPrompts Prompts
    {
        get => _guard.Prompts;
        set => _guard.Prompts = value;
    }

    /// <summary>The edited filter (valid after DialogResult.OK).</summary>
    public UsbCopyFilter Result => _selection.ToFilter();

    private void Apply()
    {
        _selection.IncludesOtherFiles = _other.Checked;
        _selection.SelectedExtensions.Clear();
        foreach (var (_, (_, list, extensions)) in _categories)
        {
            for (var i = 0; i < list.Items.Count; i++)
            {
                if (list.GetItemChecked(i))
                {
                    _selection.SelectedExtensions.Add(extensions[i]);
                }
            }
        }
    }

    private void AddRule()
    {
        var text = _rule.Text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        if (_selection.AddRule(text) is { } problem)
        {
            MessageBox.Show(this, Strings.UsRuleProblem(problem), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _rule.Focus();
            return;
        }

        _rule.Clear();
        RefreshRules();
    }

    private void RemoveRule()
    {
        if (_custom.SelectedItems.Count != 1)
        {
            return;
        }

        var name = _custom.SelectedItems[0].Name;
        if (name.StartsWith("e:", StringComparison.Ordinal))
        {
            _selection.CustomExtensions.Remove(name[2..]);
        }
        else
        {
            _selection.CustomNames.Remove(name[2..]);
        }

        RefreshRules();
        _custom.Select();
    }

    /// <summary>Extension rules first ("*.ext"), then names.</summary>
    private void RefreshRules()
    {
        var rows = _selection.CustomExtensions.Select(e => new GridRow("e:" + e, ["*." + e]))
            .Concat(_selection.CustomNames.Select(n => new GridRow("n:" + n, [n]))).ToList();
        ListSync.Apply(_custom, rows, reorder: true);
        _remove.Enabled = _custom.SelectedItems.Count == 1;
    }
}

/// <summary>Create / edit form of a USB Copy task. Field visibility follows the copy mode and direction.</summary>
internal sealed class UsbCopyTaskEditorForm : Form
{
    private readonly AppSession _session;
    private readonly UsbCopyDetails? _existing;
    private readonly IReadOnlyList<UsbCopyShare> _shares;
    private readonly bool _saveAndEnable;
    private readonly ComboBox _direction = new();
    private readonly TextBox _name = new();
    private readonly TextBox _source = new ReadOnlyTextBox();
    private readonly TextBox _destination = new ReadOnlyTextBox();
    private readonly Button _chooseSource;
    private readonly Button _chooseDestination;
    private readonly ComboBox _mode = new();
    private readonly CheckBox _rotation = new();
    private readonly ComboBox _rotationPolicy = new();
    private readonly NumericUpDown _maxVersions = new();
    private readonly CheckBox _removeSource = new();
    private readonly CheckBox _flat = new();
    private readonly ComboBox _organization = new();
    private readonly ComboBox _conflict = new();
    private readonly List<Control> _versioningControls = [];
    private readonly List<Control> _incrementalControls = [];
    private readonly List<Control> _organizationControls = [];
    private UsbCopyTrigger _trigger;
    private UsbCopyFilter _filter;
    private Button? _triggerButton;
    private readonly Label _summaryLabel = new() { Text = Strings.FormSummaryLabel, UseMnemonic = true, AutoSize = true, TabStop = false, Visible = false, Margin = new Padding(3, 8, 3, 2) };
    private readonly TextBox _summary = DialogUi.ReadOnlyText(Strings.FormSummaryName, true, 70);
    private readonly DirtyGuard _guard;

    public UsbCopyTaskEditorForm(AppSession session, IReadOnlyList<UsbCopyShare> shares, UsbCopyDetails? existing)
    {
        _session = session;
        _shares = shares;
        _existing = existing;
        var task = existing?.Task;
        _saveAndEnable = task is { IsDefaultTask: true, CanEnable: true } && string.IsNullOrWhiteSpace(task.DestinationPath);
        IsCreate = existing is null;
        DialogUi.Setup(this, IsCreate ? Strings.UsEditorCreateTitle : Strings.UsEditorEditTitle, new Size(700, 720));

        var type = task?.Type is { } t && UsbCopyTypes.All.Contains(t) ? t : UsbCopyTypes.ExportGeneral;
        var photo = type == UsbCopyTypes.ImportPhoto;
        var firstLocal = shares.FirstOrDefault(s => !s.IsExternal);
        var firstExternal = shares.FirstOrDefault(s => s.IsExternal);

        _trigger = existing?.Trigger ?? new UsbCopyTrigger(false, true, false, UsbCopySchedule.Default());
        _filter = existing?.Filter ?? UsbCopyFilter.DefaultFor(type);

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8) };
        var index = 0;
        void Add(Control control, bool hideable = false, List<Control>? group = null)
        {
            control.TabIndex = index++;
            layout.Controls.Add(control);
            if (hideable)
            {
                group?.Add(control);
            }
        }

        Label Caption(string text) => new() { Text = text, UseMnemonic = true, AutoSize = true, TabStop = false, Margin = new Padding(3, 8, 3, 2) };

        // The error summary: hidden until a check fails, focusable and read-only so that a screen reader can walk it.
        _summary.Dock = DockStyle.None;
        _summary.Width = 560;
        _summary.Visible = false;
        Add(_summaryLabel);
        Add(_summary);

        // Direction.
        Add(Caption(Strings.UsDirectionLabel));
        _direction.DropDownStyle = ComboBoxStyle.DropDownList;
        _direction.Width = 560;
        _direction.AccessibleName = Strings.UsDirectionName;
        foreach (var kind in UsbCopyTypes.All)
        {
            _direction.Items.Add(Strings.UsType(kind));
        }

        _direction.SelectedIndex = Array.IndexOf(UsbCopyTypes.All, type);
        _direction.Enabled = IsCreate;
        Add(_direction);

        // Name.
        Add(Caption(Strings.UsNameLabel));
        _name.Width = 560;
        _name.AccessibleName = Strings.UsNameName;
        _name.MaxLength = 64;
        _name.Text = task?.Name ?? string.Empty;
        _name.ReadOnly = task?.IsDefaultTask == true;
        Add(_name);

        // Source and destination.
        Add(Caption(Strings.UsSourceLabel));
        _source.Width = 560;
        _source.ReadOnly = true;
        _source.AccessibleName = Strings.UsSourceName;
        _source.Text = task?.SourcePath ?? InitialSource(type, firstLocal, firstExternal);
        Add(_source);
        _chooseSource = DialogUi.Action(Strings.UsChooseSource, Strings.UsChooseSourceName);
        _chooseSource.Click += (_, _) => Choose(_source, source: true);
        Add(_chooseSource);

        Add(Caption(Strings.UsDestinationLabel));
        _destination.Width = 560;
        _destination.ReadOnly = true;
        _destination.AccessibleName = Strings.UsDestinationName;
        _destination.Text = task is not null && task.DestinationPath != "[USB]" ? task.DestinationPath : InitialDestination(type, firstLocal, firstExternal);
        Add(_destination);
        _chooseDestination = DialogUi.Action(Strings.UsChooseDestination, Strings.UsChooseDestinationName);
        _chooseDestination.Click += (_, _) => Choose(_destination, source: false);
        Add(_chooseDestination);

        if (_saveAndEnable)
        {
            Add(NoteBox(Strings.UsSaveAndEnableHint));
        }
        else if (task is { Type: UsbCopyTypes.ExportGeneral } && !string.IsNullOrWhiteSpace(task.DestinationPath) && task.IsUsbMounted != true)
        {
            Add(NoteBox(Strings.UsEditorDeviceMissing));
        }
        else if (!shares.Any(s => s.IsExternal))
        {
            Add(NoteBox(Strings.UsEditorNoShares));
        }

        // Copy mode.
        Add(Caption(Strings.UsModeLabel));
        _mode.DropDownStyle = ComboBoxStyle.DropDownList;
        _mode.Width = 560;
        _mode.AccessibleName = Strings.UsModeName;
        foreach (var strategy in UsbCopyStrategies.All)
        {
            _mode.Items.Add(Strings.UsStrategy(strategy));
        }

        var initialStrategy = photo ? UsbCopyStrategies.Incremental : task?.CopyStrategy is { } s && UsbCopyStrategies.All.Contains(s) ? s : UsbCopyStrategies.Versioning;
        _mode.SelectedIndex = Array.IndexOf(UsbCopyStrategies.All, initialStrategy);
        Add(_mode);

        // Version rotation (versioning only).
        _rotation.Text = Strings.UsRotationCheck;
        _rotation.AccessibleName = Strings.UsRotationName;
        _rotation.AutoSize = true;
        _rotation.UseMnemonic = true;
        _rotation.Checked = !photo && task?.EnableRotation == true;
        Add(_rotation, true, _versioningControls);
        var policyCaption = Caption(Strings.UsRotationPolicyLabel);
        Add(policyCaption, true, _versioningControls);
        _rotationPolicy.DropDownStyle = ComboBoxStyle.DropDownList;
        _rotationPolicy.Width = 560;
        _rotationPolicy.AccessibleName = Strings.UsRotationPolicyName;
        _rotationPolicy.Items.AddRange(new[] { "oldest_version", "smart_recycle" }.Select(Strings.UsRotation).Cast<object>().ToArray());
        _rotationPolicy.SelectedIndex = task?.RotationPolicy == "smart_recycle" ? 1 : 0;
        Add(_rotationPolicy, true, _versioningControls);
        var versionsCaption = Caption(Strings.UsMaxVersionsLabel);
        Add(versionsCaption, true, _versioningControls);
        _maxVersions.Minimum = 1;
        _maxVersions.Maximum = 65535;
        _maxVersions.Value = Math.Clamp(task?.MaxVersionCount ?? 256, 1, 65535);
        _maxVersions.Width = 160;
        _maxVersions.AccessibleName = Strings.UsMaxVersionsName;
        Add(_maxVersions, true, _versioningControls);

        // Incremental options.
        _removeSource.Text = Strings.UsRemoveSourceCheck;
        _removeSource.AccessibleName = Strings.UsRemoveSourceName;
        _removeSource.AutoSize = true;
        _removeSource.UseMnemonic = true;
        _removeSource.Checked = task?.RemoveSourceFile == true;
        Add(_removeSource, true, _incrementalControls);
        _flat.Text = Strings.UsFlatCheck;
        _flat.AccessibleName = Strings.UsFlatName;
        _flat.AutoSize = true;
        _flat.UseMnemonic = true;
        var smartDate = task?.SmartCreateDateDirectory ?? (task?.NotKeepDirectoryStructure == true && task.RenamePhotoVideo != true);
        var renameDate = task?.RenamePhotoVideo == true;
        _flat.Checked = photo || task?.NotKeepDirectoryStructure == true;
        Add(_flat, true, _incrementalControls);
        var orgCaption = Caption(Strings.UsOrganizationLabel);
        Add(orgCaption, true, _organizationControls);
        _organization.DropDownStyle = ComboBoxStyle.DropDownList;
        _organization.Width = 560;
        _organization.AccessibleName = Strings.UsOrganizationName;
        _organization.Items.AddRange([Strings.UsOrgFolders, Strings.UsOrgRename, Strings.UsOrgBoth]);
        _organization.SelectedIndex = photo || smartDate && renameDate ? 2 : renameDate ? 1 : 0;
        Add(_organization, true, _organizationControls);
        var conflictCaption = Caption(Strings.UsConflictLabel);
        Add(conflictCaption, true, _incrementalControls);
        _conflict.DropDownStyle = ComboBoxStyle.DropDownList;
        _conflict.Width = 560;
        _conflict.AccessibleName = Strings.UsConflictName;
        _conflict.Items.AddRange(new[] { "rename", "overwrite" }.Select(Strings.UsConflict).Cast<object>().ToArray());
        _conflict.SelectedIndex = !photo && task?.ConflictPolicy == "overwrite" ? 1 : 0;
        Add(_conflict, true, _incrementalControls);


        // Trigger and filter (create mode only).
        Button? triggerButton = null;
        Button? filterButton = null;
        if (IsCreate)
        {
            triggerButton = DialogUi.Action(Strings.UsEditTrigger, Strings.UsTriggerName);
            triggerButton.Click += (_, _) =>
            {
                if (UsbCopyTriggerDialog.Edit(this, Name_(), _trigger, true, SelectedType != UsbCopyTypes.ImportPhoto) is { } edited)
                {
                    _trigger = edited;
                }
            };
            Add(triggerButton);
            _triggerButton = triggerButton;
            filterButton = DialogUi.Action(Strings.UsEditFilterButton, Strings.UsFilterName);
            filterButton.Click += (_, _) =>
            {
                using var dialog = new UsbCopyFilterForm(Name_(), _filter);
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _filter = dialog.Result;
                }
            };
            Add(filterButton);
        }

        _direction.SelectedIndexChanged += (_, _) => OnDirectionChanged();
        _mode.SelectedIndexChanged += (_, _) => ApplyRules();
        _flat.CheckedChanged += (_, _) => ApplyRules();
        _rotation.CheckedChanged += (_, _) => ApplyRules();

        var ok = DialogUi.Action(
            IsCreate ? Strings.ApCreate : _saveAndEnable ? Strings.UsSaveAndEnable : Strings.ApSave,
            IsCreate ? Strings.ApCreateName : Strings.ApSaveName);
        ok.Click += (_, _) => TryAccept();
        var cancel = DialogUi.Action(Strings.ApCancelButton, Strings.ApCancelButtonName);
        cancel.DialogResult = DialogResult.Cancel;
        var buttons = DialogUi.ButtonRow(ok, cancel);
        buttons.Dock = DockStyle.Bottom;
        buttons.Padding = new Padding(8);
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, TabStop = false };
        scroll.Controls.Add(layout);
        Controls.Add(scroll);
        Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;
        ActiveControl = IsCreate ? _name : _name.ReadOnly ? _mode : _name;
        ApplyRules();

        // Closing with edits asks first; the trigger and the filter are edited in their own windows, so their state belongs to the comparison.
        _guard = DirtyGuard.Attach(this, () => _trigger.ToJson().ToJsonString() + _filter.ToJson().ToJsonString());
    }

    /// <summary>How the form asks its questions (tests replace it).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal IFormPrompts Prompts
    {
        get => _guard.Prompts;
        set => _guard.Prompts = value;
    }

    internal TextBox Summary => _summary;

    /// <summary>The control a problem is about: "name", "source", "destination" (their choose buttons, the boxes are read-only), "trigger" (its button) and "versions".</summary>
    internal Control? ControlOf(string key) => key switch
    {
        "name" => _name,
        "source" => _chooseSource.Enabled ? _chooseSource : _source,
        "destination" => _chooseDestination.Enabled ? _chooseDestination : _destination,
        "trigger" => _triggerButton,
        "versions" => _maxVersions,
        _ => null,
    };

    public bool IsCreate { get; }

    /// <summary>Edit mode result (valid after DialogResult.OK).</summary>
    public UsbCopyTaskSettings? Settings { get; private set; }

    /// <summary>Create mode result (valid after DialogResult.OK).</summary>
    public UsbCopyTaskCreation? Creation { get; private set; }

    /// <summary>True when "Save and enable" applied: the caller enables the default task after saving.</summary>
    public bool SaveAndEnable => _saveAndEnable;

    private string SelectedType => UsbCopyTypes.All[Math.Max(0, _direction.SelectedIndex)];

    private string SelectedStrategy => UsbCopyStrategies.All[Math.Max(0, _mode.SelectedIndex)];

    private string Name_() => _name.Text.Trim().Length > 0 ? _name.Text.Trim() : Strings.UsEditorCreateTitle;

    private static string InitialSource(string type, UsbCopyShare? local, UsbCopyShare? external) =>
        UsbCopyTypes.IsImport(type) ? external is null ? string.Empty : "/" + external.Name : local is null ? string.Empty : "/" + local.Name;

    private static string InitialDestination(string type, UsbCopyShare? local, UsbCopyShare? external) =>
        UsbCopyTypes.IsImport(type) ? local is null ? string.Empty : "/" + local.Name : external is null ? string.Empty : "/" + external.Name;

    private static Control NoteBox(string text)
    {
        var box = DialogUi.ReadOnlyText(text, true, 50);
        box.Dock = DockStyle.None;
        box.Width = 560;
        box.Height = 50;
        box.Text = text;
        return box;
    }

    private IEnumerable<UsbCopyShare> CandidateShares(bool source)
    {
        var import = UsbCopyTypes.IsImport(SelectedType);
        var external = source == import;
        return _shares.Where(s => s.IsExternal == external);
    }

    private void Choose(TextBox target, bool source)
    {
        var start = target.Text.Length > 0 ? target.Text : string.Empty;
        using var picker = new NasFolderPickerForm(_session, start, allowCreate: false);
        if (picker.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var first = picker.SelectedPath.TrimStart('/').Split('/')[0];
        var candidates = CandidateShares(source).ToList();
        if (candidates.Count > 0 && !candidates.Any(s => s.Name.Equals(first, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, Strings.UsFolderOutsideShares, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        target.Text = picker.SelectedPath;
    }

    /// <summary>Changing the direction in create mode resets strategy, filter, organization and the folders.</summary>
    private void OnDirectionChanged()
    {
        if (!IsCreate)
        {
            return;
        }

        var type = SelectedType;
        var photo = type == UsbCopyTypes.ImportPhoto;
        _mode.SelectedIndex = Array.IndexOf(UsbCopyStrategies.All, photo ? UsbCopyStrategies.Incremental : UsbCopyStrategies.Versioning);
        _filter = UsbCopyFilter.DefaultFor(type);
        _organization.SelectedIndex = photo ? 2 : 0;
        _source.Text = InitialSource(type, _shares.FirstOrDefault(s => !s.IsExternal), _shares.FirstOrDefault(s => s.IsExternal));
        _destination.Text = InitialDestination(type, _shares.FirstOrDefault(s => !s.IsExternal), _shares.FirstOrDefault(s => s.IsExternal));
        ApplyRules();
    }

    private void ApplyRules()
    {
        var photo = SelectedType == UsbCopyTypes.ImportPhoto;
        var strategy = photo ? UsbCopyStrategies.Incremental : SelectedStrategy;
        var versioning = strategy == UsbCopyStrategies.Versioning;
        var incremental = strategy == UsbCopyStrategies.Incremental;
        _mode.Enabled = IsCreate && !photo;
        foreach (var control in _versioningControls)
        {
            control.Visible = versioning;
        }

        _rotationPolicy.Enabled = _rotation.Checked;
        _maxVersions.Enabled = _rotation.Checked;
        foreach (var control in _incrementalControls)
        {
            control.Visible = incremental;
        }

        _flat.Enabled = !photo;
        _conflict.Enabled = !photo;
        _removeSource.Enabled = true;
        foreach (var control in _organizationControls)
        {
            control.Visible = incremental && (_flat.Checked || photo);
        }

        _organization.Enabled = !photo;
        _chooseSource.Enabled = IsCreate && CandidateShares(source: true).Any();
        var deviceMissing = _existing?.Task is { Type: UsbCopyTypes.ExportGeneral } t && !string.IsNullOrWhiteSpace(t.DestinationPath) && t.IsUsbMounted != true;
        _chooseDestination.Enabled = !deviceMissing && (IsCreate || _saveAndEnable || CandidateShares(source: false).Any());
    }

    /// <summary>"Utwórz"/"Zapisz": checks the form (every problem names its control) and then builds the result.</summary>
    internal void TryAccept()
    {
        var type = SelectedType;
        var photo = type == UsbCopyTypes.ImportPhoto;
        var strategy = photo ? UsbCopyStrategies.Incremental : SelectedStrategy;
        var name = _name.Text.Trim();
        var source = _source.Text.Trim();
        var destination = _destination.Text.Trim();
        var versioning = strategy == UsbCopyStrategies.Versioning;
        var incremental = strategy == UsbCopyStrategies.Incremental;

        // Every problem names the control it is about: the message lists them all, the summary keeps them, and the focus goes to the first.
        var problems = new List<FieldProblem>();
        if (name.Length is 0 or > 64)
        {
            problems.Add(new FieldProblem("name", Strings.UsNeedName));
        }

        if (source.Length == 0)
        {
            problems.Add(new FieldProblem("source", Strings.UsNeedFolders));
        }

        if (destination.Length == 0)
        {
            problems.Add(new FieldProblem("destination", Strings.UsNeedFolders));
        }

        if (IsCreate && !photo && _trigger.Problems() is { Count: > 0 } scheduleProblems)
        {
            // The schedule is edited in the trigger window: the focus goes to its button, and the message says what is wrong with the schedule.
            problems.AddRange(scheduleProblems.Select(p => new FieldProblem("trigger", Strings.Input(p))));
        }

        if (versioning && (_maxVersions.Value < 1 || _maxVersions.Value > 65535))
        {
            problems.Add(new FieldProblem("versions", Strings.UsBadVersions));
        }

        if (problems.Count > 0)
        {
            FieldProblems.Report(this, Prompts, problems, ControlOf, _summary, _summaryLabel);
            return;
        }

        FieldProblems.Clear(_summary, _summaryLabel);

        var rotation = versioning && _rotation.Checked;
        var policy = _rotationPolicy.SelectedIndex == 1 ? "smart_recycle" : "oldest_version";
        var removeSource = incremental && _removeSource.Checked;
        var flat = photo || incremental && _flat.Checked;
        var organization = _organization.SelectedIndex;
        var smart = photo || flat && organization is 0 or 2;
        var rename = photo || flat && organization is 1 or 2;
        var conflict = photo || _conflict.SelectedIndex == 0 ? "rename" : "overwrite";

        if (IsCreate)
        {
            if (strategy == UsbCopyStrategies.Mirror && !ConfirmDialog.Confirm(this, Strings.UsMirrorTitle, Strings.UsMirrorMessage, Strings.UsMirrorAction, destructive: true))
            {
                return;
            }

            Creation = new UsbCopyTaskCreation(
                type, name, source, destination, strategy,
                versioning ? rotation : null,
                versioning ? policy : null,
                versioning ? (int)_maxVersions.Value : null,
                incremental ? removeSource : false,
                incremental ? flat : null,
                incremental ? smart : null,
                incremental ? rename : null,
                incremental ? conflict : null,
                _trigger.RunWhenPlugIn,
                _trigger.EjectWhenTaskDone,
                !photo && _trigger.ScheduleEnabled,
                _trigger.Schedule,
                _filter);
        }
        else
        {
            // The count is edited only for versioning; any other mode sends DSM's own value back unchanged, not the clamped field.
            var maxVersions = versioning || _existing!.Task.MaxVersionCount is not { } reported ? (int)_maxVersions.Value : reported;
            Settings = new UsbCopyTaskSettings(
                _existing!.Task.Id, type, name, source, destination, strategy, rotation, policy, maxVersions, removeSource,
                photo || incremental && flat, smart && (photo || incremental), rename && (photo || incremental), conflict);
        }

        DialogResult = DialogResult.OK;
    }
}

/// <summary>USB Copy event log with a filter form, 200 entries per page and "Wczytaj więcej wpisów".</summary>
internal sealed class UsbCopyLogForm : Form
{
    private readonly UsbCopyService _service;
    private readonly TextBox _keyword;
    private readonly ComboBox _type;
    private readonly CheckBox _range;
    private readonly DateTimePicker _from;
    private readonly DateTimePicker _to;
    private readonly Button _apply;
    private readonly Button _more;
    private readonly ListView _list;
    private readonly TextBox _status;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<UsbCopyLogEntry> _entries = [];
    private UsbCopyLogFilter _filter = UsbCopyLogFilter.All;
    private int _total;
    private bool _loading;

    public UsbCopyLogForm(UsbCopyService service)
    {
        _service = service;
        DialogUi.Setup(this, Strings.UsLogTitle, new Size(960, 740));

        var keywordLabel = DialogUi.Caption(Strings.UsKeywordLabel);
        _keyword = new TextBox { Width = 400, AccessibleName = Strings.UsKeywordName, TabStop = true };
        var typeLabel = DialogUi.Caption(Strings.UsEventTypeLabel);
        _type = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, AccessibleName = Strings.UsEventTypeName, TabStop = true };
        _type.Items.AddRange([Strings.UsLogTypeInfo, Strings.UsLogTypeErrors, Strings.UsLogTypeWarnings, Strings.UsLogTypeAll]);
        _type.SelectedIndex = 3;
        _range = new CheckBox { Text = Strings.UsRangeCheck, AccessibleName = Strings.UsRangeName, AutoSize = true, UseMnemonic = true, TabStop = true };
        var fromLabel = DialogUi.Caption(Strings.UsFromLabel);
        _from = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 160, AccessibleName = Strings.UsFromName, Value = DateTime.Today.AddDays(-7), Enabled = false };
        var toLabel = DialogUi.Caption(Strings.UsToLabel);
        _to = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 160, AccessibleName = Strings.UsToName, Value = DateTime.Today, Enabled = false };
        _apply = DialogUi.Action(Strings.UsApplyFilter, Strings.UsApplyFilterName);
        var listLabel = DialogUi.Caption(Strings.UsLogListLabel);
        _list = DialogUi.Table(
            Strings.UsLogListName, null, false,
            (Strings.UsColDate, 170), (Strings.UsColKind, 110), (Strings.UsColTask, 90), (Strings.UsColEvent, 330), (Strings.UsColMessage, 200));
        ColumnSorter.SetNumeric(_list, 0, i => (i.Tag as UsbCopyLogEntry)?.Time.ToUnixTimeSeconds());
        var statusLabel = DialogUi.Caption(Strings.CtStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);
        _more = DialogUi.Action(Strings.UsLoadMore, Strings.UsLoadMoreName);
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);

        _range.CheckedChanged += (_, _) =>
        {
            _from.Enabled = _range.Checked;
            _to.Enabled = _range.Checked;
        };
        _apply.Click += async (_, _) => await ApplyAsync();
        _more.Click += async (_, _) => await LoadAsync(reset: false);
        close.Click += (_, _) => Close();
        _keyword.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                await ApplyAsync();
            }
        };

        var filterBox = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Dock = DockStyle.Fill, TabStop = false, WrapContents = true };
        var controls = new Control[] { keywordLabel, _keyword, typeLabel, _type, _range, fromLabel, _from, toLabel, _to, _apply };
        for (var i = 0; i < controls.Length; i++)
        {
            controls[i].TabIndex = i;
            controls[i].Margin = new Padding(3, 6, 12, 3);
            filterBox.Controls.Add(controls[i]);
        }

        DialogUi.Stack(this, _list, filterBox, listLabel, _list, statusLabel, _status, DialogUi.ButtonRow(_more, close));
        AcceptButton = _apply;
        CancelButton = close;
        ActiveControl = _keyword;
        Shown += async (_, _) => await LoadAsync(reset: true);
        FormClosed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
    }

    private async Task ApplyAsync()
    {
        if (_loading)
        {
            return;
        }

        long? from = null;
        long? to = null;
        if (_range.Checked)
        {
            if (_from.Value.Date > _to.Value.Date)
            {
                MessageBox.Show(this, Strings.UsBadRange, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            (var f, var t) = UsbCopyLogFilter.DayRange(_from.Value, _to.Value);
            from = f;
            to = t;
        }

        var logType = _type.SelectedIndex switch { 0 => 1, 1 => 2, 2 => 4, _ => 7 };
        _filter = new UsbCopyLogFilter(UsbCopyLogFilter.AllDescriptionIds, _keyword.Text, from, to, logType);
        await LoadAsync(reset: true);
    }

    private async Task LoadAsync(bool reset)
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        _apply.Enabled = false;
        _more.Enabled = false;
        _status.Text = Strings.UsLogLoading;
        try
        {
            var page = await _service.GetLogAsync(_filter, reset ? 0 : _entries.Count, UsbCopyService.LogPageSize, _lifetime.Token);
            if (IsDisposed)
            {
                return;
            }

            if (reset)
            {
                _entries.Clear();
            }

            _entries.AddRange(page.Entries);
            _total = page.Count;
            var rows = _entries.OrderByDescending(e => e.Time).Select(e => new GridRow(
                e.Key,
                [Formatters.Date(e.Time.LocalDateTime), Strings.UsLogType(e.LogType), Strings.UsTaskCell(e), Strings.UsEvent(e), Strings.UsMessageCell(e)],
                e)).ToList();
            ListSync.Apply(_list, rows, reorder: true);
            if (reset)
            {
                ListSync.Focus(_list);
                _list.Select();
            }

            _status.Text = _entries.Count == 0 ? Strings.UsNoLog : Strings.UsLogShown(_entries.Count, _total) + " " + Strings.UsLogLoaded(page.Entries.Count);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            _status.Text = Strings.CtLoadFailed(Strings.UsError(ex));
            DialogUi.ShowError(this, Text, _status.Text);
        }
        catch (Exception)
        {
            return;
        }
        finally
        {
            if (!IsDisposed)
            {
                _loading = false;
                _apply.Enabled = true;
                _more.Enabled = _entries.Count < _total;
            }
        }
    }
}
