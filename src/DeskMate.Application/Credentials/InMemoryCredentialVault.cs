using System.Collections.Concurrent;

namespace DeskMate.Application.Credentials;

public sealed class InMemoryCredentialVault : ICredentialVault
{
    private readonly ConcurrentDictionary<string, string> _secrets = new(StringComparer.Ordinal);

    public bool IsOsBacked => false;

    public bool TrySaveSecret(string credentialKey, string secret, out string? errorMessage)
    {
        if (!CredentialKeyNormalizer.IsValidCredentialKey(credentialKey))
        {
            errorMessage = CredentialKeyNormalizer.InvalidCredentialKeyMessage;
            return false;
        }

        if (!CredentialKeyNormalizer.TryGetSecretByteCount(secret, out _, out errorMessage))
        {
            return false;
        }

        _secrets[credentialKey] = secret;
        return true;
    }

    public bool TryGetSecret(string credentialKey, out string? secret)
    {
        secret = null;
        return CredentialKeyNormalizer.IsValidCredentialKey(credentialKey) && _secrets.TryGetValue(credentialKey, out secret);
    }

    public bool TryDeleteSecret(string credentialKey, out string? errorMessage)
    {
        if (!CredentialKeyNormalizer.IsValidCredentialKey(credentialKey))
        {
            errorMessage = CredentialKeyNormalizer.InvalidCredentialKeyMessage;
            return false;
        }

        errorMessage = null;
        return _secrets.TryRemove(credentialKey, out _);
    }

    public bool HasSecret(string credentialKey) =>
        CredentialKeyNormalizer.IsValidCredentialKey(credentialKey) && _secrets.ContainsKey(credentialKey);

    public IReadOnlyCollection<string> ListStoredCredentialKeys() => _secrets.Keys.ToArray();
}
