using System.Text.Json;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Packages;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>Shared fixtures of the administration write tests: a fake NAS with administration APIs and failure helpers.</summary>
internal static class AdminWriteFixture
{
    public static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);

    public static (FakeNas Nas, DsmTransport Transport) Setup(params string[] apis)
    {
        var nas = new FakeNas();
        foreach (var api in apis)
        {
            nas.Apis[api] = new FakeApi("entry.cgi", 1, 3, "JSON");
        }

        var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("sid", "token");
        return (nas, transport);
    }

    public static HttpResponseMessage Ok => FakeNas.Json("""{"success":true}""");

    /// <summary>An answer for the given failure kind: "code" (DSM refuses), "lost" (timeout after sending) or "session" (119).</summary>
    public static HttpResponseMessage Fail(string kind) => kind switch
    {
        "code" => FakeNas.Json("""{"success":false,"error":{"code":3299}}"""),
        "session" => FakeNas.Json("""{"success":false,"error":{"code":119}}"""),
        "lost" => throw new TaskCanceledException("simulated timeout"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static AdminStepState StateFor(string kind) => kind switch
    {
        "code" => AdminStepState.Rejected,
        "lost" => AdminStepState.Unknown,
        _ => AdminStepState.SessionEnded,
    };

    public static string Smb(Action<Dictionary<string, object>>? change = null)
    {
        var data = new Dictionary<string, object>();
        foreach (var f in SmbSettings.BoolFields)
        {
            data[f] = false;
        }

        foreach (var f in SmbSettings.EnumFields)
        {
            data[f] = 1;
        }

        data["enable_samba"] = true;
        data["workgroup"] = "WG";
        data["wins"] = "";
        data["disable_shadow_copy"] = false;
        data["enable_access_based_share_enum"] = true;
        change?.Invoke(data);
        return JsonSerializer.Serialize(new { success = true, data });
    }
}

/// <summary>Per-step results of multi-step account writes: each failure kind at each step, session end, cancellation, compatibility views.</summary>
public sealed class AccountWriteResultTests
{
    [Theory]
    [InlineData(0, "code")]
    [InlineData(1, "code")]
    [InlineData(2, "code")]
    [InlineData(0, "lost")]
    [InlineData(1, "lost")]
    [InlineData(2, "lost")]
    [InlineData(0, "session")]
    [InlineData(1, "session")]
    [InlineData(2, "session")]
    public async Task A_failure_at_each_step_of_an_account_creation_is_reported_for_that_step_and_nothing_after_it_is_guessed(int failAt, string kind)
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.User", "SYNO.Core.Group.Member");
        nas.OnFunc("SYNO.Core.User", "create", _ => failAt == 0 ? AdminWriteFixture.Fail(kind) : AdminWriteFixture.Ok);
        nas.OnFunc("SYNO.Core.Group.Member", "change", r =>
            (failAt == 1 && r.Params["group"] == "\"a\"") || (failAt == 2 && r.Params["group"] == "\"b\"") ? AdminWriteFixture.Fail(kind) : AdminWriteFixture.Ok);
        using var _ = transport;

        var result = await new AdministrationService(transport).CreateAccountAsync(new UserDraft("m", "pw-123456", "", "", ["a", "b"]));

        Assert.Equal([AdminStepKind.CreateUser, AdminStepKind.JoinGroup, AdminStepKind.JoinGroup], result.Steps.Select(s => s.Kind));
        var failed = AdminWriteFixture.StateFor(kind);
        var expected = Enumerable.Range(0, 3).Select(i =>
            i < failAt ? AdminStepState.Applied
            : i == failAt ? failed
            // A refused group lets the next group go on; a refused creation, a lost answer or a session end stops everything after it.
            : failed == AdminStepState.Rejected && failAt > 0 ? AdminStepState.Applied
            : AdminStepState.NotAttempted).ToList();
        Assert.Equal(expected, result.Steps.Select(s => s.State));
        Assert.Equal(kind == "session" ? AdminWriteStop.SessionEnded : AdminWriteStop.None, result.Stop);
        Assert.False(result.IsComplete);
        Assert.Single(nas.For("SYNO.Core.User", "create"));
        Assert.Equal(expected.Skip(1).Count(s => s != AdminStepState.NotAttempted), nas.For("SYNO.Core.Group.Member", "change").Count());
        Assert.NotNull(result.Steps[failAt].Error);
    }

    [Fact]
    public async Task An_expired_session_mid_batch_stops_the_batch_ends_the_session_and_is_never_a_refusal()
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.Group.Member");
        nas.OnFunc("SYNO.Core.Group.Member", "change", r => r.Params["group"] == "\"b\"" ? AdminWriteFixture.Fail("session") : AdminWriteFixture.Ok);
        using var _ = transport;
        var ended = 0;
        transport.SessionEnded += (_, _) => ended++;
        var service = new AdministrationService(transport);

        var result = await service.ApplyMembershipsAsync("u", ["a", "b", "c"], ["d"]);

        Assert.Equal([AdminStepState.Applied, AdminStepState.SessionEnded, AdminStepState.NotAttempted, AdminStepState.NotAttempted], result.Steps.Select(s => s.State));
        Assert.Equal(AdminWriteStop.SessionEnded, result.Stop);
        Assert.Empty(result.InState(AdminStepState.Rejected));
        Assert.Equal(2, nas.For("SYNO.Core.Group.Member", "change").Count());
        Assert.False(transport.HasSession);
        Assert.Equal(1, ended);

        // The compatibility view rethrows the session end instead of listing "b" as refused.
        transport.AdoptSession("sid2", "token");
        var ex = await Assert.ThrowsAsync<DsmException>(() => service.SetMembershipsAsync("u", ["a", "b", "c"], []));
        Assert.Equal(DsmErrorKind.SessionExpired, ex.Kind);
    }

    [Fact]
    public async Task A_lost_membership_answer_is_unknown_stops_the_batch_and_is_not_listed_as_refused()
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.Group.Member");
        nas.OnFunc("SYNO.Core.Group.Member", "change", r => r.Params["group"] == "\"b\"" ? AdminWriteFixture.Fail("lost") : AdminWriteFixture.Ok);
        using var _ = transport;
        var service = new AdministrationService(transport);

        var result = await service.ApplyMembershipsAsync("u", ["a", "b", "c"], []);

        Assert.Equal([AdminStepState.Applied, AdminStepState.Unknown, AdminStepState.NotAttempted], result.Steps.Select(s => s.State));
        Assert.True(result.AnyUnknown);
        Assert.Single(nas.For("SYNO.Core.Group.Member", "change"), r => r.Params["group"] == "\"b\""); // sent once, never repeated
        var wrapped = await Assert.ThrowsAsync<AdminWriteException>(() => service.SetMembershipsAsync("u", ["b"], []));
        Assert.Equal(AdminStepState.Unknown, Assert.Single(wrapped.Result.Steps).State);
    }

    [Fact]
    public async Task A_refused_group_is_still_reported_by_the_compatibility_view_and_the_others_are_attempted()
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.Group.Member");
        nas.OnFunc("SYNO.Core.Group.Member", "change", r => r.Params["group"] == "\"a\"" ? AdminWriteFixture.Fail("code") : AdminWriteFixture.Ok);
        using var _ = transport;

        var refused = await new AdministrationService(transport).SetMembershipsAsync("u", ["a", "b", "users"], ["c"]);

        Assert.Equal(["a"], refused);
        Assert.Equal(3, nas.For("SYNO.Core.Group.Member", "change").Count()); // "users" is never sent
    }

    [Fact]
    public async Task Creating_a_user_then_losing_the_session_rethrows_the_session_end_from_the_compatibility_view()
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.User", "SYNO.Core.Group.Member");
        nas.On("SYNO.Core.User", "create", """{"success":true}""");
        nas.On("SYNO.Core.Group.Member", "change", """{"success":false,"error":{"code":106}}""");
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => new AdministrationService(transport).CreateUserAsync(new UserDraft("m", "pw-123456", "", "", ["a", "b"])));

        Assert.Equal(DsmErrorKind.SessionExpired, ex.Kind);
        Assert.Single(nas.For("SYNO.Core.Group.Member", "change"));
    }

    [Fact]
    public async Task Cancelling_mid_batch_marks_the_request_in_flight_unknown_sends_nothing_more_and_stays_a_cancellation()
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.Group.Member");
        using var cts = new CancellationTokenSource();
        nas.OnAsync("SYNO.Core.Group.Member", "change", (r, token) =>
        {
            if (r.Params["group"] == "\"b\"")
            {
                cts.Cancel();
                token.ThrowIfCancellationRequested();
            }

            return Task.FromResult(AdminWriteFixture.Ok);
        });
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<AdminWriteCancelledException>(() => new AdministrationService(transport).ApplyMembershipsAsync("u", ["a", "b", "c"], [], cts.Token));

        Assert.True(DsmException.IsCancellation(ex));
        Assert.Equal([AdminStepState.Applied, AdminStepState.Unknown, AdminStepState.NotAttempted], ex.Result.Steps.Select(s => s.State));
        Assert.Equal(AdminWriteStop.Cancelled, ex.Result.Stop);
        Assert.Equal(2, nas.For("SYNO.Core.Group.Member", "change").Count());
    }

    [Fact]
    public async Task A_retry_after_the_account_was_created_sends_only_the_missing_group_and_never_creates_the_account_again()
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.User", "SYNO.Core.Group.Member");
        var memberOf = new List<string>();
        var failB = true;
        nas.On("SYNO.Core.User", "create", """{"success":true}""");
        nas.OnFunc("SYNO.Core.Group.Member", "change", r =>
        {
            var group = r.Params["group"].Trim('"');
            if (group == "b" && failB)
            {
                failB = false;
                return AdminWriteFixture.Fail("lost");
            }

            memberOf.Add(group);
            return AdminWriteFixture.Ok;
        });
        nas.OnFunc("SYNO.Core.User", "list", _ => FakeNas.Json(JsonSerializer.Serialize(new
        {
            success = true,
            data = new { users = new[] { new { name = "m", groups = memberOf.Append("users").ToArray() } } },
        })));
        using var _ = transport;
        var service = new AdministrationService(transport);
        var draft = new UserDraft("m", "pw-123456", "", "", ["a", "b", "c"]);

        var first = await service.CreateAccountAsync(draft);
        var followUp = AccountCreationFollowUp.From(draft, first, await service.ListUsersAsync());

        Assert.Equal([AdminStepState.Applied, AdminStepState.Applied, AdminStepState.Unknown, AdminStepState.NotAttempted], first.Steps.Select(s => s.State));
        Assert.Equal(AccountCreationState.Created, followUp.State);
        Assert.False(followUp.MayCreateAgain);
        Assert.True(followUp.MayJoinRemainingGroups);
        Assert.Equal(["b", "c"], followUp.RemainingGroups);

        var retry = await service.ApplyMembershipsAsync(draft.Name, followUp.RemainingGroups, []);
        var after = followUp.AfterMembershipRetry(draft, retry, await service.ListUsersAsync());

        Assert.True(retry.IsComplete);
        Assert.Empty(after.RemainingGroups);
        Assert.Equal(AccountCreationState.Created, after.State);
        Assert.Single(nas.For("SYNO.Core.User", "create"));
        Assert.Equal(["a", "b", "c"], memberOf);
    }

    [Fact]
    public void A_lost_creation_answer_is_decided_only_by_a_fresh_read_of_the_accounts()
    {
        var draft = new UserDraft("m", "pw", "", "", ["a", "users"]);
        var lost = new AdminWriteResult(
            [new AdminWriteStep(AdminStepKind.CreateUser, "m", AdminStepState.Unknown), new AdminWriteStep(AdminStepKind.JoinGroup, "a", AdminStepState.NotAttempted)],
            AdminWriteStop.None);

        var exists = AccountCreationFollowUp.From(draft, lost, [new DsmUser("M", null, null, null, ["users"], false)]);
        var absent = AccountCreationFollowUp.From(draft, lost, [new DsmUser("other", null, null, null, [], false)]);
        var unread = AccountCreationFollowUp.From(draft, lost, null);

        Assert.Equal(AccountCreationState.ExistsUnconfirmed, exists.State);
        Assert.False(exists.MayCreateAgain);
        Assert.Equal(["a"], exists.RemainingGroups);
        Assert.Equal(AccountCreationState.NotCreated, absent.State);
        Assert.True(absent.MayCreateAgain);
        Assert.Equal(AccountCreationState.Unknown, unread.State);
        Assert.False(unread.MayCreateAgain);
        Assert.False(unread.MayJoinRemainingGroups);
    }

    [Fact]
    public void A_refused_creation_may_be_created_again_and_offers_no_group_change()
    {
        var draft = new UserDraft("m", "pw", "", "", ["a"]);
        var refused = new AdminWriteResult([new AdminWriteStep(AdminStepKind.CreateUser, "m", AdminStepState.Rejected)], AdminWriteStop.None);

        var followUp = AccountCreationFollowUp.From(draft, refused, []);

        Assert.True(followUp.MayCreateAgain);
        Assert.False(followUp.MayJoinRemainingGroups);
    }

    [Fact]
    public async Task Group_members_are_one_step_per_account_and_the_remaining_changes_follow_the_members_read_again()
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.Group.Member");
        var members = new HashSet<string> { "x" };
        nas.OnFunc("SYNO.Core.Group.Member", "change", r =>
        {
            var user = JsonSerializer.Deserialize<string[]>(r.Params.GetValueOrDefault("add_member") ?? r.Params["remove_member"])![0];
            if (user == "b")
            {
                return AdminWriteFixture.Fail("code");
            }

            if (r.Params.ContainsKey("add_member"))
            {
                members.Add(user);
            }
            else
            {
                members.Remove(user);
            }

            return AdminWriteFixture.Ok;
        });
        nas.OnFunc("SYNO.Core.Group.Member", "list", _ => FakeNas.Json(JsonSerializer.Serialize(new { success = true, data = new { users = members.Select(n => new { name = n }) } })));
        using var _ = transport;
        var service = new AdministrationService(transport);

        var result = await service.ApplyGroupMembersAsync("team", ["a", "b"], ["x"]);
        // Another administrator adds "c" meanwhile; the remaining changes never touch it.
        members.Add("c");
        var remaining = AdminReconcile.RemainingMembers(["a", "b"], ["x"], await service.ListGroupMembersAsync("team"));

        Assert.Equal([AdminStepState.Applied, AdminStepState.Rejected, AdminStepState.Applied], result.Steps.Select(s => s.State));
        Assert.All(result.Steps, s => Assert.Equal("team", s.Target));
        Assert.Equal(["a", "b", "x"], result.Steps.Select(s => s.Objects.Single()));
        Assert.Equal(["b"], remaining.Join);
        Assert.Empty(remaining.Leave);
        Assert.Equal(AdminWriteResult.Nothing, await service.ApplyGroupMembersAsync("users", ["a"], []));
    }
}

/// <summary>Permission drafts: partially saved rights, concurrent changes, reconciliation, the server-observed effective column.</summary>
public sealed class PermissionWriteTests
{
    /// <summary>A folder's rights on a fake NAS that applies <c>set</c> to its state (or refuses one holder type).</summary>
    private sealed class FolderRights
    {
        public Dictionary<(string Type, string Name), (string? Level, string? Inherit, bool Custom)> Rows { get; } = [];
        public string? RefuseType { get; set; }
        public string? LoseType { get; set; }

        public void Attach(FakeNas nas)
        {
            nas.OnFunc("SYNO.Core.Share.Permission", "list", r =>
            {
                var type = r.Params["user_group_type"].Trim('"');
                var items = Rows.Where(p => p.Key.Type == type).Select(p => new Dictionary<string, object?>
                {
                    ["name"] = p.Key.Name,
                    ["is_deny"] = p.Value.Level == "na",
                    ["is_writable"] = p.Value.Level == "rw",
                    ["is_readonly"] = p.Value.Level == "ro",
                    ["inherit"] = p.Value.Inherit ?? "-",
                    ["is_custom"] = p.Value.Custom,
                });
                return FakeNas.Json(JsonSerializer.Serialize(new { success = true, data = new { items } }));
            });
            nas.OnFunc("SYNO.Core.Share.Permission", "set", r =>
            {
                var type = r.Params["user_group_type"].Trim('"');
                if (type == RefuseType)
                {
                    return AdminWriteFixture.Fail("code");
                }

                if (type == LoseType)
                {
                    return AdminWriteFixture.Fail("lost");
                }

                foreach (var row in JsonDocument.Parse(r.Params["permissions"]).RootElement.EnumerateArray())
                {
                    var key = (type, row.GetProperty("name").GetString()!);
                    var level = row.GetProperty("is_deny").GetBoolean() ? "na" : row.GetProperty("is_writable").GetBoolean() ? "rw" : row.GetProperty("is_readonly").GetBoolean() ? "ro" : null;
                    Rows[key] = (level, Rows[key].Inherit, row.GetProperty("is_custom").GetBoolean());
                }

                return AdminWriteFixture.Ok;
            });
        }
    }

    private static (FakeNas Nas, DsmTransport Transport, FolderRights Rights) Folder()
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.Share.Permission");
        var rights = new FolderRights();
        rights.Rows[(SharePermission.UserType, "alice")] = (null, "ro", false);
        rights.Rows[(SharePermission.UserType, "bob")] = ("rw", null, true);
        rights.Rows[(SharePermission.GroupType, "staff")] = ("ro", null, false);
        rights.Attach(nas);
        return (nas, transport, rights);
    }

    private static List<SharePermission> Edit(IReadOnlyList<SharePermission> rows, params (string Name, PermissionLevel? Level)[] edits) =>
        rows.Select(r => edits.Any(e => e.Name == r.Name) ? r with { Granted = edits.First(e => e.Name == r.Name).Level } : r).ToList();

    [Fact]
    public async Task Partially_saved_permissions_report_each_holder_type_and_a_retry_sends_only_the_remaining_edit()
    {
        var (nas, transport, rights) = Folder();
        using var _ = transport;
        var service = new AdministrationService(transport);
        var baseline = await service.ListFolderPermissionsAsync("photo");
        var draft = Edit(baseline, ("alice", PermissionLevel.NoAccess), ("staff", PermissionLevel.ReadWrite));
        rights.RefuseType = SharePermission.GroupType;

        var result = await service.SaveFolderPermissionsAsync("photo", baseline, draft);

        Assert.Equal([AdminStepState.Applied, AdminStepState.Rejected], result.Steps.Select(s => s.State));
        Assert.Equal(["alice"], result.Steps[0].Objects);
        Assert.Equal(["staff"], result.Steps[1].Objects);

        // Reconcile with a fresh read: alice is now the baseline, staff stays a pending edit.
        var current = await service.ListFolderPermissionsAsync("photo");
        var reconciled = PermissionDrafts.Reconcile(baseline, draft, current);
        Assert.Equal(["staff"], PermissionDrafts.Changed(current, reconciled.Values).Select(p => p.Name));

        rights.RefuseType = null;
        var sets = nas.For("SYNO.Core.Share.Permission", "set").Count();
        var retry = await service.SaveFolderPermissionsAsync("photo", current, reconciled.Values.ToList());

        Assert.True(retry.IsComplete);
        var resent = nas.For("SYNO.Core.Share.Permission", "set").Skip(sets).ToList();
        Assert.Single(resent);
        Assert.Contains("\"staff\"", resent[0].Params["permissions"]);
        Assert.DoesNotContain("alice", resent[0].Params["permissions"]);
        Assert.Equal(("rw", (string?)null, false), rights.Rows[(SharePermission.GroupType, "staff")]);
    }

    [Fact]
    public async Task A_row_another_administrator_changed_is_not_overwritten_and_the_other_edits_are_sent()
    {
        var (nas, transport, rights) = Folder();
        using var _ = transport;
        var service = new AdministrationService(transport);
        var baseline = await service.ListFolderPermissionsAsync("photo");
        var draft = Edit(baseline, ("alice", PermissionLevel.NoAccess), ("bob", PermissionLevel.ReadOnly));
        rights.Rows[(SharePermission.UserType, "bob")] = ("na", null, true); // changed elsewhere after the window read it

        var result = await service.SaveFolderPermissionsAsync("photo", baseline, draft);

        Assert.Equal(["bob"], result.Conflicts);
        Assert.False(result.IsComplete);
        var set = Assert.Single(nas.For("SYNO.Core.Share.Permission", "set"));
        Assert.Contains("\"alice\"", set.Params["permissions"]);
        Assert.DoesNotContain("bob", set.Params["permissions"]);
        Assert.Equal("na", rights.Rows[(SharePermission.UserType, "bob")].Level);
    }

    [Fact]
    public async Task A_changed_custom_flag_is_a_conflict_and_an_edit_already_on_the_nas_sends_nothing()
    {
        var (nas, transport, rights) = Folder();
        using var _ = transport;
        var service = new AdministrationService(transport);
        var baseline = await service.ListFolderPermissionsAsync("photo");
        rights.Rows[(SharePermission.UserType, "alice")] = ("na", "ro", false);   // another administrator made the same change
        rights.Rows[(SharePermission.UserType, "bob")] = ("rw", null, false);     // only is_custom changed

        var result = await service.SaveFolderPermissionsAsync("photo", baseline, Edit(baseline, ("alice", PermissionLevel.NoAccess), ("bob", PermissionLevel.ReadOnly)));

        Assert.Empty(result.Steps);
        Assert.Equal(["bob"], result.Conflicts);
        Assert.Empty(nas.For("SYNO.Core.Share.Permission", "set"));
    }

    [Fact]
    public async Task A_failed_read_before_saving_sends_nothing()
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.Share.Permission");
        nas.On("SYNO.Core.Share.Permission", "list", """{"success":false,"error":{"code":3299}}""");
        using var _ = transport;
        var row = new SharePermission("alice", SharePermission.UserType, null, null, false);

        await Assert.ThrowsAsync<DsmException>(() => new AdministrationService(transport).SaveFolderPermissionsAsync("photo", [row], [row with { Granted = PermissionLevel.ReadOnly }]));

        Assert.Empty(nas.For("SYNO.Core.Share.Permission", "set"));
    }

    [Fact]
    public async Task A_holder_save_is_one_step_and_a_lost_answer_is_unknown()
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.Share.Permission");
        nas.On("SYNO.Core.Share.Permission", "list_by_user", """{"success":true,"data":{"shares":[{"name":"docs","is_writable":true},{"name":"photo"}]}}""");
        nas.OnFunc("SYNO.Core.Share.Permission", "set_by_user_group", _ => AdminWriteFixture.Fail("lost"));
        using var _ = transport;
        var service = new AdministrationService(transport);
        var baseline = await service.ListHolderPermissionsAsync("alice", SharePermission.UserType);

        var result = await service.SaveHolderPermissionsAsync("alice", SharePermission.UserType, baseline, Edit(baseline, ("photo", PermissionLevel.ReadOnly)));

        var step = Assert.Single(result.Steps);
        Assert.Equal(AdminStepKind.HolderPermissions, step.Kind);
        Assert.Equal(AdminStepState.Unknown, step.State);
        Assert.Equal(["photo"], step.Objects);
        Assert.Single(nas.For("SYNO.Core.Share.Permission", "set_by_user_group"));
    }

}

/// <summary>SMB read-modify-write: concurrent changes, the missing flag, each write step, weakening warnings, unknown-preserving choices.</summary>
public sealed class SmbWriteTests
{
    private static (FakeNas Nas, DsmTransport Transport) Setup(string[] gets, bool log = false)
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.FileServ.SMB", "SYNO.Core.SyslogClient.FileTransfer");
        nas.On("SYNO.Core.FileServ.SMB", "get", gets);
        nas.On("SYNO.Core.SyslogClient.FileTransfer", "get", log ? """{"success":true,"data":{"cifs":true}}""" : """{"success":true,"data":{"cifs":false}}""");
        return (nas, transport);
    }

    [Fact]
    public async Task Another_administrators_change_to_a_field_that_would_be_sent_refuses_the_apply_and_sends_nothing()
    {
        var (nas, transport) = Setup([AdminWriteFixture.Smb(d => d["enable_ntlmv1_auth"] = true), AdminWriteFixture.Smb()]);
        nas.On("SYNO.Core.FileServ.SMB", "set", """{"success":true}""");
        using var _ = transport;
        var service = new AdministrationService(transport);
        var baseline = await service.GetSmbStateAsync();
        var draft = baseline.Settings.Clone();
        draft.Flags["enable_dirsort"] = true;

        var ex = await Assert.ThrowsAsync<DsmException>(() => service.ApplySmbChangesAsync(baseline, draft, false));

        Assert.Equal(DsmErrorKind.ConcurrentChange, ex.Kind);
        Assert.Equal("enable_ntlmv1_auth", ex.Detail);
        Assert.True(DsmException.ProvesNotApplied(ex));
        Assert.Empty(nas.For("SYNO.Core.FileServ.SMB", "set"));
    }

    [Fact]
    public async Task A_change_elsewhere_in_a_group_that_is_not_sent_does_not_block_the_basic_apply()
    {
        var (nas, transport) = Setup([AdminWriteFixture.Smb(), AdminWriteFixture.Smb(d => d["enable_dirsort"] = true)]);
        nas.On("SYNO.Core.FileServ.SMB", "set", """{"success":true}""");
        using var _ = transport;
        var service = new AdministrationService(transport);
        var baseline = await service.GetSmbStateAsync();
        var draft = baseline.Settings.Clone();
        draft.Workgroup = "NEW";

        var result = await service.ApplySmbChangesAsync(baseline, draft, false);

        Assert.True(result.IsComplete);
        var set = Assert.Single(nas.For("SYNO.Core.FileServ.SMB", "set"));
        Assert.Equal("\"NEW\"", set.Params["workgroup"]);
        Assert.False(set.Params.ContainsKey("enable_dirsort"));
    }

    [Theory]
    [InlineData("enable_widelink")]
    [InlineData("smb_min_protocol")]
    [InlineData("workgroup")]
    public async Task A_missing_smb_field_in_the_read_before_the_apply_sends_nothing(string missing)
    {
        var (nas, transport) = Setup([AdminWriteFixture.Smb(), AdminWriteFixture.Smb(d => d.Remove(missing))]);
        nas.On("SYNO.Core.FileServ.SMB", "set", """{"success":true}""");
        using var _ = transport;
        var service = new AdministrationService(transport);
        var baseline = await service.GetSmbStateAsync();
        var draft = baseline.Settings.Clone();
        draft.Workgroup = "NEW";

        var ex = await Assert.ThrowsAsync<DsmException>(() => service.ApplySmbChangesAsync(baseline, draft, true));

        Assert.Equal(DsmErrorKind.Decoding, ex.Kind);
        Assert.Empty(nas.For("SYNO.Core.FileServ.SMB", "set"));
    }

    [Theory]
    [InlineData(0, "code")]
    [InlineData(0, "lost")]
    [InlineData(0, "session")]
    [InlineData(1, "code")]
    [InlineData(1, "lost")]
    [InlineData(1, "session")]
    public async Task A_failure_at_each_smb_group_is_reported_and_the_advanced_group_is_not_sent_after_a_failed_basic_group(int failAt, string kind)
    {
        var (nas, transport) = Setup([AdminWriteFixture.Smb()]);
        var sets = 0;
        nas.OnFunc("SYNO.Core.FileServ.SMB", "set", _ => sets++ == failAt ? AdminWriteFixture.Fail(kind) : AdminWriteFixture.Ok);
        using var _ = transport;
        var service = new AdministrationService(transport);
        var baseline = await service.GetSmbStateAsync();
        var draft = baseline.Settings.Clone();
        draft.Workgroup = "NEW";
        draft.Flags["enable_dirsort"] = true;

        var result = await service.ApplySmbChangesAsync(baseline, draft, false);

        Assert.Equal([AdminStepKind.SmbBasic, AdminStepKind.SmbAdvanced], result.Steps.Select(s => s.Kind));
        var failed = AdminWriteFixture.StateFor(kind);
        AdminStepState[] expected = failAt == 0 ? [failed, AdminStepState.NotAttempted] : [AdminStepState.Applied, failed];
        Assert.Equal(expected, result.Steps.Select(s => s.State).ToArray());
        Assert.Equal(failAt + 1, nas.For("SYNO.Core.FileServ.SMB", "set").Count());
    }

    [Fact]
    public async Task Nothing_changed_sends_nothing_and_reads_nothing_more()
    {
        var (nas, transport) = Setup([AdminWriteFixture.Smb()]);
        using var _ = transport;
        var service = new AdministrationService(transport);
        var baseline = await service.GetSmbStateAsync();

        Assert.True((await service.ApplySmbChangesAsync(baseline, baseline.Settings.Clone(), false)).IsEmpty);
        Assert.Single(nas.For("SYNO.Core.FileServ.SMB", "get"));
    }

    [Fact]
    public void Weakening_changes_are_listed_and_strengthening_ones_are_not()
    {
        var before = new SmbState(Parse(AdminWriteFixture.Smb(d =>
        {
            d["smb_min_protocol"] = 1;
            d["smb_max_protocol"] = 3;
            d["smb_encrypt_transport"] = 1;
            d["enable_server_signing"] = 1;
        })), true);
        var weaker = before.Settings.Clone();
        weaker.Enums["smb_min_protocol"] = 0;
        weaker.Enums["smb_max_protocol"] = 2;
        weaker.Enums["smb_encrypt_transport"] = 0;
        weaker.Enums["enable_server_signing"] = 0;
        weaker.Flags["enable_ntlmv1_auth"] = true;
        weaker.Flags["enable_widelink"] = true;
        weaker.Flags["enable_local_master_browser"] = true;
        weaker.HidesUnauthorizedShares = false;
        var stronger = before.Settings.Clone();
        stronger.Enums["smb_min_protocol"] = 2;
        stronger.Enums["smb_encrypt_transport"] = 2;
        stronger.Enums["enable_server_signing"] = 2;

        Assert.Equal(Enum.GetValues<SmbWeakening>(), SmbSettings.Weakenings(before, weaker, afterLogsTransfers: false));
        Assert.Empty(SmbSettings.Weakenings(before, stronger, afterLogsTransfers: true));
        Assert.Empty(SmbSettings.Weakenings(before, before.Settings.Clone(), afterLogsTransfers: true));
    }

    [Fact]
    public void A_kept_draft_keeps_only_the_users_edits_on_top_of_the_settings_read_again()
    {
        var baseline = new SmbState(Parse(AdminWriteFixture.Smb()), false);
        var draft = baseline.Settings.Clone();
        draft.Workgroup = "MINE";
        draft.Flags["enable_dirsort"] = true;
        var current = new SmbState(Parse(AdminWriteFixture.Smb(d =>
        {
            d["enable_ntlmv1_auth"] = true; // another administrator
            d["enable_dirsort"] = true;     // the advanced group applied
        })), true);

        var (merged, log) = SmbSettings.ReconcileDraft(baseline, draft, false, current);

        Assert.Equal("MINE", merged.Workgroup);
        Assert.True(merged.Flags["enable_ntlmv1_auth"]);
        Assert.True(merged.Flags["enable_dirsort"]);
        Assert.True(log);
        Assert.True(merged.AdvancedEquals(current.Settings));
        Assert.False(merged.BasicEquals(current.Settings));
    }

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 3)]
    public void A_protocol_value_outside_the_usual_choices_is_offered_as_the_nas_value_and_kept_when_untouched(bool minimum, int current)
    {
        var (labels, values) = FileServicesPanel.ProtocolChoices(minimum, current);

        var index = Array.IndexOf(values, current);
        Assert.True(index >= 0);
        Assert.Equal(current, values[index]); // saving the form untouched writes back exactly this value
        Assert.Equal(labels.Length, values.Length);
        Assert.Equal(values.Length, values.Distinct().Count());
        Assert.Equal(minimum ? current == 3 : current == 0, values.Length == 4);
    }

    private static SmbSettings Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return SmbSettings.Parse(document.RootElement.GetProperty("data"));
    }
}

/// <summary>Shared-folder limits in exact units, the explicit "no limit" state, unknown limits, concurrent edits and kept drafts.</summary>
public sealed class ShareQuotaWriteTests
{
    private static SharedFolder Share(long quotaMb, string desc = "old") =>
        new("photo", "/volume1", desc, true, false, 0, false, false, quotaMb, false, false, false, false, false);

    private static ShareDraft DraftOf(SharedFolder s) =>
        new(s.Name, s.VolumePath!, s.Description ?? "", s.RecycleBin, s.RecycleBinAdminOnly, s.Hidden, s.HideUnreadable, s.Compression, false, s.QuotaMegabytes,
            s.DisableList, s.DisableModify, s.DisableDownload, null);

    private static Dictionary<string, object> Values(int mode, int amount, int unit) => new() { ["quotaMode"] = mode, ["quotaAmount"] = amount, ["quotaUnit"] = unit };

    [Fact]
    public void The_create_window_offers_no_advanced_permissions_because_the_creation_request_cannot_carry_them()
    {
        string[] advanced = ["denyList", "denyModify", "denyDownload"];
        var create = SharesPanel.DialogFields(null, ["Volume 1"], ["/volume1"], null, QuotaFields.For(null, null));
        Assert.Contains(create, f => f.Key == "name");
        Assert.DoesNotContain(create, f => advanced.Contains(f.Key));

        var draft = new ShareDraft("photo", "/volume1", "", true, true, false, false, false, false, 0, true, true, true, null);
        Assert.False(draft.ToCreateInfo().ContainsKey("advanceperm"));

        var share = new SharedFolder("photo", "/volume1", "old", true, false, 0, false, false, 0, false, false, true, false, false);
        var edit = SharesPanel.DialogFields(share, [], [], null, QuotaFields.For(share, null));
        Assert.Equal(advanced, edit.Select(f => f.Key).Where(advanced.Contains));
        Assert.True(((CheckField)edit.Single(f => f.Key == "denyList")).Initial);
        Assert.False(((CheckField)edit.Single(f => f.Key == "denyModify")).Initial);
    }

    [Theory]
    [InlineData(500, 500, QuotaUnit.Megabytes)]
    [InlineData(1536, 1536, QuotaUnit.Megabytes)]
    [InlineData(2048, 2, QuotaUnit.Gigabytes)]
    [InlineData(3L * 1024 * 1024, 3, QuotaUnit.Terabytes)]
    [InlineData(1025, 1025, QuotaUnit.Megabytes)]
    public void A_limit_is_shown_in_its_largest_exact_unit_and_converts_back_without_rounding(long megabytes, long amount, QuotaUnit unit)
    {
        Assert.Equal((amount, unit), ShareQuota.Exact(megabytes));
        Assert.Equal(megabytes, ShareQuota.ToMegabytes(amount, unit));
    }

    [Fact]
    public void An_unchanged_sub_gigabyte_limit_is_kept_exactly_and_not_sent_when_only_the_description_changes()
    {
        var share = Share(500);
        var quota = QuotaFields.For(share, null);

        var (megabytes, keep) = quota.Read(Values(QuotaFields.ModeLimited, 500, 0));
        var info = (DraftOf(share) with { Description = "new", QuotaMegabytes = megabytes, KeepQuota = keep }).ToUpdateInfo(share)!;

        Assert.Equal(500, megabytes);
        Assert.False(keep);
        Assert.Null(quota.Problem(Values(QuotaFields.ModeLimited, 500, 0)));
        Assert.False(info.ContainsKey("share_quota"));
        Assert.Equal("new", info["desc"]);
        var mode = Assert.IsType<ChoiceField>(quota.Fields[0]);
        Assert.Equal(QuotaFields.ModeLimited, mode.Initial);
        Assert.Equal(500, Assert.IsType<NumberField>(quota.Fields[1]).Initial);
        Assert.Equal(0, Assert.IsType<ChoiceField>(quota.Fields[2]).Initial); // MB
    }

    [Fact]
    public void An_explicit_no_limit_removes_a_sub_gigabyte_limit()
    {
        var share = Share(500);
        var quota = QuotaFields.For(share, null);

        var (megabytes, keep) = quota.Read(Values(QuotaFields.ModeNone, 500, 0));
        var info = (DraftOf(share) with { QuotaMegabytes = megabytes, KeepQuota = keep }).ToUpdateInfo(share)!;

        Assert.Equal(0L, info["share_quota"]);
        Assert.Null(quota.Problem(Values(QuotaFields.ModeNone, 0, 0)));
    }

    [Fact]
    public void A_zero_limit_is_refused_as_a_limit_and_negative_values_never_reach_the_wire()
    {
        var quota = QuotaFields.For(null, null);

        Assert.NotNull(quota.Problem(Values(QuotaFields.ModeLimited, 0, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ShareQuota.ToMegabytes(0, QuotaUnit.Gigabytes));
        Assert.Throws<ArgumentOutOfRangeException>(() => ShareQuota.Exact(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => (DraftOf(Share(0)) with { QuotaMegabytes = -1 }).ToUpdateInfo(Share(0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => (DraftOf(Share(0)) with { QuotaMegabytes = -1 }).ToCreateInfo());
    }

    [Fact]
    public void Large_limits_are_converted_exactly_without_overflow()
    {
        var quota = QuotaFields.For(null, null);

        Assert.Equal((1_024_000_000L, false), quota.Read(Values(QuotaFields.ModeLimited, 1_000_000, 1)));
        Assert.Null(quota.Problem(Values(QuotaFields.ModeLimited, int.MaxValue, 2)));
        Assert.Equal(int.MaxValue * 1024L * 1024, quota.Read(Values(QuotaFields.ModeLimited, int.MaxValue, 2)).Megabytes);
        var huge = Share(int.MaxValue * 1024L * 1024);
        Assert.Equal((long)int.MaxValue, ShareQuota.Exact(huge.QuotaMegabytes).Amount);
        Assert.Equal(huge.QuotaMegabytes, QuotaFields.For(huge, null).Read(Values(QuotaFields.ModeLimited, int.MaxValue, 2)).Megabytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"quota_value\":\"abc\"")]
    [InlineData(",\"quota_value\":-5")]
    [InlineData(",\"quota_value\":1.5")]
    public void An_unreadable_limit_is_unknown_kept_unless_the_user_chooses_and_an_explicit_choice_is_sent(string quotaJson)
    {
        using var document = JsonDocument.Parse("{\"name\":\"photo\",\"vol_path\":\"/volume1\"" + quotaJson + "}");
        var share = SharedFolder.Parse(document.RootElement)!;
        var quota = QuotaFields.For(share, null);

        Assert.False(share.QuotaKnown);
        Assert.Equal(0, ((ChoiceField)quota.Fields[0]).Initial); // "Unchanged" is the first choice and selected
        var kept = quota.Read(Values(0, 0, 1));
        Assert.True(kept.Keep);
        Assert.Null((DraftOf(share) with { QuotaMegabytes = kept.Megabytes, KeepQuota = true, Description = "x" }).ToUpdateInfo(share)!.GetValueOrDefault("share_quota"));
        var none = quota.Read(Values(1, 0, 1)); // "No limit" is the second choice when the limit is unknown
        Assert.Equal((0L, false), none);
        Assert.Equal(0L, (DraftOf(share) with { QuotaMegabytes = 0 }).ToUpdateInfo(share)!["share_quota"]);
    }

    [Fact]
    public void Unreadable_shown_flags_are_named_and_absent_ones_keep_the_measured_off()
    {
        using var document = JsonDocument.Parse("""{"name":"photo","vol_path":"/volume1","quota_value":0,"hidden":"maybe","enable_share_compress":2}""");
        var share = SharedFolder.Parse(document.RootElement)!;

        Assert.Equal(["hidden"], share.UnreadableFields);
        Assert.False(share.RecycleBin);
        Assert.True(share.Compression);
        Assert.True(share.QuotaKnown);
    }

    [Fact]
    public async Task A_folder_field_another_administrator_changed_refuses_the_edit_and_an_unsent_field_does_not()
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.Share");
        nas.On("SYNO.Core.Share", "list",
            """{"success":true,"data":{"shares":[{"name":"photo","vol_path":"/volume1","desc":"other","quota_value":500,"disable_list":false,"disable_modify":false,"disable_download":false}]}}""",
            """{"success":true,"data":{"shares":[{"name":"photo","vol_path":"/volume1","desc":"old","hidden":true,"quota_value":500,"disable_list":false,"disable_modify":false,"disable_download":false}]}}""");
        nas.On("SYNO.Core.Share", "set", """{"success":true}""");
        using var _ = transport;
        var service = new AdministrationService(transport);
        var original = Share(500) with { RecycleBin = false };
        var draft = DraftOf(original) with { Description = "new" };

        var ex = await Assert.ThrowsAsync<DsmException>(() => service.UpdateShareAsync(original, draft));
        Assert.Equal(DsmErrorKind.ConcurrentChange, ex.Kind);
        Assert.Equal("desc", ex.Detail);
        Assert.Empty(nas.For("SYNO.Core.Share", "set"));

        Assert.True(await service.UpdateShareAsync(original, draft));
        var info = Assert.Single(nas.For("SYNO.Core.Share", "set")).Params["shareinfo"];
        Assert.Contains("\"desc\":\"new\"", info);
        Assert.DoesNotContain("hidden", info);
        Assert.DoesNotContain("share_quota", info);
    }

    [Fact]
    public void A_kept_share_draft_keeps_the_users_edits_and_takes_everything_else_from_the_folder_read_again()
    {
        var before = Share(500);
        var draft = DraftOf(before) with { Description = "mine" };
        var now = Share(1000) with { Hidden = true };

        var rebased = draft.Rebase(before, now);
        var info = rebased.ToUpdateInfo(now)!;

        Assert.Equal("mine", rebased.Description);
        Assert.Equal(1000, rebased.QuotaMegabytes);
        Assert.True(rebased.Hidden);
        Assert.Equal(["name", "vol_path", "desc"], info.Keys);
    }

    [Fact]
    public void Limits_are_described_exactly()
    {
        Assert.EndsWith(" MB", SharesPanel.QuotaText(500));
        Assert.StartsWith("500", SharesPanel.QuotaText(500));
        Assert.EndsWith(" GB", SharesPanel.QuotaText(2048));
    }
}

/// <summary>Package auto-update lists are rebuilt from a fresh read; stale or unreadable choices are refused, never rewritten.</summary>
public sealed class PackageAutoUpdateRefreshTests
{
    private const string Settings = """{"success":true,"data":{"enable_autoupdate":true,"autoupdateall":false,"autoupdateimportant":false,"enable_dsm":false,"enable_email":false,"update_channel":false}}""";

    private static PackageInfo Pkg(string id, bool latest = false, bool important = false) =>
        new(id, null, "1", "running", true, true, false, string.Empty, null, null, null, false, null, [], null, null, latest, important);

    private static (FakeNas Nas, DsmTransport Transport) Setup(string list, string settings = Settings)
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.Package.Setting", "SYNO.Core.Package");
        nas.On("SYNO.Core.Package.Setting", "get", settings);
        nas.On("SYNO.Core.Package.Setting", "set", """{"success":true}""");
        nas.On("SYNO.Core.Package", "list", list);
        return (nas, transport);
    }

    [Fact]
    public async Task Another_administrators_choice_made_after_the_list_was_read_is_kept()
    {
        var (nas, transport) = Setup("""{"success":true,"data":{"packages":[{"id":"a","additional":{"autoupdate":false}},{"id":"b"},{"id":"c","additional":{"autoupdate":false,"autoupdate_important":true}}]}}""");
        using var _ = transport;

        await new PackageService(transport).SetPackageAutoUpdateAsync([Pkg("a"), Pkg("b"), Pkg("c")], "b", AutoUpdateChoice.Latest);

        var set = Assert.Single(nas.For("SYNO.Core.Package.Setting", "set"));
        Assert.Equal("""["b"]""", set.Params["packages"]);
        Assert.Equal("""["c"]""", set.Params["packages_important"]);
    }

    [Fact]
    public async Task A_target_whose_choice_changed_since_it_was_shown_is_a_conflict_and_nothing_is_sent()
    {
        var (nas, transport) = Setup("""{"success":true,"data":{"packages":[{"id":"a","additional":{"autoupdate":true}}]}}""");
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => new PackageService(transport).SetPackageAutoUpdateAsync([Pkg("a")], "a", AutoUpdateChoice.Important));

        Assert.Equal(DsmErrorKind.ConcurrentChange, ex.Kind);
        Assert.Equal("a", ex.Detail);
        Assert.Empty(nas.For("SYNO.Core.Package.Setting", "set"));
    }

    [Theory]
    [InlineData("""{"autoupdate":"maybe"}""", "autoupdate")]
    [InlineData("""{"autoupdate":false,"autoupdate_important":[1]}""", "autoupdate_important")]
    public async Task An_unreadable_per_package_flag_refuses_the_rewrite_instead_of_turning_it_off(string additional, string field)
    {
        var (nas, transport) = Setup("""{"success":true,"data":{"packages":[{"id":"x","additional":""" + additional + """},{"id":"y"}]}}""");
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => new PackageService(transport).SetPackageAutoUpdateAsync([Pkg("x"), Pkg("y")], "y", AutoUpdateChoice.Latest));

        Assert.Equal(DsmErrorKind.Decoding, ex.Kind);
        Assert.Equal(field, ex.Detail);
        Assert.Empty(nas.For("SYNO.Core.Package.Setting", "set"));
    }

    [Fact]
    public async Task A_package_no_longer_installed_is_a_conflict()
    {
        var (nas, transport) = Setup("""{"success":true,"data":{"packages":[{"id":"a"}]}}""");
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => new PackageService(transport).SetPackageAutoUpdateAsync([Pkg("a"), Pkg("gone")], "gone", AutoUpdateChoice.Latest));

        Assert.Equal(DsmErrorKind.ConcurrentChange, ex.Kind);
        Assert.Empty(nas.For("SYNO.Core.Package.Setting", "set"));
    }

    [Fact]
    public async Task A_settings_save_refuses_settings_changed_elsewhere_and_sends_fresh_lists_in_package_by_package_mode()
    {
        var (nas, transport) = Setup(
            """{"success":true,"data":{"packages":[{"id":"a","additional":{"autoupdate":true}},{"id":"b","additional":{"autoupdate_important":true}}]}}""",
            Settings);
        using var _ = transport;
        var service = new PackageService(transport);
        var baseline = await service.GetSettingsAsync();

        var stale = baseline with { NotifyEmail = true };
        var ex = await Assert.ThrowsAsync<DsmException>(() => service.SaveSettingsAsync(stale, stale with { BetaChannel = true }));
        Assert.Equal(DsmErrorKind.ConcurrentChange, ex.Kind);
        Assert.Equal("enable_email", ex.Detail);
        Assert.Empty(nas.For("SYNO.Core.Package.Setting", "set"));

        await service.SaveSettingsAsync(baseline, baseline with { BetaChannel = true });
        var set = Assert.Single(nas.For("SYNO.Core.Package.Setting", "set"));
        Assert.Equal("""["a"]""", set.Params["packages"]);
        Assert.Equal("""["b"]""", set.Params["packages_important"]);
        Assert.Equal("\"beta\"", set.Params["update_channel"]);

        await service.SaveSettingsAsync(baseline, baseline.WithMode(AutoUpdateMode.Latest));
        Assert.False(nas.For("SYNO.Core.Package.Setting", "set").Last().Params.ContainsKey("packages"));
    }
}

/// <summary>Polish and English texts of the administration write results.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class AdminWriteTextTests
{
    private static (string Pl, string En) Both(Func<string> text)
    {
        try
        {
            Strings.SetLanguage("pl");
            var pl = text();
            Strings.SetLanguage("en");
            return (pl, text());
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }

    [Fact]
    public void Unreadable_folder_fields_are_named_by_the_labels_of_the_edit_window()
    {
        var note = Both(() => Strings.SharesUnreadableNote(Strings.SharesUnreadableFieldNames(["hidden", "enable_recycle_bin"])));
        Assert.Contains("„Ukryj w Moim otoczeniu sieciowym”, „Włącz kosz”", note.Pl);
        Assert.Contains("“Hide in My Network Places”, “Enable the recycle bin”", note.En);

        var every = Both(() => Strings.SharesUnreadableFieldNames(SharedFolder.ShownFlags));
        Assert.All(SharedFolder.ShownFlags, key =>
        {
            Assert.DoesNotContain(key, every.Pl);
            Assert.DoesNotContain(key, every.En);
        });
    }

    [Fact]
    public void Every_step_state_has_its_own_line_in_both_languages_and_only_an_applied_step_says_applied()
    {
        var error = new DsmException(DsmErrorKind.ApiError, "x") { Code = 3299 };
        var lines = Enum.GetValues<AdminStepState>()
            .Select(s => Both(() => Strings.AdmStepLine(new AdminWriteStep(AdminStepKind.JoinGroup, "staff", s) { Objects = ["anna"], Error = s is AdminStepState.Rejected or AdminStepState.Unknown ? error : null })))
            .ToList();

        Assert.Equal(lines.Count, lines.Select(l => l.Pl).Distinct().Count());
        Assert.Equal(lines.Count, lines.Select(l => l.En).Distinct().Count());
        Assert.All(lines, l => Assert.Contains("staff", l.Pl));
        Assert.All(lines, l => Assert.Contains("anna", l.En));
        Assert.EndsWith(": zastosowano", lines[(int)AdminStepState.Applied].Pl);
        Assert.EndsWith(": applied", lines[(int)AdminStepState.Applied].En);
        Assert.Contains("nie wiadomo", lines[(int)AdminStepState.Unknown].Pl);
        Assert.Contains("nie ponowiono", lines[(int)AdminStepState.Unknown].Pl);
        Assert.Contains("not repeated", lines[(int)AdminStepState.Unknown].En);
        Assert.Contains("sesja", lines[(int)AdminStepState.SessionEnded].Pl);
        Assert.Contains("nie wysłano", lines[(int)AdminStepState.NotAttempted].Pl);
        Assert.Contains("NAS odrzucił", lines[(int)AdminStepState.Rejected].Pl);
    }

    [Fact]
    public void A_partial_summary_says_that_applied_changes_were_not_undone_and_names_unknown_outcomes_and_conflicts()
    {
        var partial = new AdminWriteResult(
            [new AdminWriteStep(AdminStepKind.SmbBasic, "SMB", AdminStepState.Applied), new AdminWriteStep(AdminStepKind.SmbAdvanced, "SMB", AdminStepState.Unknown)],
            AdminWriteStop.None, ["bob"]);

        var (pl, en) = Both(() => Strings.AdmResultSummary(partial));

        Assert.Contains("część", pl);
        Assert.Contains("nie cofnięto", pl);
        Assert.Contains("nie wiadomo", pl);
        Assert.Contains("ktoś inny", pl);
        Assert.Contains("not undone", en);
        Assert.Contains("unknown", en);
        Assert.Contains("someone else", en);
        var (conflictPl, conflictEn) = Both(() => Strings.AdmConflictLine(["bob"]));
        Assert.Contains("bob", conflictPl);
        Assert.Contains("bob", conflictEn);
    }

    [Fact]
    public void A_concurrent_change_names_the_fields_and_says_nothing_was_sent()
    {
        var ex = new DsmException(DsmErrorKind.ConcurrentChange, "changed") { Detail = "enable_ntlmv1_auth, wins" };

        var (pl, en) = Both(() => FileStationForm.ErrorText(ex));

        Assert.Contains("enable_ntlmv1_auth, wins", pl);
        Assert.Contains("Nic nie wysłano", pl);
        Assert.Contains("Nothing was sent", en);
        Assert.DoesNotContain("changed)", en);
    }

    [Fact]
    public void The_effective_column_shows_the_last_read_result_and_never_a_forecast_of_a_pending_edit()
    {
        var observed = new SharePermission("alice", SharePermission.UserType, null, PermissionLevel.ReadOnly, false);
        var pending = observed with { Granted = PermissionLevel.NoAccess };
        foreach (var language in new[] { "pl", "en" })
        {
            try
            {
                Strings.SetLanguage(language);
                var unchanged = SharePermissionsForm.Cells(observed, observed, byFolder: true);
                var edited = SharePermissionsForm.Cells(observed, pending, byFolder: true);

                Assert.Equal(Strings.PermLevelReadOnly, unchanged[4]);
                Assert.StartsWith(Strings.PermLevelReadOnly, edited[4]); // the server's result, not "no access"
                Assert.EndsWith(Strings.PermEffectiveBeforeChange, edited[4]);
                Assert.EndsWith(Strings.PermChangedSuffix, edited[2]);
                Assert.Contains(Strings.PermLevelNone, edited[2]);
                Assert.Contains("NAS", Strings.PermColEffectiveObserved);
                Assert.Equal(4, SharePermissionsForm.Cells(observed, pending, byFolder: false).Length);
            }
            finally
            {
                Strings.SetLanguage(null);
            }
        }
    }

    [Fact]
    public void Every_weakening_and_quota_unit_has_a_text_in_both_languages()
    {
        foreach (var weakening in Enum.GetValues<SmbWeakening>())
        {
            var (pl, en) = Both(() => Strings.SmbWeakeningText(weakening));
            Assert.NotEqual(pl, en);
            Assert.NotEqual(weakening.ToString(), en);
        }

        foreach (var unit in Enum.GetValues<QuotaUnit>())
        {
            var (pl, en) = Both(() => Strings.SharesQuotaUnits(unit));
            Assert.NotEqual(pl, en);
        }

        var (createdPl, createdEn) = Both(() => Strings.UsersCreatedMissingGroups("anna", "staff"));
        Assert.Contains("doda tylko grupy", createdPl); // a retry does not create the account a second time
        Assert.Contains("adds only the groups", createdEn);
    }
}
