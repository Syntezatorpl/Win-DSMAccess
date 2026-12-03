namespace DsmAccess.Core.Session;

/// <summary>Outcome of one secret-store operation: missing is not the same as unreadable or refused.</summary>
public enum SecretStoreStatus
{
    Success,

    /// <summary>The item does not exist (Credential Manager ERROR_NOT_FOUND). Deleting a missing item reports this.</summary>
    NotFound,

    /// <summary>The store refused or failed; <see cref="SecretStoreFailure"/> says why. Nothing may be inferred about the item.</summary>
    Failed,
}

/// <summary>Why a secret-store operation failed; drives the localized, actionable message.</summary>
public enum SecretStoreFailure
{
    None,

    /// <summary>ERROR_ACCESS_DENIED.</summary>
    AccessDenied,

    /// <summary>ERROR_NO_SUCH_LOGON_SESSION: no credential set for this logon (e.g. a network or service logon).</summary>
    NoLogonSession,

    /// <summary>The value exceeds the credential blob limit.</summary>
    TooLarge,

    /// <summary>The item exists but its content cannot be used (not UTF-8, unknown JSON shape).</summary>
    Unreadable,

    /// <summary>Not running on Windows.</summary>
    Unsupported,

    /// <summary>Any other system error; <c>ErrorCode</c> holds the Win32 code.</summary>
    SystemError,
}

/// <summary>Result of a read. <see cref="Value"/> is set only for <see cref="SecretStoreStatus.Success"/>.</summary>
public readonly record struct SecretRead(SecretStoreStatus Status, string? Value, SecretStoreFailure Failure = SecretStoreFailure.None, int ErrorCode = 0)
{
    // The value of a stored item is a secret: it is never printed.
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Status = ").Append(Status).Append(", Value = ").Append(Value is null ? "(none)" : Networking.SecretRedaction.Mask)
            .Append(", Failure = ").Append(Failure).Append(", ErrorCode = ").Append(ErrorCode);
        return true;
    }

    public bool Found => Status == SecretStoreStatus.Success;
    public bool IsMissing => Status == SecretStoreStatus.NotFound;
    public bool IsFailure => Status == SecretStoreStatus.Failed;

    public static SecretRead Of(string value) => new(SecretStoreStatus.Success, value);
    public static readonly SecretRead Missing = new(SecretStoreStatus.NotFound, null);
    public static SecretRead Fail(SecretStoreFailure failure, int errorCode = 0) => new(SecretStoreStatus.Failed, null, failure, errorCode);
}

/// <summary>Result of a write or delete.</summary>
public readonly record struct SecretWrite(SecretStoreStatus Status, SecretStoreFailure Failure = SecretStoreFailure.None, int ErrorCode = 0)
{
    /// <summary>Write: stored. Delete: removed, or it was already missing (the item is gone either way).</summary>
    public bool Succeeded => Status != SecretStoreStatus.Failed;

    public static readonly SecretWrite Done = new(SecretStoreStatus.Success);
    public static readonly SecretWrite Missing = new(SecretStoreStatus.NotFound);
    public static SecretWrite Fail(SecretStoreFailure failure, int errorCode = 0) => new(SecretStoreStatus.Failed, failure, errorCode);
}

/// <summary>Result of an enumeration. An empty service is <see cref="SecretStoreStatus.Success"/> with no keys, never a failure.</summary>
public readonly record struct SecretList(SecretStoreStatus Status, IReadOnlyList<string> Keys, SecretStoreFailure Failure = SecretStoreFailure.None, int ErrorCode = 0)
{
    public bool Succeeded => Status != SecretStoreStatus.Failed;

    public static SecretList Of(IReadOnlyList<string> keys) => new(SecretStoreStatus.Success, keys);
    public static SecretList Fail(SecretStoreFailure failure, int errorCode = 0) => new(SecretStoreStatus.Failed, [], failure, errorCode);
}

/// <summary>
/// Per-user secret storage abstraction. The production implementation is Windows Credential Manager;
/// tests use <see cref="InMemorySecretStore"/>. Items are addressed by (service, key). Every operation reports
/// success, a missing item, or a failure; a failure must never be treated as "nothing stored".
/// </summary>
public interface ISecretStore
{
    SecretRead Read(string service, string key);

    /// <summary>Upserts a value.</summary>
    SecretWrite Write(string service, string key, string value, string? comment = null);

    /// <summary>Deletes an item; a missing item gives <see cref="SecretStoreStatus.NotFound"/>.</summary>
    SecretWrite Delete(string service, string key);

    /// <summary>Lists the keys stored under a service.</summary>
    SecretList ListKeys(string service);
}

public enum SecretStoreOperation
{
    Read,
    Write,
    Delete,
    List,
}

/// <summary>In-memory store for tests, with injectable faults per operation and item.</summary>
public sealed class InMemorySecretStore : ISecretStore
{
    private readonly Dictionary<(string Service, string Key), string> _items = new();
    private readonly object _lock = new();

    /// <summary>When true, every write fails (to test persistence failure handling).</summary>
    public bool FailWrites { get; set; }

    /// <summary>
    /// Optional fault injection: called before every operation with (operation, service, key; key is empty for List). A non-null
    /// failure makes the operation fail without touching the item.
    /// </summary>
    public Func<SecretStoreOperation, string, string, SecretStoreFailure?>? Fault { get; set; }

    /// <summary>Number of operations of each kind, for tests that check what was attempted.</summary>
    public int WriteCount { get; private set; }

    public SecretRead Read(string service, string key)
    {
        if (Fault?.Invoke(SecretStoreOperation.Read, service, key) is { } failure)
        {
            return SecretRead.Fail(failure);
        }

        lock (_lock)
        {
            return _items.TryGetValue((service, key), out var value) ? SecretRead.Of(value) : SecretRead.Missing;
        }
    }

    public SecretWrite Write(string service, string key, string value, string? comment = null)
    {
        WriteCount++;
        if (FailWrites)
        {
            return SecretWrite.Fail(SecretStoreFailure.SystemError);
        }

        if (Fault?.Invoke(SecretStoreOperation.Write, service, key) is { } failure)
        {
            return SecretWrite.Fail(failure);
        }

        lock (_lock)
        {
            _items[(service, key)] = value;
            return SecretWrite.Done;
        }
    }

    public SecretWrite Delete(string service, string key)
    {
        if (Fault?.Invoke(SecretStoreOperation.Delete, service, key) is { } failure)
        {
            return SecretWrite.Fail(failure);
        }

        lock (_lock)
        {
            return _items.Remove((service, key)) ? SecretWrite.Done : SecretWrite.Missing;
        }
    }

    public SecretList ListKeys(string service)
    {
        if (Fault?.Invoke(SecretStoreOperation.List, service, string.Empty) is { } failure)
        {
            return SecretList.Fail(failure);
        }

        lock (_lock)
        {
            return SecretList.Of(_items.Keys.Where(k => k.Service == service).Select(k => k.Key).ToList());
        }
    }

    /// <summary>Raw value or null, for test assertions.</summary>
    public string? Peek(string service, string key)
    {
        lock (_lock)
        {
            return _items.GetValueOrDefault((service, key));
        }
    }
}
