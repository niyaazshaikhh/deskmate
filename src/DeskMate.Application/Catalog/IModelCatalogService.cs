using DeskMate.Domain;
using DeskMate.Domain.Updates;

namespace DeskMate.Application.Catalog;

/// <summary>
/// Application port merging built-in providers with modular remote registry providers.
/// </summary>
public interface IModelCatalogService
{
    IReadOnlyList<ProviderCatalogEntry> InstalledProviders { get; }
    IReadOnlyList<ProviderCatalogEntry> RemoteCatalogProviders { get; }
    bool IsOfflineCache { get; }

    event EventHandler? CatalogChanged;

    ModelCatalogEntry? FindInstalledModel(string modelId);
    Task RefreshCatalogAsync(CancellationToken cancellationToken = default);
    Task<CatalogInstallResult> InstallProviderAsync(string providerId, CancellationToken cancellationToken = default);
    Task<CatalogInstallResult> UpdateProviderAsync(string providerId, CancellationToken cancellationToken = default);
    Task<bool> RemoveProviderAsync(string providerId, CancellationToken cancellationToken = default);
}

public enum CatalogInstallStatus
{
    Unavailable,
    IdentityConflict,
    VerificationFailed,
    MockInstalled,
    VerifiedInstalled
}

/// <summary>A live install must validate the verified manifest and its identity before activation.</summary>
public sealed class CatalogInstallResult
{
    private CatalogInstallResult(CatalogInstallStatus status, VerifiedArtifactMetadata? artifact = null)
    {
        Status = status;
        VerifiedArtifact = artifact;
    }

    public CatalogInstallStatus Status { get; }
    public VerifiedArtifactMetadata? VerifiedArtifact { get; }
    public bool Succeeded => Status is CatalogInstallStatus.MockInstalled or CatalogInstallStatus.VerifiedInstalled;

    public static CatalogInstallResult Unavailable { get; } = new(CatalogInstallStatus.Unavailable);
    public static CatalogInstallResult IdentityConflict { get; } = new(CatalogInstallStatus.IdentityConflict);
    public static CatalogInstallResult VerificationFailed { get; } = new(CatalogInstallStatus.VerificationFailed);
    internal static CatalogInstallResult MockInstalled { get; } = new(CatalogInstallStatus.MockInstalled);

    public static CatalogInstallResult FromVerifiedArtifact(VerifiedArtifactMetadata artifact) =>
        new(CatalogInstallStatus.VerifiedInstalled, artifact ?? throw new ArgumentNullException(nameof(artifact)));
}
