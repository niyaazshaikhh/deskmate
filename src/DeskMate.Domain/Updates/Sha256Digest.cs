using System.Security.Cryptography;

namespace DeskMate.Domain.Updates;

/// <summary>Exactly 32 digest bytes represented as 64 lowercase hexadecimal characters.</summary>
public sealed record Sha256Digest
{
    public Sha256Digest(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        if (hex.Length != 64 || !hex.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("SHA-256 must contain exactly 64 hexadecimal characters.", nameof(hex));
        }

        Hex = hex.ToLowerInvariant();
    }

    public string Hex { get; }

    public static string ComputeHex(ReadOnlySpan<byte> payload) => Convert.ToHexStringLower(SHA256.HashData(payload));

    public bool Matches(ReadOnlySpan<byte> payload)
    {
        Span<byte> computed = stackalloc byte[32];
        SHA256.HashData(payload, computed);
        return CryptographicOperations.FixedTimeEquals(computed, Convert.FromHexString(Hex));
    }

    public override string ToString() => Hex;
}
