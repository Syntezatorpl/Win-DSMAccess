using System.Runtime.ExceptionServices;
using DsmAccess.Core.Common;
using DsmAccess.Core.Networking;

namespace DsmAccess.Core.Administration;

/// <summary>
/// Accounts, groups, shared folders and permissions. Mutations are never replayed. Calls are GETs except
/// the ones carrying a password or an encryption key: those are POSTs with the secret in the form body (session in the query).
/// </summary>
public sealed partial class AdministrationService
{
    public const int WeakPasswordCode = 3121;

    /// <summary>SYNO.Core.User create of a name that already exists (measured on DSM 7.4.1-90080).</summary>
    public const int UserNameTakenCode = 3107;
    public const int GroupNameTakenCode = 3206;
    public const int ShareNameTakenCode = 3301;
    public const int WrongKeyCode = 3308;
    public const int ShareLimitCode = 3309;

    public static readonly DsmApi UserApi = new("SYNO.Core.User", 1);
    public static readonly DsmApi GroupApi = new("SYNO.Core.Group", 1);
    public static readonly DsmApi GroupMemberApi = new("SYNO.Core.Group.Member", 1);
    public static readonly DsmApi PasswordPolicyApi = new("SYNO.Core.User.PasswordPolicy", 1);
    public static readonly DsmApi ShareApi = new("SYNO.Core.Share", 1);
    public static readonly DsmApi SharePermissionApi = new("SYNO.Core.Share.Permission", 1);

    private static readonly string[] ShareAdditional =
    [
        "recyclebin", "share_quota", "encryption", "hidden", "advance_setting", "enable_share_compress", "enable_share_cow",
        "disable_list", "disable_modify", "disable_download",
    ];

    private readonly DsmTransport _transport;

    public AdministrationService(DsmTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    // ---------------------------------------------------------------- users and groups

    /// <summary>
    /// Lists the accounts with their groups. When DSM's answer carries no <c>groups</c> for any account (measured on DSM 7.4.1-90080:
    /// <c>SYNO.Core.User list</c> v1 ignores <c>groups</c> in <c>additional</c>), the groups are read from the members of every group
    /// (<see cref="ListGroupsAsync(bool, CancellationToken)"/>, the read the group screen already uses). If that read fails, or a group's
    /// members could not be read, the accounts keep <see cref="DsmUser.MembershipKnown"/> false instead of looking like members of nothing;
    /// a session end and cancellation propagate.
    /// </summary>
    public async Task<IReadOnlyList<DsmUser>> ListUsersAsync(CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["offset"] = DsmParameter.Integer(0),
            ["limit"] = DsmParameter.Integer(-1),
            ["additional"] = DsmParameter.FromJson(new[] { "description", "email", "expired", "groups" }),
        };
        List<DsmUser> users;
        using (var envelope = await _transport.ReadAsync(UserApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            users = JsonList.Items(envelope.RequireData(), "users").Select(DsmUser.Parse).OfType<DsmUser>()
                .OrderBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        if (users.Count == 0 || users.Any(u => u.MembershipKnown))
        {
            return users;
        }

        IReadOnlyList<DsmGroup> groups;
        try
        {
            groups = await ListGroupsAsync(includeMembers: true, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && ex is not DsmException { Kind: DsmErrorKind.SessionExpired } && ex is not OutOfMemoryException)
        {
            return users; // groups unknown: shown as unknown, never as "no groups"
        }

        var allRead = groups.All(g => g.MembersKnown);
        return users.Select(u =>
        {
            var of = groups.Where(g => g.MembersKnown && g.Members.Contains(u.Name, StringComparer.OrdinalIgnoreCase)).Select(g => g.Name).ToList();
            return u with
            {
                Groups = of,
                IsAdministrator = of.Contains("administrators", StringComparer.OrdinalIgnoreCase),
                MembershipKnown = allRead,
            };
        }).ToList();
    }

    /// <summary>Lists groups with their members (see <see cref="ListGroupsAsync(bool, CancellationToken)"/>).</summary>
    public Task<IReadOnlyList<DsmGroup>> ListGroupsAsync(CancellationToken cancellationToken = default) => ListGroupsAsync(true, cancellationToken);

    /// <summary>
    /// Lists groups; with <paramref name="includeMembers"/>, fetches the members of each group (DSM ignores <c>members</c> in <c>additional</c>),
    /// at most <see cref="BoundedReads.DefaultConcurrency"/> at a time (a screen that needs only the names asks for none).
    /// A failed member read marks only its group (<see cref="DsmGroup.MembersKnown"/> false, <see cref="DsmGroup.MembersFailure"/>); a session
    /// end (106/107/119) ends the whole read and propagates.
    /// </summary>
    public async Task<IReadOnlyList<DsmGroup>> ListGroupsAsync(bool includeMembers, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["offset"] = DsmParameter.Integer(0),
            ["limit"] = DsmParameter.Integer(-1),
            ["additional"] = DsmParameter.FromJson(new[] { "description" }),
        };
        List<DsmGroup> groups;
        using (var envelope = await _transport.ReadAsync(GroupApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            groups = JsonList.Items(envelope.RequireData(), "groups").Select(DsmGroup.Parse).OfType<DsmGroup>()
                .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        if (!includeMembers)
        {
            return groups.Select(g => g with { Members = [], MembersKnown = false }).ToList();
        }

        var reads = await BoundedReads.ReadEachAsync(groups, (g, token) => ListGroupMembersAsync(g.Name, token), BoundedReads.DefaultConcurrency, cancellationToken)
            .ConfigureAwait(false);
        return groups.Select((g, i) => reads[i].Succeeded
            ? g with { Members = reads[i].Value! }
            : g with { Members = [], MembersKnown = false, MembersFailure = reads[i].Failure }).ToList();
    }

    /// <summary>
    /// Reads the password rules of the NAS. A failed read is <see cref="PasswordPolicyReading.Unavailable"/> with its reason: it says
    /// nothing about the rules and is never "no rules", so the form never presents a failed read as a NAS without rules.
    /// An answer in which a rule is present but unreadable is unavailable too (<see cref="DsmErrorKind.Decoding"/>, the
    /// field named). Cancellation and the end of the session (106/107/119, already handled by the transport) are not "unavailable": they
    /// propagate, so the caller stops instead of opening a form for a session that is gone.
    /// </summary>
    public async Task<PasswordPolicyReading> ReadPasswordPolicyAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var envelope = await _transport.ReadAsync(PasswordPolicyApi, "get", cancellationToken: cancellationToken).ConfigureAwait(false);
            return PasswordPolicyReading.Available(PasswordPolicy.Parse(envelope.RequireData()));
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && ex is not DsmException { Kind: DsmErrorKind.SessionExpired } && ex is not OutOfMemoryException)
        {
            return PasswordPolicyReading.Unavailable(ex);
        }
    }

    /// <summary>
    /// Compatibility view of <see cref="CreateAccountAsync"/>: the groups DSM refused. The creation's own failure is rethrown as it came; a
    /// session end during the memberships is rethrown (never a refused group); an unknown membership outcome throws
    /// <see cref="AdminWriteException"/>: only DSM's own refusal makes a group "refused", never a session or network error.
    /// </summary>
    public async Task<IReadOnlyList<string>> CreateUserAsync(UserDraft draft, CancellationToken cancellationToken = default)
    {
        var result = await CreateAccountAsync(draft, cancellationToken).ConfigureAwait(false);
        if (result.Steps[0] is { State: not AdminStepState.Applied, Error: { } error })
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }

        return AdminWriteRunner.RefusedTargets(result);
    }

    /// <summary>
    /// Creates the account, then joins the groups one by one: DSM 7.4 accepts <c>group</c> in create but ignores it. The password travels in
    /// clear text inside the TLS session (no RSA), in the POST form body, never in the URL; it must never be logged. Returns one step per
    /// request: the creation first, then every group (all attempted after a refusal, none after a creation that did not apply, a lost
    /// answer or a session end). Nothing is undone; follow up with <see cref="AccountCreationFollowUp.From"/> after reading the accounts again.
    /// <para>
    /// Password expiry: <c>password_never_expire</c> is sent, as <c>true</c>, only when the draft carries the explicit
    /// <see cref="PasswordExpiryChoice.NeverExpires"/>; otherwise it is omitted and the NAS policy/default applies. The program does not
    /// decide this for the user (the macOS app always sent <c>true</c>). Not measured on a NAS: that DSM accepts a creation without the
    /// field, and what its default is. <c>cannot_chg_passwd=false</c> (the user may change the password) and <c>expired=normal</c> (the
    /// account is enabled) are DSM's defaults and stay as measured on macOS.
    /// </para>
    /// </summary>
    public Task<AdminWriteResult> CreateAccountAsync(UserDraft draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["name"] = draft.Name,
            ["password"] = draft.Password,
            ["description"] = draft.Description,
            ["email"] = draft.Email,
            ["expired"] = "normal",
            ["cannot_chg_passwd"] = DsmParameter.Boolean(false),
        };
        if (draft.PasswordExpiry == PasswordExpiryChoice.NeverExpires)
        {
            parameters["password_never_expire"] = DsmParameter.Boolean(true);
        }

        var plan = new List<AdminPlannedStep>
        {
            new(AdminStepKind.CreateUser, draft.Name, [], t => _transport.PerformAsync(UserApi, "create", parameters, httpMethod: DsmHttpMethod.Post, cancellationToken: t), Required: true),
        };
        plan.AddRange(MembershipSteps(draft.Name, draft.Groups, []));
        return AdminWriteRunner.RunAsync(plan, continueAfterRejection: true, cancellationToken);
    }

    /// <summary>
    /// Edits password, e-mail and/or description through <c>SYNO.Core.User set</c> (the call that also toggles <c>expired</c>).
    /// Extension over the macOS app, which has no edit screen: the contract is not measured on a NAS.
    /// </summary>
    public Task UpdateUserAsync(UserEdit edit, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter> { ["name"] = edit.Name };
        var carriesSecret = false;
        if (edit.Password is { Length: > 0 } password)
        {
            parameters["password"] = password;
            carriesSecret = true;
        }

        if (edit.Email is not null)
        {
            parameters["email"] = edit.Email;
        }

        if (edit.Description is not null)
        {
            parameters["description"] = edit.Description;
        }

        return _transport.PerformAsync(UserApi, "set", parameters, httpMethod: carriesSecret ? DsmHttpMethod.Post : DsmHttpMethod.Get,
            cancellationToken: cancellationToken);
    }

    public Task SetUserDisabledAsync(string name, bool disabled, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            UserApi, "set", new Dictionary<string, DsmParameter> { ["name"] = name, ["expired"] = disabled ? "now" : "normal" }, cancellationToken: cancellationToken);

    public Task DeleteUserAsync(string name, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(UserApi, "delete", new Dictionary<string, DsmParameter> { ["name"] = DsmParameter.FromJson(new[] { name }) }, cancellationToken: cancellationToken);

    public Task CreateGroupAsync(string name, string description, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            GroupApi, "create", new Dictionary<string, DsmParameter> { ["name"] = name, ["description"] = description }, cancellationToken: cancellationToken);

    public Task DeleteGroupAsync(string name, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(GroupApi, "delete", new Dictionary<string, DsmParameter> { ["name"] = DsmParameter.FromJson(new[] { name }) }, cancellationToken: cancellationToken);

    /// <summary>
    /// Compatibility view of <see cref="ApplyMembershipsAsync"/>: the groups DSM refused (every group is attempted after a refusal). A session
    /// end is rethrown and stops the change; an unknown outcome throws <see cref="AdminWriteException"/>. The <c>users</c> group is never touched
    /// (DSM answers 3216).
    /// </summary>
    public async Task<IReadOnlyList<string>> SetMembershipsAsync(string user, IEnumerable<string> joining, IEnumerable<string> leaving, CancellationToken cancellationToken = default) =>
        AdminWriteRunner.RefusedTargets(await ApplyMembershipsAsync(user, joining, leaving, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// One account joins and leaves groups, one group per request, with one step per group. After a refusal the next groups are still
    /// attempted (macOS behaviour); after a lost answer or a session end nothing more is sent.
    /// </summary>
    public Task<AdminWriteResult> ApplyMembershipsAsync(string user, IEnumerable<string> joining, IEnumerable<string> leaving, CancellationToken cancellationToken = default) =>
        AdminWriteRunner.RunAsync(MembershipSteps(user, joining, leaving), continueAfterRejection: true, cancellationToken);

    /// <summary>Members join and leave one group, one account per request, with one step per account (same rules as <see cref="ApplyMembershipsAsync"/>).</summary>
    public Task<AdminWriteResult> ApplyGroupMembersAsync(string group, IEnumerable<string> joiningUsers, IEnumerable<string> leavingUsers, CancellationToken cancellationToken = default)
    {
        if (group.Equals(DsmGroup.EveryoneName, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(AdminWriteResult.Nothing);
        }

        var plan = joiningUsers.Select(u => MembershipStep(u, group, true)).Concat(leavingUsers.Select(u => MembershipStep(u, group, false))).ToList();
        return AdminWriteRunner.RunAsync(plan, continueAfterRejection: true, cancellationToken);
    }

    /// <summary>The members of one group, read alone so that a change can be reconciled without listing every group.</summary>
    public async Task<IReadOnlyList<string>> ListGroupMembersAsync(string group, CancellationToken cancellationToken = default)
    {
        using var members = await _transport.ReadAsync(
            GroupMemberApi, "list", new Dictionary<string, DsmParameter> { ["group"] = group }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return JsonList.Items(members.RequireData(), "users").Select(u => Flex.String(u, "name")).OfType<string>().ToList();
    }

    private List<AdminPlannedStep> MembershipSteps(string user, IEnumerable<string> joining, IEnumerable<string> leaving) =>
        joining.Select(g => (g, true)).Concat(leaving.Select(g => (g, false)))
            .Where(x => !x.g.Equals(DsmGroup.EveryoneName, StringComparison.OrdinalIgnoreCase))
            .Select(x => MembershipStep(user, x.g, x.Item2))
            .ToList();

    private AdminPlannedStep MembershipStep(string user, string group, bool join)
    {
        // The keys are singular: "add" answers success and does nothing.
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["group"] = group,
            [join ? "add_member" : "remove_member"] = DsmParameter.FromJson(new[] { user }),
        };
        return new AdminPlannedStep(join ? AdminStepKind.JoinGroup : AdminStepKind.LeaveGroup, group, [user],
            t => _transport.PerformAsync(GroupMemberApi, "change", parameters, cancellationToken: t));
    }

    // ---------------------------------------------------------------- shared folders

    public async Task<IReadOnlyList<SharedFolder>> ListSharesAsync(CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter> { ["additional"] = DsmParameter.FromJson(ShareAdditional) };
        using var envelope = await _transport.ReadAsync(ShareApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        return JsonList.Items(envelope.RequireData(), "shares").Select(SharedFolder.Parse).OfType<SharedFolder>()
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>An encrypted folder's key (<c>enc_passwd</c> inside <c>shareinfo</c>) is sent in a POST form body, never in the URL.</summary>
    public Task CreateShareAsync(ShareDraft draft, CancellationToken cancellationToken = default)
    {
        RemoteNames.Require(draft.Name, RemoteNameKind.ShareName);
        return _transport.PerformAsync(
            ShareApi,
            "create",
            new Dictionary<string, DsmParameter> { ["name"] = draft.Name, ["shareinfo"] = DsmParameter.FromJson(draft.ToCreateInfo()) },
            httpMethod: string.IsNullOrEmpty(draft.EncryptionKey) ? DsmHttpMethod.Get : DsmHttpMethod.Post,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Sparse edit; returns false (and sends nothing) when the draft equals the loaded folder. Before sending, the folder is read again: when
    /// a field the edit would send no longer has the value the edit was based on (another administrator changed it), nothing is sent and a
    /// <see cref="DsmErrorKind.ConcurrentChange"/> names the fields. Fields the edit does not send are never compared or touched.
    /// </summary>
    public async Task<bool> UpdateShareAsync(SharedFolder original, ShareDraft draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.ToUpdateInfo(original) is not { } info)
        {
            return false;
        }

        var matches = (await ListSharesAsync(cancellationToken).ConfigureAwait(false))
            .Where(s => s.Name.Equals(original.Name, StringComparison.Ordinal)).Take(2).ToList();
        if (matches.Count != 1)
        {
            throw new DsmException(DsmErrorKind.ConcurrentChange, "The shared folder is no longer listed as it was read.") { Detail = original.Name };
        }

        if (SharedFolder.ChangedSentFields(original, matches[0], info.Keys) is { Count: > 0 } changed)
        {
            throw new DsmException(DsmErrorKind.ConcurrentChange, "The shared folder changed on the NAS since it was read.") { Detail = string.Join(", ", changed) };
        }

        await _transport.PerformAsync(
            ShareApi,
            "set",
            new Dictionary<string, DsmParameter> { ["name"] = original.Name, ["shareinfo"] = DsmParameter.FromJson(info) },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return true;
    }

    public Task DeleteShareAsync(string name, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(ShareApi, "delete", new Dictionary<string, DsmParameter> { ["name"] = DsmParameter.FromJson(new[] { name }) }, cancellationToken: cancellationToken);

    // ---------------------------------------------------------------- permissions

    /// <summary>Accounts (users and groups) reaching one folder. <c>with_inherit</c> is mandatory to see rights held through groups.</summary>
    public async Task<IReadOnlyList<SharePermission>> ListFolderPermissionsAsync(string share, CancellationToken cancellationToken = default)
    {
        var result = new List<SharePermission>();
        foreach (var type in new[] { SharePermission.UserType, SharePermission.GroupType })
        {
            var parameters = new Dictionary<string, DsmParameter>
            {
                ["action"] = "enum",
                ["name"] = share,
                ["user_group_type"] = type,
                ["with_inherit"] = DsmParameter.Boolean(true),
                ["is_unite_permission"] = DsmParameter.Boolean(false),
                ["offset"] = DsmParameter.Integer(0),
                ["limit"] = DsmParameter.Integer(-1),
            };
            using var envelope = await _transport.ReadAsync(SharePermissionApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
            result.AddRange(JsonList.Items(envelope.RequireData(), "items").Select(i => SharePermission.Parse(i, type)).OfType<SharePermission>());
        }

        return result;
    }

    /// <summary>Folders reachable by one user or group. Without <c>user_group_type</c> DSM answers 403.</summary>
    public async Task<IReadOnlyList<SharePermission>> ListHolderPermissionsAsync(string holder, string holderType, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter> { ["name"] = holder, ["user_group_type"] = holderType };
        var method = holderType == SharePermission.UserType ? "list_by_user" : "list_by_group";
        using var envelope = await _transport.ReadAsync(SharePermissionApi, method, parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        return JsonList.Items(envelope.RequireData(), "shares").Select(i => SharePermission.Parse(i, holderType)).OfType<SharePermission>()
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Writes the rights of one folder for the changed accounts only (DSM applies the list as a patch). Nothing is sent for an empty list.</summary>
    public async Task SetFolderPermissionsAsync(string share, IEnumerable<SharePermission> changed, CancellationToken cancellationToken = default)
    {
        foreach (var group in changed.GroupBy(p => p.HolderType))
        {
            var parameters = new Dictionary<string, DsmParameter>
            {
                ["name"] = share,
                ["user_group_type"] = group.Key,
                ["permissions"] = DsmParameter.FromJson(group.Select(p => p.ToChange()).ToList()),
            };
            await _transport.PerformAsync(SharePermissionApi, "set", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Writes one holder's rights on the changed folders only.</summary>
    public async Task SetHolderPermissionsAsync(string holder, string holderType, IEnumerable<SharePermission> changed, CancellationToken cancellationToken = default)
    {
        var rows = changed.Select(p => p.ToChange()).ToList();
        if (rows.Count == 0)
        {
            return;
        }

        var parameters = new Dictionary<string, DsmParameter>
        {
            ["name"] = holder,
            ["user_group_type"] = holderType,
            ["permissions"] = DsmParameter.FromJson(rows),
        };
        await _transport.PerformAsync(SharePermissionApi, "set_by_user_group", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Saves the edited rights of one folder: reads the folder's rights again, sends only the rows the user changed whose state on the
    /// NAS is still the one the edit was based on (one request per holder type, each a step), and returns the rows that changed meanwhile as
    /// <see cref="AdminWriteResult.Conflicts"/> without sending them. A failed read sends nothing. Reconcile the form with
    /// <see cref="PermissionDrafts.Reconcile"/> after reading again.
    /// </summary>
    public async Task<AdminWriteResult> SaveFolderPermissionsAsync(
        string share, IReadOnlyCollection<SharePermission> baseline, IReadOnlyCollection<SharePermission> draft, CancellationToken cancellationToken = default)
    {
        if (PermissionDrafts.Changed(baseline, draft).Count == 0)
        {
            return AdminWriteResult.Nothing;
        }

        var plan = PermissionDrafts.Plan(baseline, draft, await ListFolderPermissionsAsync(share, cancellationToken).ConfigureAwait(false));
        var steps = plan.ToSend.GroupBy(p => p.HolderType).Select(group =>
        {
            var parameters = new Dictionary<string, DsmParameter>
            {
                ["name"] = share,
                ["user_group_type"] = group.Key,
                ["permissions"] = DsmParameter.FromJson(group.Select(p => p.ToChange()).ToList()),
            };
            return new AdminPlannedStep(AdminStepKind.FolderPermissions, share, group.Select(p => p.Name).ToList(),
                t => _transport.PerformAsync(SharePermissionApi, "set", parameters, cancellationToken: t));
        }).ToList();
        return await AdminWriteRunner.RunAsync(steps, continueAfterRejection: true, cancellationToken, plan.Conflicts).ConfigureAwait(false);
    }

    /// <summary>The same for the rights of one user or group on its folders (one request, one step; see <see cref="SaveFolderPermissionsAsync"/>).</summary>
    public async Task<AdminWriteResult> SaveHolderPermissionsAsync(
        string holder, string holderType, IReadOnlyCollection<SharePermission> baseline, IReadOnlyCollection<SharePermission> draft, CancellationToken cancellationToken = default)
    {
        if (PermissionDrafts.Changed(baseline, draft).Count == 0)
        {
            return AdminWriteResult.Nothing;
        }

        var plan = PermissionDrafts.Plan(baseline, draft, await ListHolderPermissionsAsync(holder, holderType, cancellationToken).ConfigureAwait(false));
        var steps = new List<AdminPlannedStep>();
        if (plan.ToSend.Count > 0)
        {
            var parameters = new Dictionary<string, DsmParameter>
            {
                ["name"] = holder,
                ["user_group_type"] = holderType,
                ["permissions"] = DsmParameter.FromJson(plan.ToSend.Select(p => p.ToChange()).ToList()),
            };
            steps.Add(new AdminPlannedStep(AdminStepKind.HolderPermissions, holder, plan.ToSend.Select(p => p.Name).ToList(),
                t => _transport.PerformAsync(SharePermissionApi, "set_by_user_group", parameters, cancellationToken: t)));
        }

        return await AdminWriteRunner.RunAsync(steps, continueAfterRejection: true, cancellationToken, plan.Conflicts).ConfigureAwait(false);
    }
}
