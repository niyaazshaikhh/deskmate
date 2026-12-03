using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using DeskMate.App;
using DeskMate.App.Views;
using DeskMate.Application;
using DeskMate.Application.Catalog;
using DeskMate.Application.Credentials;
using DeskMate.Application.History;
using DeskMate.Application.Hotkeys;
using DeskMate.Application.Network;
using DeskMate.Application.Session;
using DeskMate.Application.Updates;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using DeskMate.Domain.Updates;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class ReleaseGatingAndAppLinksTests
{
    [Fact]
    public void HomeView_BuildFlagMatchesActiveConfiguration()
    {
#if DEBUG
        Assert.True(HomeView.IsDebugBuild);
        Assert.True(HomeView.ShouldShowMockChrome(HomeView.IsDebugBuild));
#else
        Assert.False(HomeView.IsDebugBuild);
        Assert.False(HomeView.ShouldShowMockChrome(HomeView.IsDebugBuild));
#endif
    }

    [Theory]
    [InlineData(SessionState.Idle, "Ctrl + Alt + G", "Start Session (Ctrl + Alt + G)")]
    [InlineData(SessionState.Connecting, "Ctrl + Alt + K", "Cancel connection (Ctrl + Alt + K)")]
    [InlineData(SessionState.Active, "Ctrl + Alt + G", "Stop Session (Ctrl + Alt + G)")]
    [InlineData(SessionState.Stopping, "Ctrl + Alt + G", "Stopping session…")]
    public void StartSessionToolTip_InRelease_ExcludesMockCopyAndIncludesShortcut(
        SessionState state,
        string shortcut,
        string expectedTooltip)
    {
        var tooltip = HomeView.BuildStartSessionToolTip(state, shortcut, isDebugBuild: false);

        Assert.Equal(expectedTooltip, tooltip);
        Assert.DoesNotContain("mock", tooltip, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StartSessionToolTip_InDebug_PreservesMockPreviewGuidance()
    {
        var idleTooltip = HomeView.BuildStartSessionToolTip(SessionState.Idle, "Ctrl + Alt + G", isDebugBuild: true);
        var activeTooltip = HomeView.BuildStartSessionToolTip(SessionState.Active, "Ctrl + Alt + G", isDebugBuild: true);

        Assert.Contains("mock", idleTooltip, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("mock", activeTooltip, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(SessionState.Idle, "Ctrl + Alt + G", "Start Session (Ctrl + Alt + G)")]
    [InlineData(SessionState.Connecting, "Ctrl + Alt + G", "Connecting session")]
    [InlineData(SessionState.Active, "Ctrl + Alt + G", "Stop Session, active for 00:05:12")]
    [InlineData(SessionState.Stopping, "Ctrl + Alt + G", "Stopping session")]
    public void StartSessionAccessibleName_InRelease_ExcludesMockCopy(
        SessionState state,
        string shortcut,
        string expectedName)
    {
        var name = HomeView.BuildStartSessionAccessibleName(
            state,
            TimeSpan.FromSeconds(312),
            shortcut,
            isDebugBuild: false);

        Assert.Equal(expectedName, name);
        Assert.DoesNotContain("mock", name, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ResolveEffectiveModelId_UsesSharedModelDirectlyInRelease()
    {
        Assert.Equal(
            "example-a-guided",
            HomeView.ResolveEffectiveModelId("example-a-guided", isDebugBuild: false, mockSelectorIndex: -1, selectedMockModelId: null));
        Assert.Null(
            HomeView.ResolveEffectiveModelId(null, isDebugBuild: false, mockSelectorIndex: 0, selectedMockModelId: "example-a-guided"));

        Assert.Null(
            HomeView.ResolveEffectiveModelId("example-a-guided", isDebugBuild: true, mockSelectorIndex: -1, selectedMockModelId: "example-a-guided"));
        Assert.Equal(
            "example-b-guided",
            HomeView.ResolveEffectiveModelId("example-b-guided", isDebugBuild: true, mockSelectorIndex: 0, selectedMockModelId: "example-a-guided"));
    }

    [Fact]
    public void AppLinks_CentralizesSixValidHttpsDestinations()
    {
        Assert.Equal(6, AppLinks.AllDestinations.Count);
        foreach (var (label, url) in AppLinks.AllDestinations)
        {
            Assert.False(string.IsNullOrWhiteSpace(label));
            Assert.True(Uri.TryCreate(url, UriKind.Absolute, out var uri));
            Assert.Equal(Uri.UriSchemeHttps, uri!.Scheme);
            Assert.Equal(label != "GitHub", AppLinks.IsPlaceholderUrl(url));
        }

        Assert.Equal("https://github.com/niyaazshaikhh/deskmate", AppLinks.GitHubUrl);
        Assert.Contains(("GitHub", AppLinks.GitHubUrl), AppLinks.AllDestinations);
        Assert.False(AppLinks.IsPlaceholderUrl("https://deskmate.app/download"));
        Assert.False(AppLinks.IsPlaceholderUrl(null));
    }

    [Fact]
    public void AppLinks_FormatsCleanProductionTooltipsAndFeedback()
    {
        var liveToolTip = AppLinks.FormatDestinationToolTip("GitHub", AppLinks.GitHubUrl, isDebugBuild: false);
        var liveAccessibleName = AppLinks.FormatDestinationAccessibleName("GitHub", AppLinks.GitHubUrl, isDebugBuild: false);
        var releaseFeedback = AppLinks.FormatLinkClickFeedback(AppLinks.WebsiteUrl, isDebugBuild: false);
        var releaseUpdate = AppLinks.FormatUpdateCheckFeedback("v0.1.0", isDebugBuild: false);
        var debugUpdate = AppLinks.FormatUpdateCheckFeedback("v0.1.0", isDebugBuild: true);

        Assert.Equal("Open GitHub (https://github.com/niyaazshaikhh/deskmate)", liveToolTip);
        Assert.Equal("GitHub, opens https://github.com/niyaazshaikhh/deskmate", liveAccessibleName);
        Assert.DoesNotContain("mock", releaseFeedback, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("mock", releaseUpdate, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("Mock check:", debugUpdate, StringComparison.Ordinal);
    }

    [Fact]
    public void LiveAppServices_StartsWithNoBundledProvidersOrMockAdapters()
    {
        var tempRoot = Directory.CreateTempSubdirectory("DeskMateReleaseCatalog_");
        try
        {
            var settingsPath = Path.Combine(tempRoot.FullName, "settings.json");
            var providersDir = Path.Combine(tempRoot.FullName, "providers");
            var registry = new DeskMate.Application.Providers.ModelProtocolAdapterRegistry();
            var verifier = new EcdsaAdapterPackVerifier();
            var validator = new ProviderManifestValidator(registry, "0.1.0");
            using var packHost = new ExternalModelPackLoader(registry, verifier, validator, providersDir);
            using var downloader = new VerifiedHttpDownloader(new System.Net.Http.HttpClientHandler());
            var guard = new DeskMate.Application.Capture.CaptureScopeGuard();

            using var services = new AppServices(
                preferencesStore: new JsonFileUserPreferencesStore(settingsPath, TimeSpan.Zero),
                globalHotkeyService: NullGlobalHotkeyService.Instance,
                captureScopeGuard: guard,
                windowPickerService: new DeskMate.Application.Capture.MockWindowPickerService(scopeGuard: guard),
                credentialVault: new InMemoryCredentialVault(),
                historyRepository: new InMemoryHistoryRepository(),
                screenCaptureService: new DeskMate.Application.Capture.MockScreenCaptureService(guard),
                audioPlaybackService: new DeskMate.Application.Audio.MockAudioPlaybackService(),
                audioCaptureService: new DeskMate.Application.Audio.MockAudioCaptureService(),
                externalModelPackHost: packHost,
                httpDownloader: downloader,
                registryIndexUrl: new Uri("https://example.com/deskmate/providers/registry.json"),
                updateManifestUrl: new Uri("https://example.com/deskmate/updates/latest.json"));

            Assert.IsType<RemoteModelCatalogService>(services.ModelCatalogService);
            Assert.Empty(services.ModelCatalogService.InstalledProviders);
            Assert.Empty(services.SharedState.InstalledModels);
            Assert.Null(services.SharedState.Settings.SelectedModelId);
            Assert.Empty(services.ProtocolAdapterRegistry.RegisteredAdapterIds);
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
    public void ReleaseTrustConfiguration_PinsProductionEndpointsAndRequiresInstallerThumbprints()
    {
        Assert.Equal("https://deskmate-registry.pages.dev/index.json", ReleaseTrustConfiguration.RegistryIndexUrl);
        Assert.Equal("https://github.com/niyaazshaikhh/deskmate/releases/latest/download/update.json", ReleaseTrustConfiguration.UpdateManifestUrl);
        Assert.Equal("https://github.com/niyaazshaikhh/deskmate/releases/download", ReleaseTrustConfiguration.ReleaseDownloadOriginUrl);
        Assert.Equal(AppLinks.RegistryIndexUrl, ReleaseTrustConfiguration.RegistryIndexUrl);
        Assert.Equal(AppLinks.UpdateManifestUrl, ReleaseTrustConfiguration.UpdateManifestUrl);
        Assert.Empty(ReleaseTrustConfiguration.PinnedInstallerPublisherThumbprints);
        Assert.True(ReleaseTrustConfiguration.IsLiveRegistryConfigured);
        Assert.False(ReleaseTrustConfiguration.IsLiveUpdatesConfigured);
        Assert.False(ReleaseTrustConfiguration.IsLiveTrustConfigured);
    }

    [Fact]
    public void ReleaseTrustConfiguration_PinsDistinctP256KeysAndRejectsUnknownSigner()
    {
        var pins = ReleaseTrustConfiguration.PinnedAdapterSigningPublicKeysPem;
        Assert.Equal(2, pins.Count);
        var distinctKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pem in pins)
        {
            using var key = ECDsa.Create();
            key.ImportFromPem(pem);
            Assert.Equal(256, key.KeySize);
            Assert.Equal(ECCurve.NamedCurves.nistP256.Oid.Value, key.ExportParameters(false).Curve.Oid.Value);
            Assert.True(distinctKeys.Add(key.ExportSubjectPublicKeyInfoPem()));
        }

        var verifier = new EcdsaAdapterPackVerifier(pins);
        using var unknownSigner = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var payloadBytes = "deskmate-unknown-signer-test"u8.ToArray();
        var signature = unknownSigner.SignData(payloadBytes, HashAlgorithmName.SHA256);
        var descriptor = new AdapterPackDescriptor(
            "sample.dll",
            new Sha256Digest(Sha256Digest.ComputeHex(payloadBytes)),
            Signature: Convert.ToBase64String(signature));
        var verifyResult = verifier.Verify(descriptor, payloadBytes);
        Assert.False(verifyResult.Succeeded);
        Assert.Equal(AdapterPackVerificationFailure.SignatureMismatch, verifyResult.Failure);
    }

    [Fact]
    public async Task ReleasePipeline_NewUpdateManifestScript_GeneratesValidRemoteUpdateManifest()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var repoRoot = LocateRepositoryRoot();
        var scriptPath = Path.Combine(repoRoot, "tools", "release", "New-UpdateManifest.ps1");
        Assert.True(File.Exists(scriptPath), $"Missing script: {scriptPath}");

        var tempDir = Directory.CreateTempSubdirectory("DeskMateUpdateManifest_");
        try
        {
            var dummyX64 = Path.Combine(tempDir.FullName, "DeskMate-v0.2.0-win-x64-portable.zip");
            var dummyArm64 = Path.Combine(tempDir.FullName, "DeskMate-v0.2.0-win-arm64-portable.zip");
            var x64Payload = "deskmate-x64-payload"u8.ToArray();
            var arm64Payload = "deskmate-arm64-payload"u8.ToArray();
            await File.WriteAllBytesAsync(dummyX64, x64Payload, TestContext.Current.CancellationToken);
            await File.WriteAllBytesAsync(dummyArm64, arm64Payload, TestContext.Current.CancellationToken);
            var outputJsonPath = Path.Combine(tempDir.FullName, "update.json");

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments =
                    $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{scriptPath}\" " +
                    $"-Version 0.2.0 " +
                    $"-ReleaseNotesUrl \"https://releases.deskmate.dev/releases/v0.2.0\" " +
                    $"-X64InstallerPath \"{dummyX64}\" " +
                    $"-X64DownloadUrl \"https://releases.deskmate.dev/downloads/DeskMate-v0.2.0-win-x64-portable.zip\" " +
                    $"-Arm64InstallerPath \"{dummyArm64}\" " +
                    $"-Arm64DownloadUrl \"https://releases.deskmate.dev/downloads/DeskMate-v0.2.0-win-arm64-portable.zip\" " +
                    $"-OutputPath \"{outputJsonPath}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.Environment.Remove("PSModulePath");

            using var process = Process.Start(startInfo);
            Assert.NotNull(process);
            var stdout = await process!.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            var stderr = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.True(process.ExitCode == 0, $"New-UpdateManifest.ps1 failed ({process.ExitCode}): {stdout}\n{stderr}");

            var manifestBytes = await File.ReadAllBytesAsync(outputJsonPath, TestContext.Current.CancellationToken);
            using var manifest = JsonDocument.Parse(manifestBytes);
            var assets = manifest.RootElement.GetProperty("assets");
            var handler = new ManifestResponseHandler(manifestBytes);
            using var downloader = new VerifiedHttpDownloader(handler);

            foreach (var (arch, payload) in new[] { ("x64", x64Payload), ("arm64", arm64Payload) })
            {
                Assert.Equal(Sha256Digest.ComputeHex(payload), assets.GetProperty(arch).GetProperty("sha256").GetString());
                var service = new RemoteUpdateCheckService(
                    downloader,
                    new Uri("https://releases.deskmate.dev/update.json"),
                    architecture: arch);
                var result = await service.CheckForUpdatesAsync("0.1.0", TestContext.Current.CancellationToken);

                Assert.Equal(AppUpdateStatus.UpdateAvailable, result.Status);
                Assert.False(result.IsPreview);
                Assert.NotNull(result.AvailableUpdate);
                Assert.Equal("0.2.0", result.AvailableUpdate!.Version);
                Assert.Equal($"https://releases.deskmate.dev/downloads/DeskMate-v0.2.0-win-{arch}-portable.zip", result.AvailableUpdate.DownloadUrl);
            }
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
    public void HostSource_ExcludesBundledProvidersAndRetainsReleaseAutomation()
    {
        var repoRoot = LocateRepositoryRoot();
        var solution = File.ReadAllText(Path.Combine(repoRoot, "DeskMate.sln"));
        Assert.DoesNotContain("DeskMate.Providers.", solution, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.EnumerateFiles(
            Path.Combine(repoRoot, "src"), "DeskMate.Providers.*.*proj", SearchOption.AllDirectories));
        Assert.False(Directory.Exists(Path.Combine(repoRoot, "providers")));

        var appProject = File.ReadAllText(Path.Combine(repoRoot, "src", "DeskMate.App", "DeskMate.App.csproj"));
        Assert.DoesNotContain("DeskMate.Providers.", appProject, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("StageDebugProviderPacks", appProject, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(typeof(AppServices).Assembly.GetReferencedAssemblies(), reference =>
            reference.Name?.StartsWith("DeskMate.Providers.", StringComparison.OrdinalIgnoreCase) == true);
        var appOutput = Path.GetDirectoryName(typeof(AppServices).Assembly.Location)!;
        Assert.False(Directory.Exists(Path.Combine(appOutput, "providers")));
        Assert.Empty(Directory.EnumerateFiles(appOutput, "DeskMate.Providers.*.dll", SearchOption.AllDirectories));

        Assert.True(File.Exists(Path.Combine(repoRoot, "tools", "release", "Publish-DeskMate.ps1")));
        Assert.True(File.Exists(Path.Combine(repoRoot, "tools", "release", "New-UpdateManifest.ps1")));
        Assert.True(File.Exists(Path.Combine(repoRoot, "tools", "release", "installer", "DeskMate.iss")));
        Assert.True(File.Exists(Path.Combine(repoRoot, "tools", "release", "installer", "Build-Installer.ps1")));
        Assert.True(File.Exists(Path.Combine(repoRoot, ".github", "workflows", "release.yml")));
    }

    private static string LocateRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "DeskMate.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate DeskMate.sln from test base directory.");
    }

    private sealed class ManifestResponseHandler(byte[] manifestBytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new ByteArrayContent(manifestBytes)
            };
            return Task.FromResult(response);
        }
    }
}
