using System.Security.Cryptography;
using DeskMate.Domain;

namespace DeskMate.Application.Catalog;

public enum AdapterPackVerificationFailure
{
    None,
    InvalidDescriptor,
    Sha256Mismatch,
    MissingSignature,
    NoTrustedKeys,
    InvalidSignatureFormat,
    SignatureMismatch
}

public sealed record AdapterPackVerificationResult(
    bool Succeeded,
    bool IsVerifiedSigned,
    AdapterPackVerificationFailure Failure = AdapterPackVerificationFailure.None,
    string? FailureReason = null);

/// <summary>
/// Verifies external Tier 2 protocol adapter assembly bytes prior to loading.
/// </summary>
public interface IAdapterPackVerifier
{
    AdapterPackVerificationResult Verify(
        AdapterPackDescriptor descriptor,
        ReadOnlySpan<byte> assemblyBytes,
        bool isLocalDevPack = false);

    AdapterPackVerificationResult Verify(
        AdapterPackDescriptor descriptor,
        ReadOnlySpan<byte> assemblyBytes,
        bool isLocalDevPack,
        bool isLocalUserFolderPack) =>
        Verify(descriptor, assemblyBytes, isLocalDevPack);
}

/// <summary>
/// Verifies Tier 2 adapter assembly bytes using constant-time SHA-256 comparison and
/// NIST P-256 ECDSA (<see cref="HashAlgorithmName.SHA256"/>) against trusted maintainer public keys.
/// Release builds unconditionally enforce cryptographic signatures with zero unsigned fallback.
/// </summary>
public sealed class EcdsaAdapterPackVerifier : IAdapterPackVerifier
{
    public const int MaxSignatureBase64Length = ProviderManifestValidator.MaxAdapterPackSignatureBase64Length;

    private readonly byte[][] _trustedSpkiKeys;
    private readonly bool _allowUnsignedLocalDevPacks;
    private readonly Func<bool>? _allowOptInUnsignedLocalUserPacks;

    public EcdsaAdapterPackVerifier(
        IEnumerable<string>? trustedPublicKeyPems = null,
        IEnumerable<ReadOnlyMemory<byte>>? trustedSpkiKeys = null,
        bool allowUnsignedLocalDevPacks = false,
        Func<bool>? allowOptInUnsignedLocalUserPacks = null)
    {
        var keys = new List<byte[]>();
        if (trustedPublicKeyPems is not null)
        {
            foreach (var pem in trustedPublicKeyPems)
            {
                if (string.IsNullOrWhiteSpace(pem))
                {
                    continue;
                }

                keys.Add(ValidateAndExtractP256Spki(ecdsa => ecdsa.ImportFromPem(pem)));
            }
        }

        if (trustedSpkiKeys is not null)
        {
            foreach (var spki in trustedSpkiKeys)
            {
                if (spki.IsEmpty)
                {
                    continue;
                }

                var keyMemory = spki;
                keys.Add(ValidateAndExtractP256Spki(ecdsa =>
                {
                    ecdsa.ImportSubjectPublicKeyInfo(keyMemory.Span, out var bytesRead);
                    if (bytesRead != keyMemory.Length)
                    {
                        throw new CryptographicException("Trailing bytes found in SPKI public key.");
                    }
                }));
            }
        }

        _trustedSpkiKeys = keys.ToArray();
        _allowOptInUnsignedLocalUserPacks = allowOptInUnsignedLocalUserPacks;
#if DEBUG
        _allowUnsignedLocalDevPacks = allowUnsignedLocalDevPacks;
#else
        _allowUnsignedLocalDevPacks = false;
#endif
    }

    public bool AllowUnsignedLocalDevPacks => _allowUnsignedLocalDevPacks;

    public AdapterPackVerificationResult Verify(
        AdapterPackDescriptor descriptor,
        ReadOnlySpan<byte> assemblyBytes,
        bool isLocalDevPack = false) =>
        Verify(descriptor, assemblyBytes, isLocalDevPack, isLocalUserFolderPack: false);

    public AdapterPackVerificationResult Verify(
        AdapterPackDescriptor descriptor,
        ReadOnlySpan<byte> assemblyBytes,
        bool isLocalDevPack,
        bool isLocalUserFolderPack)
    {
        if (descriptor is null || assemblyBytes.IsEmpty)
        {
            return new AdapterPackVerificationResult(
                Succeeded: false,
                IsVerifiedSigned: false,
                AdapterPackVerificationFailure.InvalidDescriptor,
                "Adapter pack descriptor and assembly payload are required.");
        }

        if (!descriptor.Sha256.Matches(assemblyBytes))
        {
            return new AdapterPackVerificationResult(
                Succeeded: false,
                IsVerifiedSigned: false,
                AdapterPackVerificationFailure.Sha256Mismatch,
                "Adapter assembly SHA-256 digest does not match the manifest.");
        }

        if (string.IsNullOrWhiteSpace(descriptor.Signature))
        {
#if DEBUG
            if (_allowUnsignedLocalDevPacks && isLocalDevPack && !isLocalUserFolderPack)
            {
                return new AdapterPackVerificationResult(
                    Succeeded: true,
                    IsVerifiedSigned: false);
            }
#endif
            if (isLocalUserFolderPack && !isLocalDevPack && _allowOptInUnsignedLocalUserPacks?.Invoke() == true)
            {
                return new AdapterPackVerificationResult(
                    Succeeded: true,
                    IsVerifiedSigned: false);
            }

            return new AdapterPackVerificationResult(
                Succeeded: false,
                IsVerifiedSigned: false,
                AdapterPackVerificationFailure.MissingSignature,
                "Adapter pack ECDSA signature is required.");
        }

        if (_trustedSpkiKeys.Length == 0)
        {
            return new AdapterPackVerificationResult(
                Succeeded: false,
                IsVerifiedSigned: false,
                AdapterPackVerificationFailure.NoTrustedKeys,
                "No trusted maintainer public keys are configured.");
        }

        var trimmedSignature = descriptor.Signature.Trim();
        if (trimmedSignature.Length > MaxSignatureBase64Length)
        {
            return new AdapterPackVerificationResult(
                Succeeded: false,
                IsVerifiedSigned: false,
                AdapterPackVerificationFailure.InvalidSignatureFormat,
                "Adapter pack signature exceeds maximum permitted length.");
        }

        Span<byte> signatureBuffer = stackalloc byte[256];
        if (!Convert.TryFromBase64String(trimmedSignature, signatureBuffer, out var signatureLength) ||
            signatureLength < 32)
        {
            return new AdapterPackVerificationResult(
                Succeeded: false,
                IsVerifiedSigned: false,
                AdapterPackVerificationFailure.InvalidSignatureFormat,
                "Adapter pack signature is not a valid base64 ECDSA P-256 signature.");
        }

        var signature = signatureBuffer[..signatureLength];
        foreach (var spki in _trustedSpkiKeys)
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(spki, out _);

            var verified = signature.Length == 64
                ? ecdsa.VerifyData(
                      assemblyBytes,
                      signature,
                      HashAlgorithmName.SHA256,
                      DSASignatureFormat.IeeeP1363FixedFieldConcatenation) ||
                  (signature[0] == 0x30 &&
                   ecdsa.VerifyData(
                       assemblyBytes,
                       signature,
                       HashAlgorithmName.SHA256,
                       DSASignatureFormat.Rfc3279DerSequence))
                : ecdsa.VerifyData(
                    assemblyBytes,
                    signature,
                    HashAlgorithmName.SHA256,
                    DSASignatureFormat.Rfc3279DerSequence);

            if (verified)
            {
                return new AdapterPackVerificationResult(
                    Succeeded: true,
                    IsVerifiedSigned: true);
            }
        }

        return new AdapterPackVerificationResult(
            Succeeded: false,
            IsVerifiedSigned: false,
            AdapterPackVerificationFailure.SignatureMismatch,
            "Adapter pack ECDSA P-256 signature verification failed.");
    }

    private static byte[] ValidateAndExtractP256Spki(Action<ECDsa> importer)
    {
        using var key = ECDsa.Create();
        importer(key);
        var parameters = key.ExportParameters(includePrivateParameters: false);
        if (key.KeySize != 256 ||
            !string.Equals(parameters.Curve.Oid?.Value, ECCurve.NamedCurves.nistP256.Oid?.Value, StringComparison.Ordinal))
        {
            throw new ArgumentException("Trusted adapter pack public keys must use NIST P-256 (secp256r1).");
        }

        return key.ExportSubjectPublicKeyInfo();
    }
}
