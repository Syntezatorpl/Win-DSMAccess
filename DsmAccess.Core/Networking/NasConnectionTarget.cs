namespace DsmAccess.Core.Networking;

public enum NasConnectionKind
{
    Direct,
    QuickConnect,
}

/// <summary>Either a direct endpoint or a QuickConnect identifier.</summary>
public sealed class NasConnectionTarget : IEquatable<NasConnectionTarget>
{
    private NasConnectionTarget(NasConnectionKind kind, DsmEndpoint? endpoint, string? quickConnectId)
    {
        Kind = kind;
        Endpoint = endpoint;
        QuickConnectId = quickConnectId;
    }

    public NasConnectionKind Kind { get; }
    public DsmEndpoint? Endpoint { get; }
    public string? QuickConnectId { get; }

    public static NasConnectionTarget Direct(DsmEndpoint endpoint) =>
        new(NasConnectionKind.Direct, endpoint ?? throw new ArgumentNullException(nameof(endpoint)), null);

    public static NasConnectionTarget QuickConnect(string id) =>
        new(NasConnectionKind.QuickConnect, null, id ?? throw new ArgumentNullException(nameof(id)));

    public string DefaultProfileName => Kind == NasConnectionKind.Direct ? Endpoint!.Host : QuickConnectId!;

    public string CredentialStoreKey(string account) => Kind == NasConnectionKind.Direct
        ? Endpoint!.CredentialStoreKey(account)
        : $"{account}@quickconnect://{QuickConnectId!.ToLowerInvariant()}";

    public bool Equals(NasConnectionTarget? other)
    {
        if (other is null || other.Kind != Kind)
        {
            return false;
        }

        return Kind == NasConnectionKind.Direct
            ? Endpoint == other.Endpoint
            : string.Equals(QuickConnectId, other.QuickConnectId, StringComparison.OrdinalIgnoreCase);
    }

    public override bool Equals(object? obj) => Equals(obj as NasConnectionTarget);

    public override int GetHashCode() => Kind == NasConnectionKind.Direct
        ? Endpoint!.GetHashCode()
        : StringComparer.OrdinalIgnoreCase.GetHashCode(QuickConnectId!);

    public override string ToString() => Kind == NasConnectionKind.Direct ? Endpoint!.ToString() : $"qc:{QuickConnectId}";
}
