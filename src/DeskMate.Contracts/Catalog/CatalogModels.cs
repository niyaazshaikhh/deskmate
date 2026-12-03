namespace DeskMate.Domain;

/// <summary>Provider-neutral reasoning levels offered by a catalog model.</summary>
public enum ExtendedThinkingLevel
{
    /// <summary>Low reasoning effort for fast responses.</summary>
    Low,

    /// <summary>Balanced reasoning effort.</summary>
    Medium,

    /// <summary>High reasoning effort for complex multi-step problems.</summary>
    High
}

/// <summary>A catalog model entry supporting built-in mocks and modular declarative manifests.</summary>
/// <param name="Id">Unique model identifier within the provider.</param>
/// <param name="DisplayName">Human-readable model name.</param>
/// <param name="Description">Concise description of intended model capabilities.</param>
/// <param name="SupportedExtendedThinkingLevels">Reasoning levels supported by this model.</param>
/// <param name="DefaultExtendedThinkingLevel">Default reasoning level when extended thinking is supported.</param>
/// <param name="IsRecommended">Whether this model is highlighted as recommended.</param>
/// <param name="Capabilities">Human-readable capability badges declared for this model.</param>
/// <param name="ApiModelPath">Optional upstream API model path or resource identifier.</param>
/// <param name="SettingDefinitions">Optional non-secret per-model option schemas.</param>
/// <param name="AdapterOptions">Optional non-secret model-level adapter configuration flags.</param>
/// <param name="ProviderId">Owning provider identifier.</param>
public sealed record ModelCatalogEntry(
    string Id,
    string DisplayName,
    string Description,
    IReadOnlyList<ExtendedThinkingLevel> SupportedExtendedThinkingLevels,
    ExtendedThinkingLevel? DefaultExtendedThinkingLevel,
    bool IsRecommended = false,
    IReadOnlyList<string>? Capabilities = null,
    string? ApiModelPath = null,
    IReadOnlyList<ModelSettingDefinition>? SettingDefinitions = null,
    IReadOnlyDictionary<string, string>? AdapterOptions = null,
    string? ProviderId = null)
{
    /// <summary>Indicates whether the model supports one or more extended thinking levels.</summary>
    public bool SupportsExtendedThinking => SupportedExtendedThinkingLevels.Count > 0;

    /// <summary>Provider-qualified model identifier (<c>providerId/modelId</c>) when <see cref="ProviderId"/> is set.</summary>
    public string QualifiedId => ProviderId is { } owner ? ProviderModelIdentity.Create(owner, Id) : Id;
}

/// <summary>Origin distinguishing built-in bundled providers from modular registry and external providers.</summary>
public enum ProviderOrigin
{
    /// <summary>Built into the DeskMate application binary.</summary>
    BuiltIn,

    /// <summary>Discovered from the remote curated provider registry.</summary>
    Registry,

    /// <summary>Staged from a Debug-only local testing provider directory.</summary>
    LocalTesting,

    /// <summary>Loaded from the user's external providers directory.</summary>
    External
}

/// <summary>Installation lifecycle state of a catalog provider.</summary>
public enum ProviderInstallState
{
    /// <summary>Always available as a built-in provider.</summary>
    BuiltIn,

    /// <summary>Available for download from the remote registry.</summary>
    Available,

    /// <summary>Download or installation currently in progress.</summary>
    Downloading,

    /// <summary>Installed locally and ready to use.</summary>
    Installed,

    /// <summary>Installed locally with a newer verified version available remotely.</summary>
    UpdateAvailable,

    /// <summary>The provider requires a protocol adapter that is unavailable on this host.</summary>
    Unavailable
}

/// <summary>A provider catalog entry and its declared models.</summary>
/// <param name="Id">Unique provider slug.</param>
/// <param name="DisplayName">Human-readable provider display name.</param>
/// <param name="Models">Models offered by this provider.</param>
/// <param name="ManifestVersion">Installed or advertised manifest semantic version.</param>
/// <param name="AvailableVersion">Newer remote version available when <see cref="InstallState"/> is <see cref="ProviderInstallState.UpdateAvailable"/>.</param>
/// <param name="ProtocolAdapter">Protocol adapter ID matching <c>IModelProtocolAdapter.AdapterId</c>.</param>
/// <param name="TermsUrl">Public HTTPS URL for provider terms of service.</param>
/// <param name="Summary">Short one-sentence disclosure/summary shown in the UI.</param>
/// <param name="Origin">Discovery source of the provider.</param>
/// <param name="InstallState">Current install lifecycle state.</param>
/// <param name="Endpoint">Declared API or WebSocket endpoint URL.</param>
/// <param name="Auth">Non-secret credential transport contract.</param>
/// <param name="AdapterOptions">Optional non-secret provider-level adapter configuration flags.</param>
/// <param name="SourceUrl">Optional public HTTPS URL pointing to the provider source code.</param>
/// <param name="IsUnverifiedLocalPack">True when loaded from an unsigned local pack in opt-in Developer mode.</param>
public sealed record ProviderCatalogEntry(
    string Id,
    string DisplayName,
    IReadOnlyList<ModelCatalogEntry> Models,
    string ManifestVersion = "1.0.0",
    string? AvailableVersion = null,
    string ProtocolAdapter = "openai-compatible",
    string? TermsUrl = null,
    string? Summary = null,
    ProviderOrigin Origin = ProviderOrigin.BuiltIn,
    ProviderInstallState InstallState = ProviderInstallState.BuiltIn,
    string? Endpoint = null,
    ProviderAuthContract? Auth = null,
    IReadOnlyDictionary<string, string>? AdapterOptions = null,
    Uri? SourceUrl = null,
    bool IsUnverifiedLocalPack = false)
{
    /// <summary>Returns <c>true</c> when this provider is built in or installed locally.</summary>
    public bool IsInstalled =>
        InstallState is ProviderInstallState.BuiltIn or ProviderInstallState.Installed or ProviderInstallState.UpdateAvailable;
}
