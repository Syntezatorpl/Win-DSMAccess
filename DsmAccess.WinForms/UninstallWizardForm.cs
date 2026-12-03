using DsmAccess.Core.Packages;

namespace DsmAccess.WinForms;

/// <summary>
/// Renders the dynamic uninstall questions returned by DSM as native controls: single-choice groups become a GroupBox of RadioButtons,
/// multi-choice groups become CheckBoxes, explanations become read-only multi-line TextBoxes. Nothing is sent from here; the caller
/// turns <see cref="Answers"/> (option key -> bool, read from the controls that are on screen) into an <see cref="UninstallApproval"/>.
/// Enter and Esc are both bound to Cancel (the safe button) because uninstalling is destructive.
/// Only an option that DSM marked as the single default is preselected. A single-choice group without one (none marked, several marked,
/// an unreadable marker) starts with nothing selected, stays unselected while the keyboard merely passes through it, and must be answered
/// before the uninstall button does anything (the first option is never chosen for the user; the text of an option is never consulted).
/// After the answers are complete a last confirmation lists exactly what will be sent, with Cancel as its default.
/// </summary>
internal sealed class UninstallWizardForm : Form
{
    private readonly PackageUninstallWizard _wizard;
    private readonly string _packageName;
    private readonly Dictionary<string, CheckBox> _checks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ChoiceRadio> _radios = new(StringComparer.Ordinal);
    private readonly List<ChoiceGroup> _groups = [];
    private readonly TextBox _status;
    private readonly Button _uninstall;
    private readonly Button _cancel;
    private Func<IWin32Window, string, string, IReadOnlyList<string>, bool> _confirm = AskConfirmation;

    public UninstallWizardForm(string packageName, PackageUninstallWizard wizard)
    {
        _wizard = wizard;
        _packageName = packageName;
        Text = Strings.PkgWizardTitle(packageName);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        DialogSizing.Initialize(this, new Size(620, 580));

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8), Width = 580 };
        var index = 0;
        void Add(Control control)
        {
            control.TabIndex = index++;
            layout.Controls.Add(control);
        }

        var intro = ReadOnlyBox(Strings.PkgWizardIntro, Strings.PkgWizardTitle(packageName), 72);
        Add(Caption(Strings.PkgWizardTitle(packageName) + ":"));
        Add(intro);

        for (var s = 0; s < wizard.Steps.Count; s++)
        {
            var step = wizard.Steps[s];
            var stepName = Strings.PkgWizardStepName(s + 1, wizard.Steps.Count, step.Title);
            if (wizard.Steps.Count > 1 || step.Title is not null)
            {
                Add(Caption(stepName));
            }

            foreach (var explanation in step.Explanations)
            {
                Add(Caption(Strings.PkgWizardExplanationLabel));
                Add(ReadOnlyBox(explanation, stepName + " – " + Strings.PkgWizardExplanationLabel.TrimEnd(':'), 56));
            }

            foreach (var field in step.Fields)
            {
                if (field.Kind == WizardFieldKind.SingleChoice)
                {
                    if (field.NeedsExplicitChoice)
                    {
                        Add(Caption(ExplicitChoiceNote(field)));
                    }

                    Add(BuildSingleChoice(field));
                }
                else
                {
                    // An only option named after its question (no text of its own) would repeat the question right above it.
                    var namedByPrompt = field.Options is [{ } only] && only.Label == field.Prompt;
                    if (field.Prompt is { } prompt && !namedByPrompt)
                    {
                        Add(Caption(prompt));
                    }

                    foreach (var option in field.Options)
                    {
                        var label = OptionText(option);
                        var check = new CheckBox
                        {
                            Text = label,
                            Checked = option.IsDefault,
                            AutoSize = true,
                            UseMnemonic = false,
                            AccessibleName = label,
                            AccessibleDescription = namedByPrompt ? null : field.Prompt,
                            TabStop = true,
                            MaximumSize = new Size(560, 0),
                        };
                        _checks[option.Key] = check;
                        Add(check);
                    }
                }
            }
        }

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, TabStop = false };
        scroll.Controls.Add(layout);

        _uninstall = new Button { Text = Strings.PkgWizardUninstall, AccessibleName = Strings.PkgWizardUninstallName, AutoSize = true, UseMnemonic = true, TabStop = true };
        _cancel = new Button { Text = Strings.PkgCancel, AccessibleName = Strings.PkgCancelName, AutoSize = true, UseMnemonic = true, TabStop = true, DialogResult = DialogResult.Cancel };
        _uninstall.Click += (_, _) => Submit();

        var statusLabel = new Label { Text = Strings.PkgWizardStatusLabel, UseMnemonic = true, AutoSize = true, TabStop = false };
        _status = DialogUi.ReadOnlyText(Strings.PkgWizardStatusName, true, 48);
        _status.Dock = DockStyle.Fill;
        _status.Height = 48;
        _status.WordWrap = true;
        var row = DialogUi.ButtonRow(_uninstall, _cancel);
        row.Dock = DockStyle.Fill;

        var footer = new TableLayoutPanel { ColumnCount = 1, RowCount = 3, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Bottom, Padding = new Padding(8), TabStop = false };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        statusLabel.TabIndex = 0;
        _status.TabIndex = 1;
        row.TabIndex = 2;
        footer.Controls.Add(statusLabel, 0, 0);
        footer.Controls.Add(_status, 0, 1);
        footer.Controls.Add(row, 0, 2);

        scroll.TabIndex = 0;
        footer.TabIndex = 1;
        Controls.Add(scroll);
        Controls.Add(footer);
        AcceptButton = _cancel;
        CancelButton = _cancel;
        ActiveControl = intro;
        foreach (var radio in _radios.Values)
        {
            radio.CheckedChanged += (_, _) => UpdateStatus(announce: false);
        }

        UpdateStatus(announce: false);
    }

    /// <summary>
    /// Replaces the last question dialog (tests; the default shows a <see cref="ConfirmDialog"/> whose default button is Cancel).
    /// Arguments: owner, title, message, the lines that will be sent. Returns true when the user confirmed.
    /// </summary>
    internal void UseConfirmation(Func<IWin32Window, string, string, IReadOnlyList<string>, bool> confirm) => _confirm = confirm;

    /// <summary>
    /// Option key -> true/false for every option of every field, read from the controls as they are now (what is on screen is what is
    /// sent). A single-choice group nobody answered is all false here; <see cref="Submit"/> does not accept that state.
    /// </summary>
    internal Dictionary<string, bool> Answers
    {
        get
        {
            var answers = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var question in _wizard.Fields)
            {
                foreach (var option in question.Options)
                {
                    answers[option.Key] = question.Kind == WizardFieldKind.SingleChoice ? _radios[option.Key].Checked : _checks[option.Key].Checked;
                }
            }

            return answers;
        }
    }

    /// <summary>Single-choice groups with no chosen option, in display order.</summary>
    internal IReadOnlyList<string> UnansweredQuestions => _groups.Where(g => !g.HasSelection).Select(g => g.Title).ToList();

    /// <summary>The read-only status text (accessible name: "Stan" / "Status").</summary>
    internal string StatusText => _status.Text;

    /// <summary>One line per decision that will be sent: the chosen option of each single-choice group and the state of every check box.</summary>
    internal IReadOnlyList<string> SummaryLines()
    {
        var lines = new List<string>();
        foreach (var field in _wizard.Fields)
        {
            var title = field.Prompt ?? Strings.PkgWizardChoice;
            if (field.Kind == WizardFieldKind.SingleChoice)
            {
                var chosen = field.Options.FirstOrDefault(o => _radios[o.Key].Checked);
                lines.Add(Strings.PkgWizardSummaryChoice(title, chosen is null ? null : OptionText(chosen)));
            }
            else
            {
                lines.AddRange(field.Options.Select(o => Strings.PkgWizardSummaryCheck(o.Label == field.Prompt ? null : field.Prompt, OptionText(o), _checks[o.Key].Checked)));
            }
        }

        return lines;
    }

    /// <summary>
    /// The "Odinstaluj" button. An unanswered single-choice group is reported in the read-only status box and announced, and the focus goes
    /// to its first option (the values already chosen stay as they are); nothing is closed. Complete answers go through one more
    /// confirmation (Cancel is its default) that lists what will be sent; only its "Odinstaluj" ends the dialog with <see cref="DialogResult.OK"/>.
    /// </summary>
    internal bool Submit()
    {
        var open = _groups.Where(g => !g.HasSelection).ToList();
        if (open.Count > 0)
        {
            ShowStatus(Strings.PkgWizardStatusMissing(string.Join("; ", open.Select(g => g.Title))), announce: true);
            ActiveControl = open[0].Items[0].Radio;
            return false;
        }

        if (!_confirm(this, Strings.PkgWizardConfirmTitle(_packageName), Strings.PkgWizardConfirmMessage(_packageName), SummaryLines()))
        {
            ActiveControl = _uninstall;
            return false;
        }

        DialogResult = DialogResult.OK;
        return true;
    }

    private static bool AskConfirmation(IWin32Window owner, string title, string message, IReadOnlyList<string> lines) =>
        ConfirmDialog.Ask(owner, title, message, [Strings.PkgUninstallButton], destructive: true, listLabel: Strings.PkgWizardConfirmListLabel, listName: Strings.PkgWizardConfirmListName, listItems: lines) == 0;

    /// <summary>
    /// The text of an option. One that DSM sent without a readable text, and that nothing around it names, says so and shows DSM's key, instead of
    /// showing the bare key as if it were a sentence ("pkgwizard_remove_additional").
    /// </summary>
    internal static string OptionText(WizardOption option) => option.LabelIsKey ? Strings.PkgWizardUndescribedOption(option.Key) : option.Label;

    private static string ExplicitChoiceNote(WizardField field) =>
        field.DefaultState == WizardDefaultState.Missing ? Strings.PkgWizardNoDefaultNote : Strings.PkgWizardAmbiguousDefaultNote;

    private GroupBox BuildSingleChoice(WizardField field)
    {
        var title = field.Prompt ?? Strings.PkgWizardChoice;
        var note = field.NeedsExplicitChoice ? ExplicitChoiceNote(field) : null;
        var group = new GroupBox
        {
            Text = title.Replace("&", "&&", StringComparison.Ordinal),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            AccessibleName = Strings.PkgWizardChoiceGroupName(title),
            AccessibleDescription = note,
            TabStop = false,
            Width = 560,
        };
        var inner = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Dock = DockStyle.Top, TabStop = false };
        var choice = new ChoiceGroup(field, title);
        for (var i = 0; i < field.Options.Count; i++)
        {
            var option = field.Options[i];
            var radio = new ChoiceRadio(choice)
            {
                Text = OptionText(option),
                AutoSize = true,
                UseMnemonic = false,
                AccessibleName = OptionText(option),
                AccessibleDescription = note is null ? title : title + ". " + note,
                TabStop = true,
                TabIndex = i,
                MaximumSize = new Size(530, 0),
            };
            choice.Items.Add((option, radio));
            _radios[option.Key] = radio;
            inner.Controls.Add(radio);
        }

        // Preselect only what DSM named as the single default, and only after the buttons share their container (radio exclusivity).
        if (field.PreselectedOption is { } preselected)
        {
            _radios[preselected.Key].Checked = true;
        }

        _groups.Add(choice);
        group.Controls.Add(inner);
        return group;
    }

    private void UpdateStatus(bool announce)
    {
        var open = _groups.Count(g => !g.HasSelection);
        ShowStatus(open == 0 ? Strings.PkgWizardStatusReady : Strings.PkgWizardStatusPending(open), announce);
    }

    private void ShowStatus(string text, bool announce)
    {
        DialogUi.ReplaceText(_status, text);
        if (announce)
        {
            DialogUi.Announce(_status, text, NoticeKind.Warning); // only a refusal (open questions, nothing sent) is announced
        }
    }

    private static Label Caption(string text) => new() { Text = text, UseMnemonic = false, AutoSize = true, TabStop = false, Margin = new Padding(3, 10, 3, 2), MaximumSize = new Size(560, 0) };

    private static TextBox ReadOnlyBox(string text, string accessibleName, int height)
    {
        var box = DialogUi.ReadOnlyText(accessibleName, true, height);
        box.Dock = DockStyle.None;
        box.Width = 560;
        box.Height = height;
        box.WordWrap = true;
        box.Text = text;
        return box;
    }

    /// <summary>The options of one single-choice question.</summary>
    private sealed class ChoiceGroup(WizardField field, string title)
    {
        public WizardField Field { get; } = field;

        public string Title { get; } = title;

        public List<(WizardOption Option, ChoiceRadio Radio)> Items { get; } = [];

        public bool HasSelection => Items.Any(i => i.Radio.Checked);
    }

    /// <summary>
    /// A radio button that does not choose itself when the keyboard merely arrives. WinForms checks a radio button as soon as the keyboard
    /// enters it (<c>RadioButton.OnEnter</c>), which is how arrow keys move the choice; but it also means that tabbing through a group
    /// nobody has answered would choose the first option. While the group has no chosen option the arrival does not check; Space and mouse
    /// clicks do, and once the group is answered the native arrow-key behaviour (move and choose) applies unchanged.
    /// </summary>
    private sealed class ChoiceRadio(ChoiceGroup group) : RadioButton
    {
        protected override void OnEnter(EventArgs e)
        {
            if (group.HasSelection)
            {
                base.OnEnter(e);
                return;
            }

            var auto = AutoCheck;
            AutoCheck = false;
            try
            {
                base.OnEnter(e);
            }
            finally
            {
                AutoCheck = auto;
            }
        }
    }
}
