namespace DeskMate.Domain;

/// <summary>Provider-neutral reasoning levels offered by a catalog model.</summary>
public enum ExtendedThinkingLevel
{
    Low,
    Medium,
    High
}

/// <summary>A catalog model entry supporting built-in mocks and modular declarative manifests.</summary>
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
    public bool SupportsExtendedThinking => SupportedExtendedThinkingLevels.Count > 0;
    public string QualifiedId => ProviderId is { } owner ? ProviderModelIdentity.Create(owner, Id) : Id;
}

/// <summary>Origin distinguishing built-in bundled providers from modular registry and external providers.</summary>
public enum ProviderOrigin
{
    BuiltIn,
    Registry,
    LocalTesting,
    External
}

/// <summary>Installation lifecycle state of a catalog provider.</summary>
public enum ProviderInstallState
{
    BuiltIn,
    Available,
    Downloading,
    Installed,
    UpdateAvailable
}

/// <summary>A provider catalog entry and its declared models.</summary>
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
    public bool IsInstalled =>
        InstallState is ProviderInstallState.BuiltIn or ProviderInstallState.Installed or ProviderInstallState.UpdateAvailable;
}

/// <summary>Stable fictional catalog used by the mock screens, state store, and registry previews.</summary>
public static class MockModelCatalog
{
    private static readonly IReadOnlyList<ExtendedThinkingLevel> AdjustableLevels = Array.AsReadOnly(
        [ExtendedThinkingLevel.Low, ExtendedThinkingLevel.Medium, ExtendedThinkingLevel.High]);
    private static readonly IReadOnlyList<ExtendedThinkingLevel> NoThinkingLevels = Array.Empty<ExtendedThinkingLevel>();

    public static IReadOnlyList<ProviderCatalogEntry> Providers { get; } = Array.AsReadOnly(
    [
        new ProviderCatalogEntry(
            "example-provider-a",
            "Example Provider A",
            Array.AsReadOnly(
            [
                new ModelCatalogEntry(
                    "example-a-guided",
                    "Aster Guided",
                    "For complex, multi-step tasks where additional reasoning can help.",
                    AdjustableLevels,
                    ExtendedThinkingLevel.Low,
                    IsRecommended: true,
                    Capabilities: Array.AsReadOnly(["Extended reasoning"]))
            ]),
            ManifestVersion: "1.0.0",
            ProtocolAdapter: "openai-compatible",
            TermsUrl: "https://example.com/providers/example-a/terms",
            Summary: "Built-in fictional guided reasoning provider (mock catalog only).",
            Origin: ProviderOrigin.BuiltIn,
            InstallState: ProviderInstallState.BuiltIn),
        new ProviderCatalogEntry(
            "example-provider-b",
            "Example Provider B",
            Array.AsReadOnly(
            [
                new ModelCatalogEntry(
                    "example-b-guided",
                    "Birch Guided",
                    "Natural, low-latency live voice help for everyday tasks.",
                    NoThinkingLevels,
                    null,
                    IsRecommended: false,
                    Capabilities: Array.AsReadOnly(["Live audio", "Text + images"]))
            ]),
            ManifestVersion: "1.0.0",
            ProtocolAdapter: "google-gemini",
            TermsUrl: "https://example.com/providers/example-b/terms",
            Summary: "Built-in fictional low-latency live voice provider (mock catalog only).",
            Origin: ProviderOrigin.BuiltIn,
            InstallState: ProviderInstallState.BuiltIn)
    ]);

    /// <summary>Fictional remote registry entries used only by Phase 3/4 mock Browse UI and unit tests.</summary>
    public static IReadOnlyList<ProviderCatalogEntry> RegistryProviders { get; } = Array.AsReadOnly(
    [
        new ProviderCatalogEntry(
            "example-provider-c",
            "Example Provider C",
            Array.AsReadOnly(
            [
                new ModelCatalogEntry(
                    "example-c-vision",
                    "Cedar Vision",
                    "High-clarity document and UI inspection with adjustable reasoning (mock registry).",
                    AdjustableLevels,
                    ExtendedThinkingLevel.Low,
                    IsRecommended: false,
                    Capabilities: Array.AsReadOnly(["Vision", "Streaming", "Extended reasoning"]))
            ]),
            ManifestVersion: "1.2.0",
            AvailableVersion: null,
            ProtocolAdapter: "anthropic-messages",
            TermsUrl: "https://example.com/providers/example-c/terms",
            Summary: "Fictional modular cloud vision provider from the mock remote registry.",
            Origin: ProviderOrigin.Registry,
            InstallState: ProviderInstallState.Available),
        new ProviderCatalogEntry(
            "example-provider-d",
            "Example Provider D",
            Array.AsReadOnly(
            [
                new ModelCatalogEntry(
                    "example-d-local",
                    "Dune Local Vision",
                    "On-device quantized screen guidance with zero external network calls (mock registry).",
                    NoThinkingLevels,
                    null,
                    IsRecommended: false,
                    Capabilities: Array.AsReadOnly(["Local runtime", "Vision", "Streaming"]))
            ]),
            ManifestVersion: "1.0.0",
            AvailableVersion: null,
            ProtocolAdapter: "ollama-local",
            TermsUrl: "https://example.com/providers/example-d/terms",
            Summary: "Fictional local on-device vision plug-in from the mock remote registry.",
            Origin: ProviderOrigin.Registry,
            InstallState: ProviderInstallState.Available),
        new ProviderCatalogEntry(
            "example-provider-e",
            "Example Provider E",
            Array.AsReadOnly(
            [
                new ModelCatalogEntry(
                    "example-e-live",
                    "Elm Live",
                    "Fast multimodal screen and speech guidance (mock registry preview).",
                    NoThinkingLevels,
                    null,
                    IsRecommended: false,
                    Capabilities: Array.AsReadOnly(["Vision", "Live audio", "Streaming"]))
            ]),
            ManifestVersion: "1.1.0",
            AvailableVersion: "1.3.0",
            ProtocolAdapter: "google-gemini",
            TermsUrl: "https://example.com/providers/example-e/terms",
            Summary: "Fictional multimodal assistant plug-in from the mock remote registry.",
            Origin: ProviderOrigin.Registry,
            InstallState: ProviderInstallState.Available)
    ]);

    public static IReadOnlyList<ModelCatalogEntry> Models { get; } = Array.AsReadOnly(
        Providers.SelectMany(provider => provider.Models).ToArray());

    public static ModelCatalogEntry? FindModel(string modelId) =>
        ProviderModelIdentity.Resolve(Providers, modelId);

    /// <summary>Looks up a model across both built-in providers and mock remote registry entries.</summary>
    public static ModelCatalogEntry? FindAnyModel(string modelId) =>
        ProviderModelIdentity.Resolve(Providers.Concat(RegistryProviders), modelId);
}
