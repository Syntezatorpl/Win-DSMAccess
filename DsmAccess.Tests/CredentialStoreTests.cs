using DsmAccess.Core.Networking;
using DsmAccess.Core.Session;

namespace DsmAccess.Tests;

public class CredentialStoreTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "NAS.local", 5001);
    private static readonly NasConnectionTarget Direct = NasConnectionTarget.Direct(Endpoint);
    private static readonly NasConnectionTarget QuickConnect = NasConnectionTarget.QuickConnect("My-NAS");

    private static (InMemorySecretStore Raw, CredentialStore Store) Create()
    {
        var raw = new InMemorySecretStore();
        return (raw, new CredentialStore(raw));
    }

    private static string Key(string account = "alex") => Direct.CredentialStoreKey(account);

    [Fact]
    public void Secrets_use_the_documented_services_and_keys()
    {
        var (raw, store) = Create();

        Assert.True(store.RememberPassword("alex", Direct, "pw").Succeeded);
        Assert.True(store.RememberSession("alex", Direct, new StoredDsmSession("S", "T")).Succeeded);
        Assert.True(store.RememberDeviceToken("alex", Direct, "DID").Succeeded);
        Assert.True(store.SavePinnedFingerprint(Endpoint, "AA:BB").Succeeded);

        Assert.Equal("pw", raw.Peek("math65.dsmaccess.password", "alex@https://nas.local:5001"));
        Assert.Equal("""{"sid":"S","synoToken":"T"}""", raw.Peek("math65.dsmaccess.session", "alex@https://nas.local:5001"));
        Assert.Equal("DID", raw.Peek("math65.dsmaccess.deviceToken", "alex@https://nas.local:5001"));
        Assert.Equal("AA:BB", raw.Peek("math65.dsmaccess.serverTrust", "nas.local:5001"));
    }

    [Fact]
    public void Quickconnect_targets_use_the_quickconnect_key()
    {
        var (raw, store) = Create();

        store.RememberPassword("alex", QuickConnect, "pw");

        Assert.Equal("pw", raw.Peek("math65.dsmaccess.password", "alex@quickconnect://my-nas"));
    }

    [Fact]
    public void Secrets_round_trip_and_are_scoped_by_account_and_scheme()
    {
        var (_, store) = Create();
        store.RememberPassword("alex", Direct, "pw");
        store.RememberSession("alex", Direct, new StoredDsmSession("S", null));
        store.RememberDeviceToken("alex", Direct, "DID");

        Assert.Equal("pw", store.ReadPassword("alex", Direct).Value);
        Assert.Equal(new StoredDsmSession("S", null), store.ReadSession("alex", Direct).Value);
        Assert.Equal("DID", store.ReadDeviceToken("alex", Direct).Value);

        Assert.True(store.ReadPassword("other", Direct).IsMissing);
        Assert.True(store.ReadPassword("alex", NasConnectionTarget.Direct(Endpoint with { UseHttps = false })).IsMissing);
        Assert.True(store.ReadPassword("alex", QuickConnect).IsMissing);
    }

    [Fact]
    public void Remembering_an_empty_device_token_is_refused()
    {
        var (_, store) = Create();
        Assert.False(store.RememberDeviceToken("alex", Direct, "").Succeeded);
        Assert.True(store.ReadDeviceToken("alex", Direct).IsMissing);
    }

    [Fact]
    public void A_corrupt_stored_session_is_unreadable_not_absent()
    {
        var (raw, store) = Create();
        raw.Write(CredentialStore.SessionService, Key(), "garbage");

        var read = store.ReadSession("alex", Direct);

        Assert.True(read.IsFailure);
        Assert.Equal(SecretStoreFailure.Unreadable, read.Failure);
    }

    [Fact]
    public void Write_failures_are_reported()
    {
        var (raw, store) = Create();
        raw.FailWrites = true;

        Assert.False(store.RememberPassword("alex", Direct, "pw").Succeeded);
        Assert.False(store.SavePinnedFingerprint(Endpoint, "AA").Succeeded);
        Assert.False(store.CreateTrustPolicy(Endpoint).Approve("AA"));
    }

    [Fact]
    public void Forgetting_a_session_keeps_the_password_and_the_device_token()
    {
        var (_, store) = Create();
        store.RememberPassword("alex", Direct, "pw");
        store.RememberSession("alex", Direct, new StoredDsmSession("S", null));
        store.RememberDeviceToken("alex", Direct, "DID");

        Assert.Equal(SecretStoreStatus.Success, store.ForgetSession("alex", Direct).Status);

        Assert.True(store.ReadSession("alex", Direct).IsMissing);
        Assert.Equal("pw", store.ReadPassword("alex", Direct).Value);
        Assert.Equal("DID", store.ReadDeviceToken("alex", Direct).Value);
        Assert.Equal(SecretStoreStatus.NotFound, store.ForgetSession("alex", Direct).Status);
    }

    // ------------------------------------------------------------ missing vs. failed

    [Theory]
    [InlineData(SecretStoreFailure.AccessDenied)]
    [InlineData(SecretStoreFailure.NoLogonSession)]
    [InlineData(SecretStoreFailure.SystemError)]
    public void A_denied_read_is_a_failure_and_never_reads_as_missing(SecretStoreFailure failure)
    {
        var (raw, store) = Create();
        store.RememberPassword("alex", Direct, "pw");
        raw.Fault = (op, _, _) => op == SecretStoreOperation.Read ? failure : null;

        var read = store.ReadPassword("alex", Direct);

        Assert.True(read.IsFailure);
        Assert.False(read.IsMissing);
        Assert.Equal(failure, read.Failure);
        Assert.Null(read.ValueOrDefault);
    }

    [Fact]
    public void A_failed_profile_enumeration_is_reported_not_an_empty_list()
    {
        var (raw, store) = Create();
        store.SaveProfile(new NasProfile(Guid.NewGuid(), "NAS", Direct, "alex", false));
        raw.Fault = (op, _, _) => op == SecretStoreOperation.List ? SecretStoreFailure.AccessDenied : null;

        var list = store.ListProfiles();

        Assert.False(list.Succeeded);
        Assert.Equal(SecretStoreFailure.AccessDenied, list.Failure);
    }

    [Fact]
    public void An_unreadable_profile_record_is_counted_and_skipped()
    {
        var (raw, store) = Create();
        var good = new NasProfile(Guid.NewGuid(), "NAS", Direct, "alex", false);
        store.SaveProfile(good);
        raw.Write(CredentialStore.ProfileService, Guid.NewGuid().ToString("D"), "{broken");

        var list = store.ListProfiles();

        Assert.True(list.Succeeded);
        Assert.Equal(1, list.Unreadable);
        Assert.Equal(good.Id, Assert.Single(list.Profiles).Id);
    }

    // ------------------------------------------------------------ canonical identity

    [Theory]
    [InlineData("NAS.Local", "nas.local")]
    [InlineData(" nas.local ", "nas.local")]
    [InlineData("[::1]", "::1")]
    [InlineData("0:0:0::1", "::1")]
    [InlineData("FE80::1%Eth0", "fe80::1%eth0")]
    [InlineData("bücher.example", "xn--bcher-kva.example")]
    public void Hosts_are_canonical_for_equality_and_both_store_keys(string typed, string canonical)
    {
        var endpoint = new DsmEndpoint(true, typed, 5001);
        var same = new DsmEndpoint(true, canonical, 5001);

        Assert.Equal(canonical, endpoint.Host);
        Assert.Equal(same, endpoint);
        Assert.Equal(same.GetHashCode(), endpoint.GetHashCode());
        Assert.Equal(same.TrustStoreKey, endpoint.TrustStoreKey);
        Assert.Equal(same.CredentialStoreKey("alex"), endpoint.CredentialStoreKey("alex"));
        Assert.Equal(NasConnectionTarget.Direct(same), NasConnectionTarget.Direct(endpoint));
    }

    [Fact]
    public void Ipv6_hosts_get_brackets_only_in_uris()
    {
        var endpoint = new DsmEndpoint(true, "[FE80::1]", 5001);
        Assert.Equal("fe80::1", endpoint.Host);
        Assert.Equal("https://[fe80::1]:5001", endpoint.ToString());
        Assert.Equal("fe80::1:5001", endpoint.TrustStoreKey);
        Assert.Equal("::1", (endpoint with { Host = "[::1]" }).Host);
    }

    [Fact]
    public void Signing_in_with_a_differently_cased_host_updates_the_same_profile()
    {
        var (_, store) = Create();
        var first = store.ApplySignIn(Request(NasConnectionTarget.Direct(new DsmEndpoint(true, "nas.local", 5001)), password: SecretChange.Set("pw")));

        var second = store.ApplySignIn(Request(NasConnectionTarget.Direct(new DsmEndpoint(true, "NAS.LOCAL", 5001)), password: SecretChange.Set("pw2")));

        Assert.True(first.Succeeded);
        Assert.True(second.Succeeded);
        Assert.Equal(first.Profile!.Id, second.Profile!.Id);
        Assert.Single(store.ListProfiles().Profiles);
        Assert.Equal("pw2", store.ReadPassword("alex", Direct).Value);
    }

    // ------------------------------------------------------------ ApplySignIn

    private static SignInPersistence Request(
        NasConnectionTarget? target = null, bool saveProfile = true, SecretChange? password = null, SecretChange? session = null,
        SecretChange? device = null, Guid? selected = null, string account = "alex") =>
        new(account, target ?? Direct, saveProfile, password ?? SecretChange.Remove, session ?? SecretChange.Remove, device ?? SecretChange.Remove, selected);

    private static SignInPersistence Everything() => Request(
        password: SecretChange.Set("new-pw"),
        session: SecretChange.Set(new StoredDsmSession("NEW", "T2").ToJson()),
        device: SecretChange.Set("NEW-DID"));

    private static (InMemorySecretStore Raw, CredentialStore Store, NasProfile Profile) CreateWithOldState()
    {
        var (raw, store) = Create();
        var profile = new NasProfile(Guid.NewGuid(), "Old", Direct, "alex", true);
        store.SaveProfile(profile);
        store.RememberPassword("alex", Direct, "old-pw");
        store.RememberSession("alex", Direct, new StoredDsmSession("OLD", "T1"));
        store.RememberDeviceToken("alex", Direct, "OLD-DID");
        store.SavePinnedFingerprint(Endpoint, "AA:BB");
        return (raw, store, profile);
    }

    private static Dictionary<string, string?> Snapshot(InMemorySecretStore raw, Guid profileId) => new()
    {
        ["password"] = raw.Peek(CredentialStore.PasswordService, Key()),
        ["session"] = raw.Peek(CredentialStore.SessionService, Key()),
        ["device"] = raw.Peek(CredentialStore.DeviceTokenService, Key()),
        ["profile"] = raw.Peek(CredentialStore.ProfileService, profileId.ToString("D")),
        ["pin"] = raw.Peek(CredentialStore.ServerTrustService, Endpoint.TrustStoreKey),
    };

    [Fact]
    public void All_consents_store_every_item_and_the_profile_last()
    {
        var (raw, store) = Create();
        var order = new List<string>();
        raw.Fault = (op, service, _) =>
        {
            if (op == SecretStoreOperation.Write)
            {
                order.Add(service);
            }

            return null;
        };

        var result = store.ApplySignIn(Everything());

        Assert.True(result.Succeeded);
        Assert.Equal(CredentialStore.ProfileService, order[^1]);
        Assert.Equal("new-pw", store.ReadPassword("alex", Direct).Value);
        Assert.Equal(new StoredDsmSession("NEW", "T2"), store.ReadSession("alex", Direct).Value);
        Assert.Equal("NEW-DID", store.ReadDeviceToken("alex", Direct).Value);
        var profile = Assert.Single(store.ListProfiles().Profiles);
        Assert.True(profile.RemembersPassword);
        Assert.Equal(profile.Id, result.Profile!.Id);
    }

    [Theory]
    [InlineData(CredentialStore.PasswordService)]
    [InlineData(CredentialStore.SessionService)]
    [InlineData(CredentialStore.DeviceTokenService)]
    [InlineData(CredentialStore.ProfileService)]
    public void A_failing_write_step_restores_the_previous_values(string failingService)
    {
        var (raw, store, profile) = CreateWithOldState();
        var before = Snapshot(raw, profile.Id);
        raw.Fault = (op, service, _) => op == SecretStoreOperation.Write && service == failingService ? SecretStoreFailure.AccessDenied : null;

        var result = store.ApplySignIn(Everything() with { SelectedProfileId = profile.Id, ProfileName = "Renamed" });

        Assert.Equal(CredentialChangeOutcome.RolledBack, result.Outcome);
        Assert.Equal(SecretStoreFailure.AccessDenied, result.Failure);
        raw.Fault = null;
        Assert.Equal(before, Snapshot(raw, profile.Id));
    }

    [Fact]
    public void A_failing_delete_step_restores_the_previous_values()
    {
        var (raw, store, profile) = CreateWithOldState();
        var before = Snapshot(raw, profile.Id);
        raw.Fault = (op, service, _) => op == SecretStoreOperation.Delete && service == CredentialStore.DeviceTokenService ? SecretStoreFailure.SystemError : null;

        // Unchecking everything except the profile: password and session are deleted first, then the device token fails.
        var result = store.ApplySignIn(Request(selected: profile.Id));

        Assert.Equal(CredentialChangeOutcome.RolledBack, result.Outcome);
        Assert.Equal(StoredItemKind.DeviceToken, result.FailedItem);
        raw.Fault = null;
        Assert.Equal(before, Snapshot(raw, profile.Id));
    }

    [Fact]
    public void A_failed_undo_is_reported_as_inconsistent_with_the_items()
    {
        var (raw, store, _) = CreateWithOldState();
        var passwordWrites = 0;
        raw.Fault = (op, service, _) =>
        {
            if (op == SecretStoreOperation.Write && service == CredentialStore.PasswordService && ++passwordWrites == 2)
            {
                return SecretStoreFailure.SystemError; // the undo of the password
            }

            return op == SecretStoreOperation.Write && service == CredentialStore.SessionService ? SecretStoreFailure.SystemError : null;
        };

        var result = store.ApplySignIn(Everything());

        Assert.Equal(CredentialChangeOutcome.Inconsistent, result.Outcome);
        Assert.Equal(StoredItemKind.Session, result.FailedItem);
        Assert.Equal([StoredItemKind.Password], result.Inconsistent);
    }

    [Theory]
    [InlineData(CredentialStore.PasswordService)]
    [InlineData(CredentialStore.SessionService)]
    [InlineData(CredentialStore.DeviceTokenService)]
    [InlineData(CredentialStore.ProfileService)]
    public void An_unreadable_current_state_changes_nothing(string failingService)
    {
        var (raw, store, profile) = CreateWithOldState();
        var before = Snapshot(raw, profile.Id);
        var writesBefore = raw.WriteCount;
        raw.Fault = (op, service, _) => op is SecretStoreOperation.Read or SecretStoreOperation.List && service == failingService
            ? SecretStoreFailure.AccessDenied
            : null;

        var result = store.ApplySignIn(Everything());

        Assert.Equal(CredentialChangeOutcome.NotApplied, result.Outcome);
        Assert.Equal(writesBefore, raw.WriteCount);
        raw.Fault = null;
        Assert.Equal(before, Snapshot(raw, profile.Id));
    }

    [Fact]
    public void Unchecked_options_delete_secrets_stored_earlier()
    {
        var (_, store, profile) = CreateWithOldState();

        var result = store.ApplySignIn(Request(selected: profile.Id));

        Assert.True(result.Succeeded);
        Assert.Equal([StoredItemKind.Password, StoredItemKind.Session, StoredItemKind.DeviceToken], result.Removed);
        Assert.True(store.ReadPassword("alex", Direct).IsMissing);
        Assert.True(store.ReadSession("alex", Direct).IsMissing);
        Assert.True(store.ReadDeviceToken("alex", Direct).IsMissing);
        var saved = Assert.Single(store.ListProfiles().Profiles);
        Assert.Equal(profile.Id, saved.Id);
        Assert.False(saved.RemembersPassword);
        Assert.Equal("AA:BB", store.ReadPinnedFingerprint(Endpoint).Value);
    }

    [Fact]
    public void Keep_leaves_a_stored_value_untouched()
    {
        var (_, store, profile) = CreateWithOldState();

        var result = store.ApplySignIn(Request(password: SecretChange.Keep, device: SecretChange.Keep, selected: profile.Id));

        Assert.True(result.Succeeded);
        Assert.Equal("old-pw", store.ReadPassword("alex", Direct).Value);
        Assert.Equal("OLD-DID", store.ReadDeviceToken("alex", Direct).Value);
        Assert.True(store.ReadSession("alex", Direct).IsMissing);
        Assert.True(Assert.Single(store.ListProfiles().Profiles).RemembersPassword);
    }

    [Fact]
    public void Unchecking_the_selected_profile_deletes_it_and_its_secrets()
    {
        var (_, store, profile) = CreateWithOldState();

        var result = store.ApplySignIn(Request(saveProfile: false, selected: profile.Id));

        Assert.True(result.Succeeded);
        Assert.Empty(store.ListProfiles().Profiles);
        Assert.True(store.ReadPassword("alex", Direct).IsMissing);
        Assert.Equal("AA:BB", store.ReadPinnedFingerprint(Endpoint).Value);
    }

    [Fact]
    public void Deleting_the_selected_profile_never_keeps_a_secret_without_it()
    {
        var (_, store, profile) = CreateWithOldState();

        var result = store.ApplySignIn(Request(saveProfile: false, password: SecretChange.Keep, session: SecretChange.Keep,
            device: SecretChange.Keep, selected: profile.Id));

        Assert.True(result.Succeeded);
        Assert.Empty(store.ListProfiles().Profiles);
        Assert.True(store.ReadPassword("alex", Direct).IsMissing);
        Assert.True(store.ReadSession("alex", Direct).IsMissing);
        Assert.True(store.ReadDeviceToken("alex", Direct).IsMissing);
    }

    [Fact]
    public void Without_a_saved_profile_a_typed_sign_in_keeps_an_unselected_profile_but_deletes_unchecked_secrets()
    {
        var (_, store, profile) = CreateWithOldState();

        var result = store.ApplySignIn(Request(saveProfile: false));

        Assert.True(result.Succeeded);
        var kept = Assert.Single(store.ListProfiles().Profiles);
        Assert.Equal(profile.Id, kept.Id);
        Assert.False(kept.RemembersPassword);
        Assert.True(store.ReadPassword("alex", Direct).IsMissing);
    }

    [Fact]
    public void A_secret_without_its_profile_is_refused()
    {
        var (_, store) = Create();
        Assert.Throws<ArgumentException>(() => store.ApplySignIn(Request(saveProfile: false, password: SecretChange.Set("pw"))));
    }

    [Fact]
    public void The_selected_profile_wins_over_another_profile_with_the_same_identity()
    {
        var (_, store) = Create();
        var a = new NasProfile(Guid.NewGuid(), "A", Direct, "alex", false);
        var b = new NasProfile(Guid.NewGuid(), "B", Direct, "alex", false);
        store.SaveProfile(a);
        store.SaveProfile(b);

        var result = store.ApplySignIn(Request(password: SecretChange.Set("pw"), selected: b.Id));

        Assert.Equal(b.Id, result.Profile!.Id);
        Assert.Equal("B", result.Profile.Name);
        Assert.Equal(2, store.ListProfiles().Profiles.Count);
    }

    // ------------------------------------------------------------ forget and remove

    [Fact]
    public void Forget_deletes_password_session_and_device_token_but_keeps_profile_and_pin()
    {
        var (_, store, profile) = CreateWithOldState();

        var result = store.ForgetAccountSecrets("alex", Direct);

        Assert.True(result.Succeeded);
        Assert.True(store.ReadPassword("alex", Direct).IsMissing);
        Assert.True(store.ReadSession("alex", Direct).IsMissing);
        Assert.True(store.ReadDeviceToken("alex", Direct).IsMissing);
        var kept = Assert.Single(store.ListProfiles().Profiles);
        Assert.Equal(profile.Id, kept.Id);
        Assert.False(kept.RemembersPassword);
        Assert.Equal("AA:BB", store.ReadPinnedFingerprint(Endpoint).Value);
    }

    [Fact]
    public void A_failed_forget_restores_what_was_deleted()
    {
        var (raw, store, profile) = CreateWithOldState();
        var before = Snapshot(raw, profile.Id);
        raw.Fault = (op, service, _) => op == SecretStoreOperation.Delete && service == CredentialStore.SessionService ? SecretStoreFailure.AccessDenied : null;

        var result = store.ForgetAccountSecrets("alex", Direct);

        Assert.Equal(CredentialChangeOutcome.RolledBack, result.Outcome);
        raw.Fault = null;
        Assert.Equal(before, Snapshot(raw, profile.Id));
    }

    [Fact]
    public void Removing_the_only_profile_of_a_server_deletes_secrets_pin_and_profile()
    {
        var (raw, store, profile) = CreateWithOldState();

        var result = store.RemoveProfile(profile);

        Assert.True(result.Change.Succeeded);
        Assert.Equal(PinRemoval.Removed, result.Pin);
        Assert.Empty(store.ListProfiles().Profiles);
        Assert.True(store.ReadPassword("alex", Direct).IsMissing);
        Assert.True(store.ReadSession("alex", Direct).IsMissing);
        Assert.True(store.ReadDeviceToken("alex", Direct).IsMissing);
        Assert.True(store.ReadPinnedFingerprint(Endpoint).IsMissing);
        Assert.Empty(raw.ListKeys(CredentialStore.ServerTrustService).Keys);
    }

    [Fact]
    public void Removing_one_of_two_profiles_on_the_same_server_keeps_the_shared_pin()
    {
        var (_, store) = Create();
        var alex = new NasProfile(Guid.NewGuid(), "A", Direct, "alex", true);
        var bob = new NasProfile(Guid.NewGuid(), "B", NasConnectionTarget.Direct(new DsmEndpoint(true, "nas.LOCAL", 5001)), "bob", true);
        store.SaveProfile(alex);
        store.SaveProfile(bob);
        store.RememberPassword("alex", Direct, "1");
        store.RememberPassword("bob", Direct, "2");
        store.SavePinnedFingerprint(Endpoint, "AA:BB");

        var first = store.RemoveProfile(alex);

        Assert.Equal(PinRemoval.KeptShared, first.Pin);
        Assert.Equal(1, first.SharedWith);
        Assert.Equal("AA:BB", store.ReadPinnedFingerprint(Endpoint).Value);
        Assert.Equal("2", store.ReadPassword("bob", Direct).Value);
        Assert.Equal(bob.Id, Assert.Single(store.ListProfiles().Profiles).Id);

        var second = store.RemoveProfile(bob);

        Assert.Equal(PinRemoval.Removed, second.Pin);
        Assert.True(store.ReadPinnedFingerprint(Endpoint).IsMissing);
    }

    [Fact]
    public void A_pin_is_kept_when_it_cannot_be_checked_who_else_uses_it()
    {
        var (raw, store, profile) = CreateWithOldState();
        raw.Fault = (op, _, _) => op == SecretStoreOperation.List ? SecretStoreFailure.AccessDenied : null;

        var result = store.RemoveProfile(profile);

        Assert.True(result.Change.Succeeded);
        Assert.Equal(PinRemoval.KeptUnknownUsage, result.Pin);
        Assert.Equal("AA:BB", raw.Peek(CredentialStore.ServerTrustService, Endpoint.TrustStoreKey));
    }

    [Fact]
    public void A_failed_profile_deletion_restores_its_secrets()
    {
        var (raw, store, profile) = CreateWithOldState();
        var before = Snapshot(raw, profile.Id);
        raw.Fault = (op, service, _) => op == SecretStoreOperation.Delete && service == CredentialStore.ProfileService ? SecretStoreFailure.AccessDenied : null;

        var result = store.RemoveProfile(profile);

        Assert.Equal(CredentialChangeOutcome.RolledBack, result.Change.Outcome);
        Assert.Equal(PinRemoval.NotApplicable, result.Pin);
        raw.Fault = null;
        Assert.Equal(before, Snapshot(raw, profile.Id));
    }

    [Fact]
    public void Removing_a_quickconnect_profile_leaves_certificate_pins_alone()
    {
        var (_, store) = Create();
        var profile = new NasProfile(Guid.NewGuid(), "QC", QuickConnect, "alex", true);
        store.SaveProfile(profile);
        store.RememberPassword("alex", QuickConnect, "pw");
        store.SavePinnedFingerprint(Endpoint, "AA:BB");

        var result = store.RemoveProfile(profile);

        Assert.Equal(PinRemoval.NotApplicable, result.Pin);
        Assert.True(store.ReadPassword("alex", QuickConnect).IsMissing);
        Assert.Equal("AA:BB", store.ReadPinnedFingerprint(Endpoint).Value);
    }

    // ------------------------------------------------------------ profiles

    [Fact]
    public void Profiles_round_trip_and_list_sorted_by_display_name()
    {
        var (_, store) = Create();
        var b = new NasProfile(Guid.NewGuid(), "Beta", Direct, "alex", true);
        var a = new NasProfile(Guid.NewGuid(), "alpha", QuickConnect, "alex", false);
        var unnamed = new NasProfile(Guid.NewGuid(), "  ", NasConnectionTarget.Direct(new DsmEndpoint(true, "zulu.local", 443)), "bob", false);

        Assert.True(store.SaveProfile(b).Succeeded);
        Assert.True(store.SaveProfile(a).Succeeded);
        Assert.True(store.SaveProfile(unnamed).Succeeded);

        var listed = store.ListProfiles().Profiles;
        Assert.Equal(["alpha", "Beta", "zulu.local"], listed.Select(p => p.DisplayName));
        Assert.Equal(b, listed.Single(p => p.Id == b.Id));
        Assert.Equal(NasConnectionKind.QuickConnect, listed.Single(p => p.Id == a.Id).Connection.Kind);
    }

    [Fact]
    public void Profiles_no_longer_copy_the_pin_and_ignore_a_legacy_copy()
    {
        var (raw, store) = Create();
        store.SavePinnedFingerprint(Endpoint, "AA:BB");
        var profile = new NasProfile(Guid.NewGuid(), "NAS", Direct, "alex", false);

        store.SaveProfile(profile);

        Assert.DoesNotContain("pinned", raw.Peek(CredentialStore.ProfileService, profile.Id.ToString("D")), StringComparison.OrdinalIgnoreCase);
        var legacy = NasProfile.TryParse(
            """{"id":"7E598DB5-744F-45D0-9404-8A47ECABCA4F","account":"a","connection":{"kind":"direct","host":"h","port":1},"pinnedCertificateSha256":"OLD"}""");
        Assert.NotNull(legacy);
    }

    [Fact]
    public void Profile_json_uses_the_documented_shape()
    {
        var id = Guid.Parse("7E598DB5-744F-45D0-9404-8A47ECABCA4F");
        var json = new NasProfile(id, "Studio NAS", NasConnectionTarget.Direct(new DsmEndpoint(true, "nas.local", 5001)), "alex", true).ToJson();

        Assert.Equal(
            """{"id":"7E598DB5-744F-45D0-9404-8A47ECABCA4F","name":"Studio NAS","connection":{"kind":"direct","useHTTPS":true,"host":"nas.local","port":5001},"account":"alex","remembersPassword":true}""",
            json);
        Assert.Contains("""{"kind":"quickConnect","quickConnectID":"My-NAS"}""", new NasProfile(id, "n", QuickConnect, "a", false).ToJson());
    }

    [Fact]
    public void Legacy_flat_profiles_are_read()
    {
        var profile = NasProfile.TryParse(
            """{"id":"7E598DB5-744F-45D0-9404-8A47ECABCA4F","name":"Old","host":"nas.local","port":5000,"useHTTPS":false,"account":"alex"}""");

        Assert.NotNull(profile);
        Assert.Equal(NasConnectionTarget.Direct(new DsmEndpoint(false, "nas.local", 5000)), profile.Connection);
        Assert.False(profile.RemembersPassword);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("{}")]
    [InlineData("""{"id":"x","account":"a","connection":{"kind":"direct","host":"h","port":1}}""")]
    [InlineData("""{"id":"7E598DB5-744F-45D0-9404-8A47ECABCA4F","account":"a","connection":{"kind":"direct","host":"h","port":70000}}""")]
    [InlineData("""{"id":"7E598DB5-744F-45D0-9404-8A47ECABCA4F","account":"a","connection":{"kind":"quickConnect","quickConnectID":"bad.id"}}""")]
    public void Unusable_profiles_are_skipped(string json)
    {
        Assert.Null(NasProfile.TryParse(json));
    }
}

/// <summary>
/// Round trips against the real Windows Credential Manager, using a unique service that is cleaned up afterwards. The end-to-end test
/// maps the CredentialStore services to unique test services (<see cref="IsolatedServices"/>), so no real "math65.dsmaccess.*" item is touched.
/// </summary>
public sealed class CredentialManagerSecretStoreTests : IDisposable
{
    private readonly string _service = "dsmaccess.tests." + Guid.NewGuid().ToString("N");
    private readonly CredentialManagerSecretStore _store = new();

    public void Dispose()
    {
        foreach (var key in _store.ListKeys(_service).Keys)
        {
            _store.Delete(_service, key);
        }

        foreach (var service in IsolatedServices.All)
        {
            var isolated = IsolatedServices.Name(_service, service);
            foreach (var key in _store.ListKeys(isolated).Keys)
            {
                _store.Delete(isolated, key);
            }
        }
    }

    [Fact]
    public void Write_read_overwrite_and_delete_report_missing_items_as_not_found()
    {
        if (!CredentialManagerSecretStore.IsSupported)
        {
            return;
        }

        const string key = "alex@https://nas.local:5001";
        Assert.Equal(SecretStoreStatus.NotFound, _store.Read(_service, key).Status);
        Assert.True(_store.Write(_service, key, "pässwörd ✓ 密码", "test").Succeeded);
        Assert.Equal("pässwörd ✓ 密码", _store.Read(_service, key).Value);
        Assert.True(_store.Write(_service, key, "second").Succeeded);
        Assert.Equal("second", _store.Read(_service, key).Value);
        Assert.Equal(SecretStoreStatus.Success, _store.Delete(_service, key).Status);
        Assert.Equal(SecretStoreStatus.NotFound, _store.Read(_service, key).Status);
        Assert.Equal(SecretStoreStatus.NotFound, _store.Delete(_service, key).Status);
    }

    [Fact]
    public void Lists_only_keys_of_the_requested_service_and_an_empty_service_is_not_a_failure()
    {
        if (!CredentialManagerSecretStore.IsSupported)
        {
            return;
        }

        var empty = _store.ListKeys(_service + ".empty");
        Assert.True(empty.Succeeded);
        Assert.Empty(empty.Keys);

        Assert.True(_store.Write(_service, "one", "1").Succeeded);
        Assert.True(_store.Write(_service, "two", "2").Succeeded);
        Assert.True(_store.Write(_service + "x", "three", "3").Succeeded);
        try
        {
            Assert.Equal(["one", "two"], _store.ListKeys(_service).Keys.Order());
        }
        finally
        {
            _store.Delete(_service + "x", "three");
        }
    }

    [Fact]
    public void Values_above_the_credential_blob_limit_are_refused()
    {
        if (!CredentialManagerSecretStore.IsSupported)
        {
            return;
        }

        var refused = _store.Write(_service, "big", new string('x', CredentialManagerSecretStore.MaxBlobSize + 1));
        Assert.Equal(SecretStoreFailure.TooLarge, refused.Failure);
        Assert.True(_store.Read(_service, "big").IsMissing);
        Assert.True(_store.Write(_service, "max", new string('x', CredentialManagerSecretStore.MaxBlobSize)).Succeeded);
    }

    [Fact]
    public void An_empty_value_is_stored_and_read_back_as_empty()
    {
        if (!CredentialManagerSecretStore.IsSupported)
        {
            return;
        }

        Assert.True(_store.Write(_service, "empty", string.Empty).Succeeded);
        Assert.Equal(string.Empty, _store.Read(_service, "empty").Value);
    }

    [Fact]
    public void The_credential_store_works_end_to_end_on_credential_manager()
    {
        if (!CredentialManagerSecretStore.IsSupported)
        {
            return;
        }

        var endpoint = new DsmEndpoint(true, "tests-" + Guid.NewGuid().ToString("N") + ".invalid", 5001);
        var target = NasConnectionTarget.Direct(endpoint);
        // The CredentialStore services are mapped to unique test services, so no item under the real "math65.dsmaccess.*" names is
        // created, read or deleted and the real saved profiles are not listed.
        var store = new CredentialStore(new IsolatedServices(_store, _service));
        Guid? profileId = null;
        try
        {
            Assert.True(store.SavePinnedFingerprint(endpoint, "AA:BB").Succeeded);
            var applied = store.ApplySignIn(new SignInPersistence("alex", target, true, SecretChange.Set("pw"),
                SecretChange.Set(new StoredDsmSession("S", "T").ToJson()), SecretChange.Set("DID")));
            Assert.True(applied.Succeeded);
            profileId = applied.Profile!.Id;

            Assert.Equal("pw", store.ReadPassword("alex", target).Value);
            Assert.Equal(new StoredDsmSession("S", "T"), store.ReadSession("alex", target).Value);
            Assert.Equal("DID", store.ReadDeviceToken("alex", target).Value);
            Assert.Contains(store.ListProfiles().Profiles, p => p.Id == profileId);
        }
        finally
        {
            if (profileId is { } id && store.ListProfiles().Profiles.FirstOrDefault(p => p.Id == id) is { } saved)
            {
                store.RemoveProfile(saved);
            }

            store.ForgetPinnedFingerprint(endpoint);
            store.ForgetAccountSecrets("alex", target);
        }

        Assert.True(store.ReadPassword("alex", target).IsMissing);
        Assert.True(store.ReadPinnedFingerprint(endpoint).IsMissing);
        Assert.DoesNotContain(store.ListProfiles().Profiles, p => p.Id == profileId);
    }
}

/// <summary>Secret store that prefixes every service name, so a test using the real Credential Manager never touches real items.</summary>
internal sealed class IsolatedServices(ISecretStore inner, string prefix) : ISecretStore
{
    public static readonly string[] All =
    [
        CredentialStore.PasswordService, CredentialStore.SessionService, CredentialStore.DeviceTokenService,
        CredentialStore.ServerTrustService, CredentialStore.ProfileService,
    ];

    public static string Name(string prefix, string service) => prefix + "." + service;

    public SecretRead Read(string service, string key) => inner.Read(Name(prefix, service), key);

    public SecretWrite Write(string service, string key, string value, string? comment = null) => inner.Write(Name(prefix, service), key, value, comment);

    public SecretWrite Delete(string service, string key) => inner.Delete(Name(prefix, service), key);

    public SecretList ListKeys(string service) => inner.ListKeys(Name(prefix, service));
}
