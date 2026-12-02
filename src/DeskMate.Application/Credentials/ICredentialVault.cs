namespace DeskMate.Application.Credentials;

public interface ICredentialVault
{
    bool IsOsBacked { get; }
    bool TrySaveSecret(string credentialKey, string secret, out string? errorMessage);
    bool TryGetSecret(string credentialKey, out string? secret);
    bool TryDeleteSecret(string credentialKey, out string? errorMessage);
    bool HasSecret(string credentialKey);
    IReadOnlyCollection<string> ListStoredCredentialKeys();
}
