using DsmAccess.Core.Networking;
using DsmAccess.Core.Security;

namespace DsmAccess.Core.Session;

/// <summary>The items <see cref="CredentialStore"/> keeps; each has its own consent and lifetime.</summary>
public enum StoredItemKind
{
    Profile,
    Password,
    Session,
    DeviceToken,
    CertificatePin,
}

/// <summary>Result of reading one item: found (with value), missing, or failed (unknown state).</summary>
public readonly record struct StoreRead<T>(SecretStoreStatus Status, T? Value, SecretStoreFailure Failure = SecretStoreFailure.None, int ErrorCode = 0)
{
    public bool Found => Status == SecretStoreStatus.Success;
    public bool IsMissing => Status == SecretStoreStatus.NotFound;
    public bool IsFailure => Status == SecretStoreStatus.Failed;

    /// <summary>The value when found; otherwise default. Use only where a failure was handled or does not matter.</summary>
    public T? ValueOrDefault => Found ? Value : default;
}

/// <summary>What one sign-in asks for a stored item: leave it, store this value, or delete it.</summary>
public readonly record struct SecretChange(SecretChangeKind Kind, string? Value = null)
{
    // The value is a password, a session or a device token: it is never printed.
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Kind = ").Append(Kind).Append(", Value = ").Append(Value is null ? "(none)" : Networking.SecretRedaction.Mask);
        return true;
    }

    public static readonly SecretChange Keep = new(SecretChangeKind.Keep);
    public static readonly SecretChange Remove = new(SecretChangeKind.Remove);
    public static SecretChange Set(string value) => new(SecretChangeKind.Set, value ?? throw new ArgumentNullException(nameof(value)));
}

public enum SecretChangeKind
{
    Keep,
    Set,
    Remove,
}

/// <summary>
/// The user's independent choices after a sign-in: save the profile, the password, the resumable session and the trusted-device
/// token. <see cref="SaveProfile"/> must be true whenever a secret is set, so every stored secret can be found and deleted again.
/// </summary>
public sealed record SignInPersistence(
    string Account,
    NasConnectionTarget Target,
    bool SaveProfile,
    SecretChange Password,
    SecretChange Session,
    SecretChange DeviceToken,
    Guid? SelectedProfileId = null,
    string? ProfileName = null);

/// <summary>How a multi-item change ended.</summary>
public enum CredentialChangeOutcome
{
    /// <summary>Every requested change was made.</summary>
    Applied,

    /// <summary>Reading the current state failed, so nothing was changed.</summary>
    NotApplied,

    /// <summary>A step failed and every earlier step was undone: the previous state is back.</summary>
    RolledBack,

    /// <summary>A step failed and undoing an earlier step failed too: <see cref="CredentialChangeResult.Inconsistent"/> lists the items.</summary>
    Inconsistent,
}

/// <summary>Outcome of a multi-item change, with enough detail for an actionable message.</summary>
public sealed record CredentialChangeResult(
    CredentialChangeOutcome Outcome,
    StoredItemKind? FailedItem = null,
    SecretStoreFailure Failure = SecretStoreFailure.None,
    int ErrorCode = 0,
    IReadOnlyList<StoredItemKind>? Inconsistent = null,
    NasProfile? Profile = null)
{
    public bool Succeeded => Outcome == CredentialChangeOutcome.Applied;

    /// <summary>Items stored after the change (for the confirmation message); empty unless <see cref="Succeeded"/>.</summary>
    public IReadOnlyList<StoredItemKind> Stored { get; init; } = [];

    /// <summary>Items deleted by the change (they existed before); empty unless <see cref="Succeeded"/>.</summary>
    public IReadOnlyList<StoredItemKind> Removed { get; init; } = [];
}

/// <summary>What happened to the certificate pin of a deleted direct profile.</summary>
public enum PinRemoval
{
    /// <summary>QuickConnect profile, or no pin was stored.</summary>
    NotApplicable,
    Removed,

    /// <summary>Another saved profile uses the same host and port, so the pin stays.</summary>
    KeptShared,

    /// <summary>The profile list could not be read, so it is unknown whether another profile uses the pin; it stays.</summary>
    KeptUnknownUsage,

    /// <summary>The profile is gone but deleting the pin failed.</summary>
    Failed,
}

public sealed record ProfileRemovalResult(CredentialChangeResult Change, PinRemoval Pin, int SharedWith = 0);

/// <summary>Saved profiles; <see cref="Failure"/> is set when the list itself could not be read (it is then not "no profiles").</summary>
public sealed record ProfileList(IReadOnlyList<NasProfile> Profiles, int Unreadable = 0, SecretStoreFailure? Failure = null, int ErrorCode = 0)
{
    public bool Succeeded => Failure is null;
}

/// <summary>
/// Persistence of the sign-in data on top of an <see cref="ISecretStore"/> (Windows Credential Manager in production): profile, password,
/// resumable session, trusted-device token, and the pinned certificate fingerprint per (host, port). Service names keep the macOS schema.
/// <para>
/// Lifecycle: every read distinguishes missing from failed; a change of several items (<see cref="ApplySignIn"/>,
/// <see cref="ForgetAccountSecrets"/>, <see cref="RemoveProfile"/>) first reads the current state of every item it touches (any read failure
/// changes nothing), then applies the steps in order and, if a step fails, writes the previous values back. The profile record is written
/// or deleted last. Profile identity is the canonical target (<see cref="DsmEndpoint.CanonicalHost"/>) plus the exact account name.
/// </para>
/// </summary>
public sealed class CredentialStore
{
    public const string PasswordService = "math65.dsmaccess.password";
    public const string SessionService = "math65.dsmaccess.session";
    public const string DeviceTokenService = "math65.dsmaccess.deviceToken";
    public const string ServerTrustService = "math65.dsmaccess.serverTrust";
    public const string ProfileService = "math65.dsmaccess.profile";

    private readonly ISecretStore _store;

    public CredentialStore(ISecretStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    // ---------------------------------------------------------------- single items

    public StoreRead<string> ReadPassword(string account, NasConnectionTarget target) => AsString(_store.Read(PasswordService, target.CredentialStoreKey(account)));

    public SecretWrite RememberPassword(string account, NasConnectionTarget target, string password) =>
        _store.Write(PasswordService, target.CredentialStoreKey(account), password, "DSM Access - password");


    /// <summary>A stored value that is not a session blob reads as <see cref="SecretStoreFailure.Unreadable"/>, not as missing.</summary>
    public StoreRead<StoredDsmSession> ReadSession(string account, NasConnectionTarget target)
    {
        var raw = _store.Read(SessionService, target.CredentialStoreKey(account));
        if (!raw.Found)
        {
            return new(raw.Status, null, raw.Failure, raw.ErrorCode);
        }

        return StoredDsmSession.TryParse(raw.Value) is { } session
            ? new(SecretStoreStatus.Success, session)
            : new(SecretStoreStatus.Failed, null, SecretStoreFailure.Unreadable);
    }

    public SecretWrite RememberSession(string account, NasConnectionTarget target, StoredDsmSession session) =>
        _store.Write(SessionService, target.CredentialStoreKey(account), session.ToJson(), "DSM Access - session");

    public SecretWrite ForgetSession(string account, NasConnectionTarget target) => _store.Delete(SessionService, target.CredentialStoreKey(account));

    public StoreRead<string> ReadDeviceToken(string account, NasConnectionTarget target)
    {
        var read = AsString(_store.Read(DeviceTokenService, target.CredentialStoreKey(account)));
        return read is { Found: true, Value.Length: 0 } ? new(SecretStoreStatus.NotFound, null) : read;
    }

    public SecretWrite RememberDeviceToken(string account, NasConnectionTarget target, string deviceToken) =>
        string.IsNullOrEmpty(deviceToken)
            ? SecretWrite.Fail(SecretStoreFailure.Unreadable)
            : _store.Write(DeviceTokenService, target.CredentialStoreKey(account), deviceToken, "DSM Access - trusted device");


    // ---------------------------------------------------------------- pinned certificates (host, port)

    public StoreRead<string> ReadPinnedFingerprint(DsmEndpoint endpoint) => AsString(_store.Read(ServerTrustService, endpoint.TrustStoreKey));

    public SecretWrite SavePinnedFingerprint(DsmEndpoint endpoint, string fingerprint) =>
        _store.Write(ServerTrustService, endpoint.TrustStoreKey, fingerprint, "DSM Access - pinned certificate");

    public SecretWrite ForgetPinnedFingerprint(DsmEndpoint endpoint) => _store.Delete(ServerTrustService, endpoint.TrustStoreKey);

    /// <summary>
    /// Creates a trust policy preloaded with the stored pin; approvals are persisted here. An unreadable pin is treated as no pin: the
    /// certificate is then shown to the user again instead of being trusted, which is the safe direction.
    /// </summary>
    public ServerTrustPolicy CreateTrustPolicy(DsmEndpoint endpoint, TrustPromptCallback? prompt = null) =>
        new(endpoint, ReadPinnedFingerprint(endpoint).ValueOrDefault, fingerprint => SavePinnedFingerprint(endpoint, fingerprint).Succeeded, prompt);

    // ---------------------------------------------------------------- profiles

    public ProfileList ListProfiles()
    {
        var keys = _store.ListKeys(ProfileService);
        if (!keys.Succeeded)
        {
            return new ProfileList([], 0, keys.Failure, keys.ErrorCode);
        }

        var profiles = new List<NasProfile>();
        var unreadable = 0;
        foreach (var key in keys.Keys)
        {
            var read = _store.Read(ProfileService, key);
            if (read.IsMissing)
            {
                continue; // deleted between the enumeration and the read
            }

            if (read.IsFailure)
            {
                return new ProfileList([], 0, read.Failure, read.ErrorCode);
            }

            if (NasProfile.TryParse(read.Value) is { } profile)
            {
                profiles.Add(profile);
            }
            else
            {
                unreadable++;
            }
        }

        return new ProfileList(profiles.OrderBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Id).ToList(), unreadable);
    }

    public SecretWrite SaveProfile(NasProfile profile) =>
        _store.Write(ProfileService, ProfileKey(profile.Id), profile.ToJson(), "DSM Access - profile");

    /// <summary>The profile with this identity: the preferred id when it matches, otherwise the first match by name order.</summary>
    public static NasProfile? FindProfile(IEnumerable<NasProfile> profiles, NasConnectionTarget target, string account, Guid? preferredId = null)
    {
        var matches = profiles.Where(p => p.Matches(target, account)).ToList();
        return matches.FirstOrDefault(p => p.Id == preferredId) ?? matches.FirstOrDefault();
    }

    // ---------------------------------------------------------------- lifecycle operations

    /// <summary>
    /// Makes the stored data of (account, target) match the user's choices after a successful sign-in, as one recoverable change.
    /// The profile is resolved by identity (the selected one first) and written last; if <see cref="SignInPersistence.SaveProfile"/> is
    /// false, the selected profile of this identity is deleted (a profile that was not selected stays, with its password flag updated).
    /// </summary>
    public CredentialChangeResult ApplySignIn(SignInPersistence request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.SaveProfile && (request.Password.Kind == SecretChangeKind.Set || request.Session.Kind == SecretChangeKind.Set
                || request.DeviceToken.Kind == SecretChangeKind.Set))
        {
            throw new ArgumentException("A secret can be stored only together with its profile.", nameof(request));
        }

        var profiles = ListProfiles();
        if (!profiles.Succeeded)
        {
            return new CredentialChangeResult(CredentialChangeOutcome.NotApplied, StoredItemKind.Profile, profiles.Failure!.Value, profiles.ErrorCode);
        }

        var existing = FindProfile(profiles.Profiles, request.Target, request.Account, request.SelectedProfileId);
        var removesSelected = !request.SaveProfile && existing is not null && existing.Id == request.SelectedProfileId;

        // Deleting the selected profile deletes its secrets too, so no secret is left without a profile to find and delete it by.
        SecretChange Effective(SecretChange change) => removesSelected ? SecretChange.Remove : change;

        var key = request.Target.CredentialStoreKey(request.Account);
        var steps = new List<Step>
        {
            Step.For(StoredItemKind.Password, PasswordService, key, Effective(request.Password)),
            Step.For(StoredItemKind.Session, SessionService, key, Effective(request.Session)),
            Step.For(StoredItemKind.DeviceToken, DeviceTokenService, key, Effective(request.DeviceToken)),
        };

        // The password flag of the profile follows what will be stored, so it needs the current password state first.
        var passwordNow = _store.Read(PasswordService, key);
        if (passwordNow.IsFailure)
        {
            return new CredentialChangeResult(CredentialChangeOutcome.NotApplied, StoredItemKind.Password, passwordNow.Failure, passwordNow.ErrorCode);
        }

        var remembersPassword = Effective(request.Password).Kind switch
        {
            SecretChangeKind.Set => true,
            SecretChangeKind.Remove => false,
            _ => passwordNow.Found,
        };

        NasProfile? saved = null;
        if (request.SaveProfile)
        {
            saved = new NasProfile(existing?.Id ?? Guid.NewGuid(), request.ProfileName ?? existing?.Name ?? string.Empty, request.Target,
                request.Account, remembersPassword);
            steps.Add(Step.For(StoredItemKind.Profile, ProfileService, ProfileKey(saved.Id), SecretChange.Set(saved.ToJson())));
        }
        else if (removesSelected && existing is not null)
        {
            steps.Add(Step.For(StoredItemKind.Profile, ProfileService, ProfileKey(existing.Id), SecretChange.Remove));
        }
        else if (existing is not null && existing.RemembersPassword != remembersPassword)
        {
            var updated = existing with { RemembersPassword = remembersPassword };
            steps.Add(Step.For(StoredItemKind.Profile, ProfileService, ProfileKey(existing.Id), SecretChange.Set(updated.ToJson())));
        }

        return Run(steps) with { Profile = saved };
    }

    /// <summary>
    /// "Zapomnij dane logowania": deletes the password, the stored session and the trusted-device token of (account, target) as one
    /// recoverable change, and clears the password flag of its profile. The profile and the certificate pin stay. The NAS-side trusted
    /// device and any session still open on the NAS are not revoked (no measured API for the former; the latter ends with DSM's timeout).
    /// </summary>
    public CredentialChangeResult ForgetAccountSecrets(string account, NasConnectionTarget target)
    {
        var profiles = ListProfiles();
        if (!profiles.Succeeded)
        {
            return new CredentialChangeResult(CredentialChangeOutcome.NotApplied, StoredItemKind.Profile, profiles.Failure!.Value, profiles.ErrorCode);
        }

        var key = target.CredentialStoreKey(account);
        var steps = new List<Step>
        {
            Step.For(StoredItemKind.Password, PasswordService, key, SecretChange.Remove),
            Step.For(StoredItemKind.Session, SessionService, key, SecretChange.Remove),
            Step.For(StoredItemKind.DeviceToken, DeviceTokenService, key, SecretChange.Remove),
        };
        foreach (var profile in profiles.Profiles.Where(p => p.Matches(target, account) && p.RemembersPassword))
        {
            steps.Add(Step.For(StoredItemKind.Profile, ProfileService, ProfileKey(profile.Id),
                SecretChange.Set((profile with { RemembersPassword = false }).ToJson())));
        }

        return Run(steps);
    }

    /// <summary>
    /// Deletes a profile and the secrets of its account as one recoverable change (profile record last). For a direct profile the
    /// certificate pin of its (host, port) is deleted afterwards only when no other saved profile uses that host and port, so the
    /// certificate is verified again after renewal without breaking another account's trust. Two profiles with the same identity
    /// share the secrets: deleting one deletes them for both.
    /// </summary>
    public ProfileRemovalResult RemoveProfile(NasProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var profiles = ListProfiles();
        var key = profile.Connection.CredentialStoreKey(profile.Account);
        var steps = new List<Step>
        {
            Step.For(StoredItemKind.Password, PasswordService, key, SecretChange.Remove),
            Step.For(StoredItemKind.Session, SessionService, key, SecretChange.Remove),
            Step.For(StoredItemKind.DeviceToken, DeviceTokenService, key, SecretChange.Remove),
            Step.For(StoredItemKind.Profile, ProfileService, ProfileKey(profile.Id), SecretChange.Remove),
        };

        var change = Run(steps);
        if (!change.Succeeded || profile.Connection.Kind != NasConnectionKind.Direct)
        {
            return new ProfileRemovalResult(change, PinRemoval.NotApplicable);
        }

        var endpoint = profile.Connection.Endpoint!;
        if (!profiles.Succeeded)
        {
            return new ProfileRemovalResult(change, PinRemoval.KeptUnknownUsage);
        }

        var sharing = profiles.Profiles.Count(p => p.Id != profile.Id && p.Connection.Kind == NasConnectionKind.Direct
            && p.Connection.Endpoint!.TrustStoreKey == endpoint.TrustStoreKey);
        if (sharing > 0)
        {
            return new ProfileRemovalResult(change, PinRemoval.KeptShared, sharing);
        }

        var deleted = ForgetPinnedFingerprint(endpoint);
        return new ProfileRemovalResult(change, deleted.Status switch
        {
            SecretStoreStatus.Success => PinRemoval.Removed,
            SecretStoreStatus.NotFound => PinRemoval.NotApplicable,
            _ => PinRemoval.Failed,
        });
    }

    // ---------------------------------------------------------------- transaction engine

    private sealed record Step(StoredItemKind Kind, string Service, string Key, SecretChange Change)
    {
        public static Step For(StoredItemKind kind, string service, string key, SecretChange change) => new(kind, service, key, change);

        /// <summary>Comment of the Credential Manager item, the same for a write and for an undo.</summary>
        public string Comment => Kind switch
        {
            StoredItemKind.Password => "DSM Access - password",
            StoredItemKind.Session => "DSM Access - session",
            StoredItemKind.DeviceToken => "DSM Access - trusted device",
            StoredItemKind.CertificatePin => "DSM Access - pinned certificate",
            _ => "DSM Access - profile",
        };
    }

    /// <summary>Snapshot, apply in order, undo on failure (see the type remarks).</summary>
    private CredentialChangeResult Run(IReadOnlyList<Step> requested)
    {
        var steps = requested.Where(s => s.Change.Kind != SecretChangeKind.Keep).ToList();
        var before = new List<SecretRead>(steps.Count);
        foreach (var step in steps)
        {
            var read = _store.Read(step.Service, step.Key);
            if (read.IsFailure)
            {
                return new CredentialChangeResult(CredentialChangeOutcome.NotApplied, step.Kind, read.Failure, read.ErrorCode);
            }

            before.Add(read);
        }

        var applied = new List<int>();
        var stored = new List<StoredItemKind>();
        var removed = new List<StoredItemKind>();
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            if (step.Change.Kind == SecretChangeKind.Remove && before[i].IsMissing)
            {
                continue;
            }

            if (step.Change.Kind == SecretChangeKind.Set && before[i].Found && before[i].Value == step.Change.Value)
            {
                stored.Add(step.Kind);
                continue;
            }

            var result = step.Change.Kind == SecretChangeKind.Set
                ? _store.Write(step.Service, step.Key, step.Change.Value!, step.Comment)
                : _store.Delete(step.Service, step.Key);
            if (!result.Succeeded)
            {
                var inconsistent = Undo(steps, before, applied);
                return new CredentialChangeResult(
                    inconsistent.Count == 0 ? CredentialChangeOutcome.RolledBack : CredentialChangeOutcome.Inconsistent,
                    step.Kind, result.Failure, result.ErrorCode, inconsistent);
            }

            applied.Add(i);
            (step.Change.Kind == SecretChangeKind.Set ? stored : removed).Add(step.Kind);
        }

        return new CredentialChangeResult(CredentialChangeOutcome.Applied) { Stored = stored.Distinct().ToList(), Removed = removed.Distinct().ToList() };
    }

    /// <summary>Restores the snapshot of every applied step, newest first; returns the items that could not be restored.</summary>
    private List<StoredItemKind> Undo(IReadOnlyList<Step> steps, IReadOnlyList<SecretRead> before, IReadOnlyList<int> applied)
    {
        var failed = new List<StoredItemKind>();
        foreach (var i in applied.Reverse())
        {
            var step = steps[i];
            var restored = before[i].Found
                ? _store.Write(step.Service, step.Key, before[i].Value!, step.Comment)
                : _store.Delete(step.Service, step.Key);
            if (!restored.Succeeded)
            {
                failed.Add(step.Kind);
            }
        }

        return failed;
    }

    private static StoreRead<string> AsString(SecretRead read) => new(read.Status, read.Value, read.Failure, read.ErrorCode);

    private static string ProfileKey(Guid id) => id.ToString("D");
}
