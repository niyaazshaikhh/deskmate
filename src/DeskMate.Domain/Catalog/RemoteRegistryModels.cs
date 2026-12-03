using DeskMate.Domain.Updates;

namespace DeskMate.Domain;

/// <summary>Model preview metadata declared inside a remote registry index entry.</summary>
public sealed record RemoteRegistryModelPreview(
    string Id,
    string DisplayName,
    string Description,
    IReadOnlyList<string> Capabilities,
    IReadOnlyList<ExtendedThinkingLevel> SupportedExtendedThinkingLevels,
    ExtendedThinkingLevel? DefaultExtendedThinkingLevel = null,
    bool IsRecommended = false)
{
    public ModelCatalogEntry ToModelCatalogEntry(string providerId) =>
        new(
            Id: Id,
            DisplayName: DisplayName,
            Description: Description,
            SupportedExtendedThinkingLevels: SupportedExtendedThinkingLevels,
            DefaultExtendedThinkingLevel: DefaultExtendedThinkingLevel,
            IsRecommended: IsRecommended,
            Capabilities: Capabilities,
            ProviderId: providerId);
}

/// <summary>Validated provider entry published by a remote registry index.</summary>
public sealed record RemoteRegistryProviderEntry(
    string ProviderId,
    string DisplayName,
    string Version,
    string Summary,
    Uri ManifestUrl,
    Sha256Digest ManifestSha256,
    string MinAppVersion,
    IReadOnlyList<RemoteRegistryModelPreview> Models,
    Uri? AdapterPackUrl = null,
    Sha256Digest? AdapterPackSha256 = null,
    string? AdapterPackSignature = null,
    string? TermsUrl = null,
    string ProtocolAdapter = RemoteRegistryProviderEntry.UnspecifiedProtocolAdapter,
    Uri? SourceUrl = null)
{
    public const string UnspecifiedProtocolAdapter = "external";

    public ProviderCatalogEntry ToCatalogEntry(
        ProviderInstallState installState,
        string? installedVersion = null,
        bool isUnverifiedLocalPack = false)
    {
        var manifestVersion = installedVersion ?? Version;
        var availableVersion = installState == ProviderInstallState.UpdateAvailable ? Version : null;
        return new ProviderCatalogEntry(
            Id: ProviderId,
            DisplayName: DisplayName,
            Models: Array.AsReadOnly(Models.Select(m => m.ToModelCatalogEntry(ProviderId)).ToArray()),
            ManifestVersion: manifestVersion,
            AvailableVersion: availableVersion,
            ProtocolAdapter: ProtocolAdapter,
            TermsUrl: TermsUrl,
            Summary: Summary,
            Origin: ProviderOrigin.Registry,
            InstallState: installState,
            SourceUrl: SourceUrl,
            IsUnverifiedLocalPack: isUnverifiedLocalPack);
    }
}

/// <summary>Forward-compatible signed/verified remote provider registry index.</summary>
public sealed record RemoteRegistryIndex(
    int SchemaVersion,
    DateTimeOffset PublishedAtUtc,
    IReadOnlyList<RemoteRegistryProviderEntry> Providers);
