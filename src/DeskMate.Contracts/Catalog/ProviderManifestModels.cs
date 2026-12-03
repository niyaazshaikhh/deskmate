using System.Collections.ObjectModel;
using System.Text;
using DeskMate.Domain.Updates;

namespace DeskMate.Domain;

/// <summary>Authentication transport strategy declared by a provider manifest (non-secret metadata only).</summary>
public enum ProviderAuthMode
{
    /// <summary>No API credential required (for example local loopback runtimes).</summary>
    None,

    /// <summary>Send credential as an HTTP <c>Authorization: Bearer</c> header.</summary>
    BearerHeader,

    /// <summary>Send credential in a named HTTP header.</summary>
    CustomHeader,

    /// <summary>Send credential in a named URL query parameter.</summary>
    QueryParam
}

/// <summary>Declarative authentication binding mapping an OS Credential Store slot onto HTTP/WebSocket transport.</summary>
/// <param name="CredentialKey">Credential vault key binding (must match the provider ID when auth is enabled).</param>
/// <param name="Mode">Transport placement strategy for the credential.</param>
/// <param name="HeaderOrParamName">HTTP header or query parameter name for custom auth modes.</param>
public sealed record ProviderAuthContract(
    string CredentialKey,
    ProviderAuthMode Mode,
    string? HeaderOrParamName = null)
{
    /// <summary>Returns <c>true</c> when the credential slot belongs strictly to <paramref name="providerId"/>.</summary>
    public bool UsesProviderNamespace(string providerId) =>
        (Mode == ProviderAuthMode.None && CredentialKey.Length == 0) ||
        (!string.IsNullOrWhiteSpace(providerId) && StringComparer.Ordinal.Equals(CredentialKey, providerId));

    /// <summary>Checks whether sending a credential to <paramref name="requestUri"/> matches the approved provider origin.</summary>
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
    /// <summary>Free-form short non-secret text input.</summary>
    Text,

    /// <summary>Enumerated single-selection dropdown option.</summary>
    Choice,

    /// <summary>Boolean toggle option.</summary>
    Boolean
}

/// <summary>Capability-driven non-secret model setting schema declared inside a provider manifest.</summary>
/// <param name="Key">Unique non-secret setting key stored under model options.</param>
/// <param name="Label">Human-readable label for Settings UI.</param>
/// <param name="Kind">Control/validation kind.</param>
/// <param name="DefaultValue">Default serialized value.</param>
/// <param name="AllowedValues">Optional finite list of permitted string values.</param>
/// <param name="Description">Optional concise helper copy.</param>
public sealed record ModelSettingDefinition(
    string Key,
    string Label,
    ModelSettingKind Kind,
    string DefaultValue,
    IReadOnlyList<string>? AllowedValues = null,
    string? Description = null);

/// <summary>Validated model definition parsed from a <see cref="ProviderManifest"/>.</summary>
/// <param name="Id">Unique model identifier within the provider.</param>
/// <param name="DisplayName">Human-readable model name.</param>
/// <param name="Description">Concise description shown in model lists.</param>
/// <param name="Capabilities">Capability badges declared by this model.</param>
/// <param name="SupportedExtendedThinkingLevels">Supported thinking effort levels.</param>
/// <param name="DefaultExtendedThinkingLevel">Default thinking level when supported.</param>
/// <param name="IsRecommended">Whether this model is flagged as recommended.</param>
/// <param name="ApiModelPath">Upstream API path/identifier for the adapter.</param>
/// <param name="SettingDefinitions">Optional non-secret model setting definitions.</param>
/// <param name="AdapterOptions">Optional non-secret model-level adapter flags.</param>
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
    /// <summary>Converts this manifest model entry into a <see cref="ModelCatalogEntry"/>.</summary>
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
/// <param name="AssemblyFile">Filename-only <c>.dll</c> assembly name inside the pack folder.</param>
/// <param name="Sha256">Expected 64-hex SHA-256 digest of the assembly bytes.</param>
/// <param name="Signature">Optional base64 ECDSA P-256 signature over the assembly bytes.</param>
/// <param name="MinContractVersion">Optional minimum compatible host <c>DeskMate.Contracts</c> version.</param>
public sealed record AdapterPackDescriptor(
    string AssemblyFile,
    Sha256Digest Sha256,
    string? Signature = null,
    string? MinContractVersion = null);

/// <summary>Non-executable declarative provider manifest aligned with DeskMate's schema contract.</summary>
/// <param name="SchemaVersion">Manifest schema version (currently <c>1</c>).</param>
/// <param name="Id">Unique lowercase provider slug.</param>
/// <param name="DisplayName">Human-readable provider name.</param>
/// <param name="ManifestVersion">Semantic version (<c>MAJOR.MINOR.PATCH</c>) of the manifest pack.</param>
/// <param name="MinAppVersion">Minimum required DeskMate host version.</param>
/// <param name="ProtocolAdapter">Registered adapter identifier.</param>
/// <param name="Endpoint">Primary API or WebSocket endpoint URL.</param>
/// <param name="Auth">Declarative non-secret credential binding.</param>
/// <param name="TermsUrl">Public HTTPS terms URL shown before first session use.</param>
/// <param name="Summary">Short one-sentence summary shown in catalog cards.</param>
/// <param name="Models">Non-empty list of models exposed by this provider.</param>
/// <param name="AdapterOptions">Optional non-secret provider-level adapter options.</param>
/// <param name="AdapterPack">Optional Tier 2 compiled adapter assembly descriptor.</param>
/// <param name="SourceUrl">Optional public HTTPS link to the open-source provider repository.</param>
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
    /// <summary>Maximum number of model option buckets persisted.</summary>
    public const int MaxModelBuckets = 32;

    /// <summary>Maximum number of options persisted per model.</summary>
    public const int MaxOptionsPerModel = 16;

    /// <summary>Maximum length of an option key.</summary>
    public const int MaxKeyLength = 64;

    /// <summary>Maximum length of an option value.</summary>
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

    /// <summary>Returns <c>true</c> if <paramref name="key"/> resembles a credential, password, or token name.</summary>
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

    /// <summary>Finds a declared non-secret <see cref="ModelSettingDefinition"/> for <paramref name="model"/>.</summary>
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

    /// <summary>Sanitizes raw persisted model option maps against installed model schemas.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? SanitizeModelOptions(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? rawOptions,
        Func<string, ModelCatalogEntry?> findInstalledModel) =>
        rawOptions is null ? null : SanitizeModelOptions(
            rawOptions.Where(pair => pair.Value is not null)
                .Select(pair => (pair.Key, pair.Value.Select(option => (option.Key, (string?)option.Value)))),
            findInstalledModel);

    /// <summary>Sanitizes raw enumerable model option pairs against installed model schemas.</summary>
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
