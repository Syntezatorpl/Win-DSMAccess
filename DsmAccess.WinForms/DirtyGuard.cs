using System.Security.Cryptography;
using System.Text;

namespace DsmAccess.WinForms;

/// <summary>
/// The two questions a form asks the user besides its own controls, behind an interface so that tests answer them without a message box
/// (nothing is shown on the desktop in a test).
/// </summary>
internal interface IFormPrompts
{
    /// <summary>A message the user must acknowledge (a validation problem, a failed save). It stays on screen until dismissed.</summary>
    void Warn(IWin32Window owner, string title, string message, bool error);

    /// <summary>"Discard what you typed?" True only for an explicit "discard"; Enter, Esc and the default button keep the form open.</summary>
    bool ConfirmDiscard(IWin32Window owner, string title, string message);
}

/// <summary>Message boxes: a warning or error with OK, and a Yes/No question whose default button is "No" (keep editing).</summary>
internal sealed class MessageBoxPrompts : IFormPrompts
{
    public static MessageBoxPrompts Instance { get; } = new();

    public void Warn(IWin32Window owner, string title, string message, bool error) =>
        MessageBox.Show(owner, message, title, MessageBoxButtons.OK, error ? MessageBoxIcon.Error : MessageBoxIcon.Warning);

    public bool ConfirmDiscard(IWin32Window owner, string title, string message) =>
        ConfirmDialog.YesNo(owner, title, message);
}

/// <summary>
/// Asks before a form with unsaved edits is closed without saving: Cancel, Esc, the close button and
/// Alt+F4 mean the same thing everywhere — nothing was saved — so a changed form says so and offers to go back. Dirty means "some input differs
/// from what it held when the guard was attached or last rebased". A window that has no edits closes at once; a window closed by the program
/// (the NAS session ended, the application exits) is never held up.
/// </summary>
internal sealed class DirtyGuard
{
    private readonly Form _form;
    private readonly Func<string>? _extraState;
    private string _baseline;

    private DirtyGuard(Form form, Func<string>? extraState, Func<string> message)
    {
        _form = form;
        _extraState = extraState;
        Message = message;
        _baseline = Signature();
    }

    /// <summary>The question shown when the form is closed with edits; a form that saved nothing says so, one that may have saved says it cannot tell.</summary>
    public Func<string> Message { get; set; }

    /// <summary>Answers the question; null is a message box. Tests set a recorder.</summary>
    public IFormPrompts Prompts { get; set; } = MessageBoxPrompts.Instance;

    /// <summary>True once the user chose to discard (the form then closes without asking again).</summary>
    public bool Discarded { get; private set; }

    /// <summary>When true the form is not asked about (a successful save that closes with a result other than OK, a program-initiated close).</summary>
    public bool Suppressed { get; set; }

    /// <summary>Attaches a guard to a modal form; the baseline is the state of its inputs now. <paramref name="extraState"/> adds state that is not in a control.</summary>
    public static DirtyGuard Attach(Form form, Func<string>? extraState = null, Func<string>? message = null)
    {
        var guard = new DirtyGuard(form, extraState, message ?? (() => Strings.DiscardQuestion));
        form.FormClosing += guard.OnClosing;
        return guard;
    }

    /// <summary>Makes the present state the new baseline (after data the form loads for itself was filled in).</summary>
    public void Rebase() => _baseline = Signature();

    public bool IsDirty => !string.Equals(_baseline, Signature(), StringComparison.Ordinal);

    private void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (e.Cancel || Suppressed || Discarded || SessionUi.Ended || _form.DialogResult == DialogResult.OK
            || e.CloseReason is CloseReason.ApplicationExitCall or CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing or CloseReason.FormOwnerClosing
            || !IsDirty)
        {
            return;
        }

        if (Prompts.ConfirmDiscard(_form, _form.Text, Message()))
        {
            Discarded = true;
            return;
        }

        e.Cancel = true;
        _form.DialogResult = DialogResult.None;
    }

    /// <summary>A digest of the editable inputs below the form (never the values themselves, so a password is not copied around).</summary>
    private string Signature()
    {
        var text = new StringBuilder();
        Walk(_form, text);
        if (_extraState is not null)
        {
            text.Append('|').Append(_extraState());
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    internal static void Walk(Control root, StringBuilder text)
    {
        foreach (Control control in root.Controls)
        {
            switch (control)
            {
                case TextBox { ReadOnly: false } box:
                    text.Append("t:").Append(box.Text);
                    break;
                case CheckBox box:
                    text.Append("c:").Append(box.Checked);
                    break;
                case RadioButton box:
                    text.Append("r:").Append(box.Checked);
                    break;
                case ComboBox box:
                    text.Append("b:").Append(box.SelectedIndex);
                    break;
                case NumericUpDown box:
                    text.Append("n:").Append(box.Value);
                    break;
                case DateTimePicker box:
                    text.Append("d:").Append(box.Checked ? box.Value.Ticks : 0).Append(box.Enabled);
                    break;
                case CheckedListBox box:
                    text.Append("l:").Append(string.Join(',', box.CheckedIndices.Cast<int>()));
                    break;
            }

            text.Append('\u001f');
            Walk(control, text);
        }
    }
}
