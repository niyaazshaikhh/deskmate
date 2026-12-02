using System.Collections.ObjectModel;
using System.Text;

namespace DeskMate.Domain;

/// <summary>Authentication transport strategy declared by a provider manifest (non-secret metadata only).</summary>
public enum ProviderAuthMode
{
    None,
    BearerHeader,
    CustomHeader,
    QueryParam
}

/// <summary>Declarative authentication binding mapping an OS Credential Store slot onto HTTP/WebSocket transport.</summary>
public sealed record ProviderAuthContract(
    string CredentialKey,
    ProviderAuthMode Mode,
    string? HeaderOrParamName = null);

/// <summary>UI input kind for a plug-in model's optional non-secret runtime preference.</summary>
public enum ModelSettingKind
{
    Text,
    Choice,
    Boolean
}

/// <summary>Capability-driven non-secret model setting schema declared inside a provider manifest.</summary>
public sealed record ModelSettingDefinition(
    string Key,
    string Label,
    ModelSettingKind Kind,
    string DefaultValue,
    IReadOnlyList<string>? AllowedValues = null,
    string? Description = null);

/// <summary>Validated model definition parsed from a <see cref="ProviderManifest"/>.</summary>
public sealed record ProviderManifestModel(
    string Id,
    string DisplayName,
    string Description,
    IReadOnlyList<string> Capabilities,
    IReadOnlyList<ExtendedThinkingLevel> SupportedExtendedThinkingLevels,
    ExtendedThinkingLevel? DefaultExtendedThinkingLevel = null,
    bool IsRecommended = false,
    string? ApiModelPath = null,
    IReadOnlyList<ModelSettingDefinition>? SettingDefinitions = null,
    IReadOnlyDictionary<string, string>? AdapterOptions = null)
{
    public ModelCatalogEntry ToModelCatalogEntry() =>
        new(
            Id: Id,
            DisplayName: DisplayName,
            Description: Description,
            SupportedExtendedThinkingLevels: SupportedExtendedThinkingLevels,
            DefaultExtendedThinkingLevel: DefaultExtendedThinkingLevel,
            IsRecommended: IsRecommended,
            Capabilities: Capabilities,
            ApiModelPath: ApiModelPath,
            SettingDefinitions: SettingDefinitions,
            AdapterOptions: AdapterOptions);
}

/// <summary>Non-executable declarative provider manifest aligned with DeskMate's schema contract.</summary>
public sealed record ProviderManifest(
    int SchemaVersion,
    string Id,
    string DisplayName,
    string ManifestVersion,
    string MinAppVersion,
    string ProtocolAdapter,
    string Endpoint,
    ProviderAuthContract Auth,
    string TermsUrl,
    string Summary,
    IReadOnlyList<ProviderManifestModel> Models,
    IReadOnlyDictionary<string, string>? AdapterOptions = null)
{
    /// <summary>Maps this validated manifest cleanly onto a single canonical <see cref="ProviderCatalogEntry"/>.</summary>
    public ProviderCatalogEntry ToCatalogEntry(
        ProviderOrigin origin = ProviderOrigin.Registry,
        ProviderInstallState installState = ProviderInstallState.Available,
        string? availableVersion = null) =>
        new(
            Id: Id,
            DisplayName: DisplayName,
            Models: Array.AsReadOnly(Models.Select(model => model.ToModelCatalogEntry()).ToArray()),
            ManifestVersion: ManifestVersion,
            AvailableVersion: availableVersion,
            ProtocolAdapter: ProtocolAdapter,
            TermsUrl: TermsUrl,
            Summary: Summary,
            Origin: origin,
            InstallState: installState,
            Endpoint: Endpoint,
            Auth: Auth,
            AdapterOptions: AdapterOptions);
}

/// <summary>Single security helper blocking API keys, tokens, and credential secrets from non-secret model options.</summary>
public static class ModelOptionSecurity
{
    private static readonly HashSet<string> ForbiddenExactTokens = new(StringComparer.Ordinal)
    {
        "apikey",
        "authorization",
        "bearer",
        "credential",
        "credentials",
        "passphrase",
        "passwd",
        "password",
        "passwords",
        "pwd",
        "secret",
        "secrets",
        "token"
    };

    private static readonly HashSet<string> SecretKeyQualifiers = new(StringComparer.Ordinal)
    {
        "access",
        "api",
        "auth",
        "encryption",
        "master",
        "private",
        "secret",
        "session",
        "signing"
    };

    public static bool IsForbiddenSecretKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var tokens = TokenizeKey(key);
        if (tokens.Count == 0)
        {
            return false;
        }

        if (tokens.Count == 1 && StringComparer.Ordinal.Equals(tokens[0], "key"))
        {
            return true;
        }

        foreach (var token in tokens)
        {
            if (ForbiddenExactTokens.Contains(token))
            {
                return true;
            }
        }

        return tokens.Contains("key", StringComparer.Ordinal) &&
               tokens.Any(token => SecretKeyQualifiers.Contains(token));
    }

    public static void ThrowIfForbiddenSecretKey(string key, string paramName = "key")
    {
        if (IsForbiddenSecretKey(key))
        {
            throw new ArgumentException(
                $"Option key '{key}' is not permitted in non-secret settings because it resembles a credential or token.",
                paramName);
        }
    }

    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? SanitizeModelOptions(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? rawOptions)
    {
        if (rawOptions is null || rawOptions.Count == 0)
        {
            return null;
        }

        var cleanedModels = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var (modelId, options) in rawOptions)
        {
            if (string.IsNullOrWhiteSpace(modelId) || options is null || options.Count == 0)
            {
                continue;
            }

            var cleanedEntries = SanitizeFlatOptions(options);
            if (cleanedEntries is { Count: > 0 })
            {
                cleanedModels[modelId.Trim()] = cleanedEntries;
            }
        }

        return cleanedModels.Count == 0 ? null : new ReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>(cleanedModels);
    }

    public static IReadOnlyDictionary<string, string>? SanitizeFlatOptions(IReadOnlyDictionary<string, string>? rawOptions)
    {
        if (rawOptions is null || rawOptions.Count == 0)
        {
            return null;
        }

        var cleaned = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in rawOptions)
        {
            if (string.IsNullOrWhiteSpace(key) || value is null || IsForbiddenSecretKey(key))
            {
                continue;
            }

            cleaned[key.Trim()] = value;
        }

        return cleaned.Count == 0 ? null : new ReadOnlyDictionary<string, string>(cleaned);
    }

    private static List<string> TokenizeKey(string key)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();

        for (var i = 0; i < key.Length; i++)
        {
            var ch = key[i];
            if (!char.IsLetterOrDigit(ch))
            {
                FlushToken(tokens, current);
                continue;
            }

            if (char.IsUpper(ch) && current.Length > 0)
            {
                var prev = key[i - 1];
                var nextIsLower = i + 1 < key.Length && char.IsLower(key[i + 1]);
                if (char.IsLower(prev) || char.IsDigit(prev) || (char.IsUpper(prev) && nextIsLower))
                {
                    FlushToken(tokens, current);
                }
            }

            current.Append(char.ToLowerInvariant(ch));
        }

        FlushToken(tokens, current);
        return tokens;
    }

    private static void FlushToken(List<string> tokens, StringBuilder buffer)
    {
        if (buffer.Length > 0)
        {
            tokens.Add(buffer.ToString());
            buffer.Clear();
        }
    }
}
