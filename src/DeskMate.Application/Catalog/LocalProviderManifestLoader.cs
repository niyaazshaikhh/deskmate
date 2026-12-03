using System.Text;
using DeskMate.Application.Storage;
using DeskMate.Domain;

namespace DeskMate.Application.Catalog;

public interface IProviderManifestLoader
{
    IReadOnlyList<ProviderCatalogEntry> LoadProviders();
}

/// <summary>Reads validated declarative manifests from a local directory without network access.</summary>
public sealed class LocalProviderManifestLoader(string directory, ProviderManifestValidator validator) : IProviderManifestLoader
{
    private const int MaxManifestFiles = 32;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly string _directory = Path.GetFullPath(directory);

    public IReadOnlyList<ProviderCatalogEntry> LoadProviders()
    {
        try
        {
            LocalStoragePaths.EnsureRegularDirectories(_directory);
            var files = Directory.EnumerateFiles(_directory, "*.json", SearchOption.TopDirectoryOnly)
                .Take(MaxManifestFiles + 1).ToArray();
            if (files.Length > MaxManifestFiles)
            {
                return [];
            }

            var entries = new List<ProviderCatalogEntry>();
            foreach (var file in files)
            {
                if (LoadProvider(file) is { } entry)
                {
                    entries.Add(entry);
                }
            }

            return entries.GroupBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() == 1).Select(group => group.Single()).ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private ProviderCatalogEntry? LoadProvider(string path)
    {
        var result = TryReadAndValidateManifestFile(_directory, path, validator);
        if (result is null ||
            result.Manifest?.AdapterPack is not null ||
            result.ToCatalogEntry(ProviderOrigin.LocalTesting, ProviderInstallState.Installed) is not { } entry ||
            !string.Equals(Path.GetFileName(path), ProviderManifestValidator.GetSafeManifestFileName(entry.Id),
                StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return entry;
    }

    internal static ProviderManifestValidationResult? TryReadAndValidateManifestFile(
        string directory,
        string path,
        ProviderManifestValidator validator)
    {
        try
        {
            LocalStoragePaths.EnsureRegularDirectories(directory);
            LocalStoragePaths.EnsureRegularFileIfPresent(path);
            using var stream = File.OpenRead(path);
            LocalStoragePaths.EnsureRegularFileIfPresent(path);
            LocalStoragePaths.EnsureRegularDirectories(directory);
            if (stream.Length is <= 0 or > ProviderManifestValidator.MaxManifestBytes)
            {
                return null;
            }

            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1)
            {
                return null;
            }

            var utf8 = bytes.AsSpan();
            if (utf8.StartsWith(Encoding.UTF8.Preamble))
            {
                utf8 = utf8[Encoding.UTF8.Preamble.Length..];
            }

            var result = validator.ParseAndValidate(StrictUtf8.GetString(utf8));
            return result.IsValid ? result : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return null;
        }
    }
}
