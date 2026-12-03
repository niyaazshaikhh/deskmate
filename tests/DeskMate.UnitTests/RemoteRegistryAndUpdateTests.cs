using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using DeskMate.App;
using DeskMate.App.Updates;
using DeskMate.Application;
using DeskMate.Application.Catalog;
using DeskMate.Application.Credentials;
using DeskMate.Application.History;
using DeskMate.Application.Network;
using DeskMate.Application.Providers;
using DeskMate.Application.Session;
using DeskMate.Application.Updates;
using DeskMate.Domain;
using DeskMate.Domain.Updates;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class RemoteRegistryAndUpdateTests
{
    private static readonly Uri TrustedRegistryOrigin = new("https://providers.deskmate.dev/");
    private static readonly Uri TrustedRegistryIndexUrl = new("https://providers.deskmate.dev/registry.json");
    private static readonly Uri TrustedUpdateOrigin = new("https://releases.deskmate.dev/");
    private static readonly Uri TrustedUpdateManifestUrl = new("https://releases.deskmate.dev/latest.json");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("http://providers.deskmate.dev/registry.json")]
    [InlineData("https://example.com/registry.json")]
    [InlineData("https://cdn.example.com/registry.json")]
    [InlineData("https://user:pass@providers.deskmate.dev/registry.json")]
    [InlineData("https://127.0.0.1/registry.json")]
    [InlineData("https://localhost/registry.json")]
    [InlineData("https://10.0.0.5/registry.json")]
    [InlineData("https://192.168.1.10/registry.json")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    public async Task VerifiedHttpDownloader_RejectsUntrustedUrlsWithoutNetworkCalls(string badUrl)
    {
        var handler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("Network should not be called."));
        using var downloader = new VerifiedHttpDownloader(handler);

        var jsonResult = await downloader.DownloadJsonAsync(
            new Uri(badUrl, UriKind.Absolute),
            TrustedRegistryOrigin,
            VerifiedHttpDownloader.MaxRegistryOrUpdateJsonBytes,
            Token);

        Assert.False(jsonResult.Succeeded);
        Assert.Equal(VerifiedDownloadError.UntrustedUrl, jsonResult.Error);
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task VerifiedHttpDownloader_RejectsRedirectsOversizedPayloadsAndSha256Mismatches()
    {
        var validPayload = "verified-pack-bytes"u8.ToArray();
        var validDigest = new Sha256Digest(Sha256Digest.ComputeHex(validPayload));

        // 1. 302 redirect rejected.
        var redirectHandler = new FakeHttpMessageHandler(_ =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.Found);
            resp.Headers.Location = new Uri("https://evil.deskmate.dev/pack.dll");
            return resp;
        });
        using (var downloader = new VerifiedHttpDownloader(redirectHandler))
        {
            var res = await downloader.DownloadVerifiedBytesAsync(
                new Uri(TrustedRegistryOrigin, "/pack.dll"),
                TrustedRegistryOrigin,
                validDigest,
                1024,
                Token);
            Assert.False(res.Succeeded);
            Assert.Equal(VerifiedDownloadError.CrossOriginOrRedirect, res.Error);
        }

        // 2. Response effective URI swapped across origins rejected.
        var crossOriginHandler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://other.deskmate.dev/pack.dll"),
            Content = new ByteArrayContent(validPayload)
        });
        using (var downloader = new VerifiedHttpDownloader(crossOriginHandler))
        {
            var res = await downloader.DownloadVerifiedBytesAsync(
                new Uri(TrustedRegistryOrigin, "/pack.dll"),
                TrustedRegistryOrigin,
                validDigest,
                1024,
                Token);
            Assert.False(res.Succeeded);
            Assert.Equal(VerifiedDownloadError.CrossOriginOrRedirect, res.Error);
        }

        // 3. Oversized streaming payload (no Content-Length header) aborted at cap.
        var oversizedBytes = new byte[2048];
        var oversizedHandler = new FakeHttpMessageHandler(req => new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = req,
            Content = new StreamContent(new MemoryStream(oversizedBytes))
        });
        using (var downloader = new VerifiedHttpDownloader(oversizedHandler))
        {
            var res = await downloader.DownloadVerifiedBytesAsync(
                new Uri(TrustedRegistryOrigin, "/pack.dll"),
                TrustedRegistryOrigin,
                new Sha256Digest(Sha256Digest.ComputeHex(oversizedBytes)),
                maxBytes: 1024,
                Token);
            Assert.False(res.Succeeded);
            Assert.Equal(VerifiedDownloadError.PayloadTooLarge, res.Error);
        }

        // 4. 1-byte tampered payload fails SHA-256.
        var tamperedPayload = validPayload.ToArray();
        tamperedPayload[0] ^= 0xFF;
        var tamperHandler = new FakeHttpMessageHandler(req => new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = req,
            Content = new ByteArrayContent(tamperedPayload)
        });
        using (var downloader = new VerifiedHttpDownloader(tamperHandler))
        {
            var res = await downloader.DownloadVerifiedBytesAsync(
                new Uri(TrustedRegistryOrigin, "/pack.dll"),
                TrustedRegistryOrigin,
                validDigest,
                1024,
                Token);
            Assert.False(res.Succeeded);
            Assert.Equal(VerifiedDownloadError.Sha256Mismatch, res.Error);
            Assert.Null(res.Bytes);
        }

        // 5. Valid payload succeeds.
        var okHandler = new FakeHttpMessageHandler(req => new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = req,
            Content = new ByteArrayContent(validPayload)
        });
        using (var downloader = new VerifiedHttpDownloader(okHandler))
        {
            var res = await downloader.DownloadVerifiedBytesAsync(
                new Uri(TrustedRegistryOrigin, "/pack.dll"),
                TrustedRegistryOrigin,
                validDigest,
                1024,
                Token);
            Assert.True(res.Succeeded);
            Assert.Equal(validPayload, res.Bytes);
            Assert.Equal(validDigest, res.Artifact?.Digest);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemoteModelCatalogService_ReleasedPackUsesProductionTrustAndNotifiesOutsideLock(bool tamperWithAssembly)
    {
        // Unmodified Sign-Pack outputs from deskmate-registry.pages.dev, captured on 2026-12-03.
        const string providerId = "example-tier2-provider";
        const string providerPath = "/providers/" + providerId;
        var fixtures = RegistryAdapterFixture.DirectoryPath;
        var indexBytes = await File.ReadAllBytesAsync(Path.Combine(fixtures, "index.json"), Token);
        var manifestBytes = await File.ReadAllBytesAsync(Path.Combine(fixtures, "manifest.json"), Token);
        var assemblyBytes = await File.ReadAllBytesAsync(RegistryAdapterFixture.AssemblyPath, Token);
        if (tamperWithAssembly)
        {
            assemblyBytes[^1] ^= 1;
        }

        using var handler = new FakeHttpMessageHandler(request => new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = request,
            Content = new ByteArrayContent(request.RequestUri!.AbsolutePath switch
            {
                "/index.json" => indexBytes,
                providerPath + "/manifest.json" => manifestBytes,
                providerPath + "/ExampleProviderAdapter.dll" => assemblyBytes,
                _ => throw new InvalidOperationException("Unexpected registry fixture request.")
            })
        });
        using var downloader = new VerifiedHttpDownloader(handler);
        var tempRoot = Directory.CreateTempSubdirectory("DeskMateSignedRegistryFixture_");
        try
        {
            var providersDir = Path.Combine(tempRoot.FullName, "providers");
            var registry = new ModelProtocolAdapterRegistry();
            var verifier = new EcdsaAdapterPackVerifier(ReleaseTrustConfiguration.PinnedAdapterSigningPublicKeysPem);
            var validator = new ProviderManifestValidator(registry, "0.1.0");
            using var host = new ExternalModelPackLoader(registry, verifier, validator, providersDir);
            var catalog = new RemoteModelCatalogService(host, verifier, validator, downloader,
                ReleaseTrustConfiguration.RegistryIndexUri, Path.Combine(tempRoot.FullName, "registry-cache.json"),
                providersDir);
            await catalog.RefreshCatalogAsync(Token);

            var states = new List<ProviderInstallState?>();
            void QueryCatalogFromSubscriber(object? sender, EventArgs e)
            {
                ProviderInstallState? state = null;
                // A same-thread read would still succeed if the publisher held its reentrant monitor.
                var reader = new Thread(() => state = catalog.RemoteCatalogProviders
                    .FirstOrDefault(provider => provider.Id == providerId)?.InstallState) { IsBackground = true };
                reader.Start();
                Assert.True(reader.Join(TimeSpan.FromSeconds(5)), "CatalogChanged blocked a catalog read on another thread.");
                states.Add(state);
            }

            catalog.CatalogChanged += QueryCatalogFromSubscriber;
            try
            {
                var result = await catalog.InstallProviderAsync(providerId, Token);
                var finalState = tamperWithAssembly ? ProviderInstallState.Available : ProviderInstallState.Installed;
                Assert.Equal([ProviderInstallState.Downloading, finalState], states);
                Assert.Equal(tamperWithAssembly ? CatalogInstallStatus.VerificationFailed : CatalogInstallStatus.VerifiedInstalled, result.Status);
                Assert.Equal(!tamperWithAssembly, registry.TryResolve("example-tier2-adapter", out _));
                Assert.Equal(!tamperWithAssembly, Directory.Exists(Path.Combine(providersDir, providerId)));
                if (tamperWithAssembly)
                {
                    Assert.Contains("checksum", result.ErrorMessage);
                    Assert.Empty(catalog.InstalledProviders);
                }
                else
                {
                    Assert.NotNull(result.VerifiedArtifact);
                    Assert.Equal(providerId, Assert.Single(catalog.InstalledProviders).Id);
                    Assert.Empty(Directory.EnumerateDirectories(providersDir, ".staging-*"));
                }
            }
            finally
            {
                catalog.CatalogChanged -= QueryCatalogFromSubscriber;
            }
        }
        finally
        {
            tempRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RemoteModelCatalogService_InstallsUpdatesAndRemovesVerifiedTier1AndTier2Packs()
    {
        var tempRoot = Directory.CreateTempSubdirectory("DeskMateRemoteCatalog_");
        try
        {
            var cachePath = Path.Combine(tempRoot.FullName, "registry-cache.json");
            var providersDir = Path.Combine(tempRoot.FullName, "providers");

            // Prepare Tier 1 JSON manifest (v1.0.0 & v1.1.0).
            var tier1V1Bytes = Encoding.UTF8.GetBytes(BuildTier1ManifestJson("acme-tier1", "1.0.0"));
            var tier1V1Sha = Sha256Digest.ComputeHex(tier1V1Bytes);
            var tier1V2Bytes = Encoding.UTF8.GetBytes(BuildTier1ManifestJson("acme-tier1", "1.1.0"));
            var tier1V2Sha = Sha256Digest.ComputeHex(tier1V2Bytes);

            // Prepare Tier 2 ECDSA-signed fixture pack.
            var dllBytes = await File.ReadAllBytesAsync(RegistryAdapterFixture.AssemblyPath, Token);
            var dllSha = Sha256Digest.ComputeHex(dllBytes);
            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var publicPem = ecdsa.ExportSubjectPublicKeyInfoPem();
            var dllSignature = Convert.ToBase64String(ecdsa.SignData(dllBytes, HashAlgorithmName.SHA256));
            var tier2ManifestBytes = Encoding.UTF8.GetBytes(RegistryAdapterFixture.CreateManifest(dllSha, dllSignature));
            var tier2ManifestSha = Sha256Digest.ComputeHex(tier2ManifestBytes);

            var serveV2 = false;
            var handler = new FakeHttpMessageHandler(req =>
            {
                var path = req.RequestUri!.AbsolutePath;
                byte[]? body = path switch
                {
                    "/registry.json" => Encoding.UTF8.GetBytes(BuildRegistryIndexJson(
                        tier1Version: serveV2 ? "1.1.0" : "1.0.0",
                        tier1Sha: serveV2 ? tier1V2Sha : tier1V1Sha,
                        tier1Url: serveV2 ? "https://providers.deskmate.dev/acme-v2.json" : "https://providers.deskmate.dev/acme-v1.json",
                        tier2ManifestSha: tier2ManifestSha,
                        tier2DllSha: dllSha,
                        tier2DllSig: dllSignature)),
                    "/acme-v1.json" => tier1V1Bytes,
                    "/acme-v2.json" => tier1V2Bytes,
                    "/example-tier2-provider.json" => tier2ManifestBytes,
                    "/ExampleProviderAdapter.dll" => dllBytes,
                    _ => null
                };

                if (body is null)
                {
                    return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = req };
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = req,
                    Content = new ByteArrayContent(body)
                };
            });

            var registry = new ModelProtocolAdapterRegistry();
            registry.Register(new MockProtocolAdapter());
            var packVerifier = new EcdsaAdapterPackVerifier([publicPem]);
            var manifestValidator = new ProviderManifestValidator(registry, "0.1.0");
            MockSessionCoordinator? coordinator = null;
            using var packHost = new ExternalModelPackLoader(
                registry,
                packVerifier,
                manifestValidator,
                userProvidersDirectory: providersDir,
                isProviderInUse: id => coordinator?.IsProviderInActiveSession(id) == true);
            using var downloader = new VerifiedHttpDownloader(handler);

            var catalog = new RemoteModelCatalogService(
                packHost,
                packVerifier,
                manifestValidator,
                downloader,
                TrustedRegistryIndexUrl,
                cachePath,
                providersDir,
                isProviderInUse: id => coordinator?.IsProviderInActiveSession(id) == true);

            using var state = new MockUiStateStore(
                NullUserPreferencesStore.Instance,
                catalog,
                new InMemoryCredentialVault(),
                new InMemoryHistoryRepository());
            coordinator = new MockSessionCoordinator(state);

            // 1. Refresh fetches remote index and caches atomically.
            await catalog.RefreshCatalogAsync(Token);
            Assert.False(catalog.IsOfflineCache);
            Assert.True(File.Exists(cachePath));
            Assert.Equal(2, catalog.RemoteCatalogProviders.Count);

            // 2. Install Tier 1 pack.
            var tier1Install = await catalog.InstallProviderAsync("acme-tier1", Token);
            Assert.True(tier1Install.Succeeded);
            Assert.Equal(CatalogInstallStatus.VerifiedInstalled, tier1Install.Status);
            Assert.Contains(catalog.InstalledProviders, p => p.Id == "acme-tier1" && p.ManifestVersion == "1.0.0");
            Assert.Equal(ProviderInstallState.Installed, catalog.RemoteCatalogProviders.Single(p => p.Id == "acme-tier1").InstallState);

            // 3. Update Tier 1 pack to v1.1.0.
            serveV2 = true;
            await catalog.RefreshCatalogAsync(Token);
            var browseTier1 = Assert.Single(catalog.RemoteCatalogProviders, p => p.Id == "acme-tier1");
            Assert.Equal(ProviderInstallState.UpdateAvailable, browseTier1.InstallState);
            Assert.Equal("1.1.0", browseTier1.AvailableVersion);

            var tier1Update = await catalog.UpdateProviderAsync("acme-tier1", Token);
            Assert.True(tier1Update.Succeeded);
            Assert.Contains(catalog.InstalledProviders, p => p.Id == "acme-tier1" && p.ManifestVersion == "1.1.0");
            browseTier1 = Assert.Single(catalog.RemoteCatalogProviders, p => p.Id == "acme-tier1");
            Assert.Equal(ProviderInstallState.Installed, browseTier1.InstallState);
            Assert.Equal("1.1.0", browseTier1.ManifestVersion);
            Assert.Null(browseTier1.AvailableVersion);

            // 4. Install Tier 2 ECDSA-signed pack and verify adapter registration + active-session guard + clean removal.
            var tier2States = new List<ProviderInstallState>();
            EventHandler observeTier2 = (_, _) => tier2States.Add(
                catalog.RemoteCatalogProviders.Single(p => p.Id == "example-tier2-provider").InstallState);
            catalog.CatalogChanged += observeTier2;
            var tier2Install = await catalog.InstallProviderAsync("example-tier2-provider", Token);
            catalog.CatalogChanged -= observeTier2;
            Assert.True(tier2Install.Succeeded);
            Assert.Equal([ProviderInstallState.Downloading, ProviderInstallState.Installed], tier2States);
            Assert.True(registry.TryResolve("example-tier2-adapter", out _));

            state.SelectModelFromModelPage("example-tier2-provider/example-tier2-model", ExtendedThinkingLevel.Low);
            state.SaveProviderCredential("example-tier2-provider", "test-key", out _);
            Assert.Equal(
                SessionPreflightOutcome.SourceSelectionRequired,
                coordinator.BeginPreflight("example-tier2-provider/example-tier2-model", true, CaptureSource.FullScreen, false, DateTimeOffset.UtcNow));
            Assert.True(coordinator.ChooseSource(CaptureSource.FullScreen, false));
            coordinator.ConfirmDisclosure();

            // Active session blocks removal and install/update.
            Assert.False(await catalog.RemoveProviderAsync("example-tier2-provider", Token));
            var activeUpdateAttempt = await catalog.UpdateProviderAsync("example-tier2-provider", Token);
            Assert.False(activeUpdateAttempt.Succeeded);
            Assert.Equal(CatalogInstallStatus.ActiveSessionInProgress, activeUpdateAttempt.Status);

            coordinator.CancelConnecting();

            Assert.True(await catalog.RemoveProviderAsync("example-tier2-provider", Token));
            Assert.Equal(ProviderInstallState.Available, catalog.RemoteCatalogProviders.Single(p => p.Id == "example-tier2-provider").InstallState);
            Assert.False(registry.TryResolve("example-tier2-adapter", out _));
            Assert.False(Directory.Exists(Path.Combine(providersDir, "example-tier2-provider")));
            Assert.NotEqual("example-tier2-provider/example-tier2-model", state.Settings.SelectedModelId);

            Assert.True(await catalog.RemoveProviderAsync("acme-tier1", Token));
            Assert.False(Directory.Exists(Path.Combine(providersDir, "acme-tier1")));
        }
        finally
        {
            if (Directory.Exists(tempRoot.FullName))
            {
                Directory.Delete(tempRoot.FullName, recursive: true);
            }
        }
    }

    [Fact]
    public async Task RemoteModelCatalogService_RejectsTamperedAndUnsignedPacks_AndFallsBackOffline()
    {
        var tempRoot = Directory.CreateTempSubdirectory("DeskMateRemoteFail_");
        try
        {
            var cachePath = Path.Combine(tempRoot.FullName, "registry-cache.json");
            var providersDir = Path.Combine(tempRoot.FullName, "providers");

            var dllBytes = await File.ReadAllBytesAsync(RegistryAdapterFixture.AssemblyPath, Token);
            var dllSha = Sha256Digest.ComputeHex(dllBytes);
            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var publicPem = ecdsa.ExportSubjectPublicKeyInfoPem();
            var validSig = Convert.ToBase64String(ecdsa.SignData(dllBytes, HashAlgorithmName.SHA256));

            var unsignedManifestBytes = Encoding.UTF8.GetBytes(RegistryAdapterFixture.CreateManifest(dllSha, signature: null));
            var unsignedManifestSha = Sha256Digest.ComputeHex(unsignedManifestBytes);
            var signedManifestBytes = Encoding.UTF8.GetBytes(RegistryAdapterFixture.CreateManifest(dllSha, signature: validSig));
            var signedManifestSha = Sha256Digest.ComputeHex(signedManifestBytes);

            var offline = false;
            var serveTamperedDll = false;
            var serveUnsignedManifest = true;

            var handler = new FakeHttpMessageHandler(req =>
            {
                if (offline)
                {
                    throw new HttpRequestException("Simulated offline");
                }

                var path = req.RequestUri!.AbsolutePath;
                if (path == "/registry.json")
                {
                    var tier1Sha = Sha256Digest.ComputeHex(Encoding.UTF8.GetBytes(BuildTier1ManifestJson("acme-tier1", "1.0.0")));
                    var json = BuildRegistryIndexJson(
                        "1.0.0",
                        tier1Sha,
                        "https://providers.deskmate.dev/acme-v1.json",
                        serveUnsignedManifest ? unsignedManifestSha : signedManifestSha,
                        dllSha,
                        serveUnsignedManifest ? null : validSig);
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        RequestMessage = req,
                        Content = new ByteArrayContent(Encoding.UTF8.GetBytes(json))
                    };
                }

                if (path == "/example-tier2-provider.json")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        RequestMessage = req,
                        Content = new ByteArrayContent(serveUnsignedManifest ? unsignedManifestBytes : signedManifestBytes)
                    };
                }

                if (path == "/ExampleProviderAdapter.dll")
                {
                    var bytes = dllBytes.ToArray();
                    if (serveTamperedDll)
                    {
                        bytes[^1] ^= 0xFF;
                    }

                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        RequestMessage = req,
                        Content = new ByteArrayContent(bytes)
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = req };
            });

            var registry = new ModelProtocolAdapterRegistry();
            // Developer Mode still requires signatures on remote downloads.
            var verifier = new EcdsaAdapterPackVerifier([publicPem], allowOptInUnsignedLocalUserPacks: () => true);
            var validator = new ProviderManifestValidator(registry, "0.1.0");
            using var packHost = new ExternalModelPackLoader(registry, verifier, validator, userProvidersDirectory: providersDir);
            using var downloader = new VerifiedHttpDownloader(handler);

            var catalog = new RemoteModelCatalogService(
                packHost,
                verifier,
                validator,
                downloader,
                TrustedRegistryIndexUrl,
                cachePath,
                providersDir);

            await catalog.RefreshCatalogAsync(Token);
            Assert.False(catalog.IsOfflineCache);

            // 1. Missing ECDSA signature rejected on remote install.
            var unsignedResult = await catalog.InstallProviderAsync("example-tier2-provider", Token);
            Assert.False(unsignedResult.Succeeded);
            Assert.Equal(CatalogInstallStatus.VerificationFailed, unsignedResult.Status);
            Assert.False(registry.TryResolve("example-tier2-adapter", out _));

            // 2. Signed manifest with tampered DLL rejected before touching disk.
            serveUnsignedManifest = false;
            serveTamperedDll = true;
            await catalog.RefreshCatalogAsync(Token);

            var tamperResult = await catalog.InstallProviderAsync("example-tier2-provider", Token);
            Assert.False(tamperResult.Succeeded);
            Assert.Equal(CatalogInstallStatus.VerificationFailed, tamperResult.Status);
            Assert.False(Directory.Exists(Path.Combine(providersDir, "example-tier2-provider")));

            // 3. Offline refresh falls back cleanly to registry-cache.json.
            offline = true;
            await catalog.RefreshCatalogAsync(Token);
            Assert.True(catalog.IsOfflineCache);
            Assert.Equal(2, catalog.RemoteCatalogProviders.Count);

            // 4. Placeholder example.com URL fails closed without hitting network.
            var zeroCallHandler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("Must not make network request."));
            using var zeroCallDownloader = new VerifiedHttpDownloader(zeroCallHandler);
            var placeholderCatalog = new RemoteModelCatalogService(
                packHost,
                verifier,
                validator,
                zeroCallDownloader,
                new Uri("https://example.com/deskmate/providers/registry.json"),
                cachePath,
                providersDir);

            Assert.False(placeholderCatalog.IsRegistryConfigured);
            await placeholderCatalog.RefreshCatalogAsync(Token);
            Assert.True(placeholderCatalog.IsOfflineCache);
            Assert.Equal(0, zeroCallHandler.RequestCount);
            Assert.Equal(2, placeholderCatalog.RemoteCatalogProviders.Count);
        }
        finally
        {
            if (Directory.Exists(tempRoot.FullName))
            {
                Directory.Delete(tempRoot.FullName, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RemoteModelCatalogService_RejectsTier1WithoutRegisteredAdapter(bool registryDeclaresAdapter)
    {
        var tempRoot = Directory.CreateTempSubdirectory("DeskMateUnsupportedAdapter_");
        try
        {
            var providersDir = Path.Combine(tempRoot.FullName, "providers");
            var manifestBytes = Encoding.UTF8.GetBytes(BuildTier1ManifestJson("acme-tier1", "1.0.0"));
            var manifestDigest = Sha256Digest.ComputeHex(manifestBytes);
            var index = JsonNode.Parse(BuildRegistryIndexJson(
                "1.0.0", manifestDigest, "https://providers.deskmate.dev/acme.json", manifestDigest, manifestDigest, null))!;
            if (!registryDeclaresAdapter)
            {
                index["providers"]![0]!.AsObject().Remove("protocolAdapter");
            }

            var registry = new ModelProtocolAdapterRegistry();
            var verifier = new EcdsaAdapterPackVerifier();
            var validator = new ProviderManifestValidator(registry, "0.1.0");
            using var host = new ExternalModelPackLoader(registry, verifier, validator, providersDir);
            using var handler = new FakeHttpMessageHandler(request => new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new ByteArrayContent(request.RequestUri!.AbsolutePath == "/registry.json"
                    ? Encoding.UTF8.GetBytes(index.ToJsonString())
                    : manifestBytes)
            });
            using var downloader = new VerifiedHttpDownloader(handler);
            var catalog = new RemoteModelCatalogService(host, verifier, validator, downloader, TrustedRegistryIndexUrl,
                Path.Combine(tempRoot.FullName, "registry-cache.json"), providersDir);

            await catalog.RefreshCatalogAsync(Token);
            var tier1 = Assert.Single(catalog.RemoteCatalogProviders, p => p.Id == "acme-tier1");
            Assert.Equal(registryDeclaresAdapter ? ProviderInstallState.Unavailable : ProviderInstallState.Available, tier1.InstallState);
            var tier2 = Assert.Single(catalog.RemoteCatalogProviders, p => p.Id == "example-tier2-provider");
            Assert.Equal(ProviderInstallState.Available, tier2.InstallState);

            var result = await catalog.InstallProviderAsync("acme-tier1", Token);
            Assert.Equal(CatalogInstallStatus.Unavailable, result.Status);
            Assert.Equal("This provider requires a protocol adapter that is unavailable in this build.", result.ErrorMessage);
            Assert.Equal(registryDeclaresAdapter ? 1 : 2, handler.RequestCount);
            Assert.Empty(catalog.InstalledProviders);
            Assert.Empty(host.LoadedPacks);
            Assert.False(Directory.Exists(providersDir));
        }
        finally
        {
            tempRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RemoteModelCatalogService_RefreshKeepsInstallBusyAndCancellationAllowsRetry()
    {
        var tempRoot = Directory.CreateTempSubdirectory("DeskMateCancelledRegistryInstall_");
        try
        {
            var providersDir = Path.Combine(tempRoot.FullName, "providers");
            var manifest = Encoding.UTF8.GetBytes(BuildTier1ManifestJson("acme-tier1", "1.0.0"));
            var digest = Sha256Digest.ComputeHex(manifest);
            var index = Encoding.UTF8.GetBytes(BuildRegistryIndexJson(
                "1.0.0", digest, "https://providers.deskmate.dev/acme.json", digest, digest, null));
            var waitingForManifest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var stallDownload = true;
            using var handler = new FakeHttpMessageHandler(async (request, token) =>
            {
                var isIndex = request.RequestUri!.AbsolutePath == "/registry.json";
                if (!isIndex && stallDownload)
                {
                    waitingForManifest.SetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = request,
                    Content = new ByteArrayContent(isIndex ? index : manifest)
                };
            });

            var registry = new ModelProtocolAdapterRegistry();
            registry.Register(new MockProtocolAdapter());
            var verifier = new EcdsaAdapterPackVerifier();
            var validator = new ProviderManifestValidator(registry, "0.1.0");
            using var host = new ExternalModelPackLoader(registry, verifier, validator, providersDir);
            using var downloader = new VerifiedHttpDownloader(handler);
            var catalog = new RemoteModelCatalogService(host, verifier, validator, downloader, TrustedRegistryIndexUrl,
                Path.Combine(tempRoot.FullName, "registry-cache.json"), providersDir);
            await catalog.RefreshCatalogAsync(Token);

            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var pendingInstall = catalog.InstallProviderAsync("acme-tier1", cancellation.Token);
            try
            {
                await waitingForManifest.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
                await catalog.RefreshCatalogAsync(Token);
                Assert.Equal(ProviderInstallState.Downloading, catalog.RemoteCatalogProviders.Single(p => p.Id == "acme-tier1").InstallState);
                Assert.Equal(CatalogInstallStatus.Unavailable, (await catalog.InstallProviderAsync("ACME-TIER1", Token)).Status);
            }
            finally
            {
                cancellation.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pendingInstall);
            }

            Assert.Equal(ProviderInstallState.Available, catalog.RemoteCatalogProviders.Single(p => p.Id == "acme-tier1").InstallState);
            Assert.Empty(catalog.InstalledProviders);
            stallDownload = false;
            Assert.True((await catalog.InstallProviderAsync("acme-tier1", Token)).Succeeded);
            Assert.Equal(ProviderInstallState.Installed, catalog.RemoteCatalogProviders.Single(p => p.Id == "acme-tier1").InstallState);
        }
        finally
        {
            tempRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RemoteUpdateCheckService_ValidatesVersionsDigestsPlaceholderAndAuthenticode()
    {
        var installerBytes = "fake-signed-installer-payload"u8.ToArray();
        var installerSha = Sha256Digest.ComputeHex(installerBytes);
        var manifestVersion = "0.2.0";
        var downloadUrl = "https://releases.deskmate.dev/downloads/DeskMate-0.2.0-x64.exe";
        var manifestSha = installerSha;

        var handler = new FakeHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/latest.json")
            {
                var json = $$"""
                    {
                      "schemaVersion": 1,
                      "version": "{{manifestVersion}}",
                      "publishedAtUtc": "2026-12-03T00:00:00Z",
                      "releaseNotesUrl": "https://releases.deskmate.dev/releases/{{manifestVersion}}",
                      "assets": {
                        "x64": {
                          "url": "{{downloadUrl}}",
                          "sha256": "{{manifestSha}}"
                        },
                        "arm64": {
                          "url": "{{downloadUrl}}",
                          "sha256": "{{manifestSha}}"
                        }
                      }
                    }
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = req,
                    Content = new ByteArrayContent(Encoding.UTF8.GetBytes(json))
                };
            }

            if (req.RequestUri!.AbsolutePath == "/downloads/DeskMate-0.2.0-x64.exe")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = req,
                    Content = new ByteArrayContent(installerBytes)
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = req };
        });

        using var downloader = new VerifiedHttpDownloader(handler);

        // 1. Placeholder URL returns Unconfigured with zero network calls.
        var placeholderHandler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("Must not call network."));
        using var placeholderDownloader = new VerifiedHttpDownloader(placeholderHandler);
        var unconfiguredService = new RemoteUpdateCheckService(
            placeholderDownloader,
            new Uri("https://example.com/deskmate/updates/latest.json"));
        var unconfiguredResult = await unconfiguredService.CheckForUpdatesAsync("v0.1.0", Token);
        Assert.Equal(AppUpdateStatus.Unconfigured, unconfiguredResult.Status);
        Assert.True(unconfiguredResult.IsPreview);
        Assert.Equal(0, placeholderHandler.RequestCount);

        // 2. Newer SemVer + valid SHA-256 -> UpdateAvailable (live, non-preview).
        var tempDir = Directory.CreateTempSubdirectory("DeskMateUpdateVerify_");
        try
        {
            var stubAuthenticode = new StubAuthenticodeVerifier(approvedThumbprint: "ABCDEF1234567890");
            var liveService = new RemoteUpdateCheckService(
                downloader,
                TrustedUpdateManifestUrl,
                stubAuthenticode,
                ["ABCDEF1234567890"],
                architecture: "x64");

            var available = await liveService.CheckForUpdatesAsync("v0.1.0", Token);
            Assert.Equal(AppUpdateStatus.UpdateAvailable, available.Status);
            Assert.False(available.IsPreview);
            Assert.NotNull(available.AvailableUpdate);
            Assert.Equal("0.2.0", available.AvailableUpdate!.Version);

            // Equal / older SemVer -> UpToDate.
            var upToDate = await liveService.CheckForUpdatesAsync("v0.2.0", Token);
            Assert.Equal(AppUpdateStatus.UpToDate, upToDate.Status);
            Assert.False(upToDate.IsPreview);

            var ahead = await liveService.CheckForUpdatesAsync("v0.3.0", Token);
            Assert.Equal(AppUpdateStatus.UpToDate, ahead.Status);

            // Download + SHA-256 + Authenticode succeeds when thumbprint matches.
            var verifiedDownload = await liveService.DownloadAndVerifyInstallerAsync(
                available.AvailableUpdate,
                tempDir.FullName,
                Token);
            Assert.True(verifiedDownload.Succeeded);
            Assert.True(File.Exists(verifiedDownload.FilePath));

            // Wrong thumbprint deletes staged file and fails closed.
            var wrongThumbprintService = new RemoteUpdateCheckService(
                downloader,
                TrustedUpdateManifestUrl,
                stubAuthenticode,
                ["1111111111111111"],
                architecture: "x64");
            var wrongThumbResult = await wrongThumbprintService.DownloadAndVerifyInstallerAsync(
                available.AvailableUpdate,
                tempDir.FullName,
                Token);
            Assert.False(wrongThumbResult.Succeeded);
            Assert.Single(Directory.GetFiles(tempDir.FullName)); // Only the previously verified file remains.

            // Untrusted cross-origin downloadUrl rejected.
            downloadUrl = "https://other-host.deskmate.dev/DeskMate-0.2.0-x64.exe";
            var untrustedAsset = await liveService.CheckForUpdatesAsync("v0.1.0", Token);
            Assert.Equal(AppUpdateStatus.OfflineOrError, untrustedAsset.Status);

            // Invalid SHA-256 rejected.
            downloadUrl = "https://releases.deskmate.dev/downloads/DeskMate-0.2.0-x64.exe";
            manifestSha = "not-a-valid-sha256";
            var invalidSha = await liveService.CheckForUpdatesAsync("v0.1.0", Token);
            Assert.Equal(AppUpdateStatus.OfflineOrError, invalidSha.Status);
        }
        finally
        {
            if (Directory.Exists(tempDir.FullName))
            {
                Directory.Delete(tempDir.FullName, recursive: true);
            }
        }
    }

    [Fact]
    public void AuthenticodeVerifier_FailsClosedWhenAllowedThumbprintsEmpty()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            IAuthenticodeVerifier verifier = OperatingSystem.IsWindows()
                ? new WindowsAuthenticodeVerifier()
                : UnsupportedAuthenticodeVerifier.Instance;

            Assert.False(verifier.VerifySignedFile(tempFile, Array.Empty<string>(), out var error));
            Assert.False(string.IsNullOrWhiteSpace(error));

            var bytes = "unsigned-bytes"u8.ToArray();
            var digest = new Sha256Digest(Sha256Digest.ComputeHex(bytes));
            Assert.False(VerifiedWindowsInstaller.TryVerifyFile(
                TrustedUpdateOrigin,
                TrustedUpdateManifestUrl,
                TrustedUpdateManifestUrl,
                digest,
                bytes,
                tempFile,
                verifier,
                Array.Empty<string>(),
                out _,
                out var fileError));
            Assert.False(string.IsNullOrWhiteSpace(fileError));
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void ProviderManifestValidator_ValidatesSourceUrl_AcceptsPublicHttpsAndRejectsUnsafeUrls()
    {
        var registry = new ModelProtocolAdapterRegistry();
        registry.Register(new MockProtocolAdapter());
        var validator = new ProviderManifestValidator(registry, "0.1.0");

        var validNode = JsonNode.Parse(BuildTier1ManifestJson("acme-source", "1.0.0"))!.AsObject();
        validNode["sourceUrl"] = "https://github.com/deskmate/acme-provider";
        var ok = validator.ParseAndValidate(validNode.ToJsonString());
        Assert.True(ok.IsValid);
        Assert.Equal(new Uri("https://github.com/deskmate/acme-provider"), ok.Manifest!.SourceUrl);
        Assert.Equal(new Uri("https://github.com/deskmate/acme-provider"), ok.Manifest.ToCatalogEntry().SourceUrl);

        foreach (var badUrl in new[]
                 {
                     "http://github.com/deskmate/acme-provider",
                     "https://user:pass@github.com/deskmate/acme-provider",
                     "https://127.0.0.1/repo",
                     "https://localhost/repo",
                     "https://10.0.0.5/repo",
                     "https://169.254.169.254/repo"
                 })
        {
            var badNode = JsonNode.Parse(BuildTier1ManifestJson("acme-source", "1.0.0"))!.AsObject();
            badNode["sourceUrl"] = badUrl;
            var bad = validator.ParseAndValidate(badNode.ToJsonString());
            Assert.False(bad.IsValid);
            Assert.Contains(bad.Errors, e =>
                e.Code == ProviderManifestValidationErrorCode.InsecureSourceUrl &&
                e.FieldPath == "$.sourceUrl");
        }
    }

    [Fact]
    public void ThreeLaneVerifier_SupportsMultiKeyRotation_AndOptInLocalOnlyWithoutRelaxingRemote()
    {
        var payload = "multi-key-adapter-bytes"u8.ToArray();
        var digest = new Sha256Digest(Sha256Digest.ComputeHex(payload));

        using var primaryKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var backupKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var unknownKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var allowLocalUnsigned = false;
        var verifier = new EcdsaAdapterPackVerifier(
            trustedPublicKeyPems: [primaryKey.ExportSubjectPublicKeyInfoPem(), backupKey.ExportSubjectPublicKeyInfoPem()],
            allowOptInUnsignedLocalUserPacks: () => allowLocalUnsigned);

        var primarySig = Convert.ToBase64String(primaryKey.SignData(payload, HashAlgorithmName.SHA256));
        var backupSig = Convert.ToBase64String(backupKey.SignData(payload, HashAlgorithmName.SHA256));
        var unknownSig = Convert.ToBase64String(unknownKey.SignData(payload, HashAlgorithmName.SHA256));

        Assert.True(verifier.Verify(new AdapterPackDescriptor("a.dll", digest, primarySig), payload).IsVerifiedSigned);
        Assert.True(verifier.Verify(new AdapterPackDescriptor("a.dll", digest, backupSig), payload).IsVerifiedSigned);
        Assert.Equal(
            AdapterPackVerificationFailure.SignatureMismatch,
            verifier.Verify(new AdapterPackDescriptor("a.dll", digest, unknownSig), payload).Failure);

        // Opt-in disabled: unsigned local folder pack fails.
        Assert.False(verifier.Verify(
            new AdapterPackDescriptor("a.dll", digest, null),
            payload,
            isLocalUserFolderPack: true).Succeeded);

        // Opt-in enabled: unsigned local folder pack succeeds and flags IsVerifiedSigned = false.
        allowLocalUnsigned = true;
        var localOptInResult = verifier.Verify(
            new AdapterPackDescriptor("a.dll", digest, null),
            payload,
            isLocalUserFolderPack: true);
        Assert.True(localOptInResult.Succeeded);
        Assert.False(localOptInResult.IsVerifiedSigned);

        // Opt-in enabled NEVER relaxes remote download verification.
        var remoteUnsignedResult = verifier.Verify(
            new AdapterPackDescriptor("a.dll", digest, null),
            payload,
            isLocalUserFolderPack: false);
        Assert.False(remoteUnsignedResult.Succeeded);
        Assert.Equal(AdapterPackVerificationFailure.MissingSignature, remoteUnsignedResult.Failure);
    }

    [Fact]
    public async Task RemoteCatalog_24HourJitterRefresh_PersistsAllowUnsignedLocalPacks_AndRejectsRemoteUnsigned()
    {
        var tempRoot = Directory.CreateTempSubdirectory("DeskMate24hDevMode_");
        try
        {
            var providersDir = Path.Combine(tempRoot.FullName, "providers");
            var cachePath = Path.Combine(tempRoot.FullName, "registry-cache.json");
            var settingsPath = Path.Combine(tempRoot.FullName, "settings.json");
            Directory.CreateDirectory(providersDir);

            // Stage an unsigned Tier 2 pack manually into %LocalAppData%\DeskMate\providers\example-tier2-provider\.
            var sourceDll = RegistryAdapterFixture.AssemblyPath;
            var localPackDir = Path.Combine(providersDir, "example-tier2-provider");
            Directory.CreateDirectory(localPackDir);
            File.Copy(sourceDll, Path.Combine(localPackDir, RegistryAdapterFixture.AssemblyFile));
            var dllBytes = await File.ReadAllBytesAsync(Path.Combine(localPackDir, RegistryAdapterFixture.AssemblyFile), Token);
            var dllSha = Sha256Digest.ComputeHex(dllBytes);
            await File.WriteAllTextAsync(
                Path.Combine(localPackDir, "manifest.json"),
                RegistryAdapterFixture.CreateManifest(dllSha, signature: null),
                Token);

            // Remote registry offers a signed Tier 1 manifest plus an UNSIGNED Tier 2 pack (must still fail!).
            var tier1Json = BuildTier1ManifestJson("acme-tier1", "1.0.0");
            var tier1Sha = Sha256Digest.ComputeHex(Encoding.UTF8.GetBytes(tier1Json));
            var indexJson = BuildRegistryIndexJson("1.0.0", tier1Sha, "https://providers.deskmate.dev/acme-tier1.json",
                Sha256Digest.ComputeHex(Encoding.UTF8.GetBytes(RegistryAdapterFixture.CreateManifest(dllSha, signature: null))),
                dllSha,
                tier2DllSig: null);

            var timeProvider = new ManualTimeProvider(new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero));
            var handler = new FakeHttpMessageHandler(req =>
            {
                if (req.RequestUri == TrustedRegistryIndexUrl)
                {
                    if (req.Headers.IfNoneMatch.Any(tag => tag.Tag == "\"v1-index\""))
                    {
                        var notMod = new HttpResponseMessage(HttpStatusCode.NotModified) { RequestMessage = req };
                        notMod.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"v1-index\"");
                        return notMod;
                    }

                    var ok = new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        RequestMessage = req,
                        Content = new StringContent(indexJson, Encoding.UTF8, "application/json")
                    };
                    ok.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"v1-index\"");
                    return ok;
                }

                if (req.RequestUri == new Uri("https://providers.deskmate.dev/example-tier2-provider.json"))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        RequestMessage = req,
                        Content = new StringContent(RegistryAdapterFixture.CreateManifest(dllSha, signature: null), Encoding.UTF8, "application/json")
                    };
                }

                if (req.RequestUri == new Uri("https://providers.deskmate.dev/ExampleProviderAdapter.dll"))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        RequestMessage = req,
                        Content = new ByteArrayContent(dllBytes)
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = req };
            });

            using var downloader = new VerifiedHttpDownloader(handler);
            var registry = new ModelProtocolAdapterRegistry();
            registry.Register(new MockProtocolAdapter());
            var validator = new ProviderManifestValidator(registry, "0.1.0");
            using var trustedKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            MockUiStateStore? store = null;
            using var prefsStore = new JsonFileUserPreferencesStore(settingsPath, TimeSpan.Zero);
            var initialDevMode = JsonFileUserPreferencesStore.TryReadAllowUnsignedLocalPacks(settingsPath);
            var verifier = new EcdsaAdapterPackVerifier(
                [trustedKey.ExportSubjectPublicKeyInfoPem()],
                allowOptInUnsignedLocalUserPacks: () => store?.Settings.AllowUnsignedLocalPacks ?? initialDevMode);
            using var packHost = new ExternalModelPackLoader(registry, verifier, validator, providersDir);
            var catalog = new RemoteModelCatalogService(
                packHost,
                verifier,
                validator,
                downloader,
                TrustedRegistryIndexUrl,
                cachePath,
                providersDir,
                timeProvider: timeProvider,
                jitterSeed: "deterministic-test-seed");
            store = new MockUiStateStore(prefsStore, catalog, new InMemoryCredentialVault(), new InMemoryHistoryRepository());

            // 1. Default AllowUnsignedLocalPacks == false: unsigned local pack blocked & 24h auto-refresh fetches once.
            Assert.False(store.Settings.AllowUnsignedLocalPacks);
            Assert.DoesNotContain(catalog.InstalledProviders, p => p.Id == "example-tier2-provider");

            Assert.True(catalog.IsAutoRefreshDue);
            await catalog.RefreshIfDueAsync(Token);
            Assert.Equal(1, handler.RequestCount);
            Assert.False(catalog.IsAutoRefreshDue);

            timeProvider.Advance(TimeSpan.FromHours(23));
            await catalog.RefreshIfDueAsync(Token);
            Assert.Equal(1, handler.RequestCount);

            timeProvider.Advance(TimeSpan.FromHours(2));
            Assert.True(catalog.IsAutoRefreshDue);
            await catalog.RefreshIfDueAsync(Token);
            Assert.Equal(2, handler.RequestCount);

            // 2. Enabling AllowUnsignedLocalPacks loads local unsigned pack flagged IsUnverifiedLocalPack = true...
            store.SetAllowUnsignedLocalPacks(true);
            Assert.True(store.Settings.AllowUnsignedLocalPacks);
            Assert.True(JsonFileUserPreferencesStore.TryReadAllowUnsignedLocalPacks(settingsPath));
            var loadedLocal = Assert.Single(catalog.InstalledProviders, p => p.Id == "example-tier2-provider");
            Assert.True(loadedLocal.IsUnverifiedLocalPack);

            // Marking a pack as user-installed cannot grant unsigned access outside the configured root.
            var outsidePackDir = Path.Combine(tempRoot.FullName, "example-tier2-provider");
            Directory.Move(localPackDir, outsidePackDir);
            await catalog.RefreshLocalPacksAsync(Token);
            Assert.False(packHost.LoadPack(outsidePackDir, isUserInstalled: true, out _, out var loadFailure));
            Assert.Contains("signature is required", loadFailure, StringComparison.OrdinalIgnoreCase);

            // Developer Mode still requires signatures for downloads.
            var remoteUnsignedInstall = await catalog.InstallProviderAsync("example-tier2-provider", Token);
            Assert.False(remoteUnsignedInstall.Succeeded);
            Assert.Equal(CatalogInstallStatus.VerificationFailed, remoteUnsignedInstall.Status);

            // 3. Re-stage and disable AllowUnsignedLocalPacks: immediately unloads unsigned local pack.
            Directory.CreateDirectory(localPackDir);
            File.Copy(sourceDll, Path.Combine(localPackDir, RegistryAdapterFixture.AssemblyFile));
            await File.WriteAllTextAsync(
                Path.Combine(localPackDir, "manifest.json"),
                RegistryAdapterFixture.CreateManifest(dllSha, signature: null),
                Token);
            await catalog.RefreshLocalPacksAsync(Token);
            Assert.Contains(catalog.InstalledProviders, p => p.Id == "example-tier2-provider");

            store.SetAllowUnsignedLocalPacks(false);
            Assert.False(store.Settings.AllowUnsignedLocalPacks);
            Assert.DoesNotContain(catalog.InstalledProviders, p => p.Id == "example-tier2-provider");
            store.Dispose();
        }
        finally
        {
            tempRoot.Delete(recursive: true);
        }
    }

    private sealed class ManualTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private static string BuildTier1ManifestJson(string id, string version, string? sourceUrl = null)
    {
        var sourceLine = string.IsNullOrWhiteSpace(sourceUrl)
            ? string.Empty
            : $$"""
              "sourceUrl": "{{sourceUrl}}",
              """;
        return $$"""
        {
          "schemaVersion": 1,
          "id": "{{id}}",
          "displayName": "Acme Tier 1",
          "manifestVersion": "{{version}}",
          "minAppVersion": "0.1.0",
          "protocolAdapter": "mock-guided",
          "endpoint": "https://api.acme-tier1.deskmate.dev/v1",
          "auth": { "credentialKey": "{{id}}", "mode": "BearerHeader" },
          "termsUrl": "https://acme-tier1.deskmate.dev/terms",
          {{sourceLine}}
          "summary": "Tier 1 remote test provider.",
          "models": [
            {
              "id": "acme-guided",
              "displayName": "Acme Guided {{version}}",
              "description": "Guided vision model.",
              "capabilities": ["Text", "Vision"]
            }
          ]
        }
        """;
    }

    private static string BuildRegistryIndexJson(
        string tier1Version,
        string tier1Sha,
        string tier1Url,
        string tier2ManifestSha,
        string tier2DllSha,
        string? tier2DllSig)
    {
        var sigLine = tier2DllSig is null ? string.Empty : $"""
            "adapterPackSignature": "{tier2DllSig}",
            """;

        return $$"""
        {
          "schemaVersion": 1,
          "publishedAtUtc": "2026-12-03T00:00:00Z",
          "providers": [
            {
              "providerId": "acme-tier1",
              "displayName": "Acme Tier 1",
              "version": "{{tier1Version}}",
              "summary": "Tier 1 remote test provider.",
              "manifestUrl": "{{tier1Url}}",
              "manifestSha256": "{{tier1Sha}}",
              "minAppVersion": "0.1.0",
              "protocolAdapter": "mock-guided",
              "termsUrl": "https://acme-tier1.deskmate.dev/terms",
              "models": [
                {
                  "id": "acme-guided",
                  "displayName": "Acme Guided {{tier1Version}}",
                  "description": "Guided vision model.",
                  "capabilities": ["Text", "Vision"]
                }
              ]
            },
            {
              "providerId": "example-tier2-provider",
              "displayName": "Example Tier 2 Provider",
              "version": "1.0.0",
              "summary": "Tier 2 remote test provider.",
              "manifestUrl": "https://providers.deskmate.dev/example-tier2-provider.json",
              "manifestSha256": "{{tier2ManifestSha}}",
              "adapterPackUrl": "https://providers.deskmate.dev/ExampleProviderAdapter.dll",
              "adapterPackSha256": "{{tier2DllSha}}",
              {{sigLine}}
              "minAppVersion": "0.1.0",
              "protocolAdapter": "example-tier2-adapter",
              "termsUrl": "https://example-tier2.deskmate.dev/terms",
              "models": [
                {
                  "id": "example-tier2-model",
                  "displayName": "Example Tier 2 Model",
                  "description": "Compiled plugin starter for custom streaming protocols.",
                  "capabilities": ["Text", "Vision", "Extended reasoning"],
                  "supportedExtendedThinkingLevels": ["Low", "Medium", "High"],
                  "defaultExtendedThinkingLevel": "Low"
                }
              ]
            }
          ]
        }
        """;
    }

    private sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        private int _requestCount;

        public FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
            : this((request, _) => Task.FromResult(responder(request)))
        {
        }

        public int RequestCount => Volatile.Read(ref _requestCount);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _requestCount);
            return responder(request, cancellationToken);
        }
    }

    private sealed class StubAuthenticodeVerifier(string approvedThumbprint) : IAuthenticodeVerifier
    {
        public bool VerifySignedFile(
            string filePath,
            IReadOnlyCollection<string> allowedPublisherThumbprints,
            out string? errorMessage)
        {
            if (File.Exists(filePath) &&
                allowedPublisherThumbprints.Contains(approvedThumbprint, StringComparer.OrdinalIgnoreCase))
            {
                errorMessage = null;
                return true;
            }

            errorMessage = "Thumbprint mismatch.";
            return false;
        }
    }
}
