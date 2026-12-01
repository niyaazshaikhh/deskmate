namespace DeskMate.Domain;

/// <summary>Provider-neutral reasoning levels offered by a catalog model.</summary>
public enum ExtendedThinkingLevel
{
    Low,
    Medium,
    High
}

/// <summary>A fictional, deterministic model entry used by Phase 2 UI mocks.</summary>
public sealed record ModelCatalogEntry(
    string Id,
    string DisplayName,
    string Description,
    IReadOnlyList<ExtendedThinkingLevel> SupportedExtendedThinkingLevels,
    ExtendedThinkingLevel? DefaultExtendedThinkingLevel,
    bool IsRecommended = false,
    IReadOnlyList<string>? Capabilities = null)
{
    public bool SupportsExtendedThinking => SupportedExtendedThinkingLevels.Count > 0;
}

/// <summary>A fictional provider label and its mock catalog entries.</summary>
public sealed record ProviderCatalogEntry(
    string Id,
    string DisplayName,
    IReadOnlyList<ModelCatalogEntry> Models);

/// <summary>Stable fictional catalog used by the mock screens and state store.</summary>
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
            ])),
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
            ]))
    ]);

    public static IReadOnlyList<ModelCatalogEntry> Models { get; } = Array.AsReadOnly(
        Providers.SelectMany(provider => provider.Models).ToArray());

    public static ModelCatalogEntry? FindModel(string modelId) =>
        Models.FirstOrDefault(model => StringComparer.Ordinal.Equals(model.Id, modelId));
}
