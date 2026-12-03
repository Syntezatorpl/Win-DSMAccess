using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace DsmAccess.Core.Administration;

internal static class JsonList
{
    public static IEnumerable<JsonElement> Items(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array ? array.EnumerateArray() : [];

    public static List<string> Strings(JsonElement data, string name) =>
        Items(data, name).Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).Where(s => s.Length > 0).ToList();

    public static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

/// <summary>Local DSM account.</summary>
public sealed record DsmUser(string Name, string? Description, string? Email, string? Expiration, IReadOnlyList<string> Groups, bool IsAdministrator)
{
    /// <summary><c>admin</c> and <c>guest</c> can be neither disabled nor deleted.</summary>
    public bool IsProtected => Name.Equals("admin", StringComparison.OrdinalIgnoreCase) || Name.Equals("guest", StringComparison.OrdinalIgnoreCase);

    public bool IsDisabled => Expiration?.ToLowerInvariant() is "now" or "expired" or "disabled" or "true";

    /// <summary>
    /// False when the account's groups (and so whether it is an administrator) were not read: <see cref="Groups"/> is then empty and
    /// <see cref="IsAdministrator"/> false, and both mean nothing. Measured on DSM 7.4.1-90080: <c>SYNO.Core.User list</c> v1 ignores
    /// <c>groups</c> in <c>additional</c>; <see cref="AdministrationService.ListUsersAsync"/> then reads the members of every group instead.
    /// </summary>
    public bool MembershipKnown { get; init; } = true;

    internal static DsmUser? Parse(JsonElement item)
    {
        if (JsonList.NonEmpty(Flex.String(item, "name")) is not { } name)
        {
            return null;
        }

        var listed = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("groups", out var array) && array.ValueKind == JsonValueKind.Array;
        var groups = JsonList.Strings(item, "groups");
        var flag = Flex.Bool(item, "admin") ?? Flex.Bool(item, "is_admin");
        var admin = flag ?? groups.Contains("administrators");
        return new DsmUser(name, Flex.String(item, "desc") ?? Flex.String(item, "description"), JsonList.NonEmpty(Flex.String(item, "email")), Flex.String(item, "expired"), groups, admin)
        {
            MembershipKnown = listed,
        };
    }
}

public sealed record DsmGroup(string Name, string? Description, IReadOnlyList<string> Members)
{
    /// <summary>DSM puts every account in <c>users</c> and refuses membership changes with code 3216.</summary>
    public const string EveryoneName = "users";

    /// <summary>
    /// False when the members were not read (not asked for, or their read failed: <see cref="MembersFailure"/>); <see cref="Members"/> is then
    /// empty and means nothing. A screen that edits members reads them again first (<c>ListGroupMembersAsync</c>).
    /// </summary>
    public bool MembersKnown { get; init; } = true;

    /// <summary>Why the member read of this group failed (null when it succeeded or was not asked for).</summary>
    public Exception? MembersFailure { get; init; }

    public bool IsProtected => Name.Equals("administrators", StringComparison.OrdinalIgnoreCase) || Name.Equals(EveryoneName, StringComparison.OrdinalIgnoreCase);

    internal static DsmGroup? Parse(JsonElement item)
    {
        if (JsonList.NonEmpty(Flex.String(item, "name")) is not { } name)
        {
            return null;
        }

        var members = item.TryGetProperty("users", out _) ? JsonList.Strings(item, "users") : JsonList.Strings(item, "members");
        return new DsmGroup(name, Flex.String(item, "desc") ?? Flex.String(item, "description"), members);
    }
}

/// <summary>
/// What the password expiry of a new account should be. The program never decides this for the user: it is
/// <see cref="PasswordExpiryChoice.NasDefault"/> unless the user explicitly chose otherwise.
/// </summary>
public enum PasswordExpiryChoice
{
    /// <summary>
    /// <c>password_never_expire</c> is not sent, so the NAS applies its own policy/default. Which expiry that is has not been measured on a
    /// NAS (the macOS app always sent <c>true</c>), and it is not shown: the form says so.
    /// </summary>
    NasDefault = 0,

    /// <summary>The user explicitly chose that the password of this account never expires: <c>password_never_expire=true</c> is sent.</summary>
    NeverExpires = 1,
}

/// <summary>
/// A new account as typed. <see cref="Password"/> is a secret: <c>ToString()</c> hides it, so a draft in a log line, an exception
/// text or a failing assertion cannot leak it.
/// </summary>
public sealed record UserDraft(
    string Name, string Password, string Description, string Email, IReadOnlyList<string> Groups,
    PasswordExpiryChoice PasswordExpiry = PasswordExpiryChoice.NasDefault)
{
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Name = ").Append(Name).Append(", Password = ").Append(Networking.SecretRedaction.Mask).Append(", Groups = ").Append(Groups.Count)
            .Append(", PasswordExpiry = ").Append(PasswordExpiry);
        return true;
    }
}

/// <summary>Edit of an existing account: only non-null members are sent. <c>ToString()</c> hides the password.</summary>
public sealed record UserEdit(string Name, string? Password, string? Email, string? Description)
{
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Name = ").Append(Name).Append(", Password = ").Append(Password is null ? "(unchanged)" : Networking.SecretRedaction.Mask);
        return true;
    }
}

/// <summary>A rule of the NAS password policy.</summary>
public enum PasswordRule
{
    MinimumLength,
    MixedCase,
    Digit,
    SpecialCharacter,
    ExcludeUsername,
    ExcludeCommon,
}

/// <summary>
/// The password rules of the NAS (<c>strong_password</c> of <c>SYNO.Core.User.PasswordPolicy get</c>). A policy object exists only for a
/// successful and completely readable answer; "could not be read" is <see cref="PasswordPolicyReading.Unavailable"/> and never the same
/// as "no rules". The expiry settings of the NAS are not part of the measured answer and are not modelled.
/// </summary>
public sealed record PasswordPolicy(int? MinimumLength, bool MixedCase, bool Numeric, bool Special, bool ExcludeUsername, bool ExcludeCommon)
{
    private const string Lower = "abcdefghijkmnpqrstuvwxyz";
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Digits = "23456789";
    private const string Specials = "!@#$%*-_=+";

    /// <summary>The longest password the generator makes; a policy asking for more must be satisfied by a password the user types.</summary>
    public const int MaxGeneratedLength = 256;

    /// <summary>True when at least one rule is active.</summary>
    public bool HasRules => MinimumLength is not null || MixedCase || Numeric || Special || ExcludeUsername || ExcludeCommon;

    /// <summary>False when the generator cannot make a password of the length the policy demands (<see cref="MaxGeneratedLength"/>).</summary>
    public bool CanGenerate => (MinimumLength ?? 0) <= MaxGeneratedLength;

    /// <summary>
    /// Reads <c>strong_password</c>. An absent flag, or JSON null, means "not required" (the macOS model); a flag or number that is
    /// present but unreadable, or a missing/unreadable <c>min_length</c> while <c>min_length_enable</c> is on, is a
    /// <see cref="Networking.DsmErrorKind.Decoding"/> error naming the field: an unreadable rule must never be taken for "no rule".
    /// </summary>
    internal static PasswordPolicy Parse(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("strong_password", out var p) || p.ValueKind != JsonValueKind.Object)
        {
            throw Unreadable("strong_password");
        }

        bool Flag(string name) =>
            p.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null && (Flex.Bool(p, name) ?? throw Unreadable(name));

        int? min = null;
        if (Flag("min_length_enable"))
        {
            min = Flex.NonNegativeInt(p, "min_length") ?? throw Unreadable("min_length");
        }

        return new PasswordPolicy(min, Flag("mixed_case"), Flag("included_numeric_char"), Flag("included_special_char"), Flag("exclude_username"), Flag("exclude_common_password"));
    }

    private static Networking.DsmException Unreadable(string field) =>
        new(Networking.DsmErrorKind.Decoding, $"Missing or unreadable \"{field}\".") { Detail = field };

    /// <summary>
    /// The rules that <paramref name="password"/> certainly does not meet, in policy order. Only rules a program can decide are checked, and
    /// each with a deliberately generous definition (any letter case of Unicode, any non-letter-non-digit as special, the length in UTF-8
    /// bytes because DSM's counting unit is not measured), so a password that DSM would accept is never refused here; the NAS stays the
    /// authority. <see cref="ExcludeUsername"/> and <see cref="ExcludeCommon"/> are not checked (no list of common passwords; the exact
    /// comparison with the name/description is DSM's).
    /// </summary>
    public IReadOnlyList<PasswordRule> Unmet(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var unmet = new List<PasswordRule>();
        if (MinimumLength is { } minimum && System.Text.Encoding.UTF8.GetByteCount(password) < minimum)
        {
            unmet.Add(PasswordRule.MinimumLength);
        }

        if (MixedCase && !(password.Any(char.IsUpper) && password.Any(char.IsLower)))
        {
            unmet.Add(PasswordRule.MixedCase);
        }

        if (Numeric && !password.Any(char.IsDigit))
        {
            unmet.Add(PasswordRule.Digit);
        }

        if (Special && !password.Any(c => !char.IsLetterOrDigit(c)))
        {
            unmet.Add(PasswordRule.SpecialCharacter);
        }

        return unmet;
    }

    /// <summary>
    /// Random password meeting the policy, made with <see cref="RandomNumberGenerator"/>; look-alike characters (l, I, O, 0, 1) are left out.
    /// Lower- and upper-case letters and digits are always used; a special character is used when the policy asks for one <b>or when the
    /// policy is unknown</b> (<paramref name="policy"/> null: unavailable is not "no rules", so the strictest known alphabet is assumed).
    /// When the policy excludes the account name/description (or is unknown), the password contains none of the texts in
    /// <paramref name="avoid"/> (case-insensitive). "Not a common password" cannot be checked; a random password is practically never one.
    /// </summary>
    /// <exception cref="InvalidOperationException"><see cref="CanGenerate"/> is false.</exception>
    public static string Generate(PasswordPolicy? policy, IEnumerable<string>? avoid = null)
    {
        if (policy is { CanGenerate: false })
        {
            throw new InvalidOperationException($"The policy asks for more than {MaxGeneratedLength} characters.");
        }

        var length = Math.Max(16, policy?.MinimumLength ?? 0);
        var texts = policy is null || policy.ExcludeUsername
            ? (avoid ?? []).Select(t => t?.Trim() ?? string.Empty).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : [];

        // A text of one or two characters would be inside almost every password: leave its characters out instead of retrying.
        var shortTexts = texts.Where(t => t.Length <= 2).ToList();
        var longTexts = texts.Where(t => t.Length > 2).ToList();
        string Alphabet(string all) => new(all.Where(c => !shortTexts.Any(t => t.Contains(c, StringComparison.OrdinalIgnoreCase))).ToArray());

        var classes = new List<string> { Alphabet(Lower), Alphabet(Upper), Alphabet(Digits) };
        if (policy is null || policy.Special)
        {
            classes.Add(Specials);
        }

        var union = string.Concat(classes);
        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var chars = classes.Select(c => c[RandomNumberGenerator.GetInt32(c.Length)]).ToList();
            while (chars.Count < length)
            {
                chars.Add(union[RandomNumberGenerator.GetInt32(union.Length)]);
            }

            RandomNumberGenerator.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(chars));
            var candidate = new string(chars.ToArray());
            if (!longTexts.Any(t => candidate.Contains(t, StringComparison.OrdinalIgnoreCase)))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("No password free of the account name could be generated.");
    }
}

/// <summary>
/// The outcome of reading the password policy: either the policy, or the reason it is unavailable. Unavailable means "no data about the
/// rules", never "no rules apply".
/// </summary>
public sealed record PasswordPolicyReading
{
    private PasswordPolicyReading(PasswordPolicy? policy, Exception? failure)
    {
        Policy = policy;
        Failure = failure;
    }

    /// <summary>The policy of a successful, completely readable answer; null when it is unavailable.</summary>
    public PasswordPolicy? Policy { get; }

    /// <summary>Why the policy is unavailable (a DSM error, a network error, an unreadable field); null when it is available.</summary>
    public Exception? Failure { get; }

    public bool IsAvailable => Policy is not null;

    public static PasswordPolicyReading Available(PasswordPolicy policy) => new(policy ?? throw new ArgumentNullException(nameof(policy)), null);

    public static PasswordPolicyReading Unavailable(Exception failure) => new(null, failure ?? throw new ArgumentNullException(nameof(failure)));
}

public sealed record SharedFolder(
    string Name, string? VolumePath, string? Description, bool RecycleBin, bool RecycleBinAdminOnly, int Encryption, bool Hidden, bool HideUnreadable,
    long QuotaMegabytes, bool Compression, bool Checksum, bool DisableList, bool DisableModify, bool DisableDownload)
{
    /// <summary>0 not encrypted, 1 locked, 2 mounted.</summary>
    public bool IsEncrypted => Encryption is 1 or 2;

    /// <summary>
    /// False when the NAS did not report all three advanced permission flags. They are written together as one <c>advanceperm</c>
    /// object, so an unreported flag must not be sent back as false.
    /// </summary>
    public bool AdvancedPermissionsKnown { get; init; } = true;

    /// <summary>
    /// False when the NAS did not report a readable quota (<c>quota_value</c> absent, negative, fractional or not a number). <see cref="QuotaMegabytes"/>
    /// is then 0 only for record compatibility: it means "unknown", never "no quota", and is never written back.
    /// </summary>
    public bool QuotaKnown { get; init; } = true;

    /// <summary>
    /// Shown boolean fields the NAS reported with a value that cannot be read (shown as off). They are written only when the user changes them
    /// (the edit is sparse), so an unreadable value is never sent back as false.
    /// </summary>
    public IReadOnlyList<string> UnreadableFields { get; init; } = [];

    /// <summary>The boolean fields of the listing that the edit form shows (and may write back after a change).</summary>
    internal static readonly string[] ShownFlags = ["enable_recycle_bin", "recycle_bin_admin_only", "hidden", "hide_unreadable", "enable_share_compress"];

    internal static SharedFolder? Parse(JsonElement s)
    {
        if (JsonList.NonEmpty(Flex.String(s, "name")) is not { } name)
        {
            return null;
        }

        var encryption = Flex.Int(s, "encryption") is { } enc and (1 or 2) ? enc : 0;
        var disableList = Flex.Bool(s, "disable_list");
        var disableModify = Flex.Bool(s, "disable_modify");
        var disableDownload = Flex.Bool(s, "disable_download");
        var quota = Flex.NonNegativeLong(s, "quota_value");
        // Absent booleans keep the measured macOS meaning "off" (the recycle bin flag is absent when it was never enabled); a value that
        // is present but unreadable is named, so the form can say it does not know it.
        var unreadable = ShownFlags.Where(f => Present(s, f) && Flex.Bool(s, f) is null).ToList();
        return new SharedFolder(name, Flex.String(s, "vol_path"), Flex.String(s, "desc"), Flex.Bool(s, "enable_recycle_bin") == true,
            Flex.Bool(s, "recycle_bin_admin_only") == true, encryption, Flex.Bool(s, "hidden") == true, Flex.Bool(s, "hide_unreadable") == true,
            quota ?? 0, Flex.Bool(s, "enable_share_compress") == true, Flex.Bool(s, "enable_share_cow") == true,
            disableList == true, disableModify == true, disableDownload == true)
        {
            AdvancedPermissionsKnown = disableList is not null && disableModify is not null && disableDownload is not null,
            QuotaKnown = quota is not null,
            UnreadableFields = unreadable,
        };
    }

    private static bool Present(JsonElement s, string name) => s.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null;

    /// <summary>
    /// The fields among <paramref name="sentKeys"/> (keys of a sparse <c>shareinfo</c>) whose value on the NAS (<paramref name="now"/>) is no longer
    /// the one the edit was based on (<paramref name="before"/>). <c>name</c> is the identity and is not compared.
    /// </summary>
    internal static IReadOnlyList<string> ChangedSentFields(SharedFolder before, SharedFolder now, IEnumerable<string> sentKeys)
    {
        var changed = new List<string>();
        foreach (var key in sentKeys)
        {
            var differs = key switch
            {
                "name" => false,
                "vol_path" => before.VolumePath != now.VolumePath,
                "desc" => (before.Description ?? string.Empty) != (now.Description ?? string.Empty),
                "enable_recycle_bin" => before.RecycleBin != now.RecycleBin,
                "recycle_bin_admin_only" => before.RecycleBinAdminOnly != now.RecycleBinAdminOnly,
                "hidden" => before.Hidden != now.Hidden,
                "hide_unreadable" => before.HideUnreadable != now.HideUnreadable,
                "enable_share_compress" => before.Compression != now.Compression,
                "share_quota" => before.QuotaKnown != now.QuotaKnown || before.QuotaMegabytes != now.QuotaMegabytes,
                "advanceperm" => before.AdvancedPermissionsKnown != now.AdvancedPermissionsKnown || before.DisableList != now.DisableList
                    || before.DisableModify != now.DisableModify || before.DisableDownload != now.DisableDownload,
                _ => true,
            };
            if (differs || before.UnreadableFields.Contains(key) != now.UnreadableFields.Contains(key))
            {
                changed.Add(key);
            }
        }

        return changed;
    }
}

/// <summary>Units of the shared-folder size limit; DSM stores the limit in whole megabytes (1 GB = 1024 MB).</summary>
public enum QuotaUnit { Megabytes, Gigabytes, Terabytes }

/// <summary>
/// Exact conversion of a shared-folder size limit between DSM's megabytes and the unit the user edits: a value is shown in
/// the largest unit that represents it exactly (500 MB stays 500 MB, 1536 MB is 1536 MB, 2048 MB is 2 GB) and converted back without
/// rounding, so an untouched limit is sent back unchanged and any whole number of megabytes can be entered. "No limit" is its own state
/// (DSM's 0), never a number typed into the size field.
/// </summary>
public static class ShareQuota
{
    /// <summary>Largest amount the form accepts in any unit (the size field is an <see cref="int"/>); in terabytes that is far beyond any volume.</summary>
    public const long MaxAmount = int.MaxValue;

    public static long Factor(QuotaUnit unit) => unit switch
    {
        QuotaUnit.Megabytes => 1,
        QuotaUnit.Gigabytes => 1024,
        QuotaUnit.Terabytes => 1024L * 1024,
        _ => throw new ArgumentOutOfRangeException(nameof(unit)),
    };

    /// <summary>A positive limit as (amount, unit) in the largest unit that divides it exactly.</summary>
    public static (long Amount, QuotaUnit Unit) Exact(long megabytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(megabytes);
        foreach (var unit in new[] { QuotaUnit.Terabytes, QuotaUnit.Gigabytes })
        {
            if (megabytes % Factor(unit) == 0)
            {
                return (megabytes / Factor(unit), unit);
            }
        }

        return (megabytes, QuotaUnit.Megabytes);
    }

    /// <summary>Megabytes of a positive amount in a unit (checked); 0 or negative amounts are not limits (use "no limit" instead).</summary>
    public static long ToMegabytes(long amount, QuotaUnit unit)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        return checked(amount * Factor(unit));
    }
}

/// <summary>Values of the share form; used for creation and, compared with the loaded folder, for a sparse update.</summary>
public sealed record ShareDraft(
    string Name, string VolumePath, string Description, bool RecycleBin, bool RecycleBinAdminOnly, bool Hidden, bool HideUnreadable,
    bool Compression, bool Checksum, long QuotaMegabytes, bool DisableList, bool DisableModify, bool DisableDownload, string? EncryptionKey)
{
    public const int MinimumKeyLength = 8;

    // The encryption key is a secret: ToString() hides it.
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Name = ").Append(Name).Append(", VolumePath = ").Append(VolumePath).Append(", EncryptionKey = ")
            .Append(string.IsNullOrEmpty(EncryptionKey) ? "(none)" : Networking.SecretRedaction.Mask);
        return true;
    }

    /// <summary>
    /// True when the user left the size limit as it was ("leave unchanged", offered when the NAS did not report a readable limit): no
    /// <c>share_quota</c> is sent whatever <see cref="QuotaMegabytes"/> holds.
    /// </summary>
    public bool KeepQuota { get; init; }

    /// <summary>
    /// The draft to show again after the folder was read once more (<paramref name="now"/>): the values the user edited (they differ from
    /// <paramref name="before"/>, the folder the edit started from) are kept, every other value is taken from <paramref name="now"/>, so a retry
    /// sends only the user's remaining edits and never reverts another administrator's change.
    /// </summary>
    public ShareDraft Rebase(SharedFolder before, SharedFolder now)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(now);
        T Pick<T>(T mine, T old, T current) => EqualityComparer<T>.Default.Equals(mine, old) ? current : mine;
        var quotaEdited = KeepQuota ? false : !before.QuotaKnown || QuotaMegabytes != before.QuotaMegabytes;
        return this with
        {
            VolumePath = now.VolumePath ?? VolumePath,
            Description = Description.Trim() == (before.Description ?? string.Empty) ? now.Description ?? string.Empty : Description,
            RecycleBin = Pick(RecycleBin, before.RecycleBin, now.RecycleBin),
            RecycleBinAdminOnly = Pick(RecycleBinAdminOnly, before.RecycleBinAdminOnly, now.RecycleBinAdminOnly),
            Hidden = Pick(Hidden, before.Hidden, now.Hidden),
            HideUnreadable = Pick(HideUnreadable, before.HideUnreadable, now.HideUnreadable),
            Compression = Pick(Compression, before.Compression, now.Compression),
            QuotaMegabytes = quotaEdited ? QuotaMegabytes : now.QuotaMegabytes,
            KeepQuota = !quotaEdited && !now.QuotaKnown,
            DisableList = Pick(DisableList, before.DisableList, now.DisableList),
            DisableModify = Pick(DisableModify, before.DisableModify, now.DisableModify),
            DisableDownload = Pick(DisableDownload, before.DisableDownload, now.DisableDownload),
        };
    }

    private void RequireValidQuota()
    {
        if (QuotaMegabytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(QuotaMegabytes), "A size limit is 0 (no limit) or a positive number of megabytes.");
        }
    }

    /// <summary>
    /// Creation payload. <c>encryption:false</c> (or 1) makes DSM 7.4 answer 502, so both encryption keys are
    /// omitted unless a key is given.
    /// </summary>
    public Dictionary<string, object> ToCreateInfo()
    {
        RequireValidQuota();
        var info = new Dictionary<string, object>
        {
            ["name"] = Name,
            ["vol_path"] = VolumePath,
            ["desc"] = Description.Trim(),
            ["enable_recycle_bin"] = RecycleBin,
            ["recycle_bin_admin_only"] = RecycleBinAdminOnly,
            ["hidden"] = Hidden,
            ["hide_unreadable"] = HideUnreadable,
            ["enable_share_cow"] = Checksum,
            ["enable_share_compress"] = Compression,
            ["share_quota"] = QuotaMegabytes,
        };
        if (!string.IsNullOrEmpty(EncryptionKey))
        {
            info["encryption"] = true;
            info["enc_passwd"] = EncryptionKey;
        }

        return info;
    }

    /// <summary>
    /// Sparse update: <c>name</c> and <c>vol_path</c> are always sent (403 otherwise); other keys only when changed.
    /// The quota is written as <c>share_quota</c>, advanced permissions as a nested <c>advanceperm</c> object. Checksum is never sent.
    /// The quota is sent only when it differs from the folder's readable limit, or when the folder's limit was unknown and the user chose a
    /// value (also "no limit") instead of <see cref="KeepQuota"/>. Returns null when nothing would change.
    /// </summary>
    public Dictionary<string, object>? ToUpdateInfo(SharedFolder original)
    {
        ArgumentNullException.ThrowIfNull(original);
        RequireValidQuota();
        var info = new Dictionary<string, object> { ["name"] = original.Name, ["vol_path"] = original.VolumePath ?? VolumePath };
        var changed = false;

        void Set(string key, object value, bool differs)
        {
            if (differs)
            {
                info[key] = value;
                changed = true;
            }
        }

        Set("desc", Description.Trim(), Description.Trim() != (original.Description ?? string.Empty));
        Set("enable_recycle_bin", RecycleBin, RecycleBin != original.RecycleBin);
        Set("recycle_bin_admin_only", RecycleBinAdminOnly, RecycleBinAdminOnly != original.RecycleBinAdminOnly);
        Set("hidden", Hidden, Hidden != original.Hidden);
        Set("hide_unreadable", HideUnreadable, HideUnreadable != original.HideUnreadable);
        Set("enable_share_compress", Compression, Compression != original.Compression);
        Set("share_quota", QuotaMegabytes, !KeepQuota && (!original.QuotaKnown || QuotaMegabytes != original.QuotaMegabytes));
        var advancedChanged = DisableList != original.DisableList || DisableModify != original.DisableModify || DisableDownload != original.DisableDownload;
        if (advancedChanged && !original.AdvancedPermissionsKnown)
        {
            throw new Networking.DsmException(Networking.DsmErrorKind.Decoding,
                "The NAS did not report all advanced share permissions, so they cannot be written without guessing the missing ones.")
            {
                Detail = "advanceperm",
            };
        }

        Set(
            "advanceperm",
            new Dictionary<string, bool> { ["disable_list"] = DisableList, ["disable_modify"] = DisableModify, ["disable_download"] = DisableDownload },
            advancedChanged);
        return changed ? info : null;
    }
}

public enum PermissionLevel { NoAccess, ReadWrite, ReadOnly }

/// <summary>A folder (by holder) or an account (by folder) with an explicit and an inherited right.</summary>
public sealed record SharePermission(string Name, string HolderType, PermissionLevel? Granted, PermissionLevel? Inherited, bool IsCustom)
{
    public const string UserType = "local_user";
    public const string GroupType = "local_group";

    private static int Priority(PermissionLevel? l) => l switch { PermissionLevel.NoAccess => 3, PermissionLevel.ReadWrite => 2, PermissionLevel.ReadOnly => 1, _ => 0 };

    /// <summary>The strongest of the explicit and the inherited right; no access when neither exists.</summary>
    public PermissionLevel Effective => Priority(Granted) >= Priority(Inherited) && Granted is { } g ? g : Inherited ?? PermissionLevel.NoAccess;

    internal static SharePermission? Parse(JsonElement item, string holderType)
    {
        if (JsonList.NonEmpty(Flex.String(item, "name")) is not { } name)
        {
            return null;
        }

        PermissionLevel? granted = Flex.Bool(item, "is_deny") == true ? PermissionLevel.NoAccess
            : Flex.Bool(item, "is_writable") == true ? PermissionLevel.ReadWrite
            : Flex.Bool(item, "is_readonly") == true ? PermissionLevel.ReadOnly : null;
        PermissionLevel? inherited = Flex.String(item, "inherit")?.ToLowerInvariant() switch
        {
            "na" => PermissionLevel.NoAccess,
            "rw" => PermissionLevel.ReadWrite,
            "ro" => PermissionLevel.ReadOnly,
            _ => null,
        };
        return new SharePermission(name, holderType, granted, inherited, Flex.Bool(item, "is_custom") == true);
    }

    /// <summary><c>is_custom</c> is echoed back unchanged to preserve fine-grained rights set in File Station.</summary>
    internal Dictionary<string, object> ToChange() => new()
    {
        ["name"] = Name,
        ["is_readonly"] = Granted == PermissionLevel.ReadOnly,
        ["is_writable"] = Granted == PermissionLevel.ReadWrite,
        ["is_deny"] = Granted == PermissionLevel.NoAccess,
        ["is_custom"] = IsCustom,
    };
}

/// <summary>What a permission save sends, holds back or finds already done, decided against a fresh read.</summary>
public sealed record PermissionPlan(IReadOnlyList<SharePermission> ToSend, IReadOnlyList<string> Conflicts, IReadOnlyList<string> AlreadyOnNas);

/// <summary>
/// Baseline/draft rules of the permission editor. The baseline is the last server-observed state, the draft is the baseline plus the
/// user's edits; only rows whose explicit right differs between them are edits. Nothing here ever reverts what the NAS holds.
/// </summary>
public static class PermissionDrafts
{
    public static string Key(SharePermission p) => p.HolderType + ":" + p.Name;

    /// <summary>The draft rows the user changed (explicit right differs from the baseline row of the same key).</summary>
    public static IReadOnlyList<SharePermission> Changed(IEnumerable<SharePermission> baseline, IEnumerable<SharePermission> draft)
    {
        var before = ByKey(baseline);
        return draft.Where(d => before.TryGetValue(Key(d), out var b) && b.Granted != d.Granted).ToList();
    }

    /// <summary>
    /// For every edited row, against <paramref name="current"/> (read just before the save): already holding the intended right -> nothing to
    /// send; still exactly as the edit was based on (explicit right and <c>is_custom</c>) -> sent, with <c>is_custom</c> echoed as read; changed
    /// meanwhile or no longer listed -> a conflict, not sent (sending would overwrite the other change).
    /// </summary>
    public static PermissionPlan Plan(IEnumerable<SharePermission> baseline, IEnumerable<SharePermission> draft, IEnumerable<SharePermission> current)
    {
        var before = ByKey(baseline);
        var now = ByKey(current);
        var send = new List<SharePermission>();
        var conflicts = new List<string>();
        var done = new List<string>();
        foreach (var edit in Changed(before.Values, draft))
        {
            var key = Key(edit);
            if (!now.TryGetValue(key, out var live))
            {
                conflicts.Add(edit.Name);
            }
            else if (live.Granted == edit.Granted)
            {
                done.Add(edit.Name);
            }
            else if (live.Granted != before[key].Granted || live.IsCustom != before[key].IsCustom)
            {
                conflicts.Add(edit.Name);
            }
            else
            {
                send.Add(edit with { IsCustom = live.IsCustom });
            }
        }

        return new PermissionPlan(send, conflicts, done);
    }

    /// <summary>
    /// The new draft after the rights were read again (<paramref name="current"/> is the new baseline): every row as the NAS holds it, except
    /// the rows the user edited whose intended right the NAS does not hold yet; those keep the intended right, so a retry sends exactly the
    /// remaining edits. Rows the NAS no longer lists are dropped.
    /// </summary>
    public static Dictionary<string, SharePermission> Reconcile(IEnumerable<SharePermission> baseline, IEnumerable<SharePermission> draft, IEnumerable<SharePermission> current)
    {
        var before = ByKey(baseline);
        var edits = ByKey(draft);
        var result = new Dictionary<string, SharePermission>();
        foreach (var live in current)
        {
            var key = Key(live);
            result[key] = edits.TryGetValue(key, out var edit) && before.TryGetValue(key, out var old) && edit.Granted != old.Granted && live.Granted != edit.Granted
                ? live with { Granted = edit.Granted }
                : live;
        }

        return result;
    }

    private static Dictionary<string, SharePermission> ByKey(IEnumerable<SharePermission> rows)
    {
        var map = new Dictionary<string, SharePermission>();
        foreach (var row in rows)
        {
            map[Key(row)] = row;
        }

        return map;
    }
}

public enum FileService { Smb, Nfs, Ftp, Rsync }

public enum SmbProtocol { Smb1 = 0, Smb2 = 1, Smb2LargeMtu = 2, Smb3 = 3 }

public enum SmbEncryption { Disabled = 0, ClientDefined = 1, Forced = 2 }

public enum SmbSigning { DisableSmb1Only = 0, ClientDefined = 1, Forced = 2 }

/// <summary>
/// All fields of SYNO.Core.FileServ.SMB get (38 flat fields, measured on DSM 7.4). Values are kept in a dictionary so that
/// fields the UI does not expose (veto flags) are carried through unchanged.
/// </summary>
public sealed class SmbSettings
{
    public static readonly string[] BoolFields =
    [
        "enable_op_lock", "enable_smb2_leases", "enable_smb3_directory_leasing", "enable_durable_handles", "enable_syno_catia", "enable_fruit_locking",
        "enable_local_master_browser", "enable_synotify", "enable_dirsort", "syno_wildcard_search", "enable_symlink", "enable_widelink", "enable_mask",
        "enable_aio_read", "enable_multichannel", "disable_strict_allocate", "enable_strict_sync", "enable_perf_chart", "enable_ntlmv1_auth",
        "enable_reset_on_zero_vc", "enable_enhance_log", "enable_vetofile", "enable_delete_vetofiles",
    ];

    public static readonly string[] EnumFields = ["smb_min_protocol", "smb_max_protocol", "smb_encrypt_transport", "enable_server_signing"];

    public bool Enabled { get; set; }
    public string Workgroup { get; set; } = string.Empty;
    public bool DeniesPreviousVersions { get; set; }
    public bool HidesUnauthorizedShares { get; set; }
    public string Wins { get; set; } = string.Empty;
    public Dictionary<string, bool> Flags { get; } = [];
    public Dictionary<string, int> Enums { get; } = [];

    public SmbSettings Clone()
    {
        var copy = new SmbSettings
        {
            Enabled = Enabled, Workgroup = Workgroup, DeniesPreviousVersions = DeniesPreviousVersions,
            HidesUnauthorizedShares = HidesUnauthorizedShares, Wins = Wins,
        };
        foreach (var (k, v) in Flags)
        {
            copy.Flags[k] = v;
        }

        foreach (var (k, v) in Enums)
        {
            copy.Enums[k] = v;
        }

        return copy;
    }

    /// <summary>
    /// The minimum protocol may not be higher than the maximum (both use one numbering: 0 SMB1, 1 SMB2, 2 SMB2 and Large MTU, 3 SMB3).
    /// Keys "min" and "max" are the fields of the advanced form. Null when the order is right or a value is missing.
    /// </summary>
    public Common.InputProblem? ProtocolRangeProblem() =>
        Enums.TryGetValue("smb_min_protocol", out var minimum) && Enums.TryGetValue("smb_max_protocol", out var maximum) && minimum > maximum
            ? new Common.InputProblem("min", Common.InputIssue.ProtocolRangeInverted, "max")
            : null;

    public bool BasicEquals(SmbSettings o) =>
        Enabled == o.Enabled && Workgroup == o.Workgroup && DeniesPreviousVersions == o.DeniesPreviousVersions && HidesUnauthorizedShares == o.HidesUnauthorizedShares;

    public bool AdvancedEquals(SmbSettings o) =>
        Wins == o.Wins && Flags.All(p => o.Flags.GetValueOrDefault(p.Key) == p.Value) && Enums.All(p => o.Enums.GetValueOrDefault(p.Key) == p.Value);

    /// <summary>The wire names of the basic group, which is always sent whole.</summary>
    public static readonly IReadOnlyList<string> BasicFields =
        ["enable_samba", "workgroup", "disable_shadow_copy", "enable_access_based_share_enum", SmbState.TransferLogField];

    /// <summary>The wire names of the advanced group, which is always sent whole (29 fields).</summary>
    public static IReadOnlyList<string> AdvancedFields { get; } = ["enable_samba", .. EnumFields, "wins", .. BoolFields];

    /// <summary>Wire names of the fields whose values differ between two reads (including the transfer-log flag).</summary>
    public static IReadOnlyList<string> Differences(SmbState a, SmbState b)
    {
        var changed = new List<string>();
        void Check(string field, bool differs)
        {
            if (differs)
            {
                changed.Add(field);
            }
        }

        Check("enable_samba", a.Settings.Enabled != b.Settings.Enabled);
        Check("workgroup", a.Settings.Workgroup != b.Settings.Workgroup);
        Check("disable_shadow_copy", a.Settings.DeniesPreviousVersions != b.Settings.DeniesPreviousVersions);
        Check("enable_access_based_share_enum", a.Settings.HidesUnauthorizedShares != b.Settings.HidesUnauthorizedShares);
        Check(SmbState.TransferLogField, a.LogsTransfers != b.LogsTransfers);
        Check("wins", a.Settings.Wins != b.Settings.Wins);
        foreach (var field in EnumFields)
        {
            Check(field, a.Settings.Enums.GetValueOrDefault(field, -1) != b.Settings.Enums.GetValueOrDefault(field, -1));
        }

        foreach (var field in BoolFields)
        {
            Check(field, a.Settings.Flags.TryGetValue(field, out var x) != b.Settings.Flags.TryGetValue(field, out var y) || x != y);
        }

        return changed;
    }

    /// <summary>
    /// The draft to show again after the settings were read once more (<paramref name="current"/>): every field as the NAS holds it now, except
    /// the fields the user edited (draft differs from <paramref name="baseline"/>), which keep the user's value. Applying the result sends only
    /// the user's remaining edits on top of what the NAS (or another administrator) holds now.
    /// </summary>
    public static (SmbSettings Draft, bool LogsTransfers) ReconcileDraft(SmbState baseline, SmbSettings draft, bool draftLogsTransfers, SmbState current)
    {
        var b = baseline.Settings;
        var merged = current.Settings.Clone();
        if (draft.Enabled != b.Enabled)
        {
            merged.Enabled = draft.Enabled;
        }

        if (draft.Workgroup != b.Workgroup)
        {
            merged.Workgroup = draft.Workgroup;
        }

        if (draft.DeniesPreviousVersions != b.DeniesPreviousVersions)
        {
            merged.DeniesPreviousVersions = draft.DeniesPreviousVersions;
        }

        if (draft.HidesUnauthorizedShares != b.HidesUnauthorizedShares)
        {
            merged.HidesUnauthorizedShares = draft.HidesUnauthorizedShares;
        }

        if (draft.Wins != b.Wins)
        {
            merged.Wins = draft.Wins;
        }

        foreach (var (field, value) in draft.Flags)
        {
            if (b.Flags.GetValueOrDefault(field) != value)
            {
                merged.Flags[field] = value;
            }
        }

        foreach (var (field, value) in draft.Enums)
        {
            if (b.Enums.GetValueOrDefault(field, -1) != value)
            {
                merged.Enums[field] = value;
            }
        }

        return (merged, draftLogsTransfers != baseline.LogsTransfers ? draftLogsTransfers : current.LogsTransfers);
    }

    /// <summary>
    /// The protections an apply would weaken: a lower minimum or maximum protocol, weaker transport encryption or server
    /// signing, NTLMv1, links across shared folders, the local master browser (DSM's own description says it also activates the guest
    /// account without a password; not measured here), switching transfer logging off and showing folders to users who cannot open them.
    /// The UI asks before such an apply; the default answer keeps the current settings.
    /// </summary>
    public static IReadOnlyList<SmbWeakening> Weakenings(SmbState before, SmbSettings after, bool afterLogsTransfers)
    {
        var found = new List<SmbWeakening>();
        var b = before.Settings;
        void Lowered(string field, SmbWeakening weakening)
        {
            if (after.Enums.TryGetValue(field, out var x) && b.Enums.TryGetValue(field, out var y) && x < y)
            {
                found.Add(weakening);
            }
        }

        void TurnedOn(string flag, SmbWeakening weakening)
        {
            if (after.Flags.GetValueOrDefault(flag) && !b.Flags.GetValueOrDefault(flag))
            {
                found.Add(weakening);
            }
        }

        Lowered("smb_min_protocol", SmbWeakening.MinimumProtocolLowered);
        Lowered("smb_max_protocol", SmbWeakening.MaximumProtocolLowered);
        Lowered("smb_encrypt_transport", SmbWeakening.TransportEncryptionLowered);
        Lowered("enable_server_signing", SmbWeakening.ServerSigningLowered);
        TurnedOn("enable_ntlmv1_auth", SmbWeakening.NtlmV1Allowed);
        TurnedOn("enable_widelink", SmbWeakening.WideLinksAllowed);
        TurnedOn("enable_local_master_browser", SmbWeakening.LocalMasterBrowserEnabled);
        if (before.LogsTransfers && !afterLogsTransfers)
        {
            found.Add(SmbWeakening.TransferLoggingDisabled);
        }

        if (b.HidesUnauthorizedShares && !after.HidesUnauthorizedShares)
        {
            found.Add(SmbWeakening.UnauthorizedSharesShown);
        }

        return found;
    }

    /// <summary>
    /// Strict read: both apply groups send every one of these fields back, so each must be present and readable. A missing or
    /// unreadable flag fails the read instead of becoming false (which a later write would then turn into a real setting change).
    /// </summary>
    internal static SmbSettings Parse(JsonElement data)
    {
        var s = new SmbSettings
        {
            Enabled = Flex.RequiredBool(data, "enable_samba"),
            Workgroup = Flex.RequiredString(data, "workgroup"),
            DeniesPreviousVersions = Flex.RequiredBool(data, "disable_shadow_copy"),
            HidesUnauthorizedShares = Flex.RequiredBool(data, "enable_access_based_share_enum"),
            Wins = Flex.RequiredString(data, "wins"),
        };
        foreach (var f in BoolFields)
        {
            s.Flags[f] = Flex.RequiredBool(data, f);
        }

        foreach (var f in EnumFields)
        {
            // Enumerated values are decoded strictly: an unknown integer fails the whole read.
            var raw = Flex.Int(data, f) ?? throw new Networking.DsmException(Networking.DsmErrorKind.Decoding, $"Missing \"{f}\".");
            var max = f == "enable_server_signing" || f == "smb_encrypt_transport" ? 2 : 3;
            if (raw < 0 || raw > max)
            {
                throw new Networking.DsmException(Networking.DsmErrorKind.Decoding, $"Unknown value {raw} for \"{f}\".");
            }

            s.Enums[f] = raw;
        }

        return s;
    }
}

/// <summary>A protection an SMB apply would weaken (see <see cref="SmbSettings.Weakenings"/>).</summary>
public enum SmbWeakening
{
    MinimumProtocolLowered,
    MaximumProtocolLowered,
    TransportEncryptionLowered,
    ServerSigningLowered,
    NtlmV1Allowed,
    WideLinksAllowed,
    LocalMasterBrowserEnabled,
    TransferLoggingDisabled,
    UnauthorizedSharesShown,
}

/// <summary>Everything the SMB form edits, as read together: the 33 SMB fields and the transfer-log flag (read from the log API, written with the basic group).</summary>
public sealed record SmbState(SmbSettings Settings, bool LogsTransfers)
{
    /// <summary>The wire name under which the transfer-log flag is written with the basic group; it is read as <c>cifs</c> of the transfer-log API.</summary>
    public const string TransferLogField = "smb_transfer_log_enable";
}

public sealed record SystemLogEntry(string Time, DateTime? Date, string? Level, string? Category, string? Account, string Message, string? Address, string? Operation, long? FileSize, bool IsDirectory)
{
    internal static SystemLogEntry Parse(JsonElement e)
    {
        static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) || v.Trim() == "-" ? null : v.Trim();
        var time = Flex.String(e, "time") ?? string.Empty;
        DateTime? date = DateTime.TryParseExact(time, ["yyyy/MM/dd HH:mm:ss", "yyyy/M/d H:m:s"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d) ? d : null;
        var level = Flex.String(e, "level")?.Trim().ToLowerInvariant();
        var isDir = Flex.Bool(e, "isdir") == true;
        var size = Flex.Long(e, "filesize");
        return new SystemLogEntry(time, date, string.IsNullOrEmpty(level) ? null : level,
            JsonList.NonEmpty(Flex.String(e, "orginalLogType")) ?? JsonList.NonEmpty(Flex.String(e, "logtype")),
            Clean(Flex.String(e, "who")) ?? Clean(Flex.String(e, "username")), Flex.String(e, "descr") ?? string.Empty,
            Clean(Flex.String(e, "ip")), Clean(Flex.String(e, "cmd")), !isDir && size > 0 ? size : null, isDir);
    }
}

public sealed record SystemLogPage(IReadOnlyList<SystemLogEntry> Entries, int Total);

public sealed record BlockedAddress(string Address, string? Country, DateTime? BlockedAt, DateTime? ExpiresAt)
{
    internal static BlockedAddress? Parse(JsonElement e)
    {
        if (JsonList.NonEmpty(Flex.String(e, "ip")) is not { } ip)
        {
            return null;
        }

        static DateTime? Unix(long? seconds) => Flex.FromUnixSeconds(seconds)?.LocalDateTime;
        return new BlockedAddress(ip, JsonList.NonEmpty(Flex.String(e, "country")), Unix(Flex.Long(e, "record_date")), Unix(Flex.Long(e, "expire_date")));
    }
}

/// <summary>Why DSM's answer to the update pre-check was not understood. Anything but <see cref="None"/> blocks the installation.</summary>
public enum PreCheckProblem
{
    /// <summary>Understood: every field and every entry belongs to the known schema.</summary>
    None,

    /// <summary>The answer is not a JSON object.</summary>
    NotAnObject,

    /// <summary>A property name appears twice (in the answer or in one entry): which value DSM means is unknown.</summary>
    DuplicateField,

    /// <summary>A property outside the known lists: it may report a blocker or a consequence the program cannot read.</summary>
    UnknownField,

    /// <summary>None of the known lists is present: no statement about packages at all.</summary>
    NoKnownList,

    /// <summary>A known list is not an array (null included).</summary>
    ListNotArray,

    /// <summary>An entry is neither a non-blank text nor an object naming a package (a number, a blank text, an object without a name...).</summary>
    EntryUnreadable,

    /// <summary>An entry object carries a property the program does not know.</summary>
    EntryUnknownField,
}

/// <summary>
/// What DSM reports about the staged update before it is installed. The schema is the one the macOS app
/// defines (four package lists of names or named objects); its exact shape was never measured on a NAS, so it is read strictly: an answer is
/// understood only when every property and every entry belongs to that schema. Anything else is <see cref="IsUnderstood"/> false with a
/// <see cref="Problem"/>, and the installation is refused (the user is sent to DSM). The mere presence of one known array is not proof that
/// every blocker was read.
/// </summary>
public sealed record UpgradePreCheck(bool IsUnderstood, IReadOnlyList<string> AffectedPackages)
{
    /// <summary>The lists the schema knows, in the order the macOS app reads them.</summary>
    public static readonly IReadOnlyList<string> KnownLists = ["unsupported_packages", "remove_packages", "break_pkgs", "packages"];

    /// <summary>The name properties of an entry object, in order of preference.</summary>
    public static readonly IReadOnlyList<string> EntryNameFields = ["display_name", "name", "package"];

    /// <summary>Why the answer was not understood; <see cref="PreCheckProblem.None"/> when it was.</summary>
    public PreCheckProblem Problem { get; init; }

    /// <summary>The property the problem was found at (display only; at most 64 characters, control characters removed).</summary>
    public string? ProblemField { get; init; }

    internal static UpgradePreCheck Parse(JsonElement data)
    {
        static UpgradePreCheck Refused(PreCheckProblem problem, string? field) => new(false, []) { Problem = problem, ProblemField = DisplayField(field) };

        if (data.ValueKind != JsonValueKind.Object)
        {
            return Refused(PreCheckProblem.NotAnObject, null);
        }

        var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var lists = 0;
        foreach (var property in data.EnumerateObject())
        {
            if (!seen.Add(property.Name))
            {
                return Refused(PreCheckProblem.DuplicateField, property.Name);
            }

            if (!KnownLists.Contains(property.Name, StringComparer.Ordinal))
            {
                return Refused(PreCheckProblem.UnknownField, property.Name);
            }

            if (property.Value.ValueKind != JsonValueKind.Array)
            {
                return Refused(PreCheckProblem.ListNotArray, property.Name);
            }

            lists++;
            foreach (var entry in property.Value.EnumerateArray())
            {
                var (name, problem) = EntryName(entry);
                if (problem != PreCheckProblem.None)
                {
                    return Refused(problem, property.Name);
                }

                names.Add(name!);
            }
        }

        return lists == 0 ? Refused(PreCheckProblem.NoKnownList, null) : new UpgradePreCheck(true, names.ToList());
    }

    private static (string? Name, PreCheckProblem Problem) EntryName(JsonElement entry)
    {
        if (entry.ValueKind == JsonValueKind.String)
        {
            return Readable(entry.GetString());
        }

        if (entry.ValueKind != JsonValueKind.Object)
        {
            return (null, PreCheckProblem.EntryUnreadable);
        }

        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var property in entry.EnumerateObject())
        {
            if (values.ContainsKey(property.Name))
            {
                return (null, PreCheckProblem.DuplicateField);
            }

            if (!EntryNameFields.Contains(property.Name, StringComparer.Ordinal))
            {
                return (null, PreCheckProblem.EntryUnknownField);
            }

            if (property.Value.ValueKind != JsonValueKind.String)
            {
                return (null, PreCheckProblem.EntryUnreadable);
            }

            values[property.Name] = property.Value.GetString();
        }

        // The first name that is not blank, as the macOS app chose it; a name with control characters cannot be shown reliably.
        foreach (var field in EntryNameFields)
        {
            if (values.TryGetValue(field, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return Readable(value);
            }
        }

        return (null, PreCheckProblem.EntryUnreadable);
    }

    private static (string? Name, PreCheckProblem Problem) Readable(string? value)
    {
        var name = value?.Trim();
        return string.IsNullOrEmpty(name) || name.Any(char.IsControl) ? (null, PreCheckProblem.EntryUnreadable) : (name, PreCheckProblem.None);
    }

    private static string? DisplayField(string? field)
    {
        if (field is null)
        {
            return null;
        }

        var clean = new string(field.Where(c => !char.IsControl(c)).ToArray());
        return clean.Length <= 64 ? clean : clean[..64];
    }
}

public sealed record UpgradeProgress(int? Percentage, bool IsFinished)
{
    /// <summary>
    /// DSM's own <c>status</c> word, shown to the user as it came (at most 64 characters, control characters removed) and never interpreted
    /// beyond the measured "finished" words: what other values mean is not measured.
    /// </summary>
    public string? DsmStatus { get; init; }

    internal static UpgradeProgress Parse(JsonElement data)
    {
        // Outside 0..100 is unknown, never clamped: a bogus 150 must not read as "100 %, done".
        var pct = Flex.Percent(data, "progress") ?? Flex.Percent(data, "percent");
        var raw = Flex.String(data, "status");
        var status = raw?.ToLowerInvariant();
        var finished = Flex.Bool(data, "finished") ?? status is "done" or "finished" or "complete" or "completed" or "downloaded";
        var shown = raw is null ? null : new string(raw.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return new UpgradeProgress(pct, finished) { DsmStatus = string.IsNullOrEmpty(shown) ? null : shown.Length <= 64 ? shown : shown[..64] };
    }
}

/// <summary>Result of asking Synology whether a newer DSM is available (SYNO.Core.Upgrade.Server check).</summary>
public sealed record OnlineUpdate(bool Available, string? Version, string? ReleaseNote)
{
    internal static OnlineUpdate Parse(JsonElement data)
    {
        var update = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("update", out var u) && u.ValueKind == JsonValueKind.Object ? u : data;
        var available = Flex.Bool(update, "available") ?? false;
        var version = JsonList.NonEmpty(Flex.String(update, "version_details")) ?? JsonList.NonEmpty(Flex.String(update, "version"));
        return new OnlineUpdate(available, version, JsonList.NonEmpty(Flex.String(update, "release_note")));
    }
}

/// <summary>
/// What DSM says about an update it holds itself (<c>SYNO.Core.Upgrade status</c> v1). Measured in DSM's own web client
/// on DSM 7.4.1-90080 Update 1 with Update 2 downloaded by DSM's automatic download: <c>{allow_upgrade:b, patch_info:{buildnumber:n,
/// reboot:"now", restart_all:b, restart_pkgs:[], restart_servs:[], restart_some:b, smallfixnumber:n, type:"smallupdate", unique:s,
/// upgradetype:"smallupdate"}, status:"ready_upgrade", target:"update"}</c>. Other status words were not seen; only "ready_upgrade" is
/// interpreted (<see cref="IsReady"/>).
/// </summary>
public sealed record DsmStagedUpdate(string? Status, bool? AllowUpgrade, string? Type, int? BuildNumber, int? SmallFixNumber, string? Reboot)
{
    /// <summary>DSM holds a downloaded update that its own client offers to install ("Update now").</summary>
    public bool IsReady => string.Equals(Status, "ready_upgrade", StringComparison.OrdinalIgnoreCase);

    internal static DsmStagedUpdate Parse(JsonElement data)
    {
        var patch = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("patch_info", out var p) && p.ValueKind == JsonValueKind.Object ? p : default;
        var hasPatch = patch.ValueKind == JsonValueKind.Object;
        return new DsmStagedUpdate(
            JsonList.NonEmpty(Flex.String(data, "status")),
            Flex.Bool(data, "allow_upgrade"),
            hasPatch ? JsonList.NonEmpty(Flex.String(patch, "type")) : null,
            hasPatch ? Flex.Int(patch, "buildnumber") : null,
            hasPatch ? Flex.Int(patch, "smallfixnumber") : null,
            hasPatch ? JsonList.NonEmpty(Flex.String(patch, "reboot")) : null);
    }
}
