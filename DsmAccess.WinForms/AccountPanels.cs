using DsmAccess.Core.Administration;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>"Konta użytkowników": list, create, edit, enable/disable, delete and permissions.</summary>
internal sealed class UsersPanel : AdminPanel
{
    private readonly ListView _list;
    private readonly Button _new;
    private readonly Button _edit;
    private readonly Button _toggle;
    private readonly Button _delete;
    private readonly Button _permissions;

    public UsersPanel(AppSession session)
        : base(session)
    {
        var label = DialogUi.Caption(Strings.UsersListLabel);
        _list = Table(
            Strings.UsersListName, Strings.UsersListDescription, false,
            (Strings.UsersColName, 140), (Strings.UsersColStatus, 80), (Strings.UsersColAdmin, 100), (Strings.UsersColEmail, 160), (Strings.UsersColDescription, 160), (Strings.UsersColGroups, 180));
        var statusLabel = DialogUi.Caption(Strings.ToolsStatusLabel);
        _new = DialogUi.Action(Strings.UsersNew, Strings.UsersNewName);
        _edit = DialogUi.Action(Strings.UsersEdit, Strings.UsersEditName);
        _toggle = DialogUi.Action(Strings.UsersDisable, Strings.Plain(Strings.UsersDisable));
        _delete = DialogUi.Action(Strings.UsersDelete, Strings.UsersDeleteName);
        _permissions = DialogUi.Action(Strings.UsersPermissions, Strings.UsersPermissionsName);

        _new.Click += (_, _) => _ = CreateAsync();
        _edit.Click += (_, _) => _ = EditAsync();
        _toggle.Click += (_, _) => _ = ToggleAsync();
        _delete.Click += (_, _) => _ = DeleteAsync();
        _permissions.Click += (_, _) => OpenPermissions();
        ListSync.FollowSelection(_list, UpdateButtons);
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete && _delete.Enabled)
            {
                e.Handled = e.SuppressKeyPress = true;
                _ = DeleteAsync();
            }
        };
        UpdateButtons();
        Arrange(_list, label, _list, statusLabel, StatusBox, DialogUi.ButtonRow(_new, _edit, _toggle, _delete, _permissions));
    }

    public override string Title => Strings.AdminSecUsers;

    private DsmUser? Current => _list.SelectedItems.Count == 0 ? null : (DsmUser)_list.SelectedItems[0].Tag!;

    public override void FocusMain() => _list.Select();

    public override async Task LoadAsync()
    {
        var users = await TryLoadAsync(t => Service.ListUsersAsync(t));
        if (users is null)
        {
            return;
        }

        var key = Current?.Name;
        var rows = users.Select(u => new GridRow(
            u.Name,
            [u.Name, u.IsDisabled ? Strings.UsersDisabled : Strings.UsersActive, AdministratorText(u), Formatters.OrDash(u.Email), Formatters.OrDash(u.Description),
                GroupsText(u)],
            u)).ToList();
        ListSync.Apply(_list, rows, reorder: true);
        ListSync.Reselect(_list, key);

        SetStatus(Strings.UsersCount(users.Count));
        UpdateButtons();
    }

    /// <summary>The Administrator column: "unknown" when the account's groups were not read, never a guessed "no".</summary>
    internal static string AdministratorText(DsmUser user) =>
        !user.MembershipKnown ? Strings.UsersMembershipUnknown : user.IsAdministrator ? Strings.Yes : Strings.No;

    /// <summary>The Groups column: "unknown" when the account's groups were not read, a dash for an account in no group.</summary>
    internal static string GroupsText(DsmUser user) =>
        !user.MembershipKnown ? Strings.UsersMembershipUnknown : user.Groups.Count == 0 ? Formatters.Dash : string.Join(", ", user.Groups);

    private void UpdateButtons()
    {
        var user = Current;
        _edit.Enabled = user is not null;
        _permissions.Enabled = user is not null;
        _toggle.Enabled = user is { IsProtected: false };
        _delete.Enabled = user is { IsProtected: false };
        _toggle.Text = user is { IsDisabled: true } ? Strings.UsersEnable : Strings.UsersDisable;
        _toggle.AccessibleName = Strings.Plain(_toggle.Text);
    }

    /// <summary>
    /// Creates an account and joins its groups: the result is read per step, the accounts are read again, and the follow-up decides.
    /// A refused creation (or a lost answer for an account that the fresh read does not show) reopens the form with the values typed; an account
    /// that exists is never created again, only its missing groups can be sent again, on request; nothing is undone.
    /// </summary>
    private async Task CreateAsync()
    {
        // Only the group names are needed here: no member is read.
        var groups = await TryLoadAsync(t => Service.ListGroupsAsync(includeMembers: false, t));
        if (groups is null)
        {
            return;
        }

        // An unreadable policy is "unavailable", not "no rules"; a session that ended or a closed window ends the creation here.
        PasswordPolicyReading policy;
        try
        {
            policy = await Service.ReadPasswordPolicyAsync(Token);
        }
        catch (Exception ex) when (DsmException.IsCancellation(ex) || ex is DsmException { Kind: DsmErrorKind.SessionExpired })
        {
            return;
        }

        if (IsDisposed)
        {
            return;
        }

        UserDraft? previous = null;
        while (AskNewUser(groups, policy, previous) is { } draft)
        {
            AdminWriteResult result;
            try
            {
                result = await Service.CreateAccountAsync(draft, Token);
            }
            catch (Exception ex) when (DsmException.IsCancellation(ex))
            {
                return;
            }

            if (IsDisposed || result.Stop == AdminWriteStop.SessionEnded)
            {
                return;
            }

            var (accounts, readError) = await TryReadAccountsAsync();
            await LoadAsync();
            if (!await FollowUpCreationAsync(draft, result, accounts, readError))
            {
                return;
            }

            previous = draft;
        }
    }

    private async Task<(IReadOnlyList<DsmUser>? Accounts, Exception? Error)> TryReadAccountsAsync()
    {
        try
        {
            return (await Service.ListUsersAsync(Token), null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return (null, ex);
        }
    }

    /// <summary>Reports what the creation left behind and offers only safe next steps; true when the form should open again with the values.</summary>
    private async Task<bool> FollowUpCreationAsync(UserDraft draft, AdminWriteResult result, IReadOnlyList<DsmUser>? accounts, Exception? readError)
    {
        var followUp = AccountCreationFollowUp.From(draft, result, accounts);
        var create = result.Steps[0];
        if (followUp.State == AccountCreationState.NotCreated)
        {
            var reason = create.State == AdminStepState.Unknown ? Strings.UsersCreateLostButAbsent(draft.Name)
                : Strings.UsersCreateNotCreated(draft.Name, create.Error is { } error ? AdminText.Reason(error) : string.Empty);
            SetStatus(reason);
            DialogUi.ShowError(FindForm(), Title, reason);
            return !IsDisposed && !SessionUi.Ended;
        }

        if (followUp.State == AccountCreationState.Unknown)
        {
            var unknown = Strings.UsersCreateUnknown(draft.Name) + (readError is null ? string.Empty : " " + Strings.AdmStateNotReread(AdminText.Reason(readError)));
            SetStatus(unknown);
            AdminWriteUi.ShowResult(FindForm(), Title, unknown, result);
            return false;
        }

        var current = result;
        while (true)
        {
            var done = followUp.AccountsRead ? followUp.RemainingGroups.Count == 0 : current.IsComplete;
            var missing = string.Join(", ", followUp.RemainingGroups);
            if (done && followUp.State == AccountCreationState.Created)
            {
                ListSync.Focus(_list, draft.Name);
                _list.Select();
                ReportResult(Strings.UsersCreated(draft.Name));
                return false;
            }

            var message = followUp.State == AccountCreationState.ExistsUnconfirmed
                ? Strings.UsersExistsUnconfirmed(draft.Name, done ? string.Empty : missing)
                : Strings.UsersCreatedMissingGroups(draft.Name, missing);
            if (!followUp.AccountsRead && readError is not null)
            {
                message += " " + Strings.AdmStateNotReread(AdminText.Reason(readError));
            }

            SetStatus(message);
            if (!AdminWriteUi.ShowResult(FindForm(), Title, message, current, followUp.MayJoinRemainingGroups ? Strings.UsersJoinMissingGroups : null))
            {
                ListSync.Focus(_list, draft.Name);
                return false;
            }

            try
            {
                current = await Service.ApplyMembershipsAsync(draft.Name, followUp.RemainingGroups, [], Token);
            }
            catch (Exception ex) when (DsmException.IsCancellation(ex))
            {
                return false;
            }

            if (IsDisposed || current.Stop == AdminWriteStop.SessionEnded)
            {
                return false;
            }

            (accounts, readError) = await TryReadAccountsAsync();
            await LoadAsync();
            followUp = followUp.AfterMembershipRetry(draft, current, accounts);
        }
    }

    /// <summary>
    /// The creation form; <paramref name="previous"/> refills every field after a failure (values are not lost). The form always opens
    /// with the password masked, also when it reopens with the kept password (<see cref="NewAccountDialog"/>).
    /// </summary>
    private UserDraft? AskNewUser(IReadOnlyList<DsmGroup> groups, PasswordPolicyReading policy, UserDraft? previous)
    {
        using var dialog = new NewAccountDialog(groups, policy, previous);
        return dialog.ShowDialog(FindForm()) == DialogResult.OK ? dialog.ReadDraft() : null;
    }
    /// <summary>
    /// The "edit account" form of <paramref name="user"/>. It stays open while the request runs: a refusal or a lost answer leaves every typed value
    /// (the password included, masked) in the window, and the message says whether the change certainly did not happen. The passwords are
    /// compared as typed: no trimming. <paramref name="sent"/> is told which change was sent (not called when there was nothing to send).
    /// </summary>
    internal FieldsDialog EditDialog(DsmUser user, Action<UserEdit> sent) =>
        new FieldsDialog(
            Strings.UsersEditTitle(user.Name),
            [
                new TextField("email", Strings.UsersFieldEmail, Strings.UsersFieldEmailName, user.Email ?? string.Empty),
                new TextField("description", Strings.UsersFieldDescription, Strings.UsersFieldDescriptionName, user.Description ?? string.Empty),
                new TextField("password", Strings.UsersFieldNewPassword, Strings.UsersFieldNewPasswordName, string.Empty, true),
                new TextField("confirm", Strings.UsersFieldConfirm, Strings.UsersFieldConfirmName, string.Empty, true),
            ],
            Strings.UsersSave,
            Strings.UsersSaveName,
            v => FieldCheck.When(string.Equals((string)v["password"], (string)v["confirm"], StringComparison.Ordinal) ? null : Strings.UsersPasswordMismatch, "confirm", "password"),
            commit: Commit(async (v, token) =>
            {
                var email = ((string)v["email"]).Trim();
                var description = ((string)v["description"]).Trim();
                var password = (string)v["password"];
                var edit = new UserEdit(user.Name, password.Length > 0 ? password : null, email != (user.Email ?? string.Empty) ? email : null, description != (user.Description ?? string.Empty) ? description : null);
                if (edit.Password is null && edit.Email is null && edit.Description is null)
                {
                    return;
                }

                await Service.UpdateUserAsync(edit, token);
                sent(edit);
            }, focus: ex => ex is DsmException { Code: AdministrationService.WeakPasswordCode or 407 } ? "password" : null));

    private async Task EditAsync()
    {
        if (Current is not { } user)
        {
            return;
        }

        UserEdit? sent = null;
        using var dialog = EditDialog(user, edit => sent = edit);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        if (sent is null)
        {
            ReportResult(Strings.UsersNoChanges);
            return;
        }

        await LoadAsync();
        _list.Select();
        ReportResult(Strings.UsersUpdated(user.Name));
    }

    private async Task ToggleAsync()
    {
        if (Current is not { IsProtected: false } user)
        {
            return;
        }

        var disable = !user.IsDisabled;
        if (await RunAsync(() => Service.SetUserDisabledAsync(user.Name, disable, Token)))
        {
            await LoadAsync();
            ListSync.Focus(_list, user.Name);
            ReportResult(disable ? Strings.UsersWasDisabled(user.Name) : Strings.UsersWasEnabled(user.Name));
        }
    }

    private async Task DeleteAsync()
    {
        if (Current is not { IsProtected: false } user || !ConfirmByTyping(Strings.UsersDeleteTitle, Strings.UsersDeleteWarning(user.Name), user.Name))
        {
            return;
        }

        if (await RunAsync(() => Service.DeleteUserAsync(user.Name, Token)))
        {
            await LoadAsync();
            _list.Select();
            ReportResult(Strings.UsersWasDeleted(user.Name));
        }
    }

    private void OpenPermissions()
    {
        if (Current is { } user)
        {
            using var form = SharePermissionsForm.ForHolder(Session, user.Name, isGroup: false);
            form.ShowDialog(FindForm());
        }
    }
}

/// <summary>"Grupy i członkostwo": list, create, delete, members and permissions.</summary>
internal sealed class GroupsPanel : AdminPanel
{
    private readonly ListView _list;
    private readonly Button _new;
    private readonly Button _members;
    private readonly Button _permissions;
    private readonly Button _delete;

    public GroupsPanel(AppSession session)
        : base(session)
    {
        var label = DialogUi.Caption(Strings.GroupsListLabel);
        _list = Table(Strings.GroupsListName, Strings.GroupsListDescription, false, (Strings.UsersColName, 180), (Strings.UsersColDescription, 260), (Strings.GroupsColMembers, 100));
        var statusLabel = DialogUi.Caption(Strings.ToolsStatusLabel);
        _new = DialogUi.Action(Strings.GroupsNew, Strings.GroupsNewName);
        _members = DialogUi.Action(Strings.GroupsMembers, Strings.GroupsMembersName);
        _permissions = DialogUi.Action(Strings.UsersPermissions, Strings.GroupsPermissionsName);
        _delete = DialogUi.Action(Strings.GroupsDelete, Strings.GroupsDeleteName);

        _new.Click += (_, _) => _ = CreateAsync();
        _members.Click += (_, _) => _ = EditMembersAsync();
        _permissions.Click += (_, _) => OpenPermissions();
        _delete.Click += (_, _) => _ = DeleteAsync();
        ListSync.FollowSelection(_list, UpdateButtons);
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete && _delete.Enabled)
            {
                e.Handled = e.SuppressKeyPress = true;
                _ = DeleteAsync();
            }
        };
        UpdateButtons();
        Arrange(_list, label, _list, statusLabel, StatusBox, DialogUi.ButtonRow(_new, _members, _permissions, _delete));
    }

    public override string Title => Strings.AdminSecGroups;

    private DsmGroup? Current => _list.SelectedItems.Count == 0 ? null : (DsmGroup)_list.SelectedItems[0].Tag!;

    public override void FocusMain() => _list.Select();

    public override async Task LoadAsync()
    {
        var groups = await TryLoadAsync(t => Service.ListGroupsAsync(t));
        if (groups is null)
        {
            return;
        }

        var key = Current?.Name;
        // A group whose member read failed is listed with "not read" instead of failing the whole list.
        var rows = groups.Select(g => new GridRow(
            g.Name, [g.Name, Formatters.OrDash(g.Description), g.MembersKnown ? g.Members.Count.ToString() : Strings.GroupsMembersNotRead], g)).ToList();
        ListSync.Apply(_list, rows, reorder: true);
        ListSync.Reselect(_list, key);

        var unread = groups.Where(g => g.MembersFailure is not null).ToList();
        SetStatus(unread.Count == 0
            ? Strings.GroupsCount(groups.Count)
            : Strings.GroupsCount(groups.Count) + " " + Strings.GroupsMembersUnread(unread.Select(g => g.Name).ToList(), FileStationForm.ErrorText(unread[0].MembersFailure!)));
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var group = Current;
        _members.Enabled = group is not null && !group.Name.Equals(DsmGroup.EveryoneName, StringComparison.OrdinalIgnoreCase);
        _permissions.Enabled = group is not null;
        _delete.Enabled = group is { IsProtected: false };
    }

    /// <summary>The "new group" form; it stays open while the request runs, so a refusal (for example a name that is taken) keeps the typed values.</summary>
    internal FieldsDialog CreateDialog() =>
        new FieldsDialog(
            Strings.GroupsCreateTitle,
            [
                new TextField("name", Strings.GroupsFieldName, Strings.GroupsFieldNameName),
                new TextField("description", Strings.UsersFieldDescription, Strings.UsersFieldDescriptionName),
            ],
            Strings.UsersCreate,
            Strings.UsersCreateName,
            v => FieldCheck.When(((string)v["name"]).Trim().Length == 0 ? Strings.GroupsNeedName : null, "name"),
            commit: Commit((v, token) => Service.CreateGroupAsync(((string)v["name"]).Trim(), (string)v["description"], token), focus: _ => "name"));

    private async Task CreateAsync()
    {
        using var dialog = CreateDialog();
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        var name = dialog.GetText("name").Trim();
        await LoadAsync();
        ListSync.Focus(_list, name);
        _list.Select();
        ReportResult(Strings.GroupsCreated(name));
    }

    private async Task EditMembersAsync()
    {
        if (Current is not { } group)
        {
            return;
        }

        var users = await TryLoadAsync(t => Service.ListUsersAsync(t));
        if (users is null)
        {
            return;
        }

        // The members of this group are read again now (a targeted read): the list's count may be stale or not read at all.
        var current = await TryLoadAsync(t => Service.ListGroupMembersAsync(group.Name, t));
        if (current is null || IsDisposed)
        {
            return;
        }

        var names = users.Select(u => u.Name).ToList();
        var before = current.ToHashSet(StringComparer.OrdinalIgnoreCase);
        using var dialog = new FieldsDialog(
            Strings.GroupsMembersTitle(group.Name),
            [new CheckListField("members", Strings.GroupsMembersLabel, Strings.GroupsMembersListName, names, names.Where(before.Contains).ToHashSet())],
            Strings.UsersSave,
            Strings.UsersSaveName);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        var after = ((List<string>)dialog.Values["members"]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var joining = names.Where(n => after.Contains(n) && !before.Contains(n)).ToList();
        var leaving = names.Where(n => !after.Contains(n) && before.Contains(n)).ToList();
        if (joining.Count + leaving.Count == 0)
        {
            ReportResult(Strings.UsersNoChanges);
            return;
        }

        // One request per account (DSM changes the membership of one group at a time), one step each. After a partial result the
        // members are read again and only the changes still missing can be sent again; nothing is undone.
        IReadOnlyList<string> join = joining, leave = leaving;
        while (true)
        {
            AdminWriteResult result;
            try
            {
                result = await Service.ApplyGroupMembersAsync(group.Name, join, leave, Token);
            }
            catch (Exception ex) when (DsmException.IsCancellation(ex))
            {
                return;
            }

            if (IsDisposed || result.Stop == AdminWriteStop.SessionEnded)
            {
                return;
            }

            IReadOnlyList<string>? members = null;
            Exception? readError = null;
            try
            {
                members = await Service.ListGroupMembersAsync(group.Name, Token);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                readError = ex;
            }

            await LoadAsync();
            ListSync.Focus(_list, group.Name);
            if (result.IsComplete)
            {
                _list.Select();
                ReportResult(Strings.GroupsMembersSaved(group.Name, join.Count, leave.Count));
                return;
            }

            (IReadOnlyList<string> Join, IReadOnlyList<string> Leave) remaining = members is null ? ([], []) : AdminReconcile.RemainingMembers(joining, leaving, members);
            var message = Strings.GroupsMembersPartial(group.Name) + " " + Strings.AdmResultSummary(result) + " "
                + (readError is null ? Strings.AdmStateReread : Strings.AdmStateNotReread(AdminText.Reason(readError)));
            SetStatus(message);
            var canRetry = members is not null && remaining.Join.Count + remaining.Leave.Count > 0;
            if (!AdminWriteUi.ShowResult(FindForm(), Title, message, result, canRetry ? Strings.AdmRetryRemaining : null))
            {
                _list.Select();
                return;
            }

            (join, leave) = remaining;
        }
    }

    private async Task DeleteAsync()
    {
        if (Current is not { IsProtected: false } group || !ConfirmByTyping(Strings.GroupsDeleteTitle, Strings.GroupsDeleteWarning(group.Name), group.Name))
        {
            return;
        }

        if (await RunAsync(() => Service.DeleteGroupAsync(group.Name, Token)))
        {
            await LoadAsync();
            _list.Select();
            ReportResult(Strings.GroupsWasDeleted(group.Name));
        }
    }

    private void OpenPermissions()
    {
        if (Current is { } group)
        {
            using var form = SharePermissionsForm.ForHolder(Session, group.Name, isGroup: true);
            form.ShowDialog(FindForm());
        }
    }
}
