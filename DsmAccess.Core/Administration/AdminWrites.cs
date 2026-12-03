using System.Runtime.ExceptionServices;
using DsmAccess.Core.Networking;

namespace DsmAccess.Core.Administration;

/// <summary>What is known about one write request of a multi-step administration change.</summary>
public enum AdminStepState
{
    /// <summary>DSM answered success.</summary>
    Applied,

    /// <summary>
    /// DSM answered with its own error code, or the program refused the request before sending it (<c>DsmException.ProvesNotApplied</c>): nothing
    /// was changed by this step.
    /// </summary>
    Rejected,

    /// <summary>Never sent: an earlier step failed, the outcome of an earlier step is unknown, or the change was stopped before it.</summary>
    NotAttempted,

    /// <summary>Sent, but its answer is missing or unreadable (timeout, broken connection, cancellation while in flight): it may have been applied.</summary>
    Unknown,

    /// <summary>
    /// DSM answered that the session is no longer valid (106/107/119): the request was not applied and the whole change stopped. Never a
    /// per-step rejection; the transport has already ended the session.
    /// </summary>
    SessionEnded,
}

/// <summary>The kind of one write request; the WinForms layer turns it into a Polish/English line.</summary>
public enum AdminStepKind
{
    /// <summary><c>SYNO.Core.User create</c>; <see cref="AdminWriteStep.Target"/> is the account.</summary>
    CreateUser,

    /// <summary><c>SYNO.Core.Group.Member change add_member</c>; target = group, objects = the account.</summary>
    JoinGroup,

    /// <summary><c>SYNO.Core.Group.Member change remove_member</c>; target = group, objects = the account.</summary>
    LeaveGroup,

    /// <summary><c>SYNO.Core.Share.Permission set</c> for one holder type; target = shared folder, objects = the accounts.</summary>
    FolderPermissions,

    /// <summary><c>SYNO.Core.Share.Permission set_by_user_group</c>; target = the account or group, objects = the folders.</summary>
    HolderPermissions,

    /// <summary>The five fields of the SMB basic group (<c>SYNO.Core.FileServ.SMB set</c>).</summary>
    SmbBasic,

    /// <summary>The 29 fields of the SMB advanced group (<c>SYNO.Core.FileServ.SMB set</c>).</summary>
    SmbAdvanced,
}

/// <summary>One write request and what is known about it.</summary>
public sealed record AdminWriteStep(AdminStepKind Kind, string Target, AdminStepState State)
{
    /// <summary>The objects this request carries (the account of a membership change, the rows of a permission write); may be empty.</summary>
    public IReadOnlyList<string> Objects { get; init; } = [];

    /// <summary>Why the step is not <see cref="AdminStepState.Applied"/> (the request's own error); null when applied or not attempted.</summary>
    public Exception? Error { get; init; }
}

/// <summary>Why a multi-step change stopped before its end.</summary>
public enum AdminWriteStop
{
    None,
    SessionEnded,
    Cancelled,
}

/// <summary>
/// Truthful result of a multi-step administration change: one entry per request, in the order they were planned, plus the objects that were
/// not sent because the NAS changed them since the edit was read (<see cref="Conflicts"/>). Nothing is ever rolled back: an applied step stays
/// applied (another administrator may already rely on it).
/// </summary>
public sealed class AdminWriteResult
{
    public static readonly AdminWriteResult Nothing = new([], AdminWriteStop.None);

    internal AdminWriteResult(IReadOnlyList<AdminWriteStep> steps, AdminWriteStop stop, IReadOnlyList<string>? conflicts = null)
    {
        Steps = steps;
        Stop = stop;
        Conflicts = conflicts ?? [];
    }

    public IReadOnlyList<AdminWriteStep> Steps { get; }

    public AdminWriteStop Stop { get; }

    /// <summary>Objects the user edited that were not sent because their state on the NAS is no longer the one the edit was based on.</summary>
    public IReadOnlyList<string> Conflicts { get; }

    /// <summary>Every planned request was applied and nothing was held back.</summary>
    public bool IsComplete => Stop == AdminWriteStop.None && Conflicts.Count == 0 && Steps.All(s => s.State == AdminStepState.Applied);

    /// <summary>Nothing was planned and nothing was held back (the edit equals the NAS).</summary>
    public bool IsEmpty => Steps.Count == 0 && Conflicts.Count == 0;


    public bool AnyUnknown => Steps.Any(s => s.State == AdminStepState.Unknown);

    public IReadOnlyList<AdminWriteStep> InState(AdminStepState state) => Steps.Where(s => s.State == state).ToList();

    /// <summary>The step that ended the session, if any.</summary>
    public AdminWriteStep? SessionEndStep => Steps.FirstOrDefault(s => s.State == AdminStepState.SessionEnded);
}

/// <summary>
/// A multi-step change stopped by the caller's cancellation. It is an <see cref="OperationCanceledException"/>, so cancellation stays silent in
/// the UI, and it still carries what was known when it stopped (the request in flight is <see cref="AdminStepState.Unknown"/>).
/// </summary>
public sealed class AdminWriteCancelledException : OperationCanceledException
{
    public AdminWriteCancelledException(AdminWriteResult result)
        : base("The administration change was cancelled; requests already sent were not undone.")
    {
        Result = result;
    }

    public AdminWriteResult Result { get; }
}

/// <summary>
/// Raised by the list-returning compatibility methods (<see cref="AdministrationService.CreateUserAsync"/>,
/// <see cref="AdministrationService.SetMembershipsAsync"/>) when a step's outcome is unknown: such a step can be reported neither as refused
/// nor as applied. The structured methods return the <see cref="Result"/> instead.
/// </summary>
public sealed class AdminWriteException : Exception
{
    public AdminWriteException(AdminWriteResult result)
        : base("The outcome of at least one administration request is unknown; nothing was repeated.")
    {
        Result = result;
    }

    public AdminWriteResult Result { get; }
}

/// <summary>One planned request. <paramref name="Required"/>: when it is not applied, every later step is not attempted.</summary>
internal sealed record AdminPlannedStep(AdminStepKind Kind, string Target, IReadOnlyList<string> Objects, Func<CancellationToken, Task> Send, bool Required = false);

/// <summary>Sends planned steps one at a time (each a single attempt) and classifies every outcome (<c>DsmException.ProvesNotApplied</c> decides what was not applied).</summary>
internal static class AdminWriteRunner
{
    /// <summary>
    /// Rules: a DSM error code or a local refusal is <see cref="AdminStepState.Rejected"/> (the next steps go on only when
    /// <paramref name="continueAfterRejection"/> and the step is not required); a session end stops at once (<see cref="AdminWriteStop.SessionEnded"/>,
    /// returned, never swallowed into a rejection); a lost or unreadable answer is <see cref="AdminStepState.Unknown"/> and stops the change (the
    /// next requests would act on a state nobody knows); a cancellation stops at once and throws <see cref="AdminWriteCancelledException"/>.
    /// </summary>
    public static async Task<AdminWriteResult> RunAsync(
        IReadOnlyList<AdminPlannedStep> plan, bool continueAfterRejection, CancellationToken cancellationToken, IReadOnlyList<string>? conflicts = null)
    {
        var steps = new List<AdminWriteStep>(plan.Count);
        var stop = AdminWriteStop.None;
        var halted = false;
        foreach (var planned in plan)
        {
            AdminWriteStep Step(AdminStepState state, Exception? error = null) =>
                new(planned.Kind, planned.Target, state) { Objects = planned.Objects, Error = error };

            if (halted || stop != AdminWriteStop.None)
            {
                steps.Add(Step(AdminStepState.NotAttempted));
                continue;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                stop = AdminWriteStop.Cancelled;
                steps.Add(Step(AdminStepState.NotAttempted));
                continue;
            }

            try
            {
                await planned.Send(cancellationToken).ConfigureAwait(false);
                steps.Add(Step(AdminStepState.Applied));
            }
            catch (DsmException ex) when (ex.Kind == DsmErrorKind.SessionExpired)
            {
                steps.Add(Step(AdminStepState.SessionEnded, ex));
                stop = AdminWriteStop.SessionEnded;
            }
            catch (Exception ex) when (DsmException.IsCancellation(ex))
            {
                steps.Add(Step(AdminStepState.Unknown, ex));
                stop = AdminWriteStop.Cancelled;
            }
            catch (Exception ex) when (DsmException.ProvesNotApplied(ex))
            {
                steps.Add(Step(AdminStepState.Rejected, ex));
                halted = planned.Required || !continueAfterRejection;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                steps.Add(Step(AdminStepState.Unknown, ex));
                halted = true;
            }
        }

        var result = new AdminWriteResult(steps, stop, conflicts);
        return stop == AdminWriteStop.Cancelled ? throw new AdminWriteCancelledException(result) : result;
    }

    /// <summary>
    /// The compatibility view of a result: the targets DSM refused. A session end rethrows its <see cref="DsmException"/>; an unknown outcome
    /// throws <see cref="AdminWriteException"/> (it is neither refused nor applied).
    /// </summary>
    public static IReadOnlyList<string> RefusedTargets(AdminWriteResult result)
    {
        if (result.SessionEndStep is { Error: { } sessionEnd })
        {
            ExceptionDispatchInfo.Capture(sessionEnd).Throw();
        }

        if (result.AnyUnknown)
        {
            throw new AdminWriteException(result);
        }

        return result.InState(AdminStepState.Rejected).Select(s => s.Target).ToList();
    }
}

/// <summary>Pure reconciliation rules used after a partial result has been read back. No rule ever undoes an applied change.</summary>
public static class AdminReconcile
{
    /// <summary>
    /// The membership changes still to do for an account, given the groups it is in now: a join is left only while the account is not in the
    /// group, a leave only while it still is. The <c>users</c> group is never part of a change.
    /// </summary>
    public static (IReadOnlyList<string> Join, IReadOnlyList<string> Leave) RemainingMemberships(
        IEnumerable<string> joining, IEnumerable<string> leaving, IEnumerable<string> currentGroups)
    {
        var current = currentGroups.ToHashSet(StringComparer.OrdinalIgnoreCase);
        static bool Changeable(string g) => !g.Equals(DsmGroup.EveryoneName, StringComparison.OrdinalIgnoreCase);
        return (joining.Where(Changeable).Where(g => !current.Contains(g)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            leaving.Where(Changeable).Where(current.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>The member changes still to do for a group, given its members now (same rule as <see cref="RemainingMemberships"/>).</summary>
    public static (IReadOnlyList<string> Join, IReadOnlyList<string> Leave) RemainingMembers(
        IEnumerable<string> joiningUsers, IEnumerable<string> leavingUsers, IEnumerable<string> currentMembers)
    {
        var current = currentMembers.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (joiningUsers.Where(u => !current.Contains(u)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            leavingUsers.Where(current.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }
}

/// <summary>What the account creation left behind, decided from its result and a fresh read of the accounts.</summary>
public enum AccountCreationState
{
    /// <summary>DSM answered success to the creation.</summary>
    Created,

    /// <summary>The creation's answer was lost, and the account exists now (whether this request created it is not known).</summary>
    ExistsUnconfirmed,

    /// <summary>The account does not exist: DSM refused the creation, or its answer was lost and the read shows no such account.</summary>
    NotCreated,

    /// <summary>The creation's answer was lost and the accounts could not be read: nothing can be offered until the list is read again.</summary>
    Unknown,
}

/// <summary>
/// Follow-up after <see cref="AdministrationService.CreateAccountAsync"/>: whether the account exists, which groups are still missing and
/// whether creating it again is allowed. A retry never creates an account that exists or may exist.
/// </summary>
public sealed record AccountCreationFollowUp(AccountCreationState State, IReadOnlyList<string> RemainingGroups)
{
    /// <summary>Only an account that is known not to exist may be created again (with the user's corrected values).</summary>
    public bool MayCreateAgain => State == AccountCreationState.NotCreated;

    /// <summary>True when the accounts were read again after the result (the remaining groups come from that read, not from the steps).</summary>
    public bool AccountsRead { get; init; }

    /// <summary>
    /// Group changes are offered only for an account that exists, and only when the accounts were read again: the remaining groups are then
    /// exactly the ones the account is still missing.
    /// </summary>
    public bool MayJoinRemainingGroups =>
        AccountsRead && State is AccountCreationState.Created or AccountCreationState.ExistsUnconfirmed && RemainingGroups.Count > 0;

    /// <summary>
    /// The follow-up after the missing groups were sent again (<paramref name="retry"/>, a membership result): the account's state is unchanged
    /// (it is never created again); the remaining groups come from <paramref name="accounts"/> when that read worked, otherwise from the
    /// retry's steps that were not applied.
    /// </summary>
    public AccountCreationFollowUp AfterMembershipRetry(UserDraft draft, AdminWriteResult retry, IReadOnlyList<DsmUser>? accounts)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(retry);
        var found = accounts?.FirstOrDefault(u => u.Name.Equals(draft.Name, StringComparison.OrdinalIgnoreCase));
        var remaining = found is { MembershipKnown: true }
            ? AdminReconcile.RemainingMemberships(draft.Groups, [], found.Groups).Join
            : retry.Steps.Where(s => s.Kind == AdminStepKind.JoinGroup && s.State != AdminStepState.Applied).Select(s => s.Target).ToList();
        return new AccountCreationFollowUp(State, remaining) { AccountsRead = found is not null };
    }

    /// <param name="draft">The values the creation was sent with.</param>
    /// <param name="result">The creation's result.</param>
    /// <param name="accounts">The accounts read after the result, or null when that read failed.</param>
    public static AccountCreationFollowUp From(UserDraft draft, AdminWriteResult result, IReadOnlyList<DsmUser>? accounts)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(result);
        var create = result.Steps.FirstOrDefault(s => s.Kind == AdminStepKind.CreateUser);
        var found = accounts?.FirstOrDefault(u => u.Name.Equals(draft.Name, StringComparison.OrdinalIgnoreCase));
        var wanted = draft.Groups.Where(g => !g.Equals(DsmGroup.EveryoneName, StringComparison.OrdinalIgnoreCase)).ToList();

        // The fresh read decides only when it holds the account's groups. DSM 7.4.1 lists accounts without groups (measured), and such a
        // read would make every joined group look missing although DSM had applied it; an account whose groups were not read is judged by the
        // join steps instead.
        IReadOnlyList<string> Remaining() => found is { MembershipKnown: true }
            ? AdminReconcile.RemainingMemberships(wanted, [], found.Groups).Join
            : result.Steps.Where(s => s.Kind == AdminStepKind.JoinGroup && s.State != AdminStepState.Applied).Select(s => s.Target).ToList();

        var read = accounts is not null;
        switch (create?.State)
        {
            case AdminStepState.Applied:
                return new(AccountCreationState.Created, Remaining()) { AccountsRead = read };
            case AdminStepState.Rejected or AdminStepState.SessionEnded or AdminStepState.NotAttempted:
                return new(AccountCreationState.NotCreated, wanted) { AccountsRead = read };
            default:
                // Lost answer: only a fresh read decides. DSM refuses an existing name, so creating again after "not found" cannot make a second account.
                return !read ? new(AccountCreationState.Unknown, [])
                    : found is null ? new(AccountCreationState.NotCreated, wanted) { AccountsRead = true }
                    : new(AccountCreationState.ExistsUnconfirmed, Remaining()) { AccountsRead = true };
        }
    }
}
