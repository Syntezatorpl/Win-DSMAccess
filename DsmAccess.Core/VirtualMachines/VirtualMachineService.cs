using System.Text.Json;
using DsmAccess.Core.Common;
using DsmAccess.Core.Networking;

namespace DsmAccess.Core.VirtualMachines;

public sealed record VirtualDisk(string? Id, string? Name, string? StorageName, long? SizeBytes);

public sealed record VirtualNic(string? Id, string? NetworkName, string? Mac, string? Model, string? Ip = null);

/// <summary>One guest of Virtual Machine Manager.</summary>
public sealed record VirtualMachine(
    string Id,
    string Name,
    string Status,
    string? Description,
    string? StorageId,
    string? StorageName,
    int VCpuCount,
    long? MemoryMiB,
    bool AutoRun,
    IReadOnlyList<VirtualDisk> Disks,
    IReadOnlyList<VirtualNic> Interfaces,
    string? GuestIp = null)
{
    public bool IsRunning => Status == "running";

    public bool CanStart => Status is "shutdown" or "crashed";

    public bool CanStop => Status is "running" or "booting";


    public long? MemoryBytes => MemoryMiB is { } m ? m * 1_048_576 : null;

    internal static VirtualMachine? Parse(JsonElement e)
    {
        if (Flex.String(e, "guest_id") is not { } id)
        {
            return null;
        }

        var disks = Jx.Array(e, "vdisks")
            .Select(d => new VirtualDisk(Flex.String(d, "vdisk_id"), Flex.String(d, "vdisk_name"), Flex.String(d, "storage_name"), Flex.Long(d, "size"))).ToList();
        var nics = Jx.Array(e, "vnics")
            .Select(n => new VirtualNic(Flex.String(n, "vnic_id"), Flex.String(n, "network_name"), Flex.String(n, "mac"), Flex.String(n, "model"), Ip(n))).ToList();
        return new VirtualMachine(
            id,
            Flex.String(e, "guest_name") ?? string.Empty,
            Flex.String(e, "status") ?? "unknown",
            Jx.NonBlank(Flex.String(e, "description")),
            Flex.String(e, "storage_id"),
            Flex.String(e, "storage_name"),
            Flex.NonNegativeInt(e, "vcpu_num") ?? 0,
            Flex.Long(e, "memory"),
            Flex.Bool(e, "autorun") ?? false,
            disks,
            nics,
            Ip(e));
    }

    /// <summary>DSM versions differ in where the guest address appears; the first non-blank of several known keys is used (absent means unknown).</summary>
    private static string? Ip(JsonElement e) =>
        Jx.NonBlank(Flex.String(e, "ip")) ?? Jx.NonBlank(Flex.String(e, "ip_address")) ?? Jx.NonBlank(Flex.String(e, "ipv4"));

    /// <summary>The guest address, or the first interface address.</summary>
    public string? IpAddress => GuestIp ?? Interfaces.Select(i => i.Ip).FirstOrDefault(ip => !string.IsNullOrWhiteSpace(ip));
}

public enum VirtualMachinePowerAction
{
    PowerOn,
    Shutdown,
    PowerOff,
}

/// <summary>
/// Virtual Machine Manager: inventory and the power actions the documented contract supports (power on, graceful shutdown,
/// forced power off). There is no documented contract for create, edit or delete.
/// </summary>
public sealed class VirtualMachineService
{
    public static readonly DsmApi GuestApi = new("SYNO.Virtualization.API.Guest", 1);
    public static readonly DsmApi ActionApi = new("SYNO.Virtualization.API.Guest.Action", 1);

    private readonly DsmTransport _transport;

    public VirtualMachineService(DsmTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    public async Task<IReadOnlyList<VirtualMachine>> ListAsync(CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter> { ["additional"] = DsmParameter.Boolean(true) };
        using var envelope = await _transport.ReadAsync(GuestApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        return Jx.Array(envelope.RequireData(), "guests").Select(VirtualMachine.Parse).OfType<VirtualMachine>()
            .OrderBy(v => v.Name, NaturalComparer.Instance).ToList();
    }

    public static string MethodName(VirtualMachinePowerAction action) => action switch
    {
        VirtualMachinePowerAction.PowerOn => "poweron",
        VirtualMachinePowerAction.Shutdown => "shutdown",
        _ => "poweroff",
    };

    public Task PerformAsync(string guestId, VirtualMachinePowerAction action, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            ActionApi, MethodName(action), new Dictionary<string, DsmParameter> { ["guest_id"] = guestId }, cancellationToken: cancellationToken);

    /// <summary>
    /// Restart built from the documented actions (there is no reset method): graceful shutdown, wait until the guest reports "shutdown",
    /// then power on. Returns false when the guest did not stop within <paramref name="timeout"/>; it is then not started again.
    /// </summary>
    public async Task<bool> RestartAsync(string guestId, TimeSpan timeout, TimeSpan pollInterval, CancellationToken cancellationToken = default)
    {
        await PerformAsync(guestId, VirtualMachinePowerAction.Shutdown, cancellationToken).ConfigureAwait(false);
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(pollInterval, cancellationToken).ConfigureAwait(false);
            var guest = (await ListAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(g => g.Id == guestId);
            if (guest is null)
            {
                return false;
            }

            if (guest.CanStart)
            {
                await PerformAsync(guestId, VirtualMachinePowerAction.PowerOn, cancellationToken).ConfigureAwait(false);
                return true;
            }
        }

        return false;
    }
}
