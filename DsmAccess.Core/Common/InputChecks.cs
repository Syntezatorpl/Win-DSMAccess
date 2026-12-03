using System.Globalization;
using System.Net;
using System.Net.Sockets;
using DsmAccess.Core.Containers;

namespace DsmAccess.Core.Common;

/// <summary>
/// Which rule a local input check found broken. Language-neutral: the window maps every value to a Polish and an
/// English sentence and to the control named by <see cref="InputProblem.Key"/>. A value is only listed here when the fact is certain
/// (a path separator in a name, an address outside its own subnet, a value without a key); a rule that only DSM knows is left to DSM.
/// </summary>
public enum InputIssue
{
    /// <summary>A name that must exist is empty or only white space.</summary>
    NameMissing,

    /// <summary>A name holds a path separator (and, for a shared folder, a backslash): it would name something else than one item.</summary>
    NameHasSeparator,

    /// <summary>A name holds a control character (line break, tab, NUL...).</summary>
    NameHasControlCharacter,

    /// <summary>"." and ".." are directory entries, not names.</summary>
    NameIsDotEntry,

    /// <summary>No image was chosen for a container.</summary>
    ImageMissing,

    /// <summary>A published container port is outside 1..65535 (port 0 as a service port is not measured and is refused).</summary>
    ContainerPortOutOfRange,

    /// <summary>A host port is outside 0..65535 (0 asks Docker to choose one).</summary>
    HostPortOutOfRange,

    /// <summary>The same host port and protocol is published twice (<see cref="InputProblem.RelatedKey"/> is the first mapping).</summary>
    HostPortRepeated,

    /// <summary>A folder row has no NAS folder.</summary>
    HostFolderMissing,

    /// <summary>A mount point inside the container does not start with "/".</summary>
    MountPointNotAbsolute,

    /// <summary>The same mount point is used twice (<see cref="InputProblem.RelatedKey"/> is the first one).</summary>
    MountPointRepeated,

    /// <summary>An environment row has a value but no variable name; it would be dropped silently.</summary>
    EnvironmentKeyMissing,

    /// <summary>A variable name starts or ends with white space; it is neither trimmed nor sent as typed.</summary>
    EnvironmentKeyPadded,

    /// <summary>A variable name contains "=".</summary>
    EnvironmentKeyHasEquals,

    /// <summary>The same variable name appears twice (<see cref="InputProblem.RelatedKey"/> is the first row).</summary>
    EnvironmentKeyRepeated,

    /// <summary>Manual addressing needs the subnet, the IP range and the gateway together.</summary>
    AddressesIncomplete,

    /// <summary>The subnet is not an address with a prefix length ("172.31.0.0/16").</summary>
    SubnetInvalid,

    /// <summary>The IP range is not an address with a prefix length.</summary>
    RangeInvalid,

    /// <summary>The gateway is not an IP address.</summary>
    GatewayInvalid,

    /// <summary>The IP range is not inside the subnet (<see cref="InputProblem.RelatedKey"/> is "subnet").</summary>
    RangeOutsideSubnet,

    /// <summary>The gateway is not inside the subnet (<see cref="InputProblem.RelatedKey"/> is "subnet").</summary>
    GatewayOutsideSubnet,

    /// <summary>The minimum SMB protocol is higher than the maximum (<see cref="InputProblem.RelatedKey"/> is the other field).</summary>
    ProtocolRangeInverted,

    /// <summary>A sharing link must expire on a later day than today.</summary>
    ExpiryNotInFuture,

    /// <summary>A schedule has no weekday.</summary>
    ScheduleNoWeekday,

    /// <summary>The reference date of a schedule is not a real yyyy/MM/dd date.</summary>
    ScheduleDateInvalid,
}

/// <summary>
/// One finding of a local input check: <see cref="Key"/> identifies the field (the form maps it to a control), <see cref="RelatedKey"/> a second
/// field the rule relates to (minimum/maximum, subnet/gateway, the first of two equal rows), <see cref="Number"/> a row or value for the sentence.
/// It never carries a secret: a value appears only when it is not one (a port number, a host port).
/// </summary>
public sealed record InputProblem(string Key, InputIssue Issue, string? RelatedKey = null, int Number = 0);

/// <summary>
/// An operation was asked to send input that a local check refuses. Raised by the service methods before anything is sent, for callers that did
/// not go through a form (a form shows the same findings next to the fields and never reaches the service with them). Derives from
/// <see cref="ArgumentException"/>; the message lists keys and rules only.
/// </summary>
public sealed class InvalidInputException : ArgumentException
{
    public InvalidInputException(IReadOnlyList<InputProblem> problems)
        : base("Invalid input: " + string.Join(", ", problems.Select(p => p.Key + "=" + p.Issue)))
    {
        Problems = problems;
    }

    public IReadOnlyList<InputProblem> Problems { get; }

    /// <summary>Throws when <paramref name="problems"/> is not empty.</summary>
    public static void ThrowIfAny(IReadOnlyList<InputProblem> problems)
    {
        if (problems.Count > 0)
        {
            throw new InvalidInputException(problems);
        }
    }
}

public enum RemoteNameKind
{
    /// <summary>The name of a file or folder inside a folder of the NAS (File Station).</summary>
    FolderName,

    /// <summary>The name of a shared folder (a top-level share).</summary>
    ShareName,
}

/// <summary>Checks of names that are sent to the NAS as one path component. Nothing is trimmed or rewritten here: the name is judged as it is.</summary>
public static class RemoteNames
{
    public static InputProblem? Check(string? name, RemoteNameKind kind, string key = "name")
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return new InputProblem(key, InputIssue.NameMissing);
        }

        if (name.Contains('/') || (kind == RemoteNameKind.ShareName && name.Contains('\\')))
        {
            return new InputProblem(key, InputIssue.NameHasSeparator);
        }

        if (name.Any(char.IsControl))
        {
            return new InputProblem(key, InputIssue.NameHasControlCharacter);
        }

        return name is "." or ".." ? new InputProblem(key, InputIssue.NameIsDotEntry) : null;
    }

    /// <summary>Throws <see cref="InvalidInputException"/> for a name that <see cref="Check"/> refuses.</summary>
    public static void Require(string? name, RemoteNameKind kind)
    {
        if (Check(name, kind) is { } problem)
        {
            throw new InvalidInputException([problem]);
        }
    }
}

/// <summary>An address with a prefix length, parsed strictly ("172.31.0.0/16", "fd00::/64"): dotted quad for IPv4, no scope id, decimal prefix in range.</summary>
public readonly record struct IpNetwork(IPAddress Address, int PrefixLength)
{
    public static bool TryParse(string? text, out IpNetwork network)
    {
        network = default;
        if (text is null)
        {
            return false;
        }

        var parts = text.Trim().Split('/');
        if (parts.Length != 2 || !TryParseAddress(parts[0], out var address))
        {
            return false;
        }

        var maximum = address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (parts[1].Length is 0 or > 3 || !parts[1].All(char.IsAsciiDigit)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var prefix) || prefix > maximum)
        {
            return false;
        }

        network = new IpNetwork(address, prefix);
        return true;
    }

    /// <summary>A plain address: four dotted decimal numbers, or an IPv6 literal without a scope id.</summary>
    public static bool TryParseAddress(string? text, out IPAddress address)
    {
        address = IPAddress.None;
        var value = text?.Trim() ?? string.Empty;
        if (value.Length == 0 || value.Contains('%') || !IPAddress.TryParse(value, out var parsed))
        {
            return false;
        }

        if (parsed.AddressFamily == AddressFamily.InterNetwork)
        {
            // IPAddress.TryParse("1") is 0.0.0.1: only a full dotted quad is an address here.
            if (value.Split('.').Length != 4)
            {
                return false;
            }
        }
        else if (parsed.AddressFamily != AddressFamily.InterNetworkV6 || !value.Contains(':'))
        {
            return false;
        }

        address = parsed;
        return true;
    }

    /// <summary>True when <paramref name="other"/> is of the same family and its first <see cref="PrefixLength"/> bits equal this network's.</summary>
    public bool Contains(IPAddress other)
    {
        if (other.AddressFamily != Address.AddressFamily)
        {
            return false;
        }

        var a = Address.GetAddressBytes();
        var b = other.GetAddressBytes();
        var whole = PrefixLength / 8;
        for (var i = 0; i < whole; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        var rest = PrefixLength % 8;
        if (rest == 0)
        {
            return true;
        }

        var mask = (byte)(0xFF << (8 - rest));
        return (a[whole] & mask) == (b[whole] & mask);
    }

    /// <summary>True when every address of <paramref name="inner"/> is inside this network (same family, not a shorter prefix, first address inside).</summary>
    public bool Contains(IpNetwork inner) => inner.PrefixLength >= PrefixLength && Contains(inner.Address);
}

/// <summary>Checks of the manual addressing of a Docker network (subnet, IP range, gateway); keys are "subnet", "range" and "gateway".</summary>
public static class NetworkAddressing
{
    public static IReadOnlyList<InputProblem> Check(string? subnet, string? range, string? gateway)
    {
        var problems = new List<InputProblem>();
        var parsedSubnet = default(IpNetwork);
        var subnetOk = false;
        foreach (var (key, value) in new[] { ("subnet", subnet), ("range", range), ("gateway", gateway) })
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                problems.Add(new InputProblem(key, InputIssue.AddressesIncomplete));
            }
        }

        if (!string.IsNullOrWhiteSpace(subnet))
        {
            subnetOk = IpNetwork.TryParse(subnet, out parsedSubnet);
            if (!subnetOk)
            {
                problems.Add(new InputProblem("subnet", InputIssue.SubnetInvalid));
            }
        }

        if (!string.IsNullOrWhiteSpace(range))
        {
            if (!IpNetwork.TryParse(range, out var parsedRange))
            {
                problems.Add(new InputProblem("range", InputIssue.RangeInvalid));
            }
            else if (subnetOk && !parsedSubnet.Contains(parsedRange))
            {
                problems.Add(new InputProblem("range", InputIssue.RangeOutsideSubnet, "subnet"));
            }
        }

        if (!string.IsNullOrWhiteSpace(gateway))
        {
            if (!IpNetwork.TryParseAddress(gateway, out var parsedGateway))
            {
                problems.Add(new InputProblem("gateway", InputIssue.GatewayInvalid));
            }
            else if (subnetOk && !parsedSubnet.Contains(parsedGateway))
            {
                problems.Add(new InputProblem("gateway", InputIssue.GatewayOutsideSubnet, "subnet"));
            }
        }

        return problems;
    }
}

/// <summary>
/// Checks of a new container: the keys are "name", "image", "port.N.container", "port.N.host", "folder.N.host",
/// "folder.N.mount" and "env.N.key" with N counted from 1. Nothing is trimmed or dropped here; a row that would be dropped or changed silently is
/// reported instead. An environment row with neither name nor value is an empty row and is ignored.
/// </summary>
public static class ContainerDraftChecks
{
    public static IReadOnlyList<InputProblem> Check(ContainerDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var problems = new List<InputProblem>();
        if (string.IsNullOrWhiteSpace(draft.Name))
        {
            problems.Add(new InputProblem("name", InputIssue.NameMissing));
        }

        if (string.IsNullOrWhiteSpace(draft.Image))
        {
            problems.Add(new InputProblem("image", InputIssue.ImageMissing));
        }

        var published = new Dictionary<(int Port, bool Udp), string>();
        for (var i = 0; i < draft.Ports.Count; i++)
        {
            var n = i + 1;
            var port = draft.Ports[i];
            if (port.ContainerPort is < 1 or > 65535)
            {
                problems.Add(new InputProblem($"port.{n}.container", InputIssue.ContainerPortOutOfRange, null, port.ContainerPort));
            }

            if (port.HostPort is < 0 or > 65535)
            {
                problems.Add(new InputProblem($"port.{n}.host", InputIssue.HostPortOutOfRange, null, port.HostPort));
            }
            else if (port.HostPort != 0)
            {
                if (published.TryGetValue((port.HostPort, port.Udp), out var first))
                {
                    problems.Add(new InputProblem($"port.{n}.host", InputIssue.HostPortRepeated, first, port.HostPort));
                }
                else
                {
                    published[(port.HostPort, port.Udp)] = $"port.{n}.host";
                }
            }
        }

        var mounts = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < draft.Volumes.Count; i++)
        {
            var n = i + 1;
            var volume = draft.Volumes[i];
            if (string.IsNullOrWhiteSpace(volume.HostPath))
            {
                problems.Add(new InputProblem($"folder.{n}.host", InputIssue.HostFolderMissing));
            }

            if (!volume.MountPoint.StartsWith('/'))
            {
                problems.Add(new InputProblem($"folder.{n}.mount", InputIssue.MountPointNotAbsolute));
            }
            else if (mounts.TryGetValue(volume.MountPoint, out var first))
            {
                problems.Add(new InputProblem($"folder.{n}.mount", InputIssue.MountPointRepeated, first));
            }
            else
            {
                mounts[volume.MountPoint] = $"folder.{n}.mount";
            }
        }

        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < draft.Environment.Count; i++)
        {
            var n = i + 1;
            var variable = draft.Environment[i];
            var key = variable.Key;
            if (key.Length == 0 && variable.Value.Length == 0)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(key))
            {
                // A value without a name (or a name that is only spaces) is reported, not dropped silently.
                problems.Add(new InputProblem($"env.{n}.key", InputIssue.EnvironmentKeyMissing));
            }
            else if (!string.Equals(key, key.Trim(), StringComparison.Ordinal))
            {
                problems.Add(new InputProblem($"env.{n}.key", InputIssue.EnvironmentKeyPadded));
            }
            else if (key.Contains('='))
            {
                problems.Add(new InputProblem($"env.{n}.key", InputIssue.EnvironmentKeyHasEquals));
            }
            else if (keys.TryGetValue(key, out var first))
            {
                problems.Add(new InputProblem($"env.{n}.key", InputIssue.EnvironmentKeyRepeated, first));
            }
            else
            {
                keys[key] = $"env.{n}.key";
            }
        }

        return problems;
    }
}

/// <summary>The expiry day of a sharing link: DSM takes a calendar day (yyyy-MM-dd); it must be a later day than today on this computer.</summary>
public static class SharingLinkExpiry
{
    public static InputProblem? Check(DateTime expires, DateTime today) =>
        expires.Date > today.Date ? null : new InputProblem("expire", InputIssue.ExpiryNotInFuture);
}
