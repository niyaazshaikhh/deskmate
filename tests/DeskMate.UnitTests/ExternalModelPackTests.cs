using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using DeskMate.App;
using DeskMate.Application;
using DeskMate.Application.Capture;
using DeskMate.Application.Catalog;
using DeskMate.Application.Credentials;
using DeskMate.Application.History;
using DeskMate.Application.Hotkeys;
using DeskMate.Application.Providers;
using DeskMate.Application.Session;
using DeskMate.Domain;
using DeskMate.Domain.Updates;
using DeskMate.Providers.GeminiLive;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class ExternalModelPackTests
{
    private static string GeminiFixturePath => Path.Combine(AppContext.BaseDirectory, "Fixtures", "google-gemini.json");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Validator_AcceptsValidAdapterPack_BeforeAdapterIsRegistered()
    {
        var registry = new ModelProtocolAdapterRegistry();
        var validator = new ProviderManifestValidator(registry, "0.1.0");
        var dummyDll = "MZ-test-adapter"u8.ToArray();
        var sha256 = Sha256Digest.ComputeHex(dummyDll);
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signature = Convert.ToBase64String(ecdsa.SignData(dummyDll, HashAlgorithmName.SHA256));

        var manifestJson = BuildGeminiPackManifestJson(sha256, signature, "1.0.0");
        var result = validator.ParseAndValidate(manifestJson);

        Assert.True(result.IsValid, string.Join(Environment.NewLine, result.Errors));
        var manifest = Assert.IsType<ProviderManifest>(result.Manifest);
        var pack = Assert.IsType<AdapterPackDescriptor>(manifest.AdapterPack);
        Assert.Equal("DeskMate.Providers.GeminiLive.dll", pack.AssemblyFile);
        Assert.Equal(sha256, pack.Sha256.Hex);
        Assert.Equal(signature, pack.Signature);
        Assert.Equal("1.0.0", pack.MinContractVersion);
    }

    [Theory]
    [InlineData("../evil.dll")]
    [InlineData(@"..\evil.dll")]
    [InlineData("sub/a.dll")]
    [InlineData(@"sub\a.dll")]
    [InlineData(@"C:\evil.dll")]
    [InlineData("evil.exe")]
    [InlineData(".dll")]
    [InlineData("con.dll")]
    public void Validator_RejectsUnsafeAdapterPackAssemblyFileNames(string assemblyFile)
    {
        var validator = new ProviderManifestValidator(new ModelProtocolAdapterRegistry(), "0.1.0");
        var sha256 = Sha256Digest.ComputeHex("payload"u8);
        var json = JsonNode.Parse(BuildGeminiPackManifestJson(sha256, signature: null))!;
        json["adapterPack"]!["assemblyFile"] = assemblyFile;

        var result = validator.ParseAndValidate(json.ToJsonString());
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e =>
            e.Code == ProviderManifestValidationErrorCode.InvalidAdapterPack &&
            e.FieldPath == "$.adapterPack.assemblyFile");
    }

    [Fact]
    public void Validator_RejectsInvalidAdapterPackSha256SignatureAndMinContractVersion()
    {
        var validator = new ProviderManifestValidator(new ModelProtocolAdapterRegistry(), "0.1.0");
        var validSha = Sha256Digest.ComputeHex("payload"u8);

        var badShaJson = JsonNode.Parse(BuildGeminiPackManifestJson(validSha, signature: null))!;
        badShaJson["adapterPack"]!["sha256"] = "not-a-valid-sha";
        Assert.Contains(validator.ParseAndValidate(badShaJson.ToJsonString()).Errors, e =>
            e.Code == ProviderManifestValidationErrorCode.InvalidAdapterPack &&
            e.FieldPath == "$.adapterPack.sha256");

        var badSigJson = JsonNode.Parse(BuildGeminiPackManifestJson(validSha, signature: null))!;
        badSigJson["adapterPack"]!["signature"] = "not!base64!";
        Assert.Contains(validator.ParseAndValidate(badSigJson.ToJsonString()).Errors, e =>
            e.Code == ProviderManifestValidationErrorCode.InvalidAdapterPack &&
            e.FieldPath == "$.adapterPack.signature");

        var badContractJson = JsonNode.Parse(BuildGeminiPackManifestJson(validSha, signature: null, minContractVersion: "1.0.0-beta"))!;
        Assert.Contains(validator.ParseAndValidate(badContractJson.ToJsonString()).Errors, e =>
            e.Code == ProviderManifestValidationErrorCode.InvalidAdapterPack &&
            e.FieldPath == "$.adapterPack.minContractVersion");
    }

    [Fact]
    public void EcdsaVerifier_EnforcesSha256AndP256Signatures()
    {
        var payload = "deskmate-tier2-adapter-bytes"u8.ToArray();
        var digest = new Sha256Digest(Sha256Digest.ComputeHex(payload));

        using var trustedKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var untrustedKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicPem = trustedKey.ExportSubjectPublicKeyInfoPem();

        var validSig = Convert.ToBase64String(trustedKey.SignData(payload, HashAlgorithmName.SHA256));
        var validDerSig = Convert.ToBase64String(trustedKey.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
        var wrongKeySig = Convert.ToBase64String(untrustedKey.SignData(payload, HashAlgorithmName.SHA256));

        var verifier = new EcdsaAdapterPackVerifier([publicPem], allowUnsignedLocalDevPacks: false);

        // Valid IEEE P1363 & DER signatures pass.
        var okResult = verifier.Verify(new AdapterPackDescriptor("adapter.dll", digest, validSig), payload);
        Assert.True(okResult.Succeeded);
        Assert.True(okResult.IsVerifiedSigned);

        var okDerResult = verifier.Verify(new AdapterPackDescriptor("adapter.dll", digest, validDerSig), payload);
        Assert.True(okDerResult.Succeeded);
        Assert.True(okDerResult.IsVerifiedSigned);

        // 1-byte tampered payload fails SHA-256.
        var tamperedPayload = payload.ToArray();
        tamperedPayload[0] ^= 0x01;
        var tamperResult = verifier.Verify(new AdapterPackDescriptor("adapter.dll", digest, validSig), tamperedPayload);
        Assert.False(tamperResult.Succeeded);
        Assert.Equal(AdapterPackVerificationFailure.Sha256Mismatch, tamperResult.Failure);

        // Valid SHA-256 with wrong/tampered signature fails ECDSA verification.
        var wrongKeyResult = verifier.Verify(new AdapterPackDescriptor("adapter.dll", digest, wrongKeySig), payload);
        Assert.False(wrongKeyResult.Succeeded);
        Assert.Equal(AdapterPackVerificationFailure.SignatureMismatch, wrongKeyResult.Failure);

        var sigBytes = Convert.FromBase64String(validSig);
        sigBytes[^1] ^= 0xFF;
        var tamperedSigResult = verifier.Verify(
            new AdapterPackDescriptor("adapter.dll", digest, Convert.ToBase64String(sigBytes)),
            payload);
        Assert.False(tamperedSigResult.Succeeded);
        Assert.Equal(AdapterPackVerificationFailure.SignatureMismatch, tamperedSigResult.Failure);

        // Missing signature fails when allowUnsignedLocalDevPacks == false.
        var missingSigResult = verifier.Verify(new AdapterPackDescriptor("adapter.dll", digest, null), payload);
        Assert.False(missingSigResult.Succeeded);
        Assert.Equal(AdapterPackVerificationFailure.MissingSignature, missingSigResult.Failure);

        // Empty trusted key list fails even for signed descriptors.
        var noKeysVerifier = new EcdsaAdapterPackVerifier(allowUnsignedLocalDevPacks: false);
        var noKeysResult = noKeysVerifier.Verify(new AdapterPackDescriptor("adapter.dll", digest, validSig), payload);
        Assert.False(noKeysResult.Succeeded);
        Assert.Equal(AdapterPackVerificationFailure.NoTrustedKeys, noKeysResult.Failure);
    }

    [Fact]
    public void EcdsaVerifier_RejectsWeakCurveAndEnforcesBuildUnsignedPolicy()
    {
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.Throws<ArgumentException>(() => new EcdsaAdapterPackVerifier([p384.ExportSubjectPublicKeyInfoPem()]));

        var payload = "local-dev-bytes"u8.ToArray();
        var digest = new Sha256Digest(Sha256Digest.ComputeHex(payload));
        var devVerifier = new EcdsaAdapterPackVerifier(allowUnsignedLocalDevPacks: true);

#if DEBUG
        Assert.True(devVerifier.AllowUnsignedLocalDevPacks);
        var localDevResult = devVerifier.Verify(new AdapterPackDescriptor("adapter.dll", digest, null), payload, isLocalDevPack: true);
        Assert.True(localDevResult.Succeeded);
        Assert.False(localDevResult.IsVerifiedSigned);

        // Non-local packs still require a signature even in Debug.
        var nonLocalResult = devVerifier.Verify(new AdapterPackDescriptor("adapter.dll", digest, null), payload, isLocalDevPack: false);
        Assert.False(nonLocalResult.Succeeded);
#else
        Assert.False(devVerifier.AllowUnsignedLocalDevPacks);
        var releaseResult = devVerifier.Verify(new AdapterPackDescriptor("adapter.dll", digest, null), payload, isLocalDevPack: true);
        Assert.False(releaseResult.Succeeded);
        Assert.Equal(AdapterPackVerificationFailure.MissingSignature, releaseResult.Failure);
#endif
    }

    [Fact]
    public async Task ExternalModelPackLoader_LoadsVerifiesUnifiesTypesAndUnloadsWithoutFileLocks()
    {
        var tempRoot = Directory.CreateTempSubdirectory("DeskMatePackTest_");
        try
        {
            var packDir = Path.Combine(tempRoot.FullName, "google-gemini");
            Directory.CreateDirectory(packDir);

            var sourceDllPath = typeof(GeminiLiveBidiAdapter).Assembly.Location;
            var targetDllPath = Path.Combine(packDir, "DeskMate.Providers.GeminiLive.dll");
            File.Copy(sourceDllPath, targetDllPath);
            var dllBytes = await File.ReadAllBytesAsync(targetDllPath, Token);
            var sha256 = Sha256Digest.ComputeHex(dllBytes);

            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var publicPem = ecdsa.ExportSubjectPublicKeyInfoPem();
            var signature = Convert.ToBase64String(ecdsa.SignData(dllBytes, HashAlgorithmName.SHA256));

            await File.WriteAllTextAsync(
                Path.Combine(packDir, "manifest.json"),
                BuildGeminiPackManifestJson(sha256, signature, "1.0.0"),
                Token);

            // 1. Load, verify type unification, select model, and remove inside a non-inlined frame
            // so no async state-machine fields retain references to the collectible ALC.
            var alcWeakRef = await LoadUseAndRemovePackAsync(tempRoot.FullName, packDir, publicPem);

            // Confirm collectible ALC actually unloads cleanly.
            for (var attempt = 0; attempt < 10 && alcWeakRef.IsAlive; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.False(alcWeakRef.IsAlive);
        }
        finally
        {
            if (Directory.Exists(tempRoot.FullName))
            {
                Directory.Delete(tempRoot.FullName, recursive: true);
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> LoadUseAndRemovePackAsync(string tempRoot, string packDir, string publicPem)
    {
        var registry = new ModelProtocolAdapterRegistry();
        registry.Register(new MockProtocolAdapter());
        var verifier = new EcdsaAdapterPackVerifier([publicPem], allowUnsignedLocalDevPacks: false);
        using var loader = new ExternalModelPackLoader(
            registry,
            verifier,
            new ProviderManifestValidator(registry, "0.1.0"),
            userProvidersDirectory: tempRoot);

        var catalog = new MockModelCatalogService(TimeSpan.Zero, externalPackHost: loader);
        using var state = new MockUiStateStore(
            NullUserPreferencesStore.Instance,
            catalog,
            new InMemoryCredentialVault(),
            new InMemoryHistoryRepository());

        // Adapter registered and type-unified cleanly across AssemblyLoadContext boundary.
        Assert.True(registry.TryResolve("gemini-live-bidi", out var adapter));
        Assert.NotNull(adapter);
        Assert.True(adapter!.IsLive);
        Assert.True(loader.TryGetPack("google-gemini", out var packInfo));
        Assert.NotNull(packInfo);
        Assert.True(packInfo!.IsVerifiedSigned);
        Assert.True(packInfo.HasAdapterAssembly);
        Assert.True(packInfo.IsUserInstalled);

        var geminiProvider = Assert.Single(catalog.InstalledProviders, p => p.Id == "google-gemini");
        Assert.Equal(ProviderOrigin.External, geminiProvider.Origin);
        var geminiModel = Assert.Single(geminiProvider.Models, m => m.Id == "gemini-3.8-live-extended-thinking");
        Assert.True(adapter.CanHandle(geminiProvider, geminiModel with { ProviderId = geminiProvider.Id }));
        await using (var client = adapter.CreateSessionClient())
        {
            Assert.NotNull(client);
        }

        // Select Gemini model in shared state, then remove provider and confirm fallback + zero disk lock.
        state.SelectModelFromModelPage("google-gemini/gemini-3.8-live-extended-thinking", ExtendedThinkingLevel.Medium);
        Assert.Equal("google-gemini/gemini-3.8-live-extended-thinking", state.Settings.SelectedModelId);

        var alcWeakRef = GetAdapterLoadContextWeakReference(adapter);
        Assert.NotNull(alcWeakRef.Target);
        Assert.NotSame(AssemblyLoadContext.Default, alcWeakRef.Target);

        Assert.True(await catalog.RemoveProviderAsync("google-gemini", Token));
        Assert.False(registry.TryResolve("gemini-live-bidi", out _));
        Assert.Empty(loader.LoadedPacks);
        Assert.False(Directory.Exists(packDir));
        Assert.Equal("example-provider-a/example-a-guided", state.Settings.SelectedModelId);

        return alcWeakRef;
    }

    [Fact]
    public async Task ExternalModelPackLoader_RejectsTamperedAssemblyAndGuardsActiveSessionRemoval()
    {
        var tempRoot = Directory.CreateTempSubdirectory("DeskMatePackGuard_");
        try
        {
            var packDir = Path.Combine(tempRoot.FullName, "google-gemini");
            Directory.CreateDirectory(packDir);

            var targetDllPath = Path.Combine(packDir, "DeskMate.Providers.GeminiLive.dll");
            File.Copy(typeof(GeminiLiveBidiAdapter).Assembly.Location, targetDllPath);
            var dllBytes = await File.ReadAllBytesAsync(targetDllPath, Token);
            var sha256 = Sha256Digest.ComputeHex(dllBytes);

            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var publicPem = ecdsa.ExportSubjectPublicKeyInfoPem();
            var signature = Convert.ToBase64String(ecdsa.SignData(dllBytes, HashAlgorithmName.SHA256));

            // 1. Tampered DLL byte on disk must fail before loading.
            var tamperedBytes = dllBytes.ToArray();
            tamperedBytes[^1] ^= 0xFF;
            await File.WriteAllBytesAsync(targetDllPath, tamperedBytes, Token);
            await File.WriteAllTextAsync(
                Path.Combine(packDir, "manifest.json"),
                BuildGeminiPackManifestJson(sha256, signature),
                Token);

            var registry = new ModelProtocolAdapterRegistry();
            var verifier = new EcdsaAdapterPackVerifier([publicPem], allowUnsignedLocalDevPacks: false);
            MockSessionCoordinator? coordinator = null;
            using var loader = new ExternalModelPackLoader(
                registry,
                verifier,
                new ProviderManifestValidator(registry, "0.1.0"),
                userProvidersDirectory: tempRoot.FullName,
                isProviderInUse: id => coordinator?.IsProviderInActiveSession(id) == true);

            Assert.Empty(loader.DiscoverAndLoadAll());
            Assert.False(registry.TryResolve("gemini-live-bidi", out _));

            // 2. Restore valid DLL, load, start session, and verify removal/unload is rejected while active.
            await File.WriteAllBytesAsync(targetDllPath, dllBytes, Token);
            var catalog = new MockModelCatalogService(
                TimeSpan.Zero,
                externalPackHost: loader,
                isProviderInUse: id => coordinator?.IsProviderInActiveSession(id) == true);
            using var state = new MockUiStateStore(
                NullUserPreferencesStore.Instance,
                catalog,
                new InMemoryCredentialVault(),
                new InMemoryHistoryRepository());
            coordinator = new MockSessionCoordinator(state);
            state.SaveProviderCredential("google-gemini", "test-key-value", out _);

            Assert.Single(loader.LoadedPacks);
            var outcome = coordinator.BeginPreflight(
                "google-gemini/gemini-3.8-live-extended-thinking",
                mockCredentialAvailable: true,
                CaptureSource.FullScreen,
                microphoneEnabled: false,
                DateTimeOffset.UtcNow);
            Assert.Equal(SessionPreflightOutcome.SourceSelectionRequired, outcome);
            Assert.True(coordinator.ChooseSource(CaptureSource.FullScreen, microphoneEnabled: false));
            coordinator.ConfirmDisclosure();

            // Active/connecting session prevents unload and removal.
            Assert.False(loader.UnloadPack("google-gemini"));
            Assert.False(await catalog.RemoveProviderAsync("google-gemini", Token));
            Assert.True(registry.TryResolve("gemini-live-bidi", out _));
            Assert.True(Directory.Exists(packDir));

            // Stop session -> removal now succeeds cleanly.
            coordinator.CancelConnecting();
            Assert.True(await catalog.RemoveProviderAsync("google-gemini", Token));
            Assert.False(registry.TryResolve("gemini-live-bidi", out _));
            Assert.False(Directory.Exists(packDir));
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
    public void DeskMateApp_HasZeroCompileTimeReferenceToGeminiLive()
    {
        var referencedAssemblies = typeof(AppServices).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(referencedAssemblies, name =>
            string.Equals(name.Name, "DeskMate.Providers.GeminiLive", StringComparison.OrdinalIgnoreCase));

#if !DEBUG
        var guard = new CaptureScopeGuard();
        using var services = new AppServices(
            preferencesStore: NullUserPreferencesStore.Instance,
            globalHotkeyService: NullGlobalHotkeyService.Instance,
            captureScopeGuard: guard,
            windowPickerService: new MockWindowPickerService(scopeGuard: guard),
            credentialVault: new InMemoryCredentialVault(),
            historyRepository: new InMemoryHistoryRepository(),
            screenCaptureService: new MockScreenCaptureService(guard));
        Assert.DoesNotContain(services.ModelCatalogService.InstalledProviders, p => p.Id == "google-gemini");
        Assert.False(services.ProtocolAdapterRegistry.TryResolve(GeminiLiveBidiAdapter.ProtocolId, out _));
        Assert.False(Directory.Exists(Path.Combine(AppContext.BaseDirectory, "providers")));
#endif
    }

    [Fact]
    public async Task ExternalModelPackLoader_SupportsTier1JsonPacksAndAppServicesDisposal()
    {
        var tempRoot = Directory.CreateTempSubdirectory("DeskMateTier1Pack_");
        try
        {
            var packDir = Path.Combine(tempRoot.FullName, "acme-tier1");
            Directory.CreateDirectory(packDir);
            await File.WriteAllTextAsync(Path.Combine(packDir, "manifest.json"), """
                {
                  "schemaVersion": 1,
                  "id": "acme-tier1",
                  "displayName": "Acme Tier 1",
                  "manifestVersion": "1.0.0",
                  "minAppVersion": "0.1.0",
                  "protocolAdapter": "mock-guided",
                  "endpoint": "https://api.acme-tier1.example.test/v1",
                  "auth": { "credentialKey": "acme-tier1", "mode": "BearerHeader" },
                  "termsUrl": "https://acme-tier1.example.test/terms",
                  "summary": "Tier 1 declarative JSON pack.",
                  "models": [
                    {
                      "id": "acme-model",
                      "displayName": "Acme Guided",
                      "description": "Guided model",
                      "capabilities": ["Text", "Vision"]
                    }
                  ]
                }
                """, Token);

            var registry = new ModelProtocolAdapterRegistry();
            registry.Register(new MockProtocolAdapter());
            var verifier = new EcdsaAdapterPackVerifier(allowUnsignedLocalDevPacks: false);
            var loader = new ExternalModelPackLoader(
                registry,
                verifier,
                new ProviderManifestValidator(registry, "0.1.0"),
                userProvidersDirectory: tempRoot.FullName);

            var guard = new CaptureScopeGuard();
            using (var services = new AppServices(
                preferencesStore: NullUserPreferencesStore.Instance,
                globalHotkeyService: NullGlobalHotkeyService.Instance,
                captureScopeGuard: guard,
                windowPickerService: new MockWindowPickerService(scopeGuard: guard),
                protocolAdapterRegistry: registry,
                credentialVault: new InMemoryCredentialVault(),
                historyRepository: new InMemoryHistoryRepository(),
                screenCaptureService: new MockScreenCaptureService(guard),
                externalModelPackHost: loader))
            {
                var installed = Assert.Single(services.ModelCatalogService.InstalledProviders, p => p.Id == "acme-tier1");
                Assert.Equal(ProviderOrigin.External, installed.Origin);
                Assert.True(loader.TryGetPack("acme-tier1", out var info));
                Assert.False(info!.HasAdapterAssembly);
                Assert.False(info.IsVerifiedSigned);

                services.SharedState.SelectModelFromModelPage("acme-tier1/acme-model");
                Assert.Equal("acme-tier1/acme-model", services.SharedState.Settings.SelectedModelId);

                Assert.True(await services.ModelCatalogService.RemoveProviderAsync("acme-tier1", Token));
                Assert.False(Directory.Exists(packDir));
                Assert.Equal("example-provider-a/example-a-guided", services.SharedState.Settings.SelectedModelId);
            }

            Assert.Empty(loader.LoadedPacks);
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
    public void DeskMateContracts_AndGeminiLive_IsolateExternalContractClosure()
    {
        var contractsAssembly = typeof(IModelProtocolAdapter).Assembly;
        Assert.Equal("DeskMate.Contracts", contractsAssembly.GetName().Name);
        Assert.Equal(contractsAssembly, typeof(ProviderManifest).Assembly);
        Assert.Equal(contractsAssembly, typeof(Sha256Digest).Assembly);
        Assert.DoesNotContain(
            contractsAssembly.GetReferencedAssemblies(),
            asm => asm.Name is not null && asm.Name.StartsWith("DeskMate.", StringComparison.OrdinalIgnoreCase));

        var geminiRefs = typeof(GeminiLiveBidiAdapter).Assembly.GetReferencedAssemblies()
            .Select(asm => asm.Name)
            .ToArray();
        Assert.Contains("DeskMate.Contracts", geminiRefs, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("DeskMate.Domain", geminiRefs, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("DeskMate.Application", geminiRefs, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("DeskMate.App", geminiRefs, StringComparer.OrdinalIgnoreCase);

        var repoRoot = FindRepositoryRoot();
        var csprojPath = Path.Combine(repoRoot, "src", "DeskMate.Providers.GeminiLive", "DeskMate.Providers.GeminiLive.csproj");
        var doc = XDocument.Load(csprojPath);
        var projectRefs = doc.Descendants("ProjectReference")
            .Select(el => el.Attribute("Include")?.Value ?? string.Empty)
            .ToArray();
        var singleRef = Assert.Single(projectRefs);
        Assert.Contains("DeskMate.Contracts.csproj", singleRef, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(doc.Descendants("PackageReference"));
    }

    [Fact]
    public void RegistryTemplateExampleTier1Manifest_PassesProviderManifestValidator()
    {
        var repoRoot = FindRepositoryRoot();
        var templateManifestPath = Path.Combine(
            repoRoot,
            "tools",
            "deskmate-registry-template",
            "manifests",
            "example-tier1",
            "manifest.json");
        Assert.True(File.Exists(templateManifestPath), "Template example-tier1 manifest.json must exist.");

        var registry = new ModelProtocolAdapterRegistry();
        registry.Register(new MockProtocolAdapter());
        var validator = new ProviderManifestValidator(registry, "0.1.0");

        var json = File.ReadAllText(templateManifestPath);
        var result = validator.ParseAndValidate(json);

        Assert.True(result.IsValid, string.Join(Environment.NewLine, result.Errors));
        var manifest = Assert.IsType<ProviderManifest>(result.Manifest);
        Assert.Equal("example-community-ai", manifest.Id);
        Assert.NotNull(manifest.SourceUrl);
        Assert.Single(manifest.Models);
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DeskMate.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate DeskMate.sln from test base directory.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference GetAdapterLoadContextWeakReference(IModelProtocolAdapter adapter) =>
        new(AssemblyLoadContext.GetLoadContext(adapter.GetType().Assembly));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string BuildGeminiPackManifestJson(string sha256, string? signature, string? minContractVersion = null)
    {
        var root = JsonNode.Parse(File.ReadAllText(GeminiFixturePath))!.AsObject();
        var pack = new JsonObject
        {
            ["assemblyFile"] = "DeskMate.Providers.GeminiLive.dll",
            ["sha256"] = sha256
        };
        if (signature is not null)
        {
            pack["signature"] = signature;
        }

        if (minContractVersion is not null)
        {
            pack["minContractVersion"] = minContractVersion;
        }

        root["adapterPack"] = pack;
        return root.ToJsonString();
    }
}
