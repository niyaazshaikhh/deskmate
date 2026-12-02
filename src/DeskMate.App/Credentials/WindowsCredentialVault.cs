using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using DeskMate.Application.Credentials;

namespace DeskMate.App.Credentials;

public sealed unsafe class WindowsCredentialVault : ICredentialVault
{
    private const uint GenericCredential = 1;
    private const uint PersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;
    private const string UnavailableMessage = "Windows Credential Manager is unavailable.";
    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    public bool IsOsBacked => true;

    public bool TrySaveSecret(string credentialKey, string secret, out string? errorMessage)
    {
        if (!OperatingSystem.IsWindows())
        {
            errorMessage = UnavailableMessage;
            return false;
        }

        if (!CredentialKeyNormalizer.TryGetTargetName(credentialKey, out var targetName))
        {
            errorMessage = CredentialKeyNormalizer.InvalidCredentialKeyMessage;
            return false;
        }

        if (!CredentialKeyNormalizer.TryGetSecretByteCount(secret, out var byteCount, out errorMessage))
        {
            return false;
        }

        var blob = Marshal.AllocCoTaskMem(byteCount);
        var bytes = new Span<byte>((void*)blob, byteCount);
        try
        {
            StrictUtf8.GetBytes(secret.AsSpan(), bytes);
            fixed (char* target = targetName)
            {
                var credential = new NativeCredential
                {
                    Type = GenericCredential,
                    TargetName = (nint)target,
                    BlobSize = (uint)byteCount,
                    Blob = blob,
                    Persist = PersistLocalMachine
                };
                if (CredWriteW(in credential, 0))
                {
                    return true;
                }
            }

            errorMessage = $"Windows Credential Manager could not save the key (error {Marshal.GetLastPInvokeError()}).";
            return false;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            Marshal.FreeCoTaskMem(blob);
        }
    }

    public bool TryGetSecret(string credentialKey, out string? secret) =>
        TryReadCredential(credentialKey, readSecret: true, out secret);

    public bool HasSecret(string credentialKey) => TryReadCredential(credentialKey, readSecret: false, out _);

    private static bool TryReadCredential(string credentialKey, bool readSecret, out string? secret)
    {
        secret = null;
        if (!OperatingSystem.IsWindows() ||
            !CredentialKeyNormalizer.TryGetTargetName(credentialKey, out var targetName) ||
            !CredReadW(targetName, GenericCredential, 0, out var credential))
        {
            return false;
        }

        var bytes = credential->GetBlob();
        try
        {
            if (bytes.IsEmpty || bytes.Length > CredentialKeyNormalizer.MaxSecretBytes)
            {
                return false;
            }

            if (readSecret)
            {
                secret = StrictUtf8.GetString(bytes);
            }

            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            CredFree(credential);
        }
    }

    public bool TryDeleteSecret(string credentialKey, out string? errorMessage)
    {
        errorMessage = null;
        if (!OperatingSystem.IsWindows())
        {
            errorMessage = UnavailableMessage;
            return false;
        }

        if (!CredentialKeyNormalizer.TryGetTargetName(credentialKey, out var targetName))
        {
            errorMessage = CredentialKeyNormalizer.InvalidCredentialKeyMessage;
            return false;
        }

        if (CredDeleteW(targetName, GenericCredential, 0))
        {
            return true;
        }

        var error = Marshal.GetLastPInvokeError();
        if (error != ErrorNotFound)
        {
            errorMessage = $"Windows Credential Manager could not remove the key (error {error}).";
        }

        return false;
    }

    public IReadOnlyCollection<string> ListStoredCredentialKeys()
    {
        if (!OperatingSystem.IsWindows() ||
            !CredEnumerateW(CredentialKeyNormalizer.TargetPrefix + "*", 0, out var count, out var credentials))
        {
            return [];
        }

        try
        {
            var keys = new List<string>();
            for (uint index = 0; index < count; index++)
            {
                var credential = credentials[index];
                if (credential->Type == GenericCredential && credential->Blob != 0 &&
                    credential->BlobSize is > 0 and <= CredentialKeyNormalizer.MaxSecretBytes &&
                    CredentialKeyNormalizer.TryGetCredentialKey(Marshal.PtrToStringUni(credential->TargetName), out var key))
                {
                    keys.Add(key);
                }
            }

            return keys;
        }
        finally
        {
            for (uint index = 0; index < count; index++)
            {
                CryptographicOperations.ZeroMemory(credentials[index]->GetBlob());
            }

            CredFree(credentials);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public nint TargetName;
        public nint Comment;
        public FILETIME LastWritten;
        public uint BlobSize;
        public nint Blob;
        public uint Persist;
        public uint AttributeCount;
        public nint Attributes;
        public nint TargetAlias;
        public nint UserName;

        public readonly Span<byte> GetBlob() => Blob == 0 ? Span<byte>.Empty : new((void*)Blob, (int)BlobSize);
    }

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWriteW(in NativeCredential credential, uint flags);

    [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredReadW(string targetName, uint type, uint flags, out NativeCredential* credential);

    [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDeleteW(string targetName, uint type, uint flags);

    [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredEnumerateW(string filter, uint flags, out uint count, out NativeCredential** credentials);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern void CredFree(void* buffer);
}
