using DsmAccess.Core.Administration;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>Turns DSM errors into sentence fragments that complete "The operation failed: …".</summary>
internal static class AdminText
{
    public static string Reason(Exception ex) => ex is DsmException { Code: { } code } dsm
        ? code switch
        {
            AdministrationService.WeakPasswordCode or 407 => Strings.AdminReasonWeakPassword,
            400 => Strings.AdminReasonInvalidName,
            402 => Strings.AdminReasonPermission,
            AdministrationService.UserNameTakenCode => Strings.AdminReasonUserTaken,
            AdministrationService.GroupNameTakenCode => Strings.AdminReasonGroupTaken,
            AdministrationService.ShareNameTakenCode => Strings.AdminReasonShareTaken,
            AdministrationService.ShareLimitCode => Strings.AdminReasonShareLimit,
            AdministrationService.WrongKeyCode => Strings.AdminReasonWrongKey,
            _ => FileStationForm.ErrorText(dsm),
        }
        : FileStationForm.ErrorText(ex);
}

/// <summary>
/// Base of one Administration section: a details list, a status box and a button row inside the shared form. Panels stay alive while the
/// form is open so that a running operation (DSM update) survives switching sections.
/// </summary>
internal abstract class AdminPanel : UserControl, IAccessKeyScope
{
    private readonly CancellationTokenSource _lifetime = new();

    protected AdminPanel(AppSession session)
    {
        Session = session;
        Service = new AdministrationService(session.Transport);
        Dock = DockStyle.Fill;
        StatusBox = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);
    }

    protected AppSession Session { get; }

    protected AdministrationService Service { get; }

    protected TextBox StatusBox { get; }

    protected CancellationToken Token => _lifetime.Token;

    public abstract string Title { get; }

    /// <summary>Reloads the data of the section (explicit refresh).</summary>
    public abstract Task LoadAsync();

    /// <summary>Moves keyboard focus to the main control of the section.</summary>
    public abstract void FocusMain();

    /// <summary>True while an operation must not be abandoned silently (the form warns before closing).</summary>
    public virtual bool IsBusyWithLongOperation => false;

    protected void SetStatus(string text) => DialogUi.ReplaceText(StatusBox, text); // keeps the caret's line while the user reads it

    /// <summary>
    /// The outcome of a change the user asked for in this section, a success as well as a failure: shown in the status
    /// box, announced without moving the focus and kept in the session's history. Call it after any focus move of the same step, so that the
    /// screen reader speaks the new focus first and the outcome after it.
    /// </summary>
    protected void ReportResult(string text)
    {
        SetStatus(text);
        DialogUi.Announce(StatusBox, text, NoticeKind.Result);
        SessionWindows.NoticesOf(FindForm())?.Record(NoticeKind.Result, text, Title);
    }

    /// <summary>Stacks the controls top to bottom with contiguous tab indexes; <paramref name="fill"/> takes the remaining height.</summary>
    protected void Arrange(Control? fill, params Control[] ordered)
    {
        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = ordered.Length, Dock = DockStyle.Fill, Padding = new Padding(4) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < ordered.Length; i++)
        {
            layout.RowStyles.Add(ordered[i] == fill ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            ordered[i].TabIndex = i;
            layout.Controls.Add(ordered[i], 0, i);
        }

        Controls.Add(layout);
    }

    protected static ListView Table(string accessibleName, string? description, bool multiSelect, params (string Title, int Width)[] columns) =>
        DialogUi.Table(accessibleName, description, multiSelect, columns);

    /// <summary>
    /// Runs a user-requested operation: failures are modal (they stay until dismissed), cancellation is silent, and a closed form is ignored.
    /// Returns true on success.
    /// </summary>
    protected async Task<bool> RunAsync(Func<Task> operation, Func<Exception, string>? failure = null)
    {
        try
        {
            await operation();
            return true;
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            var message = failure?.Invoke(ex) ?? Strings.OperationFailed(AdminText.Reason(ex));
            SetStatus(message);
            SessionWindows.NoticesOf(FindForm())?.Record(NoticeKind.Failure, message, Title); // kept in the session's history
            DialogUi.ShowError(FindForm(), Title, message);
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Loads data for the panel: failures are shown inline in the status box (a refresh is not an explicit operation).</summary>
    protected async Task<T?> TryLoadAsync<T>(Func<CancellationToken, Task<T>> load)
        where T : class
    {
        try
        {
            return await load(Token);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            SetStatus(Strings.AdminLoadFailed(AdminText.Reason(ex)));
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>A question before a change on the NAS; with the default No it is destructive and names the NAS, account and route.</summary>
    protected bool Confirm(string message, string title, bool defaultNo = true) => defaultNo
        ? DialogUi.ConfirmDestructive(FindForm(), message, title)
        : ConfirmDialog.YesNo(FindForm(), title, message, defaultNo: false);

    /// <summary>Type-the-name confirmation. AcceptButton is left unset so Enter can never confirm a destructive action.</summary>
    protected bool ConfirmByTyping(string title, string warning, string name)
    {
        using var dialog = new FieldsDialog(
            title,
            [
                new NoteField("warning", Strings.AdminDeleteWarningLabel, Strings.AdminDeleteWarningName, SessionWindows.WithTarget(FindForm(), warning)),
                new TextField("typed", Strings.AdminDeleteRetypeLabel, Strings.AdminDeleteRetypeName, string.Empty, false, name),
            ],
            Strings.AdminDelete,
            Strings.AdminDeleteName,
            values => FieldCheck.When(((string)values["typed"]).Trim() == name ? null : Strings.AdminDeleteMismatch, "typed"),
            acceptIsDefault: false,
            confirmDiscard: false);
        return dialog.ShowDialog(FindForm()) == DialogResult.OK;
    }

    /// <summary>
    /// The commit of a form that stays open while the request runs: a failure leaves the typed values in the window and says whether the
    /// change certainly did not happen or may have; the message is the panel's usual "The operation failed: …" unless <paramref name="failure"/> gives another.
    /// </summary>
    protected Func<IReadOnlyDictionary<string, object>, CancellationToken, Task<SaveOutcome>> Commit(
        Func<IReadOnlyDictionary<string, object>, CancellationToken, Task> mutation, Func<Exception, string>? failure = null, Func<Exception, string?>? focus = null) =>
        SaveOutcome.Commit(Token, mutation, ex => failure?.Invoke(ex) ?? Strings.OperationFailed(AdminText.Reason(ex)), focus);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        }

        base.Dispose(disposing);
    }
}
