using DeskMate.Domain;

namespace DeskMate.App;

/// <summary>
/// Centralized About destinations and aliases for the pinned registry and update endpoints.
/// </summary>
public static class AppLinks
{
    /// <summary>Canonical reference to <see cref="ReleaseTrustConfiguration.RegistryIndexUrl"/>.</summary>
    public const string RegistryIndexUrl = ReleaseTrustConfiguration.RegistryIndexUrl;

    /// <summary>Canonical reference to <see cref="ReleaseTrustConfiguration.UpdateManifestUrl"/>.</summary>
    public const string UpdateManifestUrl = ReleaseTrustConfiguration.UpdateManifestUrl;

    /// <summary>Official DeskMate GitHub repository URL.</summary>
    public const string GitHubUrl = "https://github.com/niyaazshaikhh/deskmate";

    /// <summary>Help for discovering and installing provider integrations.</summary>
    public static Uri RegistryGuideUri { get; } = new(GitHubUrl + "/blob/main/API.md#using-the-provider-registry");

    /// <summary>Help for provider account access and credential handling.</summary>
    public static Uri CredentialGuideUri { get; } = new(GitHubUrl + "/blob/main/API.md#credentials-and-validation");

    /// <summary>Pre-release placeholder for the developer LinkedIn profile URL.</summary>
    public const string LinkedInUrl = "https://example.com/deskmate/linkedin";

    /// <summary>Pre-release placeholder for the developer X profile URL.</summary>
    public const string XUrl = "https://example.com/deskmate/x";

    /// <summary>Pre-release placeholder for the developer YouTube channel URL.</summary>
    public const string YouTubeUrl = "https://example.com/deskmate/youtube";

    /// <summary>Pre-release placeholder for the official DeskMate website URL.</summary>
    public const string WebsiteUrl = "https://example.com/deskmate/website";

    /// <summary>Pre-release placeholder for the optional Buy Me a Coffee developer support URL.</summary>
    public const string SupportUrl = "https://example.com/deskmate/coffee";

    /// <summary>All external About destinations in display order.</summary>
    public static IReadOnlyList<(string Label, string Url)> AllDestinations { get; } =
    [
        ("GitHub", GitHubUrl),
        ("LinkedIn", LinkedInUrl),
        ("X", XUrl),
        ("YouTube", YouTubeUrl),
        ("Website", WebsiteUrl),
        ("Buy me a coffee", SupportUrl)
    ];

    /// <summary>Returns <see langword="true"/> when <paramref name="url"/> still points at an <c>example.com</c> placeholder host.</summary>
    public static bool IsPlaceholderUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        ProviderEndpointPolicy.IsPlaceholderHost(uri);

    /// <summary>Formats the hover tooltip for a centralized external destination button.</summary>
    public static string FormatDestinationToolTip(string label, string? url, bool isDebugBuild)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return label;
        }

        if (IsPlaceholderUrl(url))
        {
            return isDebugBuild
                ? $"Placeholder destination: {url}"
                : $"{label}: {url}";
        }

        return $"Open {label} ({url})";
    }

    /// <summary>Formats the accessibility name for a centralized external destination button.</summary>
    public static string FormatDestinationAccessibleName(string label, string? url, bool isDebugBuild)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return label;
        }

        if (IsPlaceholderUrl(url))
        {
            return isDebugBuild
                ? $"{label}, placeholder destination {url}"
                : $"{label}, {url}";
        }

        return $"{label}, opens {url}";
    }

    /// <summary>Formats inline feedback when activating a destination link before external browser launch is wired.</summary>
    public static string FormatLinkClickFeedback(string? url, bool isDebugBuild)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return isDebugBuild
                ? "Placeholder destination is shown for review and will not open a website."
                : "Destination URL is not configured.";
        }

        if (IsPlaceholderUrl(url))
        {
            return isDebugBuild
                ? $"Placeholder destination: {url} (mock only; no browser opened)"
                : $"Pre-release link: {url} (destination pending release configuration)";
        }

        return isDebugBuild
            ? $"External link preview: {url} (mock only; no browser opened)"
            : $"External link: {url}";
    }

    /// <summary>Formats inline status text after activating manual update check.</summary>
    public static string FormatUpdateCheckFeedback(string? versionText, bool isDebugBuild)
    {
        var normalized = string.IsNullOrWhiteSpace(versionText) ? "v0.1.0" : versionText;
        return isDebugBuild
            ? $"Mock check: {normalized} is current · manual updates only"
            : $"{normalized} is installed · updates are checked manually";
    }
}
