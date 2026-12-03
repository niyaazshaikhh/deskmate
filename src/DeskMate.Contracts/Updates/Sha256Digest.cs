using System.Security.Cryptography;

namespace DeskMate.Domain.Updates;

/// <summary>Exactly 32 digest bytes represented as 64 lowercase hexadecimal characters.</summary>
public sealed record Sha256Digest
{
    /// <summary>Initializes a validated lowercase SHA-256 hex digest wrapper.</summary>
    /// <param name="hex">Exactly 64 hexadecimal characters representing a 256-bit digest.</param>
    public Sha256Digest(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        if (hex.Length != 64 || !hex.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("SHA-256 must contain exactly 64 hexadecimal characters.", nameof(hex));
        }

        Hex = hex.ToLowerInvariant();
    }

    /// <summary>Normalized 64-character lowercase hexadecimal digest string.</summary>
    public string Hex { get; }

    /// <summary>Computes the lowercase SHA-256 hex digest of <paramref name="payload"/>.</summary>
    public static string ComputeHex(ReadOnlySpan<byte> payload) => Convert.ToHexStringLower(SHA256.HashData(payload));

    /// <summary>Compares <paramref name="payload"/> against this digest in constant time.</summary>
    public bool Matches(ReadOnlySpan<byte> payload)
    {
        Span<byte> computed = stackalloc byte[32];
        SHA256.HashData(payload, computed);
        return CryptographicOperations.FixedTimeEquals(computed, Convert.FromHexString(Hex));
    }

    /// <inheritdoc />
    public override string ToString() => Hex;
}
