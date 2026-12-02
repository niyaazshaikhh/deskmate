using DeskMate.Domain;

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
    Task<bool> InstallProviderAsync(string providerId, CancellationToken cancellationToken = default);
    Task<bool> UpdateProviderAsync(string providerId, CancellationToken cancellationToken = default);
    Task<bool> RemoveProviderAsync(string providerId, CancellationToken cancellationToken = default);
}
