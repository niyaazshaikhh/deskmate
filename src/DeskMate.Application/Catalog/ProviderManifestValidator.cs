using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DeskMate.Application.Providers;
using DeskMate.Domain;
using DeskMate.Domain.Updates;

namespace DeskMate.Application.Catalog;

public enum ProviderManifestValidationErrorCode
{
    InvalidJson,
    UnsupportedSchemaVersion,
    InvalidProviderField,
    RequiresAppUpdate,
    UnsupportedProtocolAdapter,
    InsecureEndpoint,
    InsecureTermsUrl,
    InsecureSourceUrl,
    InvalidAuthContract,
    SecretValueForbidden,
    MissingModels,
    DuplicateModelId,
    InvalidModelField,
    InvalidThinkingConfiguration,
    InvalidModelSetting,
    ManifestLimitExceeded,
    InvalidAdapterPack
}

public sealed record ProviderManifestValidationError(
    ProviderManifestValidationErrorCode Code,
    string FieldPath,
    string Message);

public sealed record ProviderManifestValidationResult(
    bool IsValid,
    ProviderManifest? Manifest,
    IReadOnlyList<ProviderManifestValidationError> Errors)
{
    public ProviderCatalogEntry? ToCatalogEntry(
        ProviderOrigin origin = ProviderOrigin.Registry,
        ProviderInstallState installState = ProviderInstallState.Available) =>
        IsValid ? Manifest?.ToCatalogEntry(origin, installState) : null;
}

/// <summary>
/// Forward-compatible parser and strict security/schema validator for declarative provider manifests.
/// Ignores unknown future JSON properties while enforcing HTTPS/WSS, localhost-only loopback exemptions,
/// app SemVer compatibility, non-secret option contracts, and protocol-adapter resolution.
/// </summary>
public sealed partial class ProviderManifestValidator
{
    public const int SupportedSchemaVersion = 1;
    public const int MaxManifestBytes = 128 * 1024;
    public const int MaxAdapterPackSignatureBase64Length = 512;
    private const int MaxStringLength = 2048;
    private const int MaxModels = 64;
    private const int MaxIdentifierLength = 64;

    private static readonly Regex ProviderSlugRegex = CreateSlugRegex();
    private static readonly Regex ModelIdRegex = CreateModelIdRegex();
    private static readonly Regex SettingKeyRegex = CreateSettingKeyRegex();

    private readonly IModelProtocolAdapterRegistry _adapterRegistry;
    private readonly Version _defaultAppVersion;

    public ProviderManifestValidator(
        IModelProtocolAdapterRegistry adapterRegistry,
        string? defaultAppVersion = null)
    {
        _adapterRegistry = adapterRegistry ?? throw new ArgumentNullException(nameof(adapterRegistry));
        if (!string.IsNullOrWhiteSpace(defaultAppVersion))
        {
            if (!TryParseSemVer(defaultAppVersion, out var parsed))
            {
                throw new ArgumentException("App version must use MAJOR.MINOR.PATCH format.", nameof(defaultAppVersion));
            }

            _defaultAppVersion = parsed;
        }
        else
        {
            var assemblyVersion = typeof(ProviderManifestValidator).Assembly.GetName().Version;
            _defaultAppVersion = assemblyVersion is null
                ? new Version(0, 1, 0)
                : new Version(assemblyVersion.Major, assemblyVersion.Minor, Math.Max(0, assemblyVersion.Build));
        }
    }

    public static bool TryParseSemVer(string? raw, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 32)
        {
            return false;
        }

        var parts = raw.Split('.');
        if (parts.Length != 3 || parts.Any(part => part.Length == 0 || !part.All(char.IsAsciiDigit) ||
                (part.Length > 1 && part[0] == '0')))
        {
            return false;
        }

        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major) ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor) ||
            !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var patch))
        {
            return false;
        }

        version = new Version(major, minor, patch);
        return true;
    }

    public static string GetSafeManifestFileName(string providerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        if (!IsSafeProviderId(providerId))
        {
            throw new ArgumentException("The provider ID cannot be used as a manifest filename.", nameof(providerId));
        }

        return providerId + ".json";
    }

    internal static bool IsSafeProviderId(string providerId) =>
        providerId.Length <= MaxIdentifierLength &&
        ProviderSlugRegex.IsMatch(providerId) &&
        !IsReservedDeviceName(providerId);

    private static bool IsReservedDeviceName(string id) =>
        id.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" ||
        (id.Length == 4 && id[3] is >= '1' and <= '9' &&
         (id.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
          id.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)));

    public ProviderManifestValidationResult ParseAndValidate(string json, string? currentAppVersion = null)
    {
        var errors = new List<ProviderManifestValidationError>();
        if (json is not null && (json.Length > MaxManifestBytes || Encoding.UTF8.GetByteCount(json) > MaxManifestBytes))
        {
            return InvalidManifest(ProviderManifestValidationErrorCode.ManifestLimitExceeded, "Manifest exceeds the 128 KiB payload limit.");
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.InvalidJson,
                "$",
                "Provider manifest JSON payload is empty."));
            return new ProviderManifestValidationResult(false, null, errors);
        }

        var appVersion = _defaultAppVersion;
        if (!string.IsNullOrWhiteSpace(currentAppVersion) && !TryParseSemVer(currentAppVersion, out appVersion))
        {
            throw new ArgumentException("Current app version must use MAJOR.MINOR.PATCH format.", nameof(currentAppVersion));
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
        }
        catch (JsonException)
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.InvalidJson,
                "$",
                "Manifest JSON could not be parsed."));
            return new ProviderManifestValidationResult(false, null, errors);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ProviderManifestValidationError(
                    ProviderManifestValidationErrorCode.InvalidJson,
                    "$",
                    "Provider manifest root must be a JSON object."));
                return new ProviderManifestValidationResult(false, null, errors);
            }

            var root = document.RootElement;
            try
            {
                if (!HasBoundedFields(root))
                {
                    return InvalidManifest(ProviderManifestValidationErrorCode.ManifestLimitExceeded,
                        "Manifest fields must have unique names and fit the 2048-character limit.");
                }
            }
            catch (InvalidOperationException)
            {
                return InvalidManifest(ProviderManifestValidationErrorCode.InvalidJson, "Manifest contains invalid string encoding.");
            }

            ValidateSchemaVersion(root, errors);

            var id = ReadRequiredSlug(root, "id", ProviderSlugRegex, "$.id", "provider id", errors);
            if (id.Length > 0 && !IsSafeProviderId(id))
            {
                errors.Add(new ProviderManifestValidationError(ProviderManifestValidationErrorCode.InvalidProviderField,
                    "$.id", "Provider ID must be safe to use as a manifest filename."));
            }
            var displayName = ReadRequiredText(root, "displayName", "$.displayName", errors);
            var manifestVersion = ReadRequiredSemVer(root, "manifestVersion", "$.manifestVersion", errors);
            var minAppVersion = ReadAndCheckMinAppVersion(root, appVersion, errors);
            var adapterPack = ReadAndValidateAdapterPack(root, out var hasAdapterPack, errors);
            var protocolAdapter = ReadAndValidateProtocolAdapter(root, allowUnregisteredAdapter: hasAdapterPack, errors);
            var endpoint = ReadAndValidateEndpoint(root, protocolAdapter, errors);
            var termsUrl = ReadAndValidateHttpsUrl(
                root,
                "termsUrl",
                "$.termsUrl",
                ProviderManifestValidationErrorCode.InsecureTermsUrl,
                errors);
            var sourceUrl = ReadAndValidateOptionalPublicHttpsUrl(
                root,
                "sourceUrl",
                "$.sourceUrl",
                ProviderManifestValidationErrorCode.InsecureSourceUrl,
                errors);
            var summary = ReadRequiredText(root, "summary", "$.summary", errors);
            var auth = ReadAndValidateAuth(root, id, errors);
            var providerAdapterOptions = ReadAdapterOptions(root, "$.adapterOptions", errors);
            var models = ReadAndValidateModels(root, errors);

            if (errors.Count > 0 || auth is null)
            {
                return new ProviderManifestValidationResult(false, null, errors.ToArray());
            }

            var manifest = new ProviderManifest(
                SchemaVersion: SupportedSchemaVersion,
                Id: id,
                DisplayName: displayName,
                ManifestVersion: manifestVersion,
                MinAppVersion: minAppVersion,
                ProtocolAdapter: protocolAdapter,
                Endpoint: endpoint,
                Auth: auth,
                TermsUrl: termsUrl,
                Summary: summary,
                Models: Array.AsReadOnly(models.ToArray()),
                AdapterOptions: providerAdapterOptions,
                AdapterPack: adapterPack,
                SourceUrl: sourceUrl);

            return new ProviderManifestValidationResult(true, manifest, Array.Empty<ProviderManifestValidationError>());
        }
    }

    private static ProviderManifestValidationResult InvalidManifest(ProviderManifestValidationErrorCode code, string message) =>
        new(false, null, [new ProviderManifestValidationError(code, "$", message)]);

    private static bool HasBoundedFields(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                return value.GetString()!.Length <= MaxStringLength;
            case JsonValueKind.Number:
                return value.GetRawText().Length <= MaxStringLength;
            case JsonValueKind.Array:
                return value.EnumerateArray().All(HasBoundedFields);
            case JsonValueKind.Object:
                var names = new HashSet<string>(StringComparer.Ordinal);
                return value.EnumerateObject().All(field =>
                    field.Name.Length <= MaxStringLength && names.Add(field.Name) && HasBoundedFields(field.Value));
            default:
                return true;
        }
    }

    private static void ValidateSchemaVersion(JsonElement root, List<ProviderManifestValidationError> errors)
    {
        if (!root.TryGetProperty("schemaVersion", out var prop) ||
            prop.ValueKind != JsonValueKind.Number ||
            !prop.TryGetInt32(out var version) ||
            version != SupportedSchemaVersion)
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.UnsupportedSchemaVersion,
                "$.schemaVersion",
                $"Manifest schemaVersion must be {SupportedSchemaVersion}."));
        }
    }

    private static string ReadRequiredText(
        JsonElement obj,
        string propertyName,
        string path,
        List<ProviderManifestValidationError> errors,
        ProviderManifestValidationErrorCode code = ProviderManifestValidationErrorCode.InvalidProviderField)
    {
        if (obj.TryGetProperty(propertyName, out var prop) &&
            prop.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(prop.GetString()))
        {
            return prop.GetString()!.Trim();
        }

        errors.Add(new ProviderManifestValidationError(code, path, $"Field '{propertyName}' must be a non-empty string."));
        return string.Empty;
    }

    private static string ReadRequiredSlug(
        JsonElement obj,
        string propertyName,
        Regex pattern,
        string path,
        string label,
        List<ProviderManifestValidationError> errors,
        ProviderManifestValidationErrorCode code = ProviderManifestValidationErrorCode.InvalidProviderField)
    {
        var raw = ReadRequiredText(obj, propertyName, path, errors, code);
        if (raw.Length > 0 && (raw.Length > MaxIdentifierLength || !pattern.IsMatch(raw)))
        {
            errors.Add(new ProviderManifestValidationError(
                code,
                path,
                $"Field '{label}' must be at most 64 characters and contain only supported identifier characters."));
            return string.Empty;
        }

        return raw;
    }

    private static string ReadRequiredSemVer(
        JsonElement obj,
        string propertyName,
        string path,
        List<ProviderManifestValidationError> errors)
    {
        var raw = ReadRequiredText(obj, propertyName, path, errors);
        if (raw.Length > 0 && !TryParseSemVer(raw, out _))
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.InvalidProviderField,
                path,
                $"Field '{propertyName}' must use numeric MAJOR.MINOR.PATCH SemVer format."));
            return string.Empty;
        }

        return raw;
    }

    private static string ReadAndCheckMinAppVersion(
        JsonElement root,
        Version currentAppVersion,
        List<ProviderManifestValidationError> errors)
    {
        var raw = ReadRequiredText(root, "minAppVersion", "$.minAppVersion", errors);
        if (raw.Length == 0)
        {
            return string.Empty;
        }

        if (!TryParseSemVer(raw, out var minVersion))
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.InvalidProviderField,
                "$.minAppVersion",
                "Field 'minAppVersion' must use numeric MAJOR.MINOR.PATCH SemVer format."));
            return string.Empty;
        }

        if (minVersion > currentAppVersion)
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.RequiresAppUpdate,
                "$.minAppVersion",
                $"Manifest requires DeskMate {raw} or newer (current: {currentAppVersion.ToString(3)})."));
        }

        return raw;
    }

    internal bool HasRegisteredProtocolAdapter(string adapterId) => _adapterRegistry.TryResolve(adapterId, out _);

    private string ReadAndValidateProtocolAdapter(
        JsonElement root,
        bool allowUnregisteredAdapter,
        List<ProviderManifestValidationError> errors)
    {
        var adapterId = ReadRequiredText(root, "protocolAdapter", "$.protocolAdapter", errors);
        if (adapterId.Length == 0)
        {
            return string.Empty;
        }

        if (!allowUnregisteredAdapter && !HasRegisteredProtocolAdapter(adapterId))
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.UnsupportedProtocolAdapter,
                "$.protocolAdapter",
                $"Unsupported protocol adapter '{adapterId}' — update DeskMate or register this adapter."));
        }

        return adapterId;
    }

    private static AdapterPackDescriptor? ReadAndValidateAdapterPack(
        JsonElement root,
        out bool hasAdapterPack,
        List<ProviderManifestValidationError> errors)
    {
        if (!root.TryGetProperty("adapterPack", out var packProp) || packProp.ValueKind == JsonValueKind.Null)
        {
            hasAdapterPack = false;
            return null;
        }

        hasAdapterPack = true;
        if (packProp.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.InvalidAdapterPack,
                "$.adapterPack",
                "Field 'adapterPack' must be a JSON object when provided."));
            return null;
        }

        var assemblyFile = ReadRequiredText(
            packProp,
            "assemblyFile",
            "$.adapterPack.assemblyFile",
            errors,
            ProviderManifestValidationErrorCode.InvalidAdapterPack);
        if (assemblyFile.Length > 0 && !IsValidAdapterAssemblyFileName(assemblyFile))
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.InvalidAdapterPack,
                "$.adapterPack.assemblyFile",
                "Field 'assemblyFile' must be a valid .dll filename without directory separators, drive roots, or traversal segments."));
        }

        var sha256Raw = ReadRequiredText(
            packProp,
            "sha256",
            "$.adapterPack.sha256",
            errors,
            ProviderManifestValidationErrorCode.InvalidAdapterPack);
        Sha256Digest? digest = null;
        if (sha256Raw.Length > 0)
        {
            if (sha256Raw.Length == 64 && sha256Raw.All(Uri.IsHexDigit))
            {
                digest = new Sha256Digest(sha256Raw);
            }
            else
            {
                errors.Add(new ProviderManifestValidationError(
                    ProviderManifestValidationErrorCode.InvalidAdapterPack,
                    "$.adapterPack.sha256",
                    "Field 'sha256' must contain exactly 64 hexadecimal characters."));
            }
        }

        string? signature = null;
        if (packProp.TryGetProperty("signature", out var sigProp) && sigProp.ValueKind != JsonValueKind.Null)
        {
            if (sigProp.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(sigProp.GetString()))
            {
                errors.Add(new ProviderManifestValidationError(
                    ProviderManifestValidationErrorCode.InvalidAdapterPack,
                    "$.adapterPack.signature",
                    "Field 'signature' must be a non-empty base64 string when provided."));
            }
            else
            {
                var trimmedSig = sigProp.GetString()!.Trim();
                Span<byte> signatureBytes = stackalloc byte[256];
                if (trimmedSig.Length > MaxAdapterPackSignatureBase64Length ||
                    !Convert.TryFromBase64String(trimmedSig, signatureBytes, out var decodedLength) ||
                    decodedLength < 32)
                {
                    errors.Add(new ProviderManifestValidationError(
                        ProviderManifestValidationErrorCode.InvalidAdapterPack,
                        "$.adapterPack.signature",
                        "Field 'signature' must be a bounded valid base64 ECDSA P-256 signature."));
                }
                else
                {
                    signature = trimmedSig;
                }
            }
        }

        string? minContractVersion = null;
        if (packProp.TryGetProperty("minContractVersion", out var minContractProp) &&
            minContractProp.ValueKind != JsonValueKind.Null)
        {
            if (minContractProp.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(minContractProp.GetString()) ||
                !TryParseSemVer(minContractProp.GetString()!.Trim(), out _))
            {
                errors.Add(new ProviderManifestValidationError(
                    ProviderManifestValidationErrorCode.InvalidAdapterPack,
                    "$.adapterPack.minContractVersion",
                    "Field 'minContractVersion' must use numeric MAJOR.MINOR.PATCH SemVer format when provided."));
            }
            else
            {
                minContractVersion = minContractProp.GetString()!.Trim();
            }
        }

        return digest is null ? null : new AdapterPackDescriptor(assemblyFile, digest, signature, minContractVersion);
    }

    private static bool IsValidAdapterAssemblyFileName(string assemblyFile)
    {
        if (assemblyFile.Length <= 4 ||
            assemblyFile.Length > 128 ||
            !assemblyFile.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
            assemblyFile.Contains('/') ||
            assemblyFile.Contains('\\') ||
            assemblyFile.Contains(':') ||
            assemblyFile.Contains("..", StringComparison.Ordinal) ||
            Path.IsPathRooted(assemblyFile) ||
            !StringComparer.Ordinal.Equals(Path.GetFileName(assemblyFile), assemblyFile) ||
            assemblyFile.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            assemblyFile.Any(char.IsControl))
        {
            return false;
        }

        var baseName = Path.GetFileNameWithoutExtension(assemblyFile);
        return !string.IsNullOrWhiteSpace(baseName) &&
               baseName[0] != '.' &&
               baseName[^1] != '.' &&
               !IsReservedDeviceName(baseName);
    }

    private static string ReadAndValidateEndpoint(
        JsonElement root,
        string protocolAdapter,
        List<ProviderManifestValidationError> errors)
    {
        var raw = ReadRequiredText(
            root,
            "endpoint",
            "$.endpoint",
            errors,
            ProviderManifestValidationErrorCode.InsecureEndpoint);
        if (raw.Length == 0)
        {
            return string.Empty;
        }

        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || !ProviderEndpointPolicy.HasOrigin(uri))
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.InsecureEndpoint,
                "$.endpoint",
                "Field 'endpoint' must be a valid absolute URI without user information."));
            return string.Empty;
        }

        var secure = uri.Scheme is "https" or "wss";
        if (IsLocalRuntimeAdapter(protocolAdapter)
            ? uri.IsLoopback && (secure || uri.Scheme is "http" or "ws")
            : secure && ProviderEndpointPolicy.IsPublicHost(uri))
        {
            return uri.ToString();
        }

        errors.Add(new ProviderManifestValidationError(
            ProviderManifestValidationErrorCode.InsecureEndpoint,
            "$.endpoint",
            "Remote endpoints require a public HTTPS or WSS origin. Local runtime adapters require loopback."));
        return string.Empty;
    }

    private static bool IsLocalRuntimeAdapter(string protocolAdapter) =>
        protocolAdapter.EndsWith("-local", StringComparison.OrdinalIgnoreCase);

    private static Uri? ReadAndValidateOptionalPublicHttpsUrl(
        JsonElement obj,
        string propertyName,
        string path,
        ProviderManifestValidationErrorCode errorCode,
        List<ProviderManifestValidationError> errors)
    {
        if (!obj.TryGetProperty(propertyName, out var prop) || prop.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (prop.ValueKind != JsonValueKind.String)
        {
            errors.Add(new ProviderManifestValidationError(
                errorCode,
                path,
                $"Field '{propertyName}' must be a public HTTPS URL string."));
            return null;
        }

        var raw = prop.GetString()?.Trim();
        if (string.IsNullOrEmpty(raw) ||
            !Uri.TryCreate(raw, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            !ProviderEndpointPolicy.HasOrigin(uri) ||
            !ProviderEndpointPolicy.IsPublicHost(uri))
        {
            errors.Add(new ProviderManifestValidationError(
                errorCode,
                path,
                $"Field '{propertyName}' must use a public HTTPS URL without user information."));
            return null;
        }

        return uri;
    }

    private static string ReadAndValidateHttpsUrl(
        JsonElement obj,
        string propertyName,
        string path,
        ProviderManifestValidationErrorCode errorCode,
        List<ProviderManifestValidationError> errors)
    {
        var raw = ReadRequiredText(obj, propertyName, path, errors, errorCode);
        if (raw.Length == 0)
        {
            return string.Empty;
        }

        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || !ProviderEndpointPolicy.HasOrigin(uri) ||
            !ProviderEndpointPolicy.IsPublicHost(uri))
        {
            errors.Add(new ProviderManifestValidationError(
                errorCode,
                path,
                $"Field '{propertyName}' must use a public HTTPS URL without user information."));
            return string.Empty;
        }

        return uri.ToString();
    }

    private static ProviderAuthContract? ReadAndValidateAuth(
        JsonElement root,
        string providerId,
        List<ProviderManifestValidationError> errors)
    {
        if (!root.TryGetProperty("auth", out var authProp) || authProp.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.InvalidAuthContract,
                "$.auth",
                "Field 'auth' must be a JSON object declaring credential metadata."));
            return null;
        }

        foreach (var prop in authProp.EnumerateObject())
        {
            if (!StringComparer.Ordinal.Equals(prop.Name, "credentialKey") &&
                ModelOptionSecurity.IsForbiddenSecretKey(prop.Name))
            {
                errors.Add(new ProviderManifestValidationError(
                    ProviderManifestValidationErrorCode.SecretValueForbidden,
                    $"$.auth.{prop.Name}",
                    $"Secret property '{prop.Name}' is forbidden inside provider manifests; store only 'credentialKey'."));
            }
        }

        var modeRaw = ReadRequiredText(
            authProp,
            "mode",
            "$.auth.mode",
            errors,
            ProviderManifestValidationErrorCode.InvalidAuthContract);
        if (!Enum.TryParse<ProviderAuthMode>(modeRaw, ignoreCase: true, out var mode) || !Enum.IsDefined(mode))
        {
            if (modeRaw.Length > 0)
            {
                errors.Add(new ProviderManifestValidationError(
                    ProviderManifestValidationErrorCode.InvalidAuthContract,
                    "$.auth.mode",
                    $"Unsupported auth mode '{modeRaw}'. Expected None, BearerHeader, CustomHeader, or QueryParam."));
            }

            return null;
        }

        var credentialKey = ReadOptionalText(authProp, "credentialKey") ?? string.Empty;
        var headerOrParam = ReadOptionalText(authProp, "headerOrParamName");
        if (mode is ProviderAuthMode.CustomHeader or ProviderAuthMode.QueryParam &&
            string.IsNullOrWhiteSpace(headerOrParam))
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.InvalidAuthContract,
                "$.auth.headerOrParamName",
                $"Field 'headerOrParamName' is required for auth mode '{mode}'."));
        }

        var contract = new ProviderAuthContract(credentialKey, mode, headerOrParam);
        if (!contract.UsesProviderNamespace(providerId))
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.InvalidAuthContract,
                "$.auth.credentialKey",
                "The credential key must match the manifest provider ID. Unauthenticated providers may omit it."));
        }

        return contract;
    }

    private static List<ProviderManifestModel> ReadAndValidateModels(
        JsonElement root,
        List<ProviderManifestValidationError> errors)
    {
        var result = new List<ProviderManifestModel>();
        if (!root.TryGetProperty("models", out var modelsProp) ||
            modelsProp.ValueKind != JsonValueKind.Array ||
            modelsProp.GetArrayLength() == 0)
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.MissingModels,
                "$.models",
                "Manifest must declare at least one model entry."));
            return result;
        }

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (modelsProp.GetArrayLength() > MaxModels)
        {
            errors.Add(new ProviderManifestValidationError(ProviderManifestValidationErrorCode.ManifestLimitExceeded,
                "$.models", "Manifest may declare at most 64 models."));
            return result;
        }

        var index = 0;
        foreach (var item in modelsProp.EnumerateArray())
        {
            var basePath = $"$.models[{index}]";
            index++;

            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ProviderManifestValidationError(
                    ProviderManifestValidationErrorCode.InvalidModelField,
                    basePath,
                    "Each entry in 'models' must be a JSON object."));
                continue;
            }

            var modelId = ReadRequiredSlug(
                item,
                "id",
                ModelIdRegex,
                $"{basePath}.id",
                "model id",
                errors,
                ProviderManifestValidationErrorCode.InvalidModelField);
            if (modelId.Length > 0 && !seenIds.Add(modelId))
            {
                errors.Add(new ProviderManifestValidationError(
                    ProviderManifestValidationErrorCode.DuplicateModelId,
                    $"{basePath}.id",
                    $"Duplicate model id '{modelId}' in manifest."));
            }

            var displayName = ReadRequiredText(
                item,
                "displayName",
                $"{basePath}.displayName",
                errors,
                ProviderManifestValidationErrorCode.InvalidModelField);
            var description = ReadRequiredText(
                item,
                "description",
                $"{basePath}.description",
                errors,
                ProviderManifestValidationErrorCode.InvalidModelField);
            var isRecommended = ReadOptionalBool(item, "isRecommended");
            var apiModelPath = ReadOptionalText(item, "apiModelPath");
            var capabilities = ReadRequiredCapabilities(item, $"{basePath}.capabilities", errors);
            var (supportedThinking, defaultThinking) = ReadAndValidateThinking(item, basePath, errors);
            var settingDefinitions = ReadAndValidateSettings(item, $"{basePath}.settingDefinitions", errors);
            var adapterOptions = ReadAdapterOptions(item, $"{basePath}.adapterOptions", errors);

            result.Add(new ProviderManifestModel(
                Id: modelId,
                DisplayName: displayName,
                Description: description,
                Capabilities: capabilities,
                SupportedExtendedThinkingLevels: supportedThinking,
                DefaultExtendedThinkingLevel: defaultThinking,
                IsRecommended: isRecommended,
                ApiModelPath: apiModelPath,
                SettingDefinitions: settingDefinitions,
                AdapterOptions: adapterOptions));
        }

        return result;
    }

    private static IReadOnlyList<string> ReadRequiredCapabilities(
        JsonElement modelObj,
        string path,
        List<ProviderManifestValidationError> errors)
    {
        if (!modelObj.TryGetProperty("capabilities", out var capProp) ||
            capProp.ValueKind != JsonValueKind.Array ||
            capProp.GetArrayLength() == 0)
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.InvalidModelField,
                path,
                "Each model must declare at least one capability tag."));
            return Array.Empty<string>();
        }

        var list = new List<string>();
        foreach (var entry in capProp.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(entry.GetString()))
            {
                list.Add(entry.GetString()!.Trim());
            }
            else
            {
                errors.Add(new ProviderManifestValidationError(
                    ProviderManifestValidationErrorCode.InvalidModelField,
                    path,
                    "Capability entries must be non-empty strings."));
            }
        }

        return Array.AsReadOnly(list.ToArray());
    }

    private static (IReadOnlyList<ExtendedThinkingLevel> Supported, ExtendedThinkingLevel? Default) ReadAndValidateThinking(
        JsonElement modelObj,
        string basePath,
        List<ProviderManifestValidationError> errors)
    {
        var supported = new List<ExtendedThinkingLevel>();
        if (modelObj.TryGetProperty("supportedExtendedThinkingLevels", out var levelsProp))
        {
            if (levelsProp.ValueKind != JsonValueKind.Array)
            {
                errors.Add(new ProviderManifestValidationError(
                    ProviderManifestValidationErrorCode.InvalidThinkingConfiguration,
                    $"{basePath}.supportedExtendedThinkingLevels",
                    "Field 'supportedExtendedThinkingLevels' must be a JSON array."));
            }
            else
            {
                foreach (var entry in levelsProp.EnumerateArray())
                {
                    if (entry.ValueKind == JsonValueKind.String &&
                        Enum.TryParse<ExtendedThinkingLevel>(entry.GetString(), ignoreCase: true, out var parsed) &&
                        Enum.IsDefined(parsed))
                    {
                        if (!supported.Contains(parsed))
                        {
                            supported.Add(parsed);
                        }
                    }
                    else
                    {
                        errors.Add(new ProviderManifestValidationError(
                            ProviderManifestValidationErrorCode.InvalidThinkingConfiguration,
                            $"{basePath}.supportedExtendedThinkingLevels",
                            "Supported thinking levels must contain Low, Medium, or High only."));
                    }
                }
            }
        }

        ExtendedThinkingLevel? defaultLevel = null;
        if (modelObj.TryGetProperty("defaultExtendedThinkingLevel", out var defaultProp) &&
            defaultProp.ValueKind != JsonValueKind.Null)
        {
            if (defaultProp.ValueKind == JsonValueKind.String &&
                Enum.TryParse<ExtendedThinkingLevel>(defaultProp.GetString(), ignoreCase: true, out var parsedDefault) &&
                Enum.IsDefined(parsedDefault))
            {
                defaultLevel = parsedDefault;
                if (!supported.Contains(parsedDefault))
                {
                    errors.Add(new ProviderManifestValidationError(
                        ProviderManifestValidationErrorCode.InvalidThinkingConfiguration,
                        $"{basePath}.defaultExtendedThinkingLevel",
                        $"Default thinking level '{parsedDefault}' is not present in supportedExtendedThinkingLevels."));
                }
            }
            else
            {
                errors.Add(new ProviderManifestValidationError(
                    ProviderManifestValidationErrorCode.InvalidThinkingConfiguration,
                    $"{basePath}.defaultExtendedThinkingLevel",
                    "Field 'defaultExtendedThinkingLevel' must be null or one of Low, Medium, High."));
            }
        }
        else if (supported.Count > 0)
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.InvalidThinkingConfiguration,
                $"{basePath}.defaultExtendedThinkingLevel",
                "Field 'defaultExtendedThinkingLevel' is required when supportedExtendedThinkingLevels is non-empty."));
        }

        return (Array.AsReadOnly(supported.ToArray()), defaultLevel);
    }

    private static IReadOnlyList<ModelSettingDefinition>? ReadAndValidateSettings(
        JsonElement modelObj,
        string path,
        List<ProviderManifestValidationError> errors)
    {
        if (!modelObj.TryGetProperty("settingDefinitions", out var settingsProp) ||
            settingsProp.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (settingsProp.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.InvalidModelSetting,
                path,
                "Field 'settingDefinitions' must be a JSON array."));
            return null;
        }

        if (settingsProp.GetArrayLength() > ModelOptionSecurity.MaxOptionsPerModel)
        {
            errors.Add(new ProviderManifestValidationError(ProviderManifestValidationErrorCode.ManifestLimitExceeded,
                path, "A model may declare at most 16 setting definitions."));
            return null;
        }

        var list = new List<ModelSettingDefinition>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var idx = 0;

        foreach (var item in settingsProp.EnumerateArray())
        {
            var itemPath = $"{path}[{idx}]";
            idx++;

            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ProviderManifestValidationError(
                    ProviderManifestValidationErrorCode.InvalidModelSetting,
                    itemPath,
                    "Each setting definition must be a JSON object."));
                continue;
            }

            var key = ReadRequiredSlug(
                item,
                "key",
                SettingKeyRegex,
                $"{itemPath}.key",
                "setting key",
                errors,
                ProviderManifestValidationErrorCode.InvalidModelSetting);
            if (key.Length > 0)
            {
                if (ModelOptionSecurity.IsForbiddenSecretKey(key))
                {
                    errors.Add(new ProviderManifestValidationError(
                        ProviderManifestValidationErrorCode.SecretValueForbidden,
                        $"{itemPath}.key",
                        $"Setting key '{key}' is forbidden in non-secret model settings."));
                }
                else if (!seenKeys.Add(key))
                {
                    errors.Add(new ProviderManifestValidationError(
                        ProviderManifestValidationErrorCode.InvalidModelSetting,
                        $"{itemPath}.key",
                        $"Duplicate setting key '{key}'."));
                }
            }

            var label = ReadRequiredText(
                item,
                "label",
                $"{itemPath}.label",
                errors,
                ProviderManifestValidationErrorCode.InvalidModelSetting);
            var kindRaw = ReadRequiredText(
                item,
                "kind",
                $"{itemPath}.kind",
                errors,
                ProviderManifestValidationErrorCode.InvalidModelSetting);
            if (!Enum.TryParse<ModelSettingKind>(kindRaw, ignoreCase: true, out var kind) || !Enum.IsDefined(kind))
            {
                if (kindRaw.Length > 0)
                {
                    errors.Add(new ProviderManifestValidationError(
                        ProviderManifestValidationErrorCode.InvalidModelSetting,
                        $"{itemPath}.kind",
                        $"Unsupported setting kind '{kindRaw}'. Expected Text, Choice, or Boolean."));
                }

                continue;
            }

            var defaultValue = ReadOptionalText(item, "defaultValue") ?? string.Empty;
            var description = ReadOptionalText(item, "description");
            var allowedValues = ReadOptionalStringArray(item, "allowedValues", $"{itemPath}.allowedValues", errors);

            if (kind == ModelSettingKind.Choice)
            {
                if (allowedValues is null || allowedValues.Count == 0)
                {
                    errors.Add(new ProviderManifestValidationError(
                        ProviderManifestValidationErrorCode.InvalidModelSetting,
                        $"{itemPath}.allowedValues",
                        "Choice setting definitions must declare non-empty allowedValues."));
                }
                else if (!allowedValues.Contains(defaultValue, StringComparer.Ordinal))
                {
                    errors.Add(new ProviderManifestValidationError(
                        ProviderManifestValidationErrorCode.InvalidModelSetting,
                        $"{itemPath}.defaultValue",
                        $"Choice setting '{key}' defaultValue '{defaultValue}' is not in allowedValues."));
                }
            }
            else if (kind == ModelSettingKind.Boolean &&
                     !bool.TryParse(defaultValue, out _))
            {
                errors.Add(new ProviderManifestValidationError(
                    ProviderManifestValidationErrorCode.InvalidModelSetting,
                    $"{itemPath}.defaultValue",
                    $"Boolean setting '{key}' defaultValue must be 'true' or 'false'."));
            }

            list.Add(new ModelSettingDefinition(key, label, kind, defaultValue, allowedValues, description));
        }

        return Array.AsReadOnly(list.ToArray());
    }

    private static IReadOnlyDictionary<string, string>? ReadAdapterOptions(
        JsonElement obj,
        string path,
        List<ProviderManifestValidationError> errors)
    {
        if (!obj.TryGetProperty("adapterOptions", out var optionsProp) ||
            optionsProp.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (optionsProp.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.InvalidProviderField,
                path,
                "Field 'adapterOptions' must be a JSON object when provided."));
            return null;
        }

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var prop in optionsProp.EnumerateObject())
        {
            if (ModelOptionSecurity.IsForbiddenSecretKey(prop.Name))
            {
                errors.Add(new ProviderManifestValidationError(
                    ProviderManifestValidationErrorCode.SecretValueForbidden,
                    $"{path}.{prop.Name}",
                    $"Secret property '{prop.Name}' is forbidden inside adapterOptions."));
                continue;
            }

            var value = prop.Value.ValueKind switch
            {
                JsonValueKind.String => prop.Value.GetString() ?? string.Empty,
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Number => prop.Value.GetRawText(),
                _ => string.Empty
            };

            if (prop.Value.ValueKind is JsonValueKind.String or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Number)
            {
                map[prop.Name] = value;
            }
            else
            {
                errors.Add(new ProviderManifestValidationError(
                    ProviderManifestValidationErrorCode.InvalidProviderField,
                    $"{path}.{prop.Name}",
                    "Values inside adapterOptions must be strings, numbers, or booleans."));
            }
        }

        return map.Count == 0 ? null : new ReadOnlyDictionary<string, string>(map);
    }

    private static IReadOnlyList<string>? ReadOptionalStringArray(
        JsonElement obj,
        string propertyName,
        string path,
        List<ProviderManifestValidationError> errors)
    {
        if (!obj.TryGetProperty(propertyName, out var prop) || prop.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (prop.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ProviderManifestValidationError(
                ProviderManifestValidationErrorCode.InvalidModelSetting,
                path,
                $"Field '{propertyName}' must be a JSON array."));
            return null;
        }

        var items = new List<string>();
        foreach (var entry in prop.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(entry.GetString()))
            {
                items.Add(entry.GetString()!.Trim());
            }
            else
            {
                errors.Add(new ProviderManifestValidationError(
                    ProviderManifestValidationErrorCode.InvalidModelSetting,
                    path,
                    $"Entries in '{propertyName}' must be non-empty strings."));
            }
        }

        return Array.AsReadOnly(items.ToArray());
    }

    private static string? ReadOptionalText(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()?.Trim()
            : null;

    private static bool ReadOptionalBool(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.True;

    [GeneratedRegex(@"\A[a-z0-9]+(?:-[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex CreateSlugRegex();

    [GeneratedRegex("^[a-zA-Z0-9][a-zA-Z0-9._-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateModelIdRegex();

    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9._-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateSettingKeyRegex();
}
