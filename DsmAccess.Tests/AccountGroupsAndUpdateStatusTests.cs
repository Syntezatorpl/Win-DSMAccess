using System.Text.Json;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Session;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// Failures found on a real NAS (DSM 7.4.1-90080). The DSM answers here are the shapes measured
/// there (names and kinds from the logging proxy, values invented): the account list without groups, the group members, the update status
/// read in DSM's own client, and the error codes 103 and 402. The texts are compared in a given interface language, so the class shares
/// the collection of the other classes that switch it.
/// </summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class AccountGroupsAndUpdateStatusTests
{
    private const string User = "SYNO.Core.User";
    private const string Group = "SYNO.Core.Group";
    private const string Member = "SYNO.Core.Group.Member";

    /// <summary>Measured: <c>SYNO.Core.User list</c> v1 answers description, email, expired and name only, although groups were asked for.</summary>
    private const string UsersWithoutGroups = """
        {"success":true,"data":{"offset":0,"total":3,"users":[
          {"description":"","email":"","expired":"normal","name":"anna"},
          {"description":"System default user","email":"","expired":"now","name":"admin"},
          {"description":"","email":"","expired":"normal","name":"nowy"}]}}
        """;

    private const string Groups = """
        {"success":true,"data":{"offset":0,"total":3,"groups":[
          {"description":"","name":"administrators"},{"description":"","name":"http"},{"description":"","name":"users"}]}}
        """;

    private static readonly Dictionary<string, string[]> Members = new()
    {
        ["administrators"] = ["admin", "nowy"],
        ["http"] = [],
        ["users"] = ["admin", "anna", "nowy"],
    };

    private static HttpResponseMessage MembersOf(RecordedRequest request) =>
        FakeNas.Json(JsonSerializer.Serialize(new { success = true, data = new { users = Members[request.Params["group"].Trim('"')].Select(n => new { name = n }) } }));

    private static (FakeNas Nas, AdministrationService Service) Setup()
    {
        var (nas, transport) = AdminWriteFixture.Setup(User, Group, Member);
        return (nas, new AdministrationService(transport));
    }

    // ---------------------------------------------------------------- account list and memberships

    [Fact]
    public async Task A_user_list_without_groups_takes_the_groups_from_the_members_of_every_group()
    {
        var (nas, service) = Setup();
        nas.On(User, "list", UsersWithoutGroups);
        nas.On(Group, "list", Groups);
        nas.OnFunc(Member, "list", MembersOf);

        var users = await service.ListUsersAsync();

        var nowy = Assert.Single(users, u => u.Name == "nowy");
        Assert.True(nowy.MembershipKnown);
        Assert.True(nowy.IsAdministrator); // before: "no" for every account
        Assert.Equal(["administrators", "users"], nowy.Groups);
        var anna = Assert.Single(users, u => u.Name == "anna");
        Assert.True(anna.MembershipKnown);
        Assert.False(anna.IsAdministrator);
        Assert.Equal(["users"], anna.Groups);
        Assert.Equal(3, nas.For(Member, "list").Count());
    }

    [Fact]
    public async Task A_user_list_that_carries_groups_reads_no_group_members()
    {
        var (nas, service) = Setup();
        nas.On(User, "list", """{"success":true,"data":{"users":[{"name":"anna","groups":["users"]},{"name":"root","groups":["administrators","users"]}]}}""");

        var users = await service.ListUsersAsync();

        Assert.All(users, u => Assert.True(u.MembershipKnown));
        Assert.True(Assert.Single(users, u => u.Name == "root").IsAdministrator);
        Assert.Empty(nas.For(Group, "list"));
        Assert.Empty(nas.For(Member, "list"));
    }

    [Fact]
    public async Task One_unreadable_group_leaves_every_membership_unknown_never_none()
    {
        var (nas, service) = Setup();
        nas.On(User, "list", UsersWithoutGroups);
        nas.On(Group, "list", Groups);
        nas.OnFunc(Member, "list", r => r.Params["group"].Trim('"') == "http" ? AdminWriteFixture.Fail("code") : MembersOf(r));

        var users = await service.ListUsersAsync();

        Assert.All(users, u => Assert.False(u.MembershipKnown));
    }

    [Fact]
    public async Task A_failed_group_list_leaves_the_membership_unknown_and_a_session_end_propagates()
    {
        var (nas, service) = Setup();
        nas.On(User, "list", UsersWithoutGroups);
        nas.On(Group, "list", """{"success":false,"error":{"code":3299}}""");

        Assert.All(await service.ListUsersAsync(), u => Assert.False(u.MembershipKnown));

        var (ended, endedService) = Setup();
        ended.On(User, "list", UsersWithoutGroups);
        ended.On(Group, "list", """{"success":false,"error":{"code":119}}""");
        var ex = await Assert.ThrowsAsync<DsmException>(() => endedService.ListUsersAsync());
        Assert.Equal(DsmErrorKind.SessionExpired, ex.Kind);
    }

    [Fact]
    public async Task A_new_account_in_a_group_is_complete_when_the_groups_come_from_the_members()
    {
        // The case seen on a real NAS: DSM applied the membership, the account list carried no groups, and the program said the group was still missing.
        var (nas, service) = Setup();
        nas.On(User, "create", """{"success":true,"data":{"name":"nowy","uid":1031}}""");
        nas.On(Member, "change", """{"success":true}""");
        nas.On(User, "list", UsersWithoutGroups);
        nas.On(Group, "list", Groups);
        nas.OnFunc(Member, "list", MembersOf);
        var draft = new UserDraft("nowy", "pw-123456789", "", "", ["administrators"]);

        var result = await service.CreateAccountAsync(draft);
        var followUp = AccountCreationFollowUp.From(draft, result, await service.ListUsersAsync());

        Assert.Equal(AccountCreationState.Created, followUp.State);
        Assert.Empty(followUp.RemainingGroups);
        Assert.False(followUp.MayJoinRemainingGroups);
    }

    [Theory]
    [InlineData(true, new string[0])]
    [InlineData(false, new[] { "administrators" })]
    public async Task An_account_whose_groups_were_not_read_is_judged_by_its_join_steps(bool joined, string[] remaining)
    {
        var (nas, service) = Setup();
        nas.On(User, "create", """{"success":true,"data":{"name":"nowy","uid":1031}}""");
        nas.OnFunc(Member, "change", _ => joined ? AdminWriteFixture.Ok : AdminWriteFixture.Fail("code"));
        nas.On(User, "list", UsersWithoutGroups); // no group route: the groups stay unknown
        var draft = new UserDraft("nowy", "pw-123456789", "", "", ["administrators"]);

        var result = await service.CreateAccountAsync(draft);
        var accounts = await service.ListUsersAsync();
        Assert.False(Assert.Single(accounts, u => u.Name == "nowy").MembershipKnown);
        var followUp = AccountCreationFollowUp.From(draft, result, accounts);

        Assert.Equal(AccountCreationState.Created, followUp.State);
        Assert.Equal(remaining, followUp.RemainingGroups);
    }

    [Theory]
    [InlineData("pl", "nieznane")]
    [InlineData("en", "unknown")]
    public void The_account_list_shows_unknown_membership_as_unknown_not_as_no(string language, string unknown)
    {
        NavigationRig.InLanguage(language, () =>
        {
            var notRead = new DsmUser("anna", null, null, "normal", [], false) { MembershipKnown = false };
            Assert.Equal(unknown, UsersPanel.AdministratorText(notRead));
            Assert.Equal(unknown, UsersPanel.GroupsText(notRead));

            var admin = new DsmUser("nowy", null, null, "normal", ["administrators", "users"], true);
            Assert.Equal(Strings.Yes, UsersPanel.AdministratorText(admin));
            Assert.Equal("administrators, users", UsersPanel.GroupsText(admin));
            Assert.Equal(Formatters.Dash, UsersPanel.GroupsText(new DsmUser("x", null, null, "normal", [], false)));
        });
    }

    // ---------------------------------------------------------------- DSM update

    /// <summary>Measured in DSM's own client (values invented): Update 2 downloaded by DSM's automatic download.</summary>
    private const string StagedStatus = """
        {"success":true,"data":{"allow_upgrade":true,"patch_info":{"buildnumber":90080,"reboot":"now","restart_all":false,"restart_pkgs":[],
          "restart_servs":[],"restart_some":true,"smallfixnumber":2,"type":"smallupdate","unique":"synology_r1000_923+","upgradetype":"smallupdate"},
          "status":"ready_upgrade","target":"update"}}
        """;

    [Fact]
    public async Task The_update_status_of_an_update_dsm_downloaded_is_read_as_measured()
    {
        using var rig = new UpgradeRig();
        rig.Nas.On(UpgradeRig.Upgrade, "status", StagedStatus);

        var staged = await rig.Service.ReadStagedUpdateAsync();

        Assert.True(staged.IsReady);
        Assert.Equal("smallupdate", staged.Type);
        Assert.Equal(90080, staged.BuildNumber);
        Assert.Equal(2, staged.SmallFixNumber);
        Assert.Equal("now", staged.Reboot);
        Assert.True(staged.AllowUpgrade);
        Assert.Single(rig.Nas.For(UpgradeRig.Upgrade, "status"));
        Assert.Empty(rig.Nas.For(UpgradeRig.Upgrade, "start")); // a read only

        using var other = new UpgradeRig();
        other.Nas.On(UpgradeRig.Upgrade, "status", """{"success":true,"data":{"status":"none"}}""");
        var none = await other.Service.ReadStagedUpdateAsync();
        Assert.False(none.IsReady);
        Assert.Null(none.Type);
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void A_download_refused_with_103_and_an_unreachable_nas_get_their_own_texts(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            var noMethod = new DsmException(DsmErrorKind.ApiError, "x") { Code = 103 };
            Assert.Equal(Strings.UpdOnlineDownloadUnavailable, UpdatePanel.OnlineFailureText(noMethod, download: true));
            Assert.Contains("103", Strings.UpdOnlineDownloadUnavailable, StringComparison.Ordinal);

            // The same code from the check is not about the download.
            Assert.Equal(Strings.UpdOnlineFailed(AdminText.Reason(noMethod)), UpdatePanel.OnlineFailureText(noMethod, download: false));

            var unreachable = new DsmException(DsmErrorKind.Network, "x");
            var text = UpdatePanel.OnlineFailureText(unreachable, download: false);
            Assert.Equal(Strings.UpdOnlineUnreachable(AdminText.Reason(unreachable)), text);
            Assert.DoesNotContain(".pat", text, StringComparison.Ordinal); // a file could not reach that NAS either

            Assert.Equal(Strings.UpdOnlineUnsupported, UpdatePanel.OnlineFailureText(new DsmException(DsmErrorKind.UnsupportedApi, "x"), download: true));
        });
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void An_update_dsm_already_downloaded_is_not_offered_for_download_and_the_panel_says_where_to_install_it(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            using var rig = new UpgradeRig();
            var session = new AppSession(new CredentialStore(new InMemorySecretStore()), rig.Transport, new DsmAuthenticationService(rig.Transport),
                NasConnectionTarget.Direct(rig.Transport.Endpoint), "tester", false);
            using var panel = new UpdatePanel(session);
            var offer = new OnlineUpdate(true, "DSM 7.4.1-90080 Update 2", null);

            panel.ApplyOnlineCheck(offer, null); // the status could not be read: as before
            Assert.True(panel.DownloadEnabled);

            panel.ApplyOnlineCheck(offer, new DsmStagedUpdate("ready_upgrade", true, "smallupdate", 90080, 2, "now"));
            Assert.False(panel.DownloadEnabled);
            Assert.Contains(Strings.UpdOnlineStagedNote, panel.ShownInformation, StringComparison.Ordinal);
            Assert.Contains(Strings.UpdOnlineStagedNote, panel.ShownStatus, StringComparison.Ordinal);

            panel.ApplyOnlineCheck(offer, new DsmStagedUpdate("none", null, null, null, null, null));
            Assert.True(panel.DownloadEnabled);
            Assert.DoesNotContain(Strings.UpdOnlineStagedNote, panel.ShownInformation, StringComparison.Ordinal);
        });
    }

    // ---------------------------------------------------------------- Virtual Machine Manager

    [Theory]
    [InlineData("pl", "402")]
    [InlineData("en", "402")]
    public void A_guest_list_refused_with_402_is_explained_and_other_errors_keep_the_generic_text(string language, string code)
    {
        NavigationRig.InLanguage(language, () =>
        {
            Assert.Equal(Strings.VmListRefused, VmmForm.LoadFailureReason(new DsmException(DsmErrorKind.ApiError, "x") { Code = 402 }));
            Assert.Contains(code, Strings.VmListRefused, StringComparison.Ordinal);
            Assert.Null(VmmForm.LoadFailureReason(new DsmException(DsmErrorKind.ApiError, "x") { Code = 401 }));
            Assert.Null(VmmForm.LoadFailureReason(new DsmException(DsmErrorKind.Network, "x")));
        });
    }
}
