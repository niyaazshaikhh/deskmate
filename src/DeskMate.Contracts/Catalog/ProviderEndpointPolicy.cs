using System.Net;

namespace DeskMate.Domain;

/// <summary>Checks URL metadata without contacting a provider or doing DNS resolution.</summary>
public static class ProviderEndpointPolicy
{
    /// <summary>Returns <c>true</c> when <paramref name="uri"/> is absolute, has a non-empty host, and omits user info.</summary>
    public static bool HasOrigin(Uri uri) =>
        uri.IsAbsoluteUri && !string.IsNullOrEmpty(uri.Host) && string.IsNullOrEmpty(uri.UserInfo) &&
        !uri.GetLeftPart(UriPartial.Authority).Contains('@');

    /// <summary>Returns <c>true</c> when both URIs share the same scheme, IDN host, and port without user info.</summary>
    public static bool IsSameOrigin(Uri first, Uri second) =>
        HasOrigin(first) && HasOrigin(second) &&
        StringComparer.OrdinalIgnoreCase.Equals(first.Scheme, second.Scheme) &&
        StringComparer.OrdinalIgnoreCase.Equals(first.IdnHost, second.IdnHost) &&
        first.Port == second.Port;

    /// <summary>Returns <c>true</c> when <paramref name="uri"/> uses RFC 2606 <c>example.com</c> placeholder hosts.</summary>
    public static bool IsPlaceholderHost(Uri uri)
    {
        if (!uri.IsAbsoluteUri || string.IsNullOrEmpty(uri.IdnHost))
        {
            return false;
        }

        var host = uri.IdnHost.TrimEnd('.');
        return host.Equals("example.com", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith(".example.com", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Returns <c>true</c> when <paramref name="uri"/> targets a public DNS host or public IP literal.</summary>
    public static bool IsPublicHost(Uri uri)
    {
        var host = uri.IdnHost.TrimEnd('.');
        if (uri.IsLoopback || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!IPAddress.TryParse(host, out var address))
        {
            return uri.HostNameType == UriHostNameType.Dns && host.Contains('.');
        }

        return IsPublicAddress(address);
    }

    /// <summary>Returns <c>true</c> when <paramref name="address"/> is globally routable public unicast.</summary>
    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var bytes = address.GetAddressBytes();
        if (bytes.Length == 4)
        {
            return bytes[0] is not (0 or 10 or 127 or >= 224) &&
                   !(bytes[0] == 100 && bytes[1] is >= 64 and <= 127) &&
                   !(bytes[0] == 169 && bytes[1] == 254) &&
                   !(bytes[0] == 172 && bytes[1] is >= 16 and <= 31) &&
                   !(bytes[0] == 192 && bytes[1] == 168) &&
                   !(bytes[0] == 198 && bytes[1] is 18 or 19);
        }

        // The global-unicast range excludes unspecified, loopback, ULA, link-local, and multicast.
        return (bytes[0] & 0xe0) == 0x20;
    }
}
