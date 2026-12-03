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
    bool IsRegistryConfigured => true;
    string? RegistryStatusMessage => null;

    event EventHandler? CatalogChanged;

    ModelCatalogEntry? FindInstalledModel(string modelId);
    Task RefreshCatalogAsync(CancellationToken cancellationToken = default);
    Task RefreshLocalPacksAsync(CancellationToken cancellationToken = default) => RefreshCatalogAsync(cancellationToken);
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
    VerifiedInstalled,
    ActiveSessionInProgress,
    NetworkError
}

/// <summary>A live install must validate the verified manifest and its identity before activation.</summary>
public sealed class CatalogInstallResult
{
    private CatalogInstallResult(
        CatalogInstallStatus status,
        VerifiedArtifactMetadata? artifact = null,
        string? errorMessage = null)
    {
        Status = status;
        VerifiedArtifact = artifact;
        ErrorMessage = errorMessage;
    }

    public CatalogInstallStatus Status { get; }
    public VerifiedArtifactMetadata? VerifiedArtifact { get; }
    public string? ErrorMessage { get; }
    public bool Succeeded => Status is CatalogInstallStatus.MockInstalled or CatalogInstallStatus.VerifiedInstalled;

    public static CatalogInstallResult Unavailable { get; } = new(
        CatalogInstallStatus.Unavailable,
        errorMessage: "This provider package is currently unavailable.");
    internal static CatalogInstallResult UnsupportedProtocolAdapter { get; } = new(
        CatalogInstallStatus.Unavailable,
        errorMessage: "This provider requires a protocol adapter that is unavailable in this build.");
    public static CatalogInstallResult IdentityConflict { get; } = new(
        CatalogInstallStatus.IdentityConflict,
        errorMessage: "This provider ID conflicts with an existing provider.");
    public static CatalogInstallResult VerificationFailed { get; } = new(
        CatalogInstallStatus.VerificationFailed,
        errorMessage: "Verification failed — package did not match expected checksum or signature.");
    internal static CatalogInstallResult MockInstalled { get; } = new(CatalogInstallStatus.MockInstalled);

    public static CatalogInstallResult ActiveSessionInProgress(string? message = null) => new(
        CatalogInstallStatus.ActiveSessionInProgress,
        errorMessage: string.IsNullOrWhiteSpace(message)
            ? "Stop the active session before installing or updating this provider."
            : message);

    public static CatalogInstallResult Failed(CatalogInstallStatus status, string message) => new(
        status,
        errorMessage: string.IsNullOrWhiteSpace(message) ? "Provider operation failed." : message);

    public static CatalogInstallResult FromVerifiedArtifact(VerifiedArtifactMetadata artifact) =>
        new(CatalogInstallStatus.VerifiedInstalled, artifact ?? throw new ArgumentNullException(nameof(artifact)));
}
