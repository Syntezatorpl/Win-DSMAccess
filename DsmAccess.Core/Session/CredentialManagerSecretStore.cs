using System.Runtime.InteropServices;
using System.Text;

namespace DsmAccess.Core.Session;

/// <summary>
/// <see cref="ISecretStore"/> backed by Windows Credential Manager (advapi32 CredWrite/CredRead/CredDelete/CredEnumerate).
/// Generic credentials, persisted per Windows user on the local machine (not roamed). The target name is
/// "service/key"; the secret is stored as UTF-8 bytes in the credential blob. ERROR_NOT_FOUND is reported as
/// <see cref="SecretStoreStatus.NotFound"/>; every other error as <see cref="SecretStoreStatus.Failed"/> with its code.
/// Credential Manager does not isolate these items from other processes running as the same Windows user.
/// </summary>
public sealed class CredentialManagerSecretStore : ISecretStore
{
    /// <summary>CRED_MAX_CREDENTIAL_BLOB_SIZE.</summary>
    public const int MaxBlobSize = 2560;

    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;
    private const int ErrorAccessDenied = 5;
    private const int ErrorNotFound = 1168;
    private const int ErrorNoSuchLogonSession = 1312;

    public static bool IsSupported => OperatingSystem.IsWindows();

    public static string TargetName(string service, string key) => service + "/" + key;

    public SecretRead Read(string service, string key)
    {
        if (!IsSupported)
        {
            return SecretRead.Fail(SecretStoreFailure.Unsupported);
        }

        if (!NativeMethods.CredRead(TargetName(service, key), CredTypeGeneric, 0, out var pointer))
        {
            var error = Marshal.GetLastWin32Error();
            return error == ErrorNotFound ? SecretRead.Missing : SecretRead.Fail(Classify(error), error);
        }

        try
        {
            return ReadBlob(Marshal.PtrToStructure<NativeCredential>(pointer)) is { } value
                ? SecretRead.Of(value)
                : SecretRead.Fail(SecretStoreFailure.Unreadable);
        }
        finally
        {
            NativeMethods.CredFree(pointer);
        }
    }

    public SecretWrite Write(string service, string key, string value, string? comment = null)
    {
        if (!IsSupported)
        {
            return SecretWrite.Fail(SecretStoreFailure.Unsupported);
        }

        var blob = Encoding.UTF8.GetBytes(value);
        if (blob.Length > MaxBlobSize)
        {
            Array.Clear(blob);
            return SecretWrite.Fail(SecretStoreFailure.TooLarge);
        }

        var handle = GCHandle.Alloc(blob, GCHandleType.Pinned);
        try
        {
            var credential = new NativeCredential
            {
                Type = CredTypeGeneric,
                TargetName = TargetName(service, key),
                Comment = comment,
                UserName = key,
                CredentialBlobSize = (uint)blob.Length,
                CredentialBlob = blob.Length == 0 ? IntPtr.Zero : handle.AddrOfPinnedObject(),
                Persist = CredPersistLocalMachine,
            };
            if (NativeMethods.CredWrite(ref credential, 0))
            {
                return SecretWrite.Done;
            }

            var error = Marshal.GetLastWin32Error();
            return SecretWrite.Fail(Classify(error), error);
        }
        finally
        {
            handle.Free();
            Array.Clear(blob);
        }
    }

    public SecretWrite Delete(string service, string key)
    {
        if (!IsSupported)
        {
            return SecretWrite.Fail(SecretStoreFailure.Unsupported);
        }

        if (NativeMethods.CredDelete(TargetName(service, key), CredTypeGeneric, 0))
        {
            return SecretWrite.Done;
        }

        var error = Marshal.GetLastWin32Error();
        return error == ErrorNotFound ? SecretWrite.Missing : SecretWrite.Fail(Classify(error), error);
    }

    public SecretList ListKeys(string service)
    {
        if (!IsSupported)
        {
            return SecretList.Fail(SecretStoreFailure.Unsupported);
        }

        var prefix = service + "/";
        if (!NativeMethods.CredEnumerate(prefix + "*", 0, out var count, out var array))
        {
            // ERROR_NOT_FOUND means "no matching credential"; any other error is a failure, never an empty list.
            var error = Marshal.GetLastWin32Error();
            return error == ErrorNotFound ? SecretList.Of([]) : SecretList.Fail(Classify(error), error);
        }

        try
        {
            var keys = new List<string>(count);
            for (var i = 0; i < count; i++)
            {
                var pointer = Marshal.ReadIntPtr(array, i * IntPtr.Size);
                var credential = Marshal.PtrToStructure<NativeCredential>(pointer);
                if (credential.Type == CredTypeGeneric
                    && credential.TargetName is { } target
                    && target.StartsWith(prefix, StringComparison.Ordinal))
                {
                    keys.Add(target[prefix.Length..]);
                }
            }

            return SecretList.Of(keys);
        }
        finally
        {
            NativeMethods.CredFree(array);
        }
    }

    private static SecretStoreFailure Classify(int error) => error switch
    {
        ErrorAccessDenied => SecretStoreFailure.AccessDenied,
        ErrorNoSuchLogonSession => SecretStoreFailure.NoLogonSession,
        _ => SecretStoreFailure.SystemError,
    };

    private static string? ReadBlob(NativeCredential credential)
    {
        if (credential.CredentialBlobSize == 0 || credential.CredentialBlob == IntPtr.Zero)
        {
            return string.Empty;
        }

        var bytes = new byte[credential.CredentialBlobSize];
        Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length);
        try
        {
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public string? TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    private static class NativeMethods
    {
        [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CredWrite(ref NativeCredential credential, uint flags);

        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CredDelete(string target, uint type, uint flags);

        [DllImport("advapi32.dll", EntryPoint = "CredEnumerateW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CredEnumerate(string filter, uint flags, out int count, out IntPtr credentials);

        [DllImport("advapi32.dll", SetLastError = false)]
        public static extern void CredFree(IntPtr buffer);
    }
}
