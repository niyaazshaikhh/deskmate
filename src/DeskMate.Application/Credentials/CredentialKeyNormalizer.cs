using System.Diagnostics.CodeAnalysis;
using System.Text;
using DeskMate.Application.Catalog;

namespace DeskMate.Application.Credentials;

public static class CredentialKeyNormalizer
{
    public const string TargetPrefix = "DeskMate:Provider:";
    public const int MaxSecretBytes = 2048;
    public const string InvalidCredentialKeyMessage = "Choose a valid provider before continuing.";

    private static readonly UTF8Encoding SecretEncoding = new(false, throwOnInvalidBytes: true);

    public static bool IsValidCredentialKey([NotNullWhen(true)] string? credentialKey) =>
        credentialKey is not null && ProviderManifestValidator.IsSafeProviderId(credentialKey);

    public static bool TryGetTargetName(string? credentialKey, [NotNullWhen(true)] out string? targetName)
    {
        targetName = IsValidCredentialKey(credentialKey) ? TargetPrefix + credentialKey : null;
        return targetName is not null;
    }

    public static bool TryGetCredentialKey(string? targetName, [NotNullWhen(true)] out string? credentialKey)
    {
        credentialKey = targetName?.StartsWith(TargetPrefix, StringComparison.Ordinal) == true
            ? targetName[TargetPrefix.Length..]
            : null;
        if (IsValidCredentialKey(credentialKey))
        {
            return true;
        }

        credentialKey = null;
        return false;
    }

    public static bool TryGetSecretByteCount(string? secret, out int byteCount, out string? errorMessage)
    {
        byteCount = 0;
        if (string.IsNullOrWhiteSpace(secret))
        {
            errorMessage = "Enter a key before selecting Save.";
            return false;
        }

        try
        {
            if (secret.Length <= MaxSecretBytes)
            {
                byteCount = SecretEncoding.GetByteCount(secret);
                if (byteCount <= MaxSecretBytes)
                {
                    errorMessage = null;
                    return true;
                }
            }
        }
        catch (EncoderFallbackException)
        {
            errorMessage = "The key contains invalid characters. Check the value and try again.";
            return false;
        }

        byteCount = 0;
        errorMessage = $"The key must be {MaxSecretBytes} UTF-8 bytes or fewer.";
        return false;
    }
}
