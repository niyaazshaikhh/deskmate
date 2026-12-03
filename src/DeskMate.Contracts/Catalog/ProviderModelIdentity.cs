namespace DeskMate.Domain;

/// <summary>Builds and resolves provider-qualified model identifiers (<c>providerId/modelId</c>).</summary>
public static class ProviderModelIdentity
{
    /// <summary>Creates a normalized <c>providerId/modelId</c> identifier.</summary>
    public static string Create(string providerId, string modelId) =>
        string.Concat(providerId.ToLowerInvariant(), "/", modelId.ToLowerInvariant());

    /// <summary>Resolves a qualified ID, or a bare legacy ID only when its owner is unambiguous.</summary>
    public static ModelCatalogEntry? Resolve(IEnumerable<ProviderCatalogEntry> providers, string modelId)
    {
        var separator = modelId.IndexOf('/');
        var providerId = separator < 0 ? null : modelId[..separator];
        var bareId = separator < 0 ? modelId : modelId[(separator + 1)..];
        ModelCatalogEntry? result = null;

        foreach (var provider in providers)
        {
            if (providerId is not null && !StringComparer.OrdinalIgnoreCase.Equals(provider.Id, providerId))
            {
                continue;
            }

            foreach (var model in provider.Models)
            {
                if (!StringComparer.OrdinalIgnoreCase.Equals(model.Id, bareId))
                {
                    continue;
                }

                if (result is not null)
                {
                    return null;
                }

                result = model with { ProviderId = provider.Id };
            }
        }

        return result;
    }
}
