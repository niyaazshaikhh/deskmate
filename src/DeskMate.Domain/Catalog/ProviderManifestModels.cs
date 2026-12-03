using System.Collections.ObjectModel;
using System.Text;
using DeskMate.Domain.Updates;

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
    string? HeaderOrParamName = null)
{
    public bool UsesProviderNamespace(string providerId) =>
        (Mode == ProviderAuthMode.None && CredentialKey.Length == 0) ||
        (!string.IsNullOrWhiteSpace(providerId) && StringComparer.Ordinal.Equals(CredentialKey, providerId));

    /// <summary>The approved origin is supplied by the adapter's trusted provider configuration.</summary>
    public bool CanSendCredential(string providerId, Uri approvedOrigin, Uri requestUri) =>
        Mode != ProviderAuthMode.None && UsesProviderNamespace(providerId) &&
        ProviderEndpointPolicy.IsSameOrigin(approvedOrigin, requestUri) &&
        (approvedOrigin.Scheme is "https" or "wss"
            ? ProviderEndpointPolicy.IsPublicHost(approvedOrigin) || approvedOrigin.IsLoopback
            : approvedOrigin.IsLoopback && approvedOrigin.Scheme is "http" or "ws");
}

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
    public ModelCatalogEntry ToModelCatalogEntry(string? providerId = null) =>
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
            AdapterOptions: AdapterOptions,
            ProviderId: providerId);
}

/// <summary>Optional Tier 2 compiled protocol adapter pack descriptor declared by a provider manifest.</summary>
public sealed record AdapterPackDescriptor(
    string AssemblyFile,
    Sha256Digest Sha256,
    string? Signature = null,
    string? MinContractVersion = null);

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
    IReadOnlyDictionary<string, string>? AdapterOptions = null,
    AdapterPackDescriptor? AdapterPack = null,
    Uri? SourceUrl = null)
{
    /// <summary>Maps this validated manifest cleanly onto a single canonical <see cref="ProviderCatalogEntry"/>.</summary>
    public ProviderCatalogEntry ToCatalogEntry(
        ProviderOrigin origin = ProviderOrigin.Registry,
        ProviderInstallState installState = ProviderInstallState.Available,
        string? availableVersion = null,
        bool isUnverifiedLocalPack = false) =>
        new(
            Id: Id,
            DisplayName: DisplayName,
            Models: Array.AsReadOnly(Models.Select(model => model.ToModelCatalogEntry(Id)).ToArray()),
            ManifestVersion: ManifestVersion,
            AvailableVersion: availableVersion,
            ProtocolAdapter: ProtocolAdapter,
            TermsUrl: TermsUrl,
            Summary: Summary,
            Origin: origin,
            InstallState: installState,
            Endpoint: Endpoint,
            Auth: Auth,
            AdapterOptions: AdapterOptions,
            SourceUrl: SourceUrl,
            IsUnverifiedLocalPack: isUnverifiedLocalPack);
}

/// <summary>Single security helper blocking API keys, tokens, and credential secrets from non-secret model options.</summary>
public static class ModelOptionSecurity
{
    public const int MaxModelBuckets = 32;
    public const int MaxOptionsPerModel = 16;
    public const int MaxKeyLength = 64;
    public const int MaxValueLength = 256;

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

    public static ModelSettingDefinition? FindDefinition(ModelCatalogEntry model, string? key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > MaxKeyLength || IsForbiddenSecretKey(key))
        {
            return null;
        }

        var trimmed = key.Trim();
        return model.SettingDefinitions?.FirstOrDefault(definition => StringComparer.Ordinal.Equals(definition.Key, trimmed));
    }

    /// <summary>Normalizes a declared option. An empty value clears the override.</summary>
    public static bool TryNormalizeValue(ModelSettingDefinition definition, string? value, out string? normalized)
    {
        normalized = null;
        if (value is { Length: > MaxValueLength })
        {
            return false;
        }

        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return true;
        }

        switch (definition.Kind)
        {
            case ModelSettingKind.Text:
                break;
            case ModelSettingKind.Choice when definition.AllowedValues is { Count: > 0 }:
                break;
            case ModelSettingKind.Boolean when bool.TryParse(trimmed, out var parsed):
                trimmed = parsed ? "true" : "false";
                break;
            default:
                return false;
        }

        if (definition.AllowedValues is { Count: > 0 } allowed &&
            !allowed.Contains(trimmed, definition.Kind == ModelSettingKind.Boolean ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal))
        {
            return false;
        }

        normalized = trimmed;
        return true;
    }

    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? SanitizeModelOptions(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? rawOptions,
        Func<string, ModelCatalogEntry?> findInstalledModel) =>
        rawOptions is null ? null : SanitizeModelOptions(
            rawOptions.Where(pair => pair.Value is not null)
                .Select(pair => (pair.Key, pair.Value.Select(option => (option.Key, (string?)option.Value)))),
            findInstalledModel);

    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? SanitizeModelOptions(
        IEnumerable<(string ModelId, IEnumerable<(string Key, string? Value)> Options)> rawOptions,
        Func<string, ModelCatalogEntry?> findInstalledModel)
    {
        var cleanedModels = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var (modelId, options) in rawOptions)
        {
            if (string.IsNullOrWhiteSpace(modelId) ||
                findInstalledModel(modelId.Trim()) is not { SettingDefinitions.Count: > 0 } model ||
                cleanedModels.ContainsKey(model.QualifiedId))
            {
                continue;
            }

            var cleanedEntries = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, value) in options)
            {
                if (FindDefinition(model, key) is { } definition &&
                    TryNormalizeValue(definition, value, out var normalized) &&
                    normalized is not null)
                {
                    cleanedEntries.TryAdd(definition.Key, normalized);
                    if (cleanedEntries.Count == MaxOptionsPerModel)
                    {
                        break;
                    }
                }
            }
            if (cleanedEntries.Count == 0)
            {
                continue;
            }

            cleanedModels.Add(model.QualifiedId, new ReadOnlyDictionary<string, string>(cleanedEntries));
            if (cleanedModels.Count == MaxModelBuckets)
            {
                break;
            }
        }

        return cleanedModels.Count == 0 ? null : new ReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>(cleanedModels);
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
