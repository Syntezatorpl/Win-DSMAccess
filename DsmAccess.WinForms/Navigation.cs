using System.Runtime.CompilerServices;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Who and what a window works on: the friendly NAS name (saved profile name, else the address or QuickConnect ID the user typed),
/// the account, the logical target the user chose (a direct address or <c>qc:ID</c>) and the route the program is actually connected through.
/// For QuickConnect the two differ and both are shown; neither replaces the other.
/// </summary>
internal sealed record SessionContext(string NasName, string Account, NasConnectionTarget Target, DsmEndpoint Route)
{
    public static SessionContext Of(AppSession session) =>
        new(string.IsNullOrWhiteSpace(session.ProfileName) ? session.Target.DefaultProfileName : session.ProfileName.Trim(), session.Account, session.Target,
            session.Transport.Endpoint);

    public bool IsQuickConnect => Target.Kind == NasConnectionKind.QuickConnect;

    /// <summary>False for a plain-HTTP route the user consented to for this sign-in.</summary>
    public bool IsEncrypted => Route.UseHttps;
}

/// <summary>
/// The session context of the windows of a session. A module window is registered when the hub opens it; a dialog finds the context
/// through its owner chain, so a destructive confirmation can name the NAS, the account and the route without every caller passing them.
/// Weak keys: a closed window does not stay alive because of this table.
/// </summary>
internal static class SessionWindows
{
    private static readonly ConditionalWeakTable<Form, SessionContext> Contexts = [];
    private static readonly ConditionalWeakTable<Form, NoticeHistory> Histories = [];

    public static void Register(Form form, SessionContext context) => Contexts.AddOrUpdate(form, context);

    /// <summary>The session's event history for windows that have no session reference themselves.</summary>
    public static void Register(Form form, NoticeHistory history) => Histories.AddOrUpdate(form, history);

    /// <summary>The event history of the session <paramref name="owner"/> belongs to (owner chain, like <see cref="ContextOf"/>); null outside a session.</summary>
    public static NoticeHistory? NoticesOf(IWin32Window? owner)
    {
        var form = owner switch
        {
            Form f => f,
            Control c => c.FindForm(),
            _ => null,
        };
        for (var depth = 0; form is not null && depth < 16; depth++)
        {
            if (Histories.TryGetValue(form, out var history))
            {
                return history;
            }

            form = form.Owner;
        }

        return null;
    }

    /// <summary>The context of <paramref name="owner"/> (a form, or a control inside one) or of the nearest owner form that has one; null otherwise.</summary>
    public static SessionContext? ContextOf(IWin32Window? owner)
    {
        var form = owner switch
        {
            Form f => f,
            Control c => c.FindForm(),
            _ => null,
        };
        for (var depth = 0; form is not null && depth < 16; depth++)
        {
            if (Contexts.TryGetValue(form, out var context))
            {
                return context;
            }

            form = form.Owner;
        }

        return null;
    }

    /// <summary><paramref name="title"/> followed by the NAS name and account when <paramref name="form"/> belongs to a session.</summary>
    public static string Title(Form form, string title) => ContextOf(form) is { } context ? Strings.WindowTitle(title, context) : title;

    /// <summary>A destructive question followed by the line that names the NAS, account and route (unchanged when no context is known).</summary>
    public static string WithTarget(IWin32Window? owner, string message) =>
        ContextOf(owner) is { } context ? message + Environment.NewLine + Environment.NewLine + Strings.DestructiveTarget(context) : message;
}

/// <summary>What the session remembers about navigation (memory only): the section each multi-section window showed last.</summary>
internal sealed class NavigationMemory
{
    public AdministrationForm.SectionId? AdministrationSection { get; set; }

    public SystemStorageForm.SectionId? SystemSection { get; set; }
}

/// <summary>
/// Common behaviour of every module window the hub opens: the title names the NAS and account, Ctrl+Shift+T opens the
/// session's operation list from any module window (so ongoing transfers and NAS tasks can be reached without closing the module), and F1
/// shows the keyboard map. Windows stay modal: one module window at a time.
/// </summary>
internal static class ModuleWindow
{
    public const Keys OperationsKey = Keys.Control | Keys.Shift | Keys.T;
    public const Keys HelpKey = Keys.F1;

    public static T Prepare<T>(T form, AppSession session)
        where T : Form
    {
        var context = SessionContext.Of(session);
        SessionWindows.Register(form, context);
        SessionWindows.Register(form, session.Notices);
        form.Text = Strings.WindowTitle(form.Text, context);
        form.KeyPreview = true;
        form.KeyDown += (_, e) =>
        {
            if (e.KeyData == OperationsKey)
            {
                e.Handled = e.SuppressKeyPress = true;
                session.OperationsUi.ShowList(form);
            }
            else if (e.KeyData == HelpKey)
            {
                e.Handled = e.SuppressKeyPress = true;
                ShowShortcuts(form);
            }
        };
        return form;
    }

    /// <summary>The keyboard map: the general part, and for File Station its own keys first.</summary>
    public static string ShortcutText(Form? form) => form is FileStationForm ? Strings.FsShortcutsText + "\r\n\r\n" + Strings.ShortcutsText : Strings.ShortcutsText;

    public static void ShowShortcuts(Form owner)
    {
        using var dialog = new InfoForm(Strings.ShortcutsTitle, Strings.ShortcutsLabel, ShortcutText(owner));
        dialog.ShowDialog(owner);
    }
}

/// <summary>What to do with an existing operation preview when the user asks for it from some window.</summary>
internal enum PreviewReuse
{
    /// <summary>Visible and owned by the asking window: bring it forward.</summary>
    BringForward,

    /// <summary>Hidden, owned by the asking window: show it again.</summary>
    ShowAgain,

    /// <summary>
    /// Owned by another window: a modal module window disables every other window, so a preview owned by the hub could not be used from inside
    /// a module. A new preview owned by the asking window replaces it; closing a preview never touches the operation.
    /// </summary>
    Recreate,
}

internal static class PreviewPlacement
{
    public static PreviewReuse Decide(bool existingVisible, IWin32Window? existingOwner, IWin32Window? requestedOwner) =>
        !ReferenceEquals(existingOwner, requestedOwner) ? PreviewReuse.Recreate
        : existingVisible ? PreviewReuse.BringForward
        : PreviewReuse.ShowAgain;
}
