using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using DeskMate.Application.Catalog;
using DeskMate.Domain;
using DeskMate.Domain.Updates;

namespace DeskMate.Application.Network;

public enum VerifiedDownloadError
{
    None,
    UntrustedUrl,
    CrossOriginOrRedirect,
    Timeout,
    NetworkError,
    HttpError,
    PayloadTooLarge,
    Sha256Mismatch
}

public sealed record HttpDownloadResult(
    bool Succeeded,
    bool NotModified,
    byte[]? Bytes,
    Uri? ResponseUri,
    string? ETag,
    VerifiedDownloadError Error = VerifiedDownloadError.None,
    string? ErrorMessage = null);

public sealed record HttpVerifiedBytesResult(
    bool Succeeded,
    byte[]? Bytes,
    VerifiedArtifactMetadata? Artifact,
    VerifiedDownloadError Error = VerifiedDownloadError.None,
    string? ErrorMessage = null);

/// <summary>
/// Bounded, redirect-disabled HTTPS downloader enforcing strict origin pinning,
/// placeholder host rejection, explicit timeouts, streaming byte limits, and
/// constant-time SHA-256 verification prior to disk persistence.
/// </summary>
public sealed class VerifiedHttpDownloader : IDisposable
{
    public const int MaxRegistryOrUpdateJsonBytes = 256 * 1024;
    public const int MaxManifestBytes = ProviderManifestValidator.MaxManifestBytes;
    public const int MaxAdapterAssemblyBytes = ExternalModelPackLoader.MaxAssemblyBytes;

    public static readonly TimeSpan DefaultMetadataTimeout = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan DefaultBinaryTimeout = TimeSpan.FromSeconds(60);

    private readonly HttpClient _httpClient;
    private readonly TimeSpan _metadataTimeout;
    private readonly TimeSpan _binaryTimeout;
    private bool _disposed;

    public VerifiedHttpDownloader(
        HttpMessageHandler? messageHandler = null,
        TimeSpan? metadataTimeout = null,
        TimeSpan? binaryTimeout = null)
    {
        if (messageHandler is null)
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false
            };
            _httpClient = new HttpClient(handler, disposeHandler: true);
        }
        else
        {
            _httpClient = new HttpClient(messageHandler, disposeHandler: false);
        }

        _httpClient.Timeout = Timeout.InfiniteTimeSpan;
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("DeskMate/0.1");
        _metadataTimeout = metadataTimeout is { } meta && meta > TimeSpan.Zero ? meta : DefaultMetadataTimeout;
        _binaryTimeout = binaryTimeout is { } bin && bin > TimeSpan.Zero ? bin : DefaultBinaryTimeout;
    }

    public static bool IsTrustedHttpsUrl(Uri? uri) =>
        uri is not null &&
        ProviderEndpointPolicy.HasOrigin(uri) &&
        uri.Scheme == Uri.UriSchemeHttps &&
        ProviderEndpointPolicy.IsPublicHost(uri) &&
        !ProviderEndpointPolicy.IsPlaceholderHost(uri);

    public static bool IsTrustedHttpsUrl(Uri? uri, Uri? trustedOrigin) =>
        IsTrustedHttpsUrl(uri) &&
        IsTrustedHttpsUrl(trustedOrigin) &&
        ProviderEndpointPolicy.IsSameOrigin(trustedOrigin!, uri!);

    public Task<HttpDownloadResult> DownloadJsonAsync(
        Uri url,
        Uri trustedOrigin,
        long maxBytes = MaxRegistryOrUpdateJsonBytes,
        CancellationToken cancellationToken = default,
        string? ifNoneMatchETag = null) =>
        SendAndReadBoundedAsync(
            url,
            trustedOrigin,
            maxBytes,
            _metadataTimeout,
            allowNotModified: true,
            ifNoneMatchETag,
            cancellationToken);

    public async Task<HttpVerifiedBytesResult> DownloadVerifiedBytesAsync(
        Uri url,
        Uri trustedOrigin,
        Sha256Digest expectedSha256,
        long maxBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedSha256);
        var download = await SendAndReadBoundedAsync(
            url,
            trustedOrigin,
            maxBytes,
            _binaryTimeout,
            allowNotModified: false,
            ifNoneMatchETag: null,
            cancellationToken).ConfigureAwait(false);

        if (!download.Succeeded || download.Bytes is null || download.ResponseUri is null)
        {
            return new HttpVerifiedBytesResult(
                Succeeded: false,
                Bytes: null,
                Artifact: null,
                download.Error,
                download.ErrorMessage);
        }

        if (!VerifiedArtifactMetadata.TryVerify(
                trustedOrigin,
                url,
                download.ResponseUri,
                expectedSha256,
                download.Bytes,
                out var artifact))
        {
            return new HttpVerifiedBytesResult(
                Succeeded: false,
                Bytes: null,
                Artifact: null,
                VerifiedDownloadError.Sha256Mismatch,
                "Verification failed — package did not match expected checksum.");
        }

        return new HttpVerifiedBytesResult(
            Succeeded: true,
            download.Bytes,
            artifact);
    }

    private async Task<HttpDownloadResult> SendAndReadBoundedAsync(
        Uri url,
        Uri trustedOrigin,
        long maxBytes,
        TimeSpan timeout,
        bool allowNotModified,
        string? ifNoneMatchETag,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (maxBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBytes));
        }

        if (!IsTrustedHttpsUrl(url, trustedOrigin))
        {
            return new HttpDownloadResult(
                Succeeded: false,
                NotModified: false,
                Bytes: null,
                ResponseUri: null,
                ETag: null,
                VerifiedDownloadError.UntrustedUrl,
                "Download URL must use a public HTTPS origin matching the pinned source.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (allowNotModified &&
            !string.IsNullOrWhiteSpace(ifNoneMatchETag) &&
            EntityTagHeaderValue.TryParse(ifNoneMatchETag.Trim(), out var etag))
        {
            request.Headers.IfNoneMatch.Add(etag);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        try
        {
            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);

            var statusCode = (int)response.StatusCode;
            if (statusCode is >= 300 and <= 399 &&
                !(allowNotModified && response.StatusCode == HttpStatusCode.NotModified))
            {
                return new HttpDownloadResult(
                    Succeeded: false,
                    NotModified: false,
                    Bytes: null,
                    ResponseUri: response.RequestMessage?.RequestUri,
                    ETag: null,
                    VerifiedDownloadError.CrossOriginOrRedirect,
                    "Automatic redirects are not allowed for verified downloads.");
            }

            var effectiveUri = response.RequestMessage?.RequestUri ?? url;
            if (!IsTrustedHttpsUrl(effectiveUri, trustedOrigin))
            {
                return new HttpDownloadResult(
                    Succeeded: false,
                    NotModified: false,
                    Bytes: null,
                    ResponseUri: effectiveUri,
                    ETag: null,
                    VerifiedDownloadError.CrossOriginOrRedirect,
                    "Response origin did not match the pinned HTTPS origin.");
            }

            if (allowNotModified && response.StatusCode == HttpStatusCode.NotModified)
            {
                return new HttpDownloadResult(
                    Succeeded: true,
                    NotModified: true,
                    Bytes: null,
                    effectiveUri,
                    response.Headers.ETag?.ToString());
            }

            if (!response.IsSuccessStatusCode)
            {
                return new HttpDownloadResult(
                    Succeeded: false,
                    NotModified: false,
                    Bytes: null,
                    effectiveUri,
                    response.Headers.ETag?.ToString(),
                    VerifiedDownloadError.HttpError,
                    $"Server returned HTTP {statusCode}.");
            }

            if (response.Content.Headers.ContentLength is { } contentLength && contentLength > maxBytes)
            {
                return new HttpDownloadResult(
                    Succeeded: false,
                    NotModified: false,
                    Bytes: null,
                    effectiveUri,
                    response.Headers.ETag?.ToString(),
                    VerifiedDownloadError.PayloadTooLarge,
                    "Response payload exceeds the maximum permitted byte limit.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
            var (ok, bytes) = await ReadBoundedBytesAsync(stream, maxBytes, timeoutCts.Token).ConfigureAwait(false);
            if (!ok || bytes is null)
            {
                return new HttpDownloadResult(
                    Succeeded: false,
                    NotModified: false,
                    Bytes: null,
                    effectiveUri,
                    response.Headers.ETag?.ToString(),
                    VerifiedDownloadError.PayloadTooLarge,
                    "Response payload exceeded the maximum permitted byte limit.");
            }

            return new HttpDownloadResult(
                Succeeded: true,
                NotModified: false,
                bytes,
                effectiveUri,
                response.Headers.ETag?.ToString());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new HttpDownloadResult(
                Succeeded: false,
                NotModified: false,
                Bytes: null,
                ResponseUri: null,
                ETag: null,
                VerifiedDownloadError.Timeout,
                "Request timed out.");
        }
        catch (HttpRequestException)
        {
            return new HttpDownloadResult(
                Succeeded: false,
                NotModified: false,
                Bytes: null,
                ResponseUri: null,
                ETag: null,
                VerifiedDownloadError.NetworkError,
                "Could not reach the server. Check your internet connection.");
        }
    }

    private static async Task<(bool Succeeded, byte[]? Bytes)> ReadBoundedBytesAsync(
        Stream stream,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        using var bufferStream = new MemoryStream();
        var chunk = ArrayPool<byte>.Shared.Rent(16 * 1024);
        try
        {
            long totalRead = 0;
            while (true)
            {
                var bytesToRead = (int)Math.Min(chunk.Length, (maxBytes - totalRead) + 1);
                var read = await stream.ReadAsync(chunk.AsMemory(0, bytesToRead), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                totalRead += read;
                if (totalRead > maxBytes)
                {
                    return (false, null);
                }

                bufferStream.Write(chunk, 0, read);
            }

            return (true, bufferStream.ToArray());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _httpClient.Dispose();
    }
}
