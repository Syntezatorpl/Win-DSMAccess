namespace DsmAccess.Core.Session;

/// <summary>
/// Chooses the <see cref="ISecretStore"/> of the program. Normally it is Windows Credential Manager. A test that starts the real
/// program (the UI Automation suite) sets <c>DSMACCESS_SECRET_STORE=memory</c> in the environment of that one process: the program then keeps
/// every secret in memory only, so it neither reads nor writes the saved profiles, passwords and sessions of the Windows user who runs the test.
/// The switch can only remove persistence, never add it. Any other non-empty value is refused instead of silently using the real store, because a
/// typing mistake in a test setup must not reach production entries.
/// </summary>
public static class SecretStoreChoice
{
    public const string EnvironmentVariable = "DSMACCESS_SECRET_STORE";

    public const string MemoryValue = "memory";

    public const string CredentialManagerValue = "credential-manager";

    /// <summary>The store for the given value of <see cref="EnvironmentVariable"/> (null or empty = Credential Manager).</summary>
    public static ISecretStore Create(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), CredentialManagerValue, StringComparison.OrdinalIgnoreCase))
        {
            return new CredentialManagerSecretStore();
        }

        if (string.Equals(value.Trim(), MemoryValue, StringComparison.OrdinalIgnoreCase))
        {
            return new InMemorySecretStore();
        }

        throw new InvalidOperationException($"{EnvironmentVariable} must be empty, \"{CredentialManagerValue}\" or \"{MemoryValue}\".");
    }

    /// <summary>The store chosen by this process's environment.</summary>
    public static ISecretStore FromEnvironment() => Create(System.Environment.GetEnvironmentVariable(EnvironmentVariable));
}
