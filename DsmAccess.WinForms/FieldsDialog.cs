namespace DsmAccess.WinForms;

internal abstract record DialogField(string Key, string Label, string AccessibleName, string? Description = null);

internal sealed record TextField(string Key, string Label, string AccessibleName, string Initial = "", bool Password = false, string? Description = null)
    : DialogField(Key, Label, AccessibleName, Description)
{
    // The initial text of a password field is the kept draft password: it is never printed.
    protected override bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Key = ").Append(Key).Append(", Password = ").Append(Password)
            .Append(", Initial = ").Append(Password ? (Initial.Length == 0 ? "(empty)" : DsmAccess.Core.Networking.SecretRedaction.Mask) : Initial);
        return true;
    }
}

internal sealed record CheckField(string Key, string Label, string AccessibleName, bool Initial = false, string? Description = null)
    : DialogField(Key, Label, AccessibleName, Description);

internal sealed record NumberField(string Key, string Label, string AccessibleName, int Minimum, int Maximum, int Initial, string? Description = null)
    : DialogField(Key, Label, AccessibleName, Description);

/// <summary>
/// A drop-down list; its value is the selected index. A list without options (no volume found, nothing to pick) shows one entry that says so,
/// has the value -1 and blocks saving with a message on the field, unless <paramref name="AllowEmpty"/> says that "nothing to choose" is fine.
/// </summary>
internal sealed record ChoiceField(string Key, string Label, string AccessibleName, string[] Options, int Initial = 0, string? Description = null, bool AllowEmpty = false)
    : DialogField(Key, Label, AccessibleName, Description);

/// <summary>A list of check boxes (group memberships, groups of a new user). The value is the list of checked item names.</summary>
internal sealed record CheckListField(string Key, string Label, string AccessibleName, IReadOnlyList<string> Items, IReadOnlySet<string> Checked, string? Description = null)
    : DialogField(Key, Label, AccessibleName, Description);

/// <summary>Read-only multi-line text (rules, warnings) that a screen reader can walk with the arrow keys.</summary>
internal sealed record NoteField(string Key, string Label, string AccessibleName, string Text) : DialogField(Key, Label, AccessibleName);

/// <summary>A button of the bottom row. With a <paramref name="Key"/> the dialog can change its text/accessible name later (a toggle such as "Show password" / "Hide password").</summary>
internal sealed record ExtraButton(string Text, string AccessibleName, Action<FieldsDialog> Click, string? Description = null, string? Key = null);

/// <summary>
/// Generic modal form built from field descriptions. Every input has a preceding mnemonic label with a contiguous tab index.
/// <c>acceptIsDefault: false</c> leaves AcceptButton unset so that Enter can never confirm a destructive action.
/// <list type="bullet">
/// <item>Validation: <c>validate</c> returns a <see cref="FieldCheck"/> naming the field of every problem. The values stay, the problems
/// are listed in a focusable error summary at the top of the form and in one message, and after the message is dismissed the focus goes to the
/// first faulty field. The field's accessible description carries its problem until it is edited.</item>
/// <item>Saving: with <c>commit</c> the request is made while the form stays open, so a failure never costs the typed values; the form
/// closes only on <see cref="SaveState.Saved"/>. Cancel or Esc while the request runs stops waiting for the answer and says that the change may
/// still have reached the NAS.</item>
/// <item>Leaving: Cancel, Esc and the close button ask before throwing away edits (<c>confirmDiscard</c>).</item>
/// <item>Size: the window is as large as its fields need and never larger than the working area of its monitor; a long form scrolls and
/// its buttons stay docked at the bottom.</item>
/// </list>
/// </summary>
internal sealed class FieldsDialog : Form
{
    private const int FieldWidthDesign = 420;

    private readonly Dictionary<string, Control> _controls = [];
    private readonly Dictionary<string, int> _order = [];
    private readonly HashSet<string> _requiredEmpty = [];
    private readonly HashSet<string> _optionalEmpty = [];
    private readonly Dictionary<Control, string?> _marked = [];
    private readonly Dictionary<string, Button> _extraByKey = [];
    private readonly Func<IReadOnlyDictionary<string, object>, FieldCheck?>? _validate;
    private readonly Func<IReadOnlyDictionary<string, object>, CancellationToken, Task<SaveOutcome>>? _commit;
    private readonly Panel _content;
    private readonly TableLayoutPanel _layout;
    private readonly Label _summaryLabel;
    private readonly TextBox _summary;
    private readonly FlowLayoutPanel _row;
    private readonly Button _ok;
    private readonly Button _cancel;
    private readonly DirtyGuard _guard;
    private readonly Size _chrome;
    private readonly int _fieldWidth;
    private readonly List<Control> _frozen = [];
    private CancellationTokenSource? _saveCts;
    private bool _busy;
    private bool _outcomeUnknown;
    private bool _externalEdit;
    private bool _abortRequested;

    public FieldsDialog(
        string title,
        IReadOnlyList<DialogField> fields,
        string okText,
        string okAccessibleName,
        Func<IReadOnlyDictionary<string, object>, FieldCheck?>? validate = null,
        bool acceptIsDefault = true,
        IReadOnlyList<ExtraButton>? extraButtons = null,
        Func<IReadOnlyDictionary<string, object>, CancellationToken, Task<SaveOutcome>>? commit = null,
        bool confirmDiscard = true,
        bool unsavedAtStart = false)
    {
        _validate = validate;
        _commit = commit;
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(LogicalToDeviceUnits(200), LogicalToDeviceUnits(100));
        _chrome = DialogSizing.Chrome(this);
        var area = DialogSizing.WorkingAreaFor(Form.ActiveForm);

        // The fields are as wide as the design asks, but not wider than the screen leaves room for.
        var padding = LogicalToDeviceUnits(8);
        var widest = DialogSizing.MaximumClient(area, _chrome).Width - 2 * padding - SystemInformation.VerticalScrollBarWidth;
        _fieldWidth = Math.Max(LogicalToDeviceUnits(140), Math.Min(LogicalToDeviceUnits(FieldWidthDesign), widest));

        _layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(padding) };
        var index = 0;
        void Add(Control control, string? key = null)
        {
            control.TabIndex = index++;
            _layout.Controls.Add(control);
            if (key is not null)
            {
                _order[key] = index;
            }
        }

        // The error summary: a labelled, focusable, read-only box that stays until the next check (hidden while empty).
        _summaryLabel = new Label { Text = Strings.FormSummaryLabel, UseMnemonic = true, AutoSize = true, TabStop = false, Visible = false, Margin = new Padding(3, 8, 3, 2) };
        _summary = DialogUi.ReadOnlyText(Strings.FormSummaryName, true, LogicalToDeviceUnits(60));
        _summary.Dock = DockStyle.None;
        _summary.Width = _fieldWidth;
        _summary.Visible = false;
        Add(_summaryLabel);
        Add(_summary);

        foreach (var field in fields)
        {
            switch (field)
            {
                case TextField t:
                    Add(Caption(t.Label));
                    var text = new TextBox { Text = t.Initial, Width = _fieldWidth, AccessibleName = t.AccessibleName, AccessibleDescription = t.Description, TabStop = true, UseSystemPasswordChar = t.Password };
                    text.TextChanged += (_, _) => ClearProblemMarks();
                    _controls[t.Key] = text;
                    Add(text, t.Key);
                    break;
                case CheckField c:
                    var check = new CheckBox { Text = c.Label, Checked = c.Initial, AutoSize = true, UseMnemonic = true, AccessibleName = c.AccessibleName, AccessibleDescription = c.Description, TabStop = true, Margin = new Padding(3, 8, 3, 2) };
                    _controls[c.Key] = check;
                    Add(check, c.Key);
                    break;
                case NumberField n:
                    Add(Caption(n.Label));
                    var number = new NumericUpDown { Minimum = n.Minimum, Maximum = n.Maximum, Value = Math.Clamp(n.Initial, n.Minimum, n.Maximum), Width = Math.Min(_fieldWidth, LogicalToDeviceUnits(160)), AccessibleName = n.AccessibleName, AccessibleDescription = n.Description, TabStop = true };
                    _controls[n.Key] = number;
                    Add(number, n.Key);
                    break;
                case ChoiceField ch:
                    Add(Caption(ch.Label));
                    var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = _fieldWidth, AccessibleName = ch.AccessibleName, AccessibleDescription = ch.Description, TabStop = true };
                    if (ch.Options.Length == 0)
                    {
                        // Nothing to choose: one entry says so (the box stays focusable and readable), the value is -1 and, unless allowed, saving is refused.
                        combo.Items.Add(Strings.FieldNoChoicesItem);
                        combo.SelectedIndex = 0;
                        (ch.AllowEmpty ? _optionalEmpty : _requiredEmpty).Add(ch.Key);
                    }
                    else
                    {
                        combo.Items.AddRange(ch.Options);
                        combo.SelectedIndex = Math.Clamp(ch.Initial, 0, ch.Options.Length - 1);
                    }

                    _controls[ch.Key] = combo;
                    Add(combo, ch.Key);
                    break;
                case CheckListField cl:
                    Add(Caption(cl.Label));
                    var checkedList = new CheckedListBox { Width = _fieldWidth, Height = LogicalToDeviceUnits(130), CheckOnClick = true, IntegralHeight = false, AccessibleName = cl.AccessibleName, AccessibleDescription = cl.Description, TabStop = true };
                    foreach (var item in cl.Items)
                    {
                        checkedList.Items.Add(item, cl.Checked.Contains(item));
                    }

                    _controls[cl.Key] = checkedList;
                    Add(checkedList, cl.Key);
                    break;
                case NoteField note:
                    Add(Caption(note.Label));
                    var box = DialogUi.ReadOnlyText(note.AccessibleName, true, LogicalToDeviceUnits(90));
                    box.Dock = DockStyle.None;
                    box.Width = _fieldWidth;
                    box.Text = note.Text;
                    // A note is as tall as its text needs (3 to 12 lines); a longer one scrolls inside the box.
                    box.Height = DialogSizing.TextBoxHeight(box, note.Text, _fieldWidth, 3, 12);
                    _controls[note.Key] = box;
                    Add(box, note.Key);
                    break;
            }
        }

        _ok = new Button { Text = okText, AccessibleName = okAccessibleName, AutoSize = true, UseMnemonic = true, TabStop = true };
        _ok.Click += async (_, _) => await AcceptAsync();
        _cancel = new Button { Text = Strings.PromptCancel, AccessibleName = Strings.PromptCancelName, AutoSize = true, UseMnemonic = true, TabStop = true };
        _cancel.Click += (_, _) => RequestCancel();
        var buttons = new List<Button>();
        if (extraButtons is not null)
        {
            foreach (var extra in extraButtons)
            {
                var button = new Button { Text = extra.Text, AccessibleName = extra.AccessibleName, AccessibleDescription = extra.Description, AutoSize = true, UseMnemonic = true, TabStop = true };
                button.Click += (_, _) => extra.Click(this);
                if (extra.Key is not null)
                {
                    _extraByKey[extra.Key] = button;
                }

                buttons.Add(button);
            }
        }

        buttons.Add(_ok);
        buttons.Add(_cancel);
        _row = DialogUi.ButtonRow([.. buttons]);
        _row.Dock = DockStyle.Bottom;
        _row.Padding = new Padding(padding);

        _content = new Panel { Dock = DockStyle.Fill, AutoScroll = true, TabStop = false };
        _content.Controls.Add(_layout);
        _content.TabIndex = 0;
        _row.TabIndex = 1;
        Controls.Add(_content);
        Controls.Add(_row);

        FitToContent(area);
        AcceptButton = acceptIsDefault ? _ok : null;
        CancelButton = _cancel;
        ActiveControl = _layout.Controls.OfType<Control>().FirstOrDefault(c => c is TextBox { ReadOnly: false } or ComboBox or NumericUpDown or CheckBox or CheckedListBox) ?? _ok;

        _guard = DirtyGuard.Attach(this, () => _externalEdit ? "edited elsewhere" : string.Empty, () => _outcomeUnknown ? Strings.DiscardQuestionUnknown : Strings.DiscardQuestion);
        _guard.Suppressed = !confirmDiscard;
        _externalEdit = unsavedAtStart;
    }

    /// <summary>How the form asks its two questions (a validation message, "discard your edits?"). Tests replace it; the default shows message boxes.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal IFormPrompts Prompts
    {
        get => _guard.Prompts;
        set => _guard.Prompts = value;
    }

    /// <summary>True while a commit is waiting for the NAS.</summary>
    internal bool IsSaving => _busy;

    /// <summary>The error summary box (tests and screen readers read it; it is visible only while it has text).</summary>
    internal TextBox Summary => _summary;

    /// <summary>The OK button (its text is the caller's).</summary>
    internal Button OkButton => _ok;

    /// <summary>The Cancel button.</summary>
    internal Button CancelButtonControl => _cancel;

    /// <summary>The panel that scrolls; the buttons are outside it.</summary>
    internal Panel ContentPanel => _content;

    /// <summary>The row of buttons, docked at the bottom, outside every scrolling area.</summary>
    internal FlowLayoutPanel ButtonRowPanel => _row;

    /// <summary>True when an input differs from what it held when the window opened, or <see cref="NoteExternalEdit"/> was called.</summary>
    internal bool IsDirty => _guard.IsDirty;

    private Label Caption(string text) => new() { Text = text, UseMnemonic = true, AutoSize = true, TabStop = false, Margin = new Padding(3, 8, 3, 2) };

    public IReadOnlyDictionary<string, object> Values
    {
        get
        {
            var result = new Dictionary<string, object>();
            foreach (var (key, control) in _controls)
            {
                result[key] = control switch
                {
                    CheckBox c => c.Checked,
                    NumericUpDown n => (int)n.Value,
                    ComboBox b => _requiredEmpty.Contains(key) || _optionalEmpty.Contains(key) ? -1 : b.SelectedIndex,
                    CheckedListBox l => l.CheckedItems.Cast<string>().ToList(),
                    TextBox t => t.Text,
                    _ => string.Empty,
                };
            }

            return result;
        }
    }

    public string GetText(string key) => (string)Values[key];

    /// <summary>Sets a text field (used by helper buttons such as "generate a password").</summary>
    public void SetText(string key, string value)
    {
        if (_controls[key] is TextBox box)
        {
            box.Text = value;
        }
    }

    /// <summary>
    /// Shows (true) or masks (false) a password field. A field made with <c>Password: true</c> starts masked, and only an explicit call
    /// (the user's "Show password") unmasks it: setting its text never does.
    /// </summary>
    public void SetPasswordVisible(string key, bool visible)
    {
        if (_controls[key] is TextBox box)
        {
            box.UseSystemPasswordChar = !visible;
        }
    }

    /// <summary>True while the text of the field is masked (the control is a password field for assistive technology).</summary>
    public bool IsPasswordMasked(string key) => _controls[key] is TextBox { UseSystemPasswordChar: true };

    /// <summary>The control of a field (helpers and tests; values are read through <see cref="Values"/>).</summary>
    internal Control ControlFor(string key) => _controls[key];

    /// <summary>The bottom-row button made from an <see cref="ExtraButton"/> with this key.</summary>
    internal Button ExtraButtonFor(string key) => _extraByKey[key];

    /// <summary>Changes the text, accessible name and description of a keyed bottom-row button (a toggle that shows its state).</summary>
    public void SetExtraButton(string key, string text, string accessibleName, string? description)
    {
        var button = _extraByKey[key];
        button.Text = text;
        button.AccessibleName = accessibleName;
        button.AccessibleDescription = description;
    }

    /// <summary>An extra button (for example "Advanced...") changed something the form's own inputs do not show: closing the form must ask first.</summary>
    public void NoteExternalEdit() => _externalEdit = true;

    /// <summary>Moves the focus to the control of <paramref name="key"/> (or the first input when the key is unknown) and scrolls it into view.</summary>
    internal void FocusField(string? key)
    {
        var control = key is not null && _controls.TryGetValue(key, out var found)
            ? found
            : _layout.Controls.OfType<Control>().FirstOrDefault(c => c is TextBox { ReadOnly: false } or ComboBox or NumericUpDown or CheckBox or CheckedListBox) ?? _ok;
        _content.ScrollControlIntoView(control);
        ActiveControl = control;
        if (control is TextBox { ReadOnly: false } box)
        {
            // The caret goes to the end; selecting the whole text would have a screen reader read all of it (and a password is never read).
            box.Select(box.TextLength, 0);
        }
    }

    // ------------------------------------------------------------------ checking

    /// <summary>The problems of the present values, in screen order: empty choices first found by the dialog itself, then the caller's check.</summary>
    internal IReadOnlyList<FieldProblem> Problems()
    {
        var found = new List<FieldProblem>();
        foreach (var key in _requiredEmpty)
        {
            found.Add(new FieldProblem(key, Strings.FieldNoChoices(NameOf(key))));
        }

        if (_validate?.Invoke(Values) is { IsValid: false } check)
        {
            found.AddRange(check.Problems);
        }

        return [.. found.OrderBy(p => _order.GetValueOrDefault(p.Key, int.MaxValue))];
    }

    /// <summary>The accessible name of a field (what the summary calls it).</summary>
    internal string NameOf(string key) => _controls.TryGetValue(key, out var control) && !string.IsNullOrWhiteSpace(control.AccessibleName) ? control.AccessibleName! : key;

    /// <summary>
    /// Checks the form. When something is wrong: every value stays, the problems are written in the summary, marked in the descriptions of the
    /// fields, shown in one message, and only after that message is dismissed does the focus move to the first faulty field.
    /// </summary>
    internal bool Check()
    {
        ClearProblemMarks();
        var problems = Problems();
        if (problems.Count == 0)
        {
            SetSummary(string.Empty);
            return true;
        }

        var text = SummaryText(problems);
        MarkProblems(problems);
        SetSummary(text);
        Prompts.Warn(this, Text, text, error: false);
        FocusField(problems[0].Key);
        return false;
    }

    private string SummaryText(IReadOnlyList<FieldProblem> problems) => FieldProblems.Text(problems, NameOf);

    private void MarkProblems(IReadOnlyList<FieldProblem> problems)
    {
        foreach (var problem in problems)
        {
            foreach (var key in problem.Related.Prepend(problem.Key))
            {
                if (_controls.TryGetValue(key, out var control) && !_marked.ContainsKey(control))
                {
                    _marked[control] = control.AccessibleDescription;
                    control.AccessibleDescription = Strings.FieldErrorDescription(problem.Message) + (string.IsNullOrEmpty(control.AccessibleDescription) ? string.Empty : " " + control.AccessibleDescription);
                }
            }
        }
    }

    private void ClearProblemMarks()
    {
        if (_marked.Count == 0)
        {
            return;
        }

        foreach (var (control, description) in _marked)
        {
            control.AccessibleDescription = description;
        }

        _marked.Clear();
    }

    private void SetSummary(string text)
    {
        var visible = text.Length > 0;
        var changed = _summary.Visible != visible || _summary.Text != text;
        _summary.Text = text;
        _summaryLabel.Visible = visible;
        _summary.Visible = visible;
        if (visible)
        {
            _summary.Height = DialogSizing.TextBoxHeight(_summary, text, _summary.Width, 2, 7);
        }

        if (changed && IsHandleCreated)
        {
            var area = DialogSizing.WorkingAreaFor(Owner);
            FitToContent(area);
            if (Visible)
            {
                Location = DialogSizing.Place(Size, area, Bounds);
            }
        }
    }

    // ------------------------------------------------------------------ accepting and saving

    /// <summary>OK: checks the form, then closes with OK or, with a commit, makes the request while the form stays open. True when the form is done.</summary>
    internal async Task<bool> AcceptAsync()
    {
        if (_busy)
        {
            return false;
        }

        if (!Check())
        {
            return false;
        }

        if (_commit is null)
        {
            DialogResult = DialogResult.OK;
            return true;
        }

        return await CommitAsync();
    }

    private async Task<bool> CommitAsync()
    {
        var values = Values;
        _saveCts = new CancellationTokenSource();
        _abortRequested = false;
        SetBusy(true);
        SaveOutcome outcome;
        try
        {
            outcome = await _commit!(values, _saveCts.Token);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            outcome = SaveOutcome.FromFailure(ex, FileStationForm.ErrorText);
        }
        finally
        {
            _saveCts.Dispose();
            _saveCts = null;
        }

        if (IsDisposed)
        {
            return false;
        }

        SetBusy(false);
        if (outcome.State == SaveState.Saved)
        {
            _outcomeUnknown = false;
            DialogResult = DialogResult.OK;
            return true;
        }

        _outcomeUnknown = outcome.State == SaveState.OutcomeUnknown;
        if (SessionUi.Ended)
        {
            // The NAS session ended: the single coordinator closes every window and explains it once.
            return false;
        }

        SetSummary(outcome.Message);
        if (outcome.Message.Length > 0)
        {
            Prompts.Warn(this, Text, outcome.Message, error: outcome.State == SaveState.NotApplied);
        }

        FocusField(outcome.FocusKey);
        return false;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        if (busy)
        {
            _frozen.Clear();
            foreach (var control in _controls.Values.Concat(_row.Controls.Cast<Control>()).Where(c => c != _cancel && c.Enabled))
            {
                _frozen.Add(control);
                control.Enabled = false;
            }

            SetSummary(Strings.FormSaving);
            ActiveControl = _summary;
            return;
        }

        foreach (var control in _frozen)
        {
            control.Enabled = true;
        }

        _frozen.Clear();
    }

    /// <summary>Cancel, or Esc: closes the form, or, while a request runs, stops waiting for its answer (the form stays and reports the outcome).</summary>
    internal void RequestCancel()
    {
        if (_busy)
        {
            // Stop waiting. The request may have reached the NAS; the outcome message says so when the wait ends.
            _abortRequested = true;
            _saveCts?.Cancel();
            return;
        }

        DialogResult = DialogResult.Cancel;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_busy && !SessionUi.Ended)
        {
            // The user closed the window while a request is in flight: stop waiting and keep the window to report the outcome.
            _abortRequested = true;
            _saveCts?.Cancel();
            e.Cancel = true;
            DialogResult = DialogResult.None;
            return;
        }

        if (_busy)
        {
            _saveCts?.Cancel();
        }

        base.OnFormClosing(e);
    }

    // ------------------------------------------------------------------ size

    /// <summary>
    /// Sizes the window to what its fields need (plus the buttons), limited to <paramref name="area"/>; what does not fit scrolls in the content
    /// panel, and the button row keeps its own space at the bottom.
    /// </summary>
    internal void FitToContent(Rectangle area)
    {
        var maximum = DialogSizing.MaximumClient(area, _chrome);
        var layoutSize = _layout.GetPreferredSize(Size.Empty);
        var scrollBar = SystemInformation.VerticalScrollBarWidth;
        var wanted = Math.Max(layoutSize.Width + scrollBar, _row.GetPreferredSize(Size.Empty).Width + _row.Padding.Horizontal);
        var width = Math.Min(maximum.Width, wanted);
        var rowHeight = _row.GetPreferredSize(new Size(width, 0)).Height;
        var height = Math.Min(maximum.Height, layoutSize.Height + rowHeight + LogicalToDeviceUnits(8));
        ClientSize = new Size(width, Math.Max(height, rowHeight + LogicalToDeviceUnits(40)));
    }

    protected override void OnLoad(EventArgs e)
    {
        var area = DialogSizing.WorkingAreaFor(Owner);
        FitToContent(area);
        base.OnLoad(e);
        Location = DialogSizing.Place(Size, area, Owner?.Bounds);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _saveCts?.Cancel();
        }

        base.Dispose(disposing);
    }

    /// <summary>True when Cancel, Esc or the close button asked to stop waiting for a request that was running (tests).</summary>
    internal bool AbortRequested => _abortRequested;
}
