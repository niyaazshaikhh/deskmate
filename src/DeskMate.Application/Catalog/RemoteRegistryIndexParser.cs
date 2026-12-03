using System.Globalization;
using System.Text;
using System.Text.Json;
using DeskMate.Application.Network;
using DeskMate.Domain;
using DeskMate.Domain.Updates;

namespace DeskMate.Application.Catalog;

public sealed record RemoteRegistryParseResult(
    bool IsValid,
    RemoteRegistryIndex? Index,
    string? ErrorMessage = null);

/// <summary>
/// Forward-compatible parser and strict origin/schema validator for remote provider registry indexes.
/// </summary>
public static class RemoteRegistryIndexParser
{
    public const int SupportedSchemaVersion = 1;
    public const int MaxIndexBytes = VerifiedHttpDownloader.MaxRegistryOrUpdateJsonBytes;
    private const int MaxProviders = 64;
    private const int MaxModelsPerProvider = 64;
    private const int MaxStringLength = 2048;

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static RemoteRegistryParseResult ParseAndValidate(ReadOnlySpan<byte> utf8Bytes, Uri? pinnedOrigin)
    {
        if (utf8Bytes.IsEmpty || utf8Bytes.Length > MaxIndexBytes)
        {
            return new RemoteRegistryParseResult(false, null, "Registry index payload is empty or exceeds the 256 KiB limit.");
        }

        if (utf8Bytes.StartsWith(Encoding.UTF8.Preamble))
        {
            utf8Bytes = utf8Bytes[Encoding.UTF8.Preamble.Length..];
        }

        string json;
        try
        {
            json = StrictUtf8.GetString(utf8Bytes);
        }
        catch (DecoderFallbackException)
        {
            return new RemoteRegistryParseResult(false, null, "Registry index contains invalid UTF-8 encoding.");
        }

        return ParseAndValidate(json, pinnedOrigin);
    }

    public static RemoteRegistryParseResult ParseAndValidate(string json, Uri? pinnedOrigin)
    {
        if (string.IsNullOrWhiteSpace(json) || Encoding.UTF8.GetByteCount(json) > MaxIndexBytes)
        {
            return new RemoteRegistryParseResult(false, null, "Registry index payload is empty or exceeds the 256 KiB limit.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
        }
        catch (JsonException)
        {
            return new RemoteRegistryParseResult(false, null, "Registry index JSON could not be parsed.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new RemoteRegistryParseResult(false, null, "Registry index root must be a JSON object.");
            }

            try
            {
                if (!HasBoundedUniqueFields(root))
                {
                    return new RemoteRegistryParseResult(false, null, "Registry index fields exceed bounds or contain duplicates.");
                }
            }
            catch (InvalidOperationException)
            {
                return new RemoteRegistryParseResult(false, null, "Registry index contains invalid string encoding.");
            }

            if (!root.TryGetProperty("schemaVersion", out var schemaProp) ||
                schemaProp.ValueKind != JsonValueKind.Number ||
                !schemaProp.TryGetInt32(out var schemaVersion) ||
                schemaVersion != SupportedSchemaVersion)
            {
                return new RemoteRegistryParseResult(false, null, $"Registry schemaVersion must be {SupportedSchemaVersion}.");
            }

            var publishedRaw = ReadRequiredText(root, "publishedAtUtc");
            if (publishedRaw is null ||
                !DateTimeOffset.TryParse(
                    publishedRaw,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var publishedAtUtc))
            {
                return new RemoteRegistryParseResult(false, null, "Registry field 'publishedAtUtc' must be a valid ISO-8601 timestamp.");
            }

            if (!root.TryGetProperty("providers", out var providersProp) ||
                providersProp.ValueKind != JsonValueKind.Array)
            {
                return new RemoteRegistryParseResult(false, null, "Registry field 'providers' must be a JSON array.");
            }

            if (providersProp.GetArrayLength() > MaxProviders)
            {
                return new RemoteRegistryParseResult(false, null, "Registry index exceeds the 64-provider limit.");
            }

            var providers = new List<RemoteRegistryProviderEntry>();
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in providersProp.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    return new RemoteRegistryParseResult(false, null, "Each entry in 'providers' must be a JSON object.");
                }

                if (!TryParseProvider(item, pinnedOrigin, seenIds, out var provider, out var error))
                {
                    return new RemoteRegistryParseResult(false, null, error);
                }

                providers.Add(provider!);
            }

            return new RemoteRegistryParseResult(
                true,
                new RemoteRegistryIndex(
                    SupportedSchemaVersion,
                    publishedAtUtc,
                    Array.AsReadOnly(providers.ToArray())));
        }
    }

    private static bool TryParseProvider(
        JsonElement item,
        Uri? pinnedOrigin,
        HashSet<string> seenIds,
        out RemoteRegistryProviderEntry? entry,
        out string? error)
    {
        entry = null;
        error = null;

        var providerId = ReadRequiredText(item, "providerId");
        if (string.IsNullOrWhiteSpace(providerId) || !ProviderManifestValidator.IsSafeProviderId(providerId))
        {
            error = "Registry entry 'providerId' must be a safe lowercase slug without reserved device names.";
            return false;
        }

        if (!seenIds.Add(providerId))
        {
            error = $"Duplicate providerId '{providerId}' in registry index.";
            return false;
        }

        var displayName = ReadRequiredText(item, "displayName");
        var summary = ReadRequiredText(item, "summary");
        var version = ReadRequiredText(item, "version");
        var minAppVersion = ReadRequiredText(item, "minAppVersion");
        if (displayName is null || summary is null || version is null || minAppVersion is null ||
            !ProviderManifestValidator.TryParseSemVer(version, out _) ||
            !ProviderManifestValidator.TryParseSemVer(minAppVersion, out _))
        {
            error = $"Registry entry '{providerId}' has missing metadata or invalid SemVer versions.";
            return false;
        }

        var manifestUrlRaw = ReadRequiredText(item, "manifestUrl");
        if (!TryParseTrustedOriginUri(manifestUrlRaw, pinnedOrigin, out var manifestUrl))
        {
            error = $"Registry entry '{providerId}' manifestUrl must use HTTPS on the pinned registry origin.";
            return false;
        }

        var manifestShaRaw = ReadRequiredText(item, "manifestSha256");
        if (!TryParseSha256(manifestShaRaw, out var manifestSha256))
        {
            error = $"Registry entry '{providerId}' manifestSha256 must be a valid 64-hex SHA-256 digest.";
            return false;
        }

        Uri? adapterPackUrl = null;
        Sha256Digest? adapterPackSha256 = null;
        string? adapterPackSignature = null;

        var hasAdapterUrl = item.TryGetProperty("adapterPackUrl", out var adapterUrlProp) && adapterUrlProp.ValueKind != JsonValueKind.Null;
        var hasAdapterSha = item.TryGetProperty("adapterPackSha256", out var adapterShaProp) && adapterShaProp.ValueKind != JsonValueKind.Null;
        var hasAdapterSig = item.TryGetProperty("adapterPackSignature", out var adapterSigProp) && adapterSigProp.ValueKind != JsonValueKind.Null;

        if (hasAdapterUrl || hasAdapterSha || hasAdapterSig)
        {
            if (!hasAdapterUrl || !hasAdapterSha ||
                adapterUrlProp.ValueKind != JsonValueKind.String ||
                adapterShaProp.ValueKind != JsonValueKind.String ||
                !TryParseTrustedOriginUri(adapterUrlProp.GetString()?.Trim(), pinnedOrigin, out adapterPackUrl) ||
                !TryParseSha256(adapterShaProp.GetString()?.Trim(), out adapterPackSha256))
            {
                error = $"Registry entry '{providerId}' adapterPackUrl and adapterPackSha256 must both be valid and pinned.";
                return false;
            }

            if (hasAdapterSig)
            {
                var sigRaw = adapterSigProp.ValueKind == JsonValueKind.String ? adapterSigProp.GetString()?.Trim() : null;
                Span<byte> decoded = stackalloc byte[256];
                if (string.IsNullOrWhiteSpace(sigRaw) ||
                    sigRaw.Length > ProviderManifestValidator.MaxAdapterPackSignatureBase64Length ||
                    !Convert.TryFromBase64String(sigRaw, decoded, out var len) ||
                    len < 32)
                {
                    error = $"Registry entry '{providerId}' adapterPackSignature must be a valid base64 ECDSA P-256 signature.";
                    return false;
                }

                adapterPackSignature = sigRaw;
            }
        }

        string? termsUrl = null;
        if (item.TryGetProperty("termsUrl", out var termsProp) && termsProp.ValueKind != JsonValueKind.Null)
        {
            if (termsProp.ValueKind != JsonValueKind.String ||
                !Uri.TryCreate(termsProp.GetString()?.Trim(), UriKind.Absolute, out var termsUri) ||
                !VerifiedHttpDownloader.IsTrustedHttpsUrl(termsUri))
            {
                error = $"Registry entry '{providerId}' termsUrl must be a valid public HTTPS URL.";
                return false;
            }

            termsUrl = termsUri.ToString();
        }

        Uri? sourceUrl = null;
        if (item.TryGetProperty("sourceUrl", out var sourceProp) && sourceProp.ValueKind != JsonValueKind.Null)
        {
            if (sourceProp.ValueKind != JsonValueKind.String ||
                !Uri.TryCreate(sourceProp.GetString()?.Trim(), UriKind.Absolute, out sourceUrl) ||
                !VerifiedHttpDownloader.IsTrustedHttpsUrl(sourceUrl))
            {
                error = $"Registry entry '{providerId}' sourceUrl must be a valid public HTTPS URL.";
                return false;
            }
        }

        var protocolAdapter = ReadOptionalText(item, "protocolAdapter") ?? RemoteRegistryProviderEntry.UnspecifiedProtocolAdapter;
        if (!TryParseModels(item, providerId, out var models, out error))
        {
            return false;
        }

        entry = new RemoteRegistryProviderEntry(
            providerId,
            displayName,
            version,
            summary,
            manifestUrl!,
            manifestSha256!,
            minAppVersion,
            models!,
            adapterPackUrl,
            adapterPackSha256,
            adapterPackSignature,
            termsUrl,
            protocolAdapter,
            sourceUrl);
        return true;
    }

    private static bool TryParseModels(
        JsonElement item,
        string providerId,
        out IReadOnlyList<RemoteRegistryModelPreview>? models,
        out string? error)
    {
        models = null;
        error = null;

        if (!item.TryGetProperty("models", out var modelsProp) ||
            modelsProp.ValueKind != JsonValueKind.Array ||
            modelsProp.GetArrayLength() == 0 ||
            modelsProp.GetArrayLength() > MaxModelsPerProvider)
        {
            error = $"Registry entry '{providerId}' must declare between 1 and 64 model previews.";
            return false;
        }

        var list = new List<RemoteRegistryModelPreview>();
        var seenModelIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var modelObj in modelsProp.EnumerateArray())
        {
            if (modelObj.ValueKind != JsonValueKind.Object)
            {
                error = $"Registry entry '{providerId}' contains a non-object model entry.";
                return false;
            }

            var modelId = ReadRequiredText(modelObj, "id");
            var displayName = ReadRequiredText(modelObj, "displayName");
            var description = ReadRequiredText(modelObj, "description");
            if (modelId is null || displayName is null || description is null || !seenModelIds.Add(modelId))
            {
                error = $"Registry entry '{providerId}' has an invalid or duplicate model preview.";
                return false;
            }

            var capabilities = new List<string>();
            if (modelObj.TryGetProperty("capabilities", out var capsProp) && capsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var cap in capsProp.EnumerateArray())
                {
                    if (cap.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(cap.GetString()))
                    {
                        capabilities.Add(cap.GetString()!.Trim());
                    }
                }
            }

            if (capabilities.Count == 0)
            {
                error = $"Registry entry '{providerId}' model '{modelId}' must declare at least one capability.";
                return false;
            }

            var thinkingLevels = new List<ExtendedThinkingLevel>();
            if (modelObj.TryGetProperty("supportedExtendedThinkingLevels", out var levelsProp) &&
                levelsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var levelElem in levelsProp.EnumerateArray())
                {
                    if (levelElem.ValueKind == JsonValueKind.String &&
                        Enum.TryParse<ExtendedThinkingLevel>(levelElem.GetString(), ignoreCase: true, out var parsed) &&
                        Enum.IsDefined(parsed) &&
                        !thinkingLevels.Contains(parsed))
                    {
                        thinkingLevels.Add(parsed);
                    }
                }
            }

            ExtendedThinkingLevel? defaultThinking = null;
            if (modelObj.TryGetProperty("defaultExtendedThinkingLevel", out var defaultProp) &&
                defaultProp.ValueKind == JsonValueKind.String &&
                Enum.TryParse<ExtendedThinkingLevel>(defaultProp.GetString(), ignoreCase: true, out var parsedDefault) &&
                Enum.IsDefined(parsedDefault) &&
                thinkingLevels.Contains(parsedDefault))
            {
                defaultThinking = parsedDefault;
            }
            else if (thinkingLevels.Count > 0)
            {
                defaultThinking = thinkingLevels[0];
            }

            var isRecommended = modelObj.TryGetProperty("isRecommended", out var recProp) &&
                                recProp.ValueKind == JsonValueKind.True;

            list.Add(new RemoteRegistryModelPreview(
                modelId,
                displayName,
                description,
                Array.AsReadOnly(capabilities.ToArray()),
                Array.AsReadOnly(thinkingLevels.ToArray()),
                defaultThinking,
                isRecommended));
        }

        models = Array.AsReadOnly(list.ToArray());
        return true;
    }

    private static bool TryParseTrustedOriginUri(string? raw, Uri? pinnedOrigin, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(raw) || !Uri.TryCreate(raw, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        if (pinnedOrigin is not null
                ? !VerifiedHttpDownloader.IsTrustedHttpsUrl(parsed, pinnedOrigin)
                : !VerifiedHttpDownloader.IsTrustedHttpsUrl(parsed))
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    private static bool TryParseSha256(string? raw, out Sha256Digest? digest)
    {
        digest = null;
        if (string.IsNullOrWhiteSpace(raw) || raw.Length != 64 || !raw.All(Uri.IsHexDigit))
        {
            return false;
        }

        digest = new Sha256Digest(raw);
        return true;
    }

    private static bool HasBoundedUniqueFields(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                return value.GetString()!.Length <= MaxStringLength;
            case JsonValueKind.Number:
                return value.GetRawText().Length <= MaxStringLength;
            case JsonValueKind.Array:
                return value.EnumerateArray().All(HasBoundedUniqueFields);
            case JsonValueKind.Object:
                var names = new HashSet<string>(StringComparer.Ordinal);
                return value.EnumerateObject().All(field =>
                    field.Name.Length <= MaxStringLength &&
                    names.Add(field.Name) &&
                    HasBoundedUniqueFields(field.Value));
            default:
                return true;
        }
    }

    private static string? ReadRequiredText(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) &&
        prop.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(prop.GetString())
            ? prop.GetString()!.Trim()
            : null;

    private static string? ReadOptionalText(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()?.Trim()
            : null;
}
