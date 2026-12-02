using DeskMate.App.Views;
using DeskMate.Application;
using DeskMate.Application.Catalog;
using DeskMate.Application.Session;
using DeskMate.Application.Updates;
using DeskMate.Domain;
using DeskMate.Domain.Updates;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class UpdateAndRegistryServicesTests
{
    [Fact]
    public void ArtifactVerificationRequiresTheExpectedSha256AndApprovedHttpsOrigin()
    {
        const string expected = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
        var digest = new Sha256Digest(expected.ToUpperInvariant());
        Assert.Equal(expected, digest.Hex);
        Assert.Equal(expected, Sha256Digest.ComputeHex("abc"u8));
        Assert.True(digest.Matches("abc"u8));
        Assert.False(digest.Matches("abd"u8));
        Assert.Throws<ArgumentException>(() => new Sha256Digest("abcd"));
        Assert.Throws<ArgumentException>(() => new Sha256Digest(new string('g', 64)));

        var origin = new Uri("https://registry.example.com/");
        var download = new Uri(origin, "/downloads/provider.json");
        Assert.True(VerifiedArtifactMetadata.TryVerify(origin, download, download, digest, "abc"u8, out var verified));
        Assert.Equal(digest, verified.Digest);
        Assert.Equal(download, verified.Source);
        Assert.Equal(CatalogInstallStatus.VerifiedInstalled, CatalogInstallResult.FromVerifiedArtifact(verified).Status);
        Assert.False(VerifiedArtifactMetadata.TryVerify(origin, download, download, digest, "abd"u8, out _));
        Assert.False(VerifiedArtifactMetadata.TryVerify(origin, download, new Uri("https://other.example.com/provider.json"), digest, "abc"u8, out _));
        Assert.False(VerifiedArtifactMetadata.TryVerify(origin, download, new Uri("http://registry.example.com/provider.json"), digest, "abc"u8, out _));
    }

    [Fact]
    public void InstallerVerificationAlsoRequiresAnApprovedAuthenticodeSignature()
    {
        var origin = new Uri("https://releases.example.com/");
        var download = new Uri(origin, "/DeskMate.exe");
        var digest = new Sha256Digest(Sha256Digest.ComputeHex("installer"u8));
        Assert.False(VerifiedWindowsInstaller.TryVerify(origin, download, download, digest, "installer"u8,
            new MockPublisherSignatureVerifier(approved: false), out _));
        Assert.True(VerifiedWindowsInstaller.TryVerify(origin, download, download, digest, "installer"u8,
            new MockPublisherSignatureVerifier(approved: true), out var installer));
        Assert.Equal(digest, installer!.Artifact.Digest);
    }

    private sealed class MockPublisherSignatureVerifier(bool approved) : IWindowsInstallerSignatureVerifier
    {
        public bool HasValidAuthenticodeFromApprovedPublisher(ReadOnlySpan<byte> installer) =>
            approved && installer.SequenceEqual("installer"u8);
    }

    [Fact]
    public async Task RegistryCannotInstallOverAnExistingProviderNamespace()
    {
        var builtIn = MockModelCatalog.Providers[0];
        var collision = builtIn with
        {
            Id = builtIn.Id.ToUpperInvariant(),
            DisplayName = "Conflicting preview",
            InstallState = ProviderInstallState.Installed
        };
        var catalog = new MockModelCatalogService(TimeSpan.Zero, [builtIn], [collision]);
        Assert.Equal(builtIn.DisplayName, Assert.Single(catalog.InstalledProviders).DisplayName);
        var result = await catalog.InstallProviderAsync(collision.Id, TestContext.Current.CancellationToken);
        Assert.False(result.Succeeded);
        Assert.Equal(CatalogInstallStatus.IdentityConflict, result.Status);
        Assert.Equal(builtIn.DisplayName, Assert.Single(catalog.InstalledProviders).DisplayName);
    }

    [Fact]
    public async Task AboutUpdateCheck_ContainsUnexpectedErrorsAndPreservesCancellation()
    {
        const string version = "v0.1.0";
        var ct = TestContext.Current.CancellationToken;
        var result = await AboutView.CheckForUpdatesSafelyAsync(
            new ThrowingUpdateCheckService(new HttpRequestException("Internal transport details")), version, ct);

        Assert.Equal(AppUpdateStatus.OfflineOrError, result.Status);
        Assert.Equal(version, result.CurrentVersion);
        Assert.Null(result.ErrorMessage);
        Assert.Null(result.AvailableUpdate);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AboutView.CheckForUpdatesSafelyAsync(
            new ThrowingUpdateCheckService(new OperationCanceledException()), version, ct));
    }

    private sealed class ThrowingUpdateCheckService(Exception error) : IUpdateCheckService
    {
        public Task<AppUpdateCheckResult> CheckForUpdatesAsync(string currentVersion, CancellationToken cancellationToken) =>
            Task.FromException<AppUpdateCheckResult>(error);
    }

    [Fact]
    public async Task MockUpdateCheckService_IdentifiesAllSimulatedOutcomesAsPreview()
    {
        var ct = TestContext.Current.CancellationToken;
        var service = new MockUpdateCheckService(TimeSpan.Zero);

        var upToDate = await service.CheckForUpdatesAsync("v0.1.0", ct);
        Assert.Equal(AppUpdateStatus.UpToDate, upToDate.Status);
        Assert.True(upToDate.IsPreview);
        Assert.Equal("v0.1.0", upToDate.CurrentVersion);
        Assert.Null(upToDate.AvailableUpdate);

        service.MockOutcome = AppUpdateStatus.UpdateAvailable;
        var available = await service.CheckForUpdatesAsync("v0.1.0", ct);
        Assert.Equal(AppUpdateStatus.UpdateAvailable, available.Status);
        Assert.True(available.IsPreview);
        Assert.NotNull(available.AvailableUpdate);
        Assert.False(string.IsNullOrWhiteSpace(available.AvailableUpdate!.Version));
        Assert.False(string.IsNullOrWhiteSpace(available.AvailableUpdate.Sha256.Hex));
        Assert.StartsWith("https://", available.AvailableUpdate.ReleaseNotesUrl, StringComparison.OrdinalIgnoreCase);

        service.MockOutcome = AppUpdateStatus.OfflineOrError;
        var offline = await service.CheckForUpdatesAsync("v0.1.0", ct);
        Assert.Equal(AppUpdateStatus.OfflineOrError, offline.Status);
        Assert.True(offline.IsPreview);
        Assert.Equal("Preview build · Simulated update check failure.", offline.ErrorMessage);
    }

    [Fact]
    public async Task MockUpdateCheckService_RespectsCancellationToken()
    {
        var service = new MockUpdateCheckService(TimeSpan.FromMilliseconds(250));
        using var immediateCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        immediateCts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.CheckForUpdatesAsync("v0.1.0", immediateCts.Token));

        using var delayedCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        delayedCts.CancelAfter(TimeSpan.FromMilliseconds(25));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.CheckForUpdatesAsync("v0.1.0", delayedCts.Token));
    }

    [Fact]
    public void MockModelCatalogService_StartsWithBuiltInsInstalledAndRegistryProvidersAvailable()
    {
        var catalog = new MockModelCatalogService(TimeSpan.Zero);

        Assert.Equal(["example-provider-a", "example-provider-b"], catalog.InstalledProviders.Select(p => p.Id));
        Assert.All(catalog.InstalledProviders, provider =>
        {
            Assert.Equal(ProviderOrigin.BuiltIn, provider.Origin);
            Assert.Equal(ProviderInstallState.BuiltIn, provider.InstallState);
            Assert.True(provider.IsInstalled);
        });

        Assert.Contains(catalog.RemoteCatalogProviders, p => p.Id == "example-provider-c");
        Assert.Contains(catalog.RemoteCatalogProviders, p => p.Id == "example-provider-d");
        Assert.Contains(catalog.RemoteCatalogProviders, p => p.Id == "example-provider-e");
        Assert.All(catalog.RemoteCatalogProviders, provider =>
        {
            Assert.Equal(ProviderOrigin.Registry, provider.Origin);
            Assert.Equal(ProviderInstallState.Available, provider.InstallState);
            Assert.False(provider.IsInstalled);
        });

        Assert.NotNull(catalog.FindInstalledModel("example-a-guided"));
        Assert.Null(catalog.FindInstalledModel("example-c-vision"));
    }

    [Fact]
    public async Task MockModelCatalogService_InstallUpdateRemoveAndOfflineRefresh_WorkCleanly()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new MockModelCatalogService(TimeSpan.Zero);
        var eventCount = 0;
        catalog.CatalogChanged += (_, _) => eventCount++;

        Assert.True((await catalog.InstallProviderAsync("example-provider-c", ct)).Succeeded);
        Assert.NotNull(catalog.FindInstalledModel("example-c-vision"));
        var installedC = Assert.Single(catalog.RemoteCatalogProviders, p => p.Id == "example-provider-c");
        Assert.Equal(ProviderInstallState.Installed, installedC.InstallState);

        Assert.True(catalog.SimulateUpdateAvailable("example-provider-c", "2.0.0"));
        var pendingUpdateC = Assert.Single(catalog.RemoteCatalogProviders, p => p.Id == "example-provider-c");
        Assert.Equal(ProviderInstallState.UpdateAvailable, pendingUpdateC.InstallState);
        Assert.Equal("2.0.0", pendingUpdateC.AvailableVersion);

        Assert.True((await catalog.UpdateProviderAsync("example-provider-c", ct)).Succeeded);
        var updatedC = Assert.Single(catalog.RemoteCatalogProviders, p => p.Id == "example-provider-c");
        Assert.Equal(ProviderInstallState.Installed, updatedC.InstallState);
        Assert.Equal("2.0.0", updatedC.ManifestVersion);
        Assert.Null(updatedC.AvailableVersion);

        Assert.True(await catalog.RemoveProviderAsync("example-provider-c", ct));
        Assert.Null(catalog.FindInstalledModel("example-c-vision"));
        Assert.False(await catalog.RemoveProviderAsync("example-provider-a", ct));

        catalog.SetOfflineCacheMode(true);
        Assert.True(catalog.IsOfflineCache);
        await catalog.RefreshCatalogAsync(ct);
        Assert.True(catalog.IsOfflineCache);

        catalog.SetOfflineCacheMode(false);
        await catalog.RefreshCatalogAsync(ct);
        Assert.False(catalog.IsOfflineCache);
        Assert.True(eventCount >= 7);
    }

    [Fact]
    public async Task MockModelCatalogService_CancelingDownloadOrUpdate_RevertsProviderState()
    {
        var catalog = new MockModelCatalogService(TimeSpan.FromMilliseconds(300));

        using (var installCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
        {
            installCts.CancelAfter(TimeSpan.FromMilliseconds(25));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                catalog.InstallProviderAsync("example-provider-c", installCts.Token));
        }

        var cAfterCancel = Assert.Single(catalog.RemoteCatalogProviders, p => p.Id == "example-provider-c");
        Assert.Equal(ProviderInstallState.Available, cAfterCancel.InstallState);
        Assert.Null(catalog.FindInstalledModel("example-c-vision"));
    }

    [Fact]
    public async Task MockModelCatalogService_UpdatingActiveProvider_KeepsProviderInstalledWhileDownloading()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new MockModelCatalogService(TimeSpan.FromMilliseconds(150));
        await catalog.InstallProviderAsync("example-provider-c", ct);
        using var store = new MockUiStateStore(catalog);
        store.SelectModelFromModelPage("example-c-vision", ExtendedThinkingLevel.High);

        catalog.SimulateUpdateAvailable("example-provider-c", "2.1.0");
        var settingsChangedDuringUpdate = false;
        store.SettingsChanged += _ => settingsChangedDuringUpdate = true;

        var updateTask = catalog.UpdateProviderAsync("example-provider-c", ct);
        Assert.NotNull(catalog.FindInstalledModel("example-c-vision"));
        Assert.True((await updateTask).Succeeded);
        Assert.False(settingsChangedDuringUpdate);
        Assert.Equal("example-provider-c/example-c-vision", store.Settings.SelectedModelId);
        Assert.Equal(ExtendedThinkingLevel.High, store.Settings.ExtendedThinkingLevel);
    }

    [Fact]
    public async Task MockUiStateStore_InstalledRegistryModelCanBeSelectedPersistedAndSafelyFallenBackOnRemoval()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Path.Combine(Path.GetTempPath(), $"deskmate-registry-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            var catalog = new MockModelCatalogService(TimeSpan.Zero);
            await catalog.InstallProviderAsync("example-provider-c", ct);

            using var prefStore = new JsonFileUserPreferencesStore(settingsPath, TimeSpan.Zero, catalog.FindInstalledModel);
            using var store = new MockUiStateStore(prefStore, catalog);
            store.SelectModelFromModelPage("example-c-vision", ExtendedThinkingLevel.Medium);

            using var reloadPrefStore = new JsonFileUserPreferencesStore(settingsPath, TimeSpan.Zero, catalog.FindInstalledModel);
            var reloaded = reloadPrefStore.Load();
            Assert.NotNull(reloaded);
            Assert.Equal("example-provider-c/example-c-vision", reloaded!.Settings.SelectedModelId);
            Assert.Equal(ExtendedThinkingLevel.Medium, reloaded.Settings.ExtendedThinkingLevel);

            AppSettings? fallbackSettings = null;
            var catalogChangedRaised = false;
            store.SettingsChanged += settings => fallbackSettings = settings;
            store.CatalogChanged += (_, _) => catalogChangedRaised = true;

            Assert.True(await catalog.RemoveProviderAsync("example-provider-c", ct));

            Assert.True(catalogChangedRaised);
            Assert.NotNull(fallbackSettings);
            Assert.Equal("example-provider-a/example-a-guided", fallbackSettings!.SelectedModelId);
            Assert.Equal(ExtendedThinkingLevel.Low, fallbackSettings.ExtendedThinkingLevel);
            Assert.Equal("example-provider-a/example-a-guided", store.Settings.SelectedModelId);

            var afterRemovalReload = reloadPrefStore.Load();
            Assert.NotNull(afterRemovalReload);
            Assert.Equal("example-provider-a/example-a-guided", afterRemovalReload!.Settings.SelectedModelId);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task MockUiStateStore_RemovingNonDefaultProvider_PreservesCurrentSelection()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new MockModelCatalogService(TimeSpan.Zero);
        await catalog.InstallProviderAsync("example-provider-c", ct);

        using var store = new MockUiStateStore(catalog);
        store.SelectModelFromModelPage("example-a-guided", ExtendedThinkingLevel.High);

        var settingsChangedCount = 0;
        store.SettingsChanged += _ => settingsChangedCount++;

        Assert.True(await catalog.RemoveProviderAsync("example-provider-c", ct));
        Assert.Equal(0, settingsChangedCount);
        Assert.Equal("example-provider-a/example-a-guided", store.Settings.SelectedModelId);
        Assert.Equal(ExtendedThinkingLevel.High, store.Settings.ExtendedThinkingLevel);
    }

    [Fact]
    public async Task MockUiStateStore_RemovingFinalRemainingProvider_ResetsSelectedModelToNull()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new MockModelCatalogService(
            TimeSpan.Zero,
            builtInProviders: Array.Empty<ProviderCatalogEntry>(),
            registryProviders: MockModelCatalog.RegistryProviders);
        await catalog.InstallProviderAsync("example-provider-d", ct);

        using var store = new MockUiStateStore(catalog);
        store.SelectModelFromModelPage("example-d-local");
        Assert.Equal("example-provider-d/example-d-local", store.Settings.SelectedModelId);

        Assert.True(await catalog.RemoveProviderAsync("example-provider-d", ct));
        Assert.Null(store.Settings.SelectedModelId);
        Assert.Null(store.Settings.ExtendedThinkingLevel);
    }

    [Fact]
    public async Task MockSessionCoordinator_BoundToStore_SupportsNewlyInstalledRegistryProvider()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new MockModelCatalogService(TimeSpan.Zero);
        await catalog.InstallProviderAsync("example-provider-c", ct);
        using var store = new MockUiStateStore(catalog);
        Assert.True(store.SaveProviderCredential("example-provider-c", "sample-key", out _));

        var coordinator = new MockSessionCoordinator(store);
        var now = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        var outcome = coordinator.BeginPreflight(
            "example-c-vision",
            mockCredentialAvailable: store.HasConfiguredCredential("example-provider-c"),
            CaptureSource.Window,
            microphoneEnabled: false,
            now);

        Assert.Equal(SessionPreflightOutcome.SourceSelectionRequired, outcome);
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, microphoneEnabled: false));
        Assert.Equal("example-provider-c", coordinator.CurrentDisclosure?.ProviderId);
        Assert.Equal("https://example.com/providers/example-c/terms", coordinator.CurrentDisclosure?.TermsUrl);
    }
}
