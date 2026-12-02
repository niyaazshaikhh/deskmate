using System.Text.Json;
using System.Text.Json.Nodes;
using DeskMate.App;
using DeskMate.Application;
using DeskMate.Application.Catalog;
using DeskMate.Application.Providers;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class ExtensibilityContractsTests
{
    private const string Gemini38LiveManifestJson = """
        {
          "schemaVersion": 1,
          "futureRootProperty": { "ignored": true },
          "id": "google-gemini-live",
          "displayName": "Google Gemini Live",
          "manifestVersion": "1.0.0",
          "minAppVersion": "0.1.0",
          "protocolAdapter": "gemini-live-bidi",
          "endpoint": "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent",
          "auth": {
            "credentialKey": "google-gemini-live",
            "mode": "QueryParam",
            "headerOrParamName": "key"
          },
          "termsUrl": "https://ai.google.dev/gemini-api/terms",
          "summary": "Bidirectional Gemini Live streaming vision and speech with asynchronous extended reasoning.",
          "adapterOptions": {
            "apiVersion": "v1beta",
            "audioInputSampleRateHz": 16000,
            "audioOutputSampleRateHz": 24000,
            "maxScreenFps": 1
          },
          "models": [
            {
              "id": "gemini-3.8-live-extended-thinking",
              "futureModelField": "ignored-for-forward-compatibility",
              "displayName": "Gemini 3.8 Live Extended Thinking",
              "description": "Multimodal real-time screen and voice assistant with asynchronous background reasoning.",
              "isRecommended": true,
              "apiModelPath": "models/gemini-3.8-live-extended-thinking",
              "capabilities": ["Live audio", "Text + images", "Extended reasoning"],
              "supportedExtendedThinkingLevels": ["Low", "Medium", "High"],
              "defaultExtendedThinkingLevel": "Low",
              "settingDefinitions": [
                {
                  "key": "voiceName",
                  "label": "Voice",
                  "kind": "Choice",
                  "defaultValue": "Puck",
                  "allowedValues": ["Puck", "Charon", "Kore", "Fenrir", "Aoede"],
                  "description": "Prebuilt spoken voice used by Gemini Live audio responses."
                },
                {
                  "key": "maxOutputTokens",
                  "label": "Output limit",
                  "kind": "Text"
                },
                {
                  "key": "renderHints",
                  "label": "Render hints",
                  "kind": "Boolean",
                  "defaultValue": "false"
                }
              ],
              "adapterOptions": {
                "thinkingMapping": "lowercase"
              }
            }
          ]
        }
        """;

    private static string CreateTempSettingsPath(out string directory)
    {
        directory = Path.Combine(Path.GetTempPath(), "DeskMateExtensibilityTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, "settings.json");
    }

    private static ProviderManifestValidator CreateManifestValidator()
    {
        var registry = new ModelProtocolAdapterRegistry();
        registry.Register(new MockProtocolAdapter("gemini-live-bidi"));
        return new ProviderManifestValidator(registry, "0.1.0");
    }

    [Fact]
    public void ManifestCredentialsRequireTheProviderNamespaceAndApprovedOrigin()
    {
        var json = JsonNode.Parse(Gemini38LiveManifestJson)!;
        json["auth"]!["credentialKey"] = "other-provider";
        var validator = CreateManifestValidator();
        Assert.Contains(validator.ParseAndValidate(json.ToJsonString()).Errors,
            error => error.Code == ProviderManifestValidationErrorCode.InvalidAuthContract && error.FieldPath == "$.auth.credentialKey");

        var manifest = Assert.IsType<ProviderManifest>(validator.ParseAndValidate(Gemini38LiveManifestJson).Manifest);
        var approved = new Uri(manifest.Endpoint);
        Assert.True(manifest.Auth.CanSendCredential(manifest.Id, approved, new Uri(approved, "/next")));
        Assert.False(manifest.Auth.CanSendCredential("other-provider", approved, approved));
        Assert.False(manifest.Auth.CanSendCredential(manifest.Id, approved, new Uri("https://other.example.com/")));
        Assert.False(manifest.Auth.CanSendCredential(manifest.Id, approved, new UriBuilder(approved) { Port = 8443 }.Uri));
    }

    [Theory]
    [InlineData("https://test-user:test-pass@api.example.com/")]
    [InlineData("wss://test-user:test-pass@api.example.com/")]
    [InlineData("https://localhost/")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("wss://10.0.0.1/")]
    [InlineData("https://172.16.0.1/")]
    [InlineData("wss://192.168.1.1/")]
    [InlineData("https://169.254.2.3/")]
    [InlineData("https://0.0.0.0/")]
    [InlineData("wss://[::1]/")]
    [InlineData("https://[fe80::1]/")]
    [InlineData("https://[fd00::1]/")]
    [InlineData("wss://[::ffff:192.168.0.1]/")]
    public void ManifestRejectsNonpublicOrUserInfoRemoteEndpoints(string endpoint)
    {
        var json = JsonNode.Parse(Gemini38LiveManifestJson)!;
        json["endpoint"] = endpoint;
        Assert.Contains(CreateManifestValidator().ParseAndValidate(json.ToJsonString()).Errors,
            error => error.Code == ProviderManifestValidationErrorCode.InsecureEndpoint);
    }

    [Theory]
    [InlineData("https://test-user:test-pass@terms.example.com/")]
    [InlineData("https://192.168.1.1/")]
    public void ManifestRequiresPublicTermsWithoutUserInfo(string termsUrl)
    {
        var json = JsonNode.Parse(Gemini38LiveManifestJson)!;
        json["termsUrl"] = termsUrl;
        Assert.Contains(CreateManifestValidator().ParseAndValidate(json.ToJsonString()).Errors,
            error => error.Code == ProviderManifestValidationErrorCode.InsecureTermsUrl);
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("COM1")]
    [InlineData("lpt9")]
    [InlineData("../unsafe")]
    public void ManifestRejectsUnsafeProviderFileNames(string id)
    {
        Assert.Throws<ArgumentException>(() => ProviderManifestValidator.GetSafeManifestFileName(id));
        var json = JsonNode.Parse(Gemini38LiveManifestJson)!;
        json["id"] = id;
        json["auth"]!["credentialKey"] = id;
        Assert.Contains(CreateManifestValidator().ParseAndValidate(json.ToJsonString()).Errors,
            error => error.Code == ProviderManifestValidationErrorCode.InvalidProviderField && error.FieldPath == "$.id");
        Assert.Equal("acme-ai.json", ProviderManifestValidator.GetSafeManifestFileName("acme-ai"));
    }

    [Fact]
    public void ManifestEnforcesByteStringModelAndSettingLimits()
    {
        var validator = CreateManifestValidator();
        // This is under the UTF-16 character limit but over the UTF-8 byte limit.
        var oversize = "{\"future\":\"" + new string('é', 65_536) + "\"}";
        Assert.Contains(validator.ParseAndValidate(oversize).Errors,
            error => error.Code == ProviderManifestValidationErrorCode.ManifestLimitExceeded);

        var json = JsonNode.Parse(Gemini38LiveManifestJson)!;
        json["summary"] = new string('a', 2049);
        Assert.Contains(validator.ParseAndValidate(json.ToJsonString()).Errors,
            error => error.Code == ProviderManifestValidationErrorCode.ManifestLimitExceeded);

        json = JsonNode.Parse(Gemini38LiveManifestJson)!;
        var models = json["models"]!.AsArray();
        while (models.Count < 65)
        {
            models.Add(models[0]!.DeepClone());
        }

        Assert.Contains(validator.ParseAndValidate(json.ToJsonString()).Errors,
            error => error.Code == ProviderManifestValidationErrorCode.ManifestLimitExceeded && error.FieldPath == "$.models");

        json = JsonNode.Parse(Gemini38LiveManifestJson)!;
        var settings = json["models"]![0]!["settingDefinitions"]!.AsArray();
        while (settings.Count < 17)
        {
            settings.Add(settings[0]!.DeepClone());
        }

        Assert.Contains(validator.ParseAndValidate(json.ToJsonString()).Errors,
            error => error.Code == ProviderManifestValidationErrorCode.ManifestLimitExceeded && error.FieldPath == "$.models[0].settingDefinitions");
    }

    [Theory]
    [InlineData("01.0.0")]
    [InlineData("1.00.0")]
    [InlineData("1.0.01")]
    [InlineData("1.0.0\0")]
    public void ManifestRejectsNoncanonicalNumericVersions(string version)
    {
        Assert.False(ProviderManifestValidator.TryParseSemVer(version, out _));
        Assert.True(ProviderManifestValidator.TryParseSemVer("1.0.10", out var parsed));
        Assert.Equal(new Version(1, 0, 10), parsed);

        var json = JsonNode.Parse(Gemini38LiveManifestJson)!;
        json["manifestVersion"] = version;
        Assert.Contains(CreateManifestValidator().ParseAndValidate(json.ToJsonString()).Errors,
            error => error.FieldPath == "$.manifestVersion");
    }

    private static void SafeDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch
        {
            // Ignore transient cleanup lock in temp folder.
        }
    }

    [Fact]
    public void ProtocolAdapterRegistry_ResolvesCaseInsensitivelyRejectsDuplicatesAndUnknowns()
    {
        var registry = new ModelProtocolAdapterRegistry();
        var mockAdapter = new MockProtocolAdapter();
        registry.Register(mockAdapter);

        Assert.True(registry.TryResolve("MOCK-GUIDED", out var resolved));
        Assert.Same(mockAdapter, resolved);
        Assert.Contains("mock-guided", registry.RegisteredAdapterIds, StringComparer.OrdinalIgnoreCase);

        Assert.Throws<InvalidOperationException>(() => registry.Register(new MockProtocolAdapter("Mock-Guided")));
        Assert.False(registry.TryResolve("unknown-adapter", out var missing));
        Assert.Null(missing);

        using var appServices = AppServices.CreateInMemory();
        Assert.True(appServices.ProtocolAdapterRegistry.TryResolve(MockProtocolAdapter.DefaultAdapterId, out var appMock));
        Assert.NotNull(appMock);
    }

    [Fact]
    public void ManifestValidator_ParsesAndMapsGemini38LiveManifestForwardCompatibly()
    {
        var registry = new ModelProtocolAdapterRegistry();
        registry.Register(new MockProtocolAdapter("gemini-live-bidi"));
        var validator = new ProviderManifestValidator(registry, defaultAppVersion: "0.1.0");

        var result = validator.ParseAndValidate(Gemini38LiveManifestJson);

        Assert.Empty(result.Errors);
        Assert.True(result.IsValid);
        var manifest = Assert.IsType<ProviderManifest>(result.Manifest);
        Assert.Equal("google-gemini-live", manifest.Id);
        Assert.Equal(ProviderAuthMode.QueryParam, manifest.Auth.Mode);
        Assert.Equal("google-gemini-live", manifest.Auth.CredentialKey);
        Assert.Equal("key", manifest.Auth.HeaderOrParamName);
        Assert.Equal("v1beta", manifest.AdapterOptions!["apiVersion"]);
        Assert.Equal("16000", manifest.AdapterOptions["audioInputSampleRateHz"]);

        var catalogEntry = Assert.IsType<ProviderCatalogEntry>(result.ToCatalogEntry(ProviderOrigin.Registry, ProviderInstallState.Installed));
        var model = Assert.Single(catalogEntry.Models);
        Assert.Equal("gemini-3.8-live-extended-thinking", model.Id);
        Assert.Equal("models/gemini-3.8-live-extended-thinking", model.ApiModelPath);
        Assert.Equal(ExtendedThinkingLevel.Low, model.DefaultExtendedThinkingLevel);
        Assert.Equal([ExtendedThinkingLevel.Low, ExtendedThinkingLevel.Medium, ExtendedThinkingLevel.High], model.SupportedExtendedThinkingLevels);
        var voiceSetting = Assert.Single(model.SettingDefinitions!, definition => definition.Key == "voiceName");
        Assert.Equal("voiceName", voiceSetting.Key);
        Assert.Equal(ModelSettingKind.Choice, voiceSetting.Kind);
        Assert.Equal("Puck", voiceSetting.DefaultValue);
        Assert.Contains("Fenrir", voiceSetting.AllowedValues!);
    }

    [Fact]
    public void ManifestValidator_EnforcesSecuritySemVerThinkingAndAdapterRules()
    {
        var registry = new ModelProtocolAdapterRegistry();
        registry.Register(new MockProtocolAdapter("gemini-live-bidi"));
        registry.Register(new MockProtocolAdapter("openai-compatible"));
        registry.Register(new MockProtocolAdapter("ollama-local"));
        var validator = new ProviderManifestValidator(registry, defaultAppVersion: "0.1.0");

        var badEndpointJson = Gemini38LiveManifestJson.Replace(
            "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent",
            "http://api.insecure.example.test/v1");
        var endpointResult = validator.ParseAndValidate(badEndpointJson);
        Assert.False(endpointResult.IsValid);
        Assert.Contains(endpointResult.Errors, e => e.Code == ProviderManifestValidationErrorCode.InsecureEndpoint);

        var localhostOnCloudAdapter = Gemini38LiveManifestJson.Replace(
            "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent",
            "http://localhost:11434");
        Assert.Contains(
            validator.ParseAndValidate(localhostOnCloudAdapter).Errors,
            e => e.Code == ProviderManifestValidationErrorCode.InsecureEndpoint);

        var badTermsJson = Gemini38LiveManifestJson.Replace(
            "https://ai.google.dev/gemini-api/terms",
            "http://ai.google.dev/gemini-api/terms");
        Assert.Contains(
            validator.ParseAndValidate(badTermsJson).Errors,
            e => e.Code == ProviderManifestValidationErrorCode.InsecureTermsUrl);

        var newerVersionJson = Gemini38LiveManifestJson.Replace(
            "\"minAppVersion\": \"0.1.0\"",
            "\"minAppVersion\": \"9.0.0\"");
        Assert.Contains(
            validator.ParseAndValidate(newerVersionJson).Errors,
            e => e.Code == ProviderManifestValidationErrorCode.RequiresAppUpdate);

        var unsupportedAdapterJson = Gemini38LiveManifestJson.Replace(
            "\"protocolAdapter\": \"gemini-live-bidi\"",
            "\"protocolAdapter\": \"unknown-future-adapter\"");
        Assert.Contains(
            validator.ParseAndValidate(unsupportedAdapterJson).Errors,
            e => e.Code == ProviderManifestValidationErrorCode.UnsupportedProtocolAdapter);

        var badThinkingJson = Gemini38LiveManifestJson.Replace(
            "\"supportedExtendedThinkingLevels\": [\"Low\", \"Medium\", \"High\"]",
            "\"supportedExtendedThinkingLevels\": [\"Medium\", \"High\"]");
        Assert.Contains(
            validator.ParseAndValidate(badThinkingJson).Errors,
            e => e.Code == ProviderManifestValidationErrorCode.InvalidThinkingConfiguration);

        var localOllamaJson = """
            {
              "schemaVersion": 1,
              "id": "ollama-local-provider",
              "displayName": "Local Ollama",
              "manifestVersion": "1.0.0",
              "minAppVersion": "0.1.0",
              "protocolAdapter": "ollama-local",
              "endpoint": "http://localhost:11434",
              "auth": { "credentialKey": "", "mode": "None" },
              "termsUrl": "https://ollama.com/terms",
              "summary": "Local Ollama runtime on loopback HTTP.",
              "models": [
                {
                  "id": "llama-vision",
                  "displayName": "Llama Vision Local",
                  "description": "On-device vision model.",
                  "capabilities": ["Local runtime", "Vision"]
                }
              ]
            }
            """;
        var localResult = validator.ParseAndValidate(localOllamaJson);
        Assert.Empty(localResult.Errors);
        Assert.True(localResult.IsValid);
    }

    [Fact]
    public void ModelOptions_RoundTripPersistSafelyStripSecretsAndKeepBackwardCompat()
    {
        var registry = new ModelProtocolAdapterRegistry();
        registry.Register(new MockProtocolAdapter("gemini-live-bidi"));
        var validator = new ProviderManifestValidator(registry, "0.1.0");
        var geminiEntry = validator.ParseAndValidate(Gemini38LiveManifestJson)
            .ToCatalogEntry(ProviderOrigin.BuiltIn, ProviderInstallState.BuiltIn)!;
        var catalog = new MockModelCatalogService(
            TimeSpan.Zero,
            builtInProviders: [geminiEntry, .. MockModelCatalog.Providers],
            registryProviders: Array.Empty<ProviderCatalogEntry>());

        var filePath = CreateTempSettingsPath(out var tempDir);
        try
        {
            using (var jsonStore = new JsonFileUserPreferencesStore(filePath, TimeSpan.Zero, catalog.FindInstalledModel))
            {
                var store = new MockUiStateStore(jsonStore, catalog);

                // Default choice setting comes from manifest SettingDefinitions even before user edits.
                Assert.Equal("Puck", store.GetModelOptions("gemini-3.8-live-extended-thinking")["voiceName"]);

                Assert.Throws<ArgumentException>(() => store.SetModelOption("gemini-3.8-live-extended-thinking", "apiKey", "bad-secret"));
                Assert.Throws<ArgumentException>(() => store.SetModelOption("gemini-3.8-live-extended-thinking", "token", "bad-token"));
                Assert.Throws<ArgumentException>(() => store.SetModelOption("gemini-3.8-live-extended-thinking", "password", "bad-pass"));
                Assert.Throws<ArgumentException>(() => store.SetModelOption("gemini-3.8-live-extended-thinking", "undeclared", "value"));
                Assert.Throws<ArgumentException>(() => store.SetModelOption("gemini-3.8-live-extended-thinking", "voiceName", "invalid"));
                Assert.Throws<ArgumentException>(() => store.SetModelOption("gemini-3.8-live-extended-thinking", "renderHints", "yes"));
                Assert.Throws<ArgumentException>(() => store.SetModelOption("gemini-3.8-live-extended-thinking", "maxOutputTokens", new string('x', 257)));

                store.SetModelOption("gemini-3.8-live-extended-thinking", "voiceName", "Fenrir");
                store.SetModelOption("gemini-3.8-live-extended-thinking", "maxOutputTokens", "2048");

                // Switching active model preserves other model's saved options.
                store.SelectModelFromModelPage("example-a-guided", ExtendedThinkingLevel.High);
                Assert.Equal("Fenrir", store.GetModelOptions("gemini-3.8-live-extended-thinking")["voiceName"]);
                Assert.Equal("2048", store.GetModelOptions("gemini-3.8-live-extended-thinking")["maxOutputTokens"]);
            }

            using (var reloadJson = new JsonFileUserPreferencesStore(filePath, TimeSpan.Zero, catalog.FindInstalledModel))
            {
                var reloaded = new MockUiStateStore(reloadJson, catalog);
                Assert.Equal("example-provider-a/example-a-guided", reloaded.Settings.SelectedModelId);
                Assert.Equal("Fenrir", reloaded.GetModelOptions("gemini-3.8-live-extended-thinking")["voiceName"]);
                Assert.Equal("2048", reloaded.GetModelOptions("gemini-3.8-live-extended-thinking")["maxOutputTokens"]);
            }

            // Legacy camelCase options and scalar values use the same schema as UI edits.
            var tampered = JsonSerializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(filePath))!;
            tampered["modelOptions"] = new Dictionary<string, Dictionary<string, object>>
            {
                ["gemini-3.8-live-extended-thinking"] = new()
                {
                    ["voiceName"] = "Invalid choice",
                    ["renderHints"] = true,
                    ["maxOutputTokens"] = new string('x', 257),
                    ["undeclared"] = "injected option",
                    ["apiKey"] = "AIzaShouldBeStripped",
                    ["access_token"] = "BearerShouldBeStripped"
                },
                ["unknown-model"] = new() { ["voiceName"] = "Puck" },
                ["example-a-guided"] = new() { ["voiceName"] = "Puck" }
            };
            tampered.Remove("ModelOptions");
            File.WriteAllText(filePath, JsonSerializer.Serialize(tampered));

            using (var strictReload = new JsonFileUserPreferencesStore(filePath, TimeSpan.Zero, catalog.FindInstalledModel))
            {
                var loaded = strictReload.Load()!;
                var bucket = Assert.Single(loaded.Settings.ModelOptions!);
                Assert.Equal("google-gemini-live/gemini-3.8-live-extended-thinking", bucket.Key);
                Assert.Equal(new KeyValuePair<string, string>("renderHints", "true"), Assert.Single(bucket.Value));

                // Direct persistence callers also get validation against installed definitions.
                strictReload.Save(loaded with
                {
                    Settings = loaded.Settings with
                    {
                        ModelOptions = new Dictionary<string, IReadOnlyDictionary<string, string>>
                        {
                            [bucket.Key] = new Dictionary<string, string>
                            {
                                ["voiceName"] = "Kore",
                                ["renderHints"] = "yes",
                                ["undeclared"] = "injected option"
                            },
                            ["unknown-model"] = new Dictionary<string, string> { ["voiceName"] = "Puck" }
                        }
                    }
                });
                using var saved = JsonDocument.Parse(File.ReadAllText(filePath));
                var savedModel = Assert.Single(saved.RootElement.GetProperty("ModelOptions").EnumerateObject());
                Assert.Equal(bucket.Key, savedModel.Name);
                var savedSetting = Assert.Single(savedModel.Value.EnumerateObject());
                Assert.Equal("voiceName", savedSetting.Name);
                Assert.Equal("Kore", savedSetting.Value.GetString());
            }

            // Legacy settings.json without ModelOptions/modelOptions loads cleanly with ModelOptions == null.
            File.WriteAllText(filePath, """{ "SchemaVersion": 1, "Theme": "Dark" }""");
            using (var legacyStore = new JsonFileUserPreferencesStore(filePath, TimeSpan.Zero, catalog.FindInstalledModel))
            {
                var loadedLegacy = legacyStore.Load()!;
                Assert.Equal(AppearanceTheme.Dark, loadedLegacy.Settings.Theme);
                Assert.Null(loadedLegacy.Settings.ModelOptions);
            }
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void ModelOptions_HydrationBoundsModelCountOptionCountAndKeyLength()
    {
        var filePath = CreateTempSettingsPath(out var directory);
        try
        {
            var oversizedKey = new string('a', 65);
            var keys = Enumerable.Range(0, 17).Select(index => "option" + index).Prepend(oversizedKey).ToArray();
            var definitions = keys.Select(key => new ModelSettingDefinition(key, key, ModelSettingKind.Text, "")).ToArray();
            var models = Enumerable.Range(0, 33).Select(index => MockModelCatalog.Providers[0].Models[0] with
            {
                Id = "test-model-" + index,
                SettingDefinitions = definitions
            }).ToDictionary(model => model.Id);
            var options = keys.ToDictionary(key => key, _ => "valid text");
            File.WriteAllText(filePath, JsonSerializer.Serialize(new
            {
                ModelOptions = models.Keys.ToDictionary(modelId => modelId, _ => options)
            }));

            using var store = new JsonFileUserPreferencesStore(filePath, modelLookup: modelId => models.GetValueOrDefault(modelId));
            var hydrated = store.Load()!.Settings.ModelOptions!;
            Assert.Equal(32, hydrated.Count);
            Assert.All(hydrated.Values, values =>
            {
                Assert.Equal(16, values.Count);
                Assert.DoesNotContain(oversizedKey, values.Keys);
            });
        }
        finally
        {
            SafeDeleteDirectory(directory);
        }
    }

    [Theory]
    [InlineData(null, "<empty>")]
    [InlineData(" \t", "<empty>")]
    [InlineData("test-credential-should-never-appear", "[REDACTED]")]
    public void SessionStartRequest_DiagnosticsRedactCredentialAndOmitRawOptions(string? secret, string display)
    {
        var provider = MockModelCatalog.Providers[0];
        var request = new ModelSessionStartRequest(provider, provider.Models[0], secret, null, false,
            new Dictionary<string, string> { ["voiceName"] = "test-option-should-never-appear" });

        var diagnostic = request.ToString();
        Assert.Contains($"CredentialSecret = {display}", diagnostic, StringComparison.Ordinal);
        if (!string.IsNullOrWhiteSpace(secret))
        {
            Assert.DoesNotContain(secret, diagnostic, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("test-option-should-never-appear", diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MockProtocolAdapter_StreamsExpectedStatusAndTextEventsAndDisposesCleanly()
    {
        var ct = TestContext.Current.CancellationToken;
        var adapter = new MockProtocolAdapter();
        var provider = MockModelCatalog.Providers[0];
        var model = provider.Models[0];

        Assert.True(adapter.CanHandle(provider with { ProtocolAdapter = "mock-guided" }, model));
        await using var client = adapter.CreateSessionClient();

        var startRequest = new ModelSessionStartRequest(
            Provider: provider with { ProtocolAdapter = "mock-guided" },
            Model: model,
            CredentialSecret: null,
            ThinkingLevel: ExtendedThinkingLevel.High,
            MicrophoneEnabled: false,
            ModelOptions: new Dictionary<string, string> { ["voiceName"] = "Puck" });

        await client.ConnectAsync(startRequest, ct);
        await client.SendScreenFrameAsync(new byte[] { 1, 2, 3, 4 }, "image/jpeg", ct);
        await client.SendAudioChunkAsync(new byte[] { 5, 6 }, "audio/pcm;rate=16000", ct);
        await client.SendTextAsync("Explain the highlighted error.", interruptActiveGeneration: false, ct);
        await client.DisconnectAsync(ct);

        var received = new List<ModelSessionEvent>();
        await foreach (var ev in client.ReceiveEventsAsync(ct))
        {
            received.Add(ev);
        }

        Assert.Collection(
            received,
            ev => Assert.Equal(ModelInteractionStatus.Idle, Assert.IsType<ModelInteractionStatusEvent>(ev).Status),
            ev => Assert.Equal(ModelInteractionStatus.InProgress, Assert.IsType<ModelInteractionStatusEvent>(ev).Status),
            ev => Assert.True(Assert.IsType<ModelTextDeltaEvent>(ev).IsThoughtSummary),
            ev => Assert.False(Assert.IsType<ModelTextDeltaEvent>(ev).IsThoughtSummary),
            ev => Assert.IsType<ModelTurnCompletedEvent>(ev),
            ev => Assert.Equal(ModelInteractionStatus.Idle, Assert.IsType<ModelInteractionStatusEvent>(ev).Status));
        Assert.Equal(ModelInteractionStatus.Idle, client.InteractionStatus);
    }
}
