using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;
using DeskMate.App;
using DeskMate.App.Views;
using DeskMate.App.Views.Dialogs;
using DeskMate.App.Views.Overlay;
using DeskMate.Application;
using DeskMate.Application.Catalog;
using DeskMate.Application.Session;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class UserPreferencesPersistenceTests
{
    [Fact]
    public void CollidingBareModelIdsNeverShareSelectionOptionsOrDisclosureConsent()
    {
        var path = CreateTempSettingsPath(out var directory);
        try
        {
            var firstModel = MockModelCatalog.Providers[0].Models[0] with
            {
                Id = "shared-model",
                SettingDefinitions = [new("variant", "Variant", ModelSettingKind.Text, "default")]
            };
            var firstProvider = MockModelCatalog.Providers[0] with { Models = [firstModel] };
            var secondProvider = MockModelCatalog.Providers[1] with { Models = [firstModel with { Id = "SHARED-MODEL" }] };
            var catalog = new MockModelCatalogService(TimeSpan.Zero, [firstProvider, secondProvider], []);
            const string firstId = "example-provider-a/shared-model";
            const string secondId = "example-provider-b/shared-model";

            File.WriteAllText(path, """
                {"SelectedModelId":"shared-model","AcknowledgedDisclosureModelIds":["shared-model"]}
                """);
            using var preferences = new JsonFileUserPreferencesStore(path, TimeSpan.Zero, catalog.FindInstalledModel);
            Assert.Null(catalog.FindInstalledModel("shared-model"));
            Assert.Null(preferences.Load()!.Settings.SelectedModelId);
            Assert.Empty(preferences.Load()!.AcknowledgedDisclosureModelIds);

            using var state = new MockUiStateStore(preferences, catalog);
            state.SetDefaultModelFromSettings(secondId.ToUpperInvariant());
            Assert.Equal(secondId, state.Settings.SelectedModelId);
            state.SetModelOption(firstId, "variant", "first");
            state.SetModelOption(secondId, "variant", "second");

            var coordinator = new MockSessionCoordinator(state);
            var now = DateTimeOffset.UtcNow;
            coordinator.BeginPreflight(firstId, true, CaptureSource.FullScreen, false, now);
            Assert.True(coordinator.ChooseSource(CaptureSource.FullScreen, false));
            coordinator.ConfirmDisclosure();
            coordinator.CancelConnecting();
            coordinator.BeginPreflight(secondId, true, CaptureSource.FullScreen, false, now);
            Assert.True(coordinator.ChooseSource(CaptureSource.FullScreen, false));
            Assert.Equal(secondProvider.Id, coordinator.CurrentDisclosure!.ProviderId);
            coordinator.ConfirmDisclosure();
            coordinator.CancelConnecting();

            using var restarted = new MockUiStateStore(preferences, catalog);
            Assert.Equal(secondId, restarted.Settings.SelectedModelId);
            Assert.Equal("first", restarted.GetModelOptions(firstId)["variant"]);
            Assert.Equal("second", restarted.GetModelOptions(secondId)["variant"]);
            Assert.True(restarted.HasAcknowledgedModelDisclosure(firstId));
            Assert.True(restarted.HasAcknowledgedModelDisclosure(secondId));
            restarted.ClearProviderDisclosureAcknowledgements(secondProvider.Id);
            Assert.Equal([firstId], preferences.Load()!.AcknowledgedDisclosureModelIds);
        }
        finally
        {
            SafeDeleteDirectory(directory);
        }
    }

    [Fact]
    public void LegacyBareIdsMigrateToTheKnownShippedProvider()
    {
        var path = CreateTempSettingsPath(out var directory);
        try
        {
            File.WriteAllText(path, """
                {"SelectedModelId":"EXAMPLE-B-GUIDED","AcknowledgedDisclosureModelIds":["example-b-guided"]}
                """);
            using var preferences = new JsonFileUserPreferencesStore(path, TimeSpan.Zero);
            using var state = new MockUiStateStore(preferences);
            const string qualifiedModel = "example-provider-b/example-b-guided";
            Assert.Equal(qualifiedModel, state.Settings.SelectedModelId);
            Assert.Equal([qualifiedModel], preferences.Load()!.AcknowledgedDisclosureModelIds);
            state.SetTheme(AppearanceTheme.Dark);
            using var saved = JsonDocument.Parse(File.ReadAllText(path));
            Assert.Equal(qualifiedModel, saved.RootElement.GetProperty("SelectedModelId").GetString());
            Assert.Equal(qualifiedModel, saved.RootElement.GetProperty("AcknowledgedDisclosureModelIds")[0].GetString());
        }
        finally
        {
            SafeDeleteDirectory(directory);
        }
    }

    [Fact]
    public void ConfirmedModelSkipsDisclosureAfterRestartEvenWithDebouncedPreferences()
    {
        var path = CreateTempSettingsPath(out var directory);
        try
        {
            File.WriteAllText(path, """{ "SchemaVersion": 1, "Theme": "Dark" }""");
            using var preferences = new JsonFileUserPreferencesStore(path, TimeSpan.FromHours(1));
            var vault = new DeskMate.Application.Credentials.InMemoryCredentialVault();
            using var initial = new MockUiStateStore(preferences, catalogService: null, credentialVault: vault);
            Assert.True(initial.SaveProviderCredential("example-provider-a", "sample-key", out _));
            var now = DateTimeOffset.UtcNow;
            var coordinator = new MockSessionCoordinator(initial);
            Assert.False(initial.HasAcknowledgedModelDisclosure("example-a-guided"));

            _ = coordinator.BeginPreflight("example-a-guided", true, CaptureSource.FullScreen, false, now);
            Assert.True(coordinator.ChooseSource(CaptureSource.FullScreen, false));
            coordinator.ConfirmDisclosure();
            initial.MarkModelDisclosureAcknowledged("EXAMPLE-A-GUIDED");

            using var restartedPreferences = new JsonFileUserPreferencesStore(path);
            using var restarted = new MockUiStateStore(restartedPreferences, catalogService: null, credentialVault: vault);
            Assert.Equal(new[] { "example-provider-a/example-a-guided" }, restartedPreferences.Load()!.AcknowledgedDisclosureModelIds);
            Assert.Equal(AppearanceTheme.Dark, restarted.Settings.Theme);
            Assert.True(restarted.HasAcknowledgedModelDisclosure("EXAMPLE-A-GUIDED"));

            var restartedCoordinator = new MockSessionCoordinator(restarted);
            _ = restartedCoordinator.BeginPreflight(
                "example-a-guided", restarted.HasConfiguredCredential("example-provider-a"), CaptureSource.FullScreen, false, now);
            Assert.False(restartedCoordinator.ChooseSource(CaptureSource.FullScreen, false));
            Assert.Equal(SessionState.Connecting, restartedCoordinator.State);
        }
        finally
        {
            SafeDeleteDirectory(directory);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EditingOrRemovingCredentialClearsOnlyThatProvidersPersistedAcknowledgements(bool remove)
    {
        var path = CreateTempSettingsPath(out var directory);
        try
        {
            using var preferences = new JsonFileUserPreferencesStore(path, TimeSpan.FromHours(1));
            using var store = new MockUiStateStore(preferences);
            Assert.True(store.SaveProviderCredential("example-provider-a", "sample-key", out _));
            Assert.True(store.SaveProviderCredential("example-provider-b", "sample-key", out _));
            store.MarkModelDisclosureAcknowledged("example-a-guided");
            store.MarkModelDisclosureAcknowledged("example-b-guided");

            Assert.False(ApiKeySetupLogic.TryValidateAndSave(store, "example-provider-a", "invalid").Succeeded);
            Assert.True(store.HasAcknowledgedModelDisclosure("example-a-guided"));

            if (remove)
            {
                Assert.True(store.RemoveProviderCredential("example-provider-a", out _));
                Assert.False(store.HasConfiguredCredential("example-provider-a"));
                Assert.True(store.SaveProviderCredential("example-provider-a", "sample-key", out _));
            }
            else
            {
                Assert.True(ApiKeySetupLogic.TryValidateAndSave(store, "example-provider-a", "mock-replacement").Succeeded);
            }

            Assert.Equal(new[] { "example-provider-b/example-b-guided" }, preferences.Load()!.AcknowledgedDisclosureModelIds);
            var coordinator = new MockSessionCoordinator(store);
            var now = DateTimeOffset.UtcNow;
            _ = coordinator.BeginPreflight("example-a-guided", true, CaptureSource.FullScreen, false, now);
            Assert.True(coordinator.ChooseSource(CaptureSource.FullScreen, false));
            coordinator.CancelDisclosure();

            _ = coordinator.BeginPreflight("example-b-guided", true, CaptureSource.FullScreen, false, now);
            Assert.False(coordinator.ChooseSource(CaptureSource.FullScreen, false));
            Assert.Equal(SessionState.Connecting, coordinator.State);
        }
        finally
        {
            SafeDeleteDirectory(directory);
        }
    }

    private static string CreateTempSettingsPath(out string directory)
    {
        directory = Path.Combine(Path.GetTempPath(), "DeskMateTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, "settings.json");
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
    public void DefaultMicrophonePreference_ReloadsLegacyOffAndPersistsBothValues()
    {
        var filePath = CreateTempSettingsPath(out var directory);
        try
        {
            File.WriteAllText(filePath, """{"SchemaVersion":1}""");
            foreach (var enabled in new[] { true, false })
            {
                using var preferences = new JsonFileUserPreferencesStore(filePath, TimeSpan.Zero);
                using var state = new MockUiStateStore(preferences);
                Assert.Equal(!enabled, state.Settings.DefaultMicrophoneOn);

                state.SetDefaultMicrophoneOn(enabled);
                state.FlushPreferences();

                using var saved = JsonDocument.Parse(File.ReadAllText(filePath));
                Assert.Equal(enabled, saved.RootElement.GetProperty("DefaultMicrophoneOn").GetBoolean());
                Assert.False(File.Exists(filePath + ".tmp"));

                using var reopened = new JsonFileUserPreferencesStore(filePath, TimeSpan.Zero);
                Assert.Equal(enabled, reopened.Load()!.Settings.DefaultMicrophoneOn);
            }
        }
        finally
        {
            SafeDeleteDirectory(directory);
        }
    }

    [Fact]
    public void RoundTripSaveAndReload_PersistsAllAppSettingsOverlayAndWindowPlacement()
    {
        var filePath = CreateTempSettingsPath(out var tempDir);
        try
        {
            using (var jsonStore = new JsonFileUserPreferencesStore(filePath, TimeSpan.FromMilliseconds(250)))
            {
                var firstStore = new MockUiStateStore(jsonStore);
                firstStore.SelectModelFromModelPage("example-a-guided", ExtendedThinkingLevel.High);
                firstStore.SetDefaultCaptureSourceFromSettings(CaptureSource.FullScreen);
                firstStore.SetFocusSharedWindowOnStart(false);
                firstStore.SetTheme(AppearanceTheme.Dark);
                firstStore.SetCloseBehavior(CloseBehavior.CloseApplication);
                firstStore.SetShortcut(new SessionShortcut('k'));
                firstStore.SetSessionIconOpacity(42);
                firstStore.SetSessionIconSize(130);
                firstStore.SetSessionIconColor(OverlayIconColor.Black);
                firstStore.SetSessionOverlayPosition(1180, 112);
                firstStore.SetMainWindowPlacement(180, 96, 1120, 630);
                Assert.True(firstStore.SaveProviderCredential("example-provider-a", "sample-key", out _));

                firstStore.FlushPreferences();
            }

            Assert.True(File.Exists(filePath));
            Assert.False(File.Exists(filePath + ".tmp"));

            using (var saved = JsonDocument.Parse(File.ReadAllText(filePath)))
            {
                Assert.DoesNotContain(saved.RootElement.EnumerateObject(), property =>
                    property.Name.Contains("provider", StringComparison.OrdinalIgnoreCase) ||
                    property.Name.Contains("credential", StringComparison.OrdinalIgnoreCase) ||
                    property.Name.Contains("apiKey", StringComparison.OrdinalIgnoreCase));
                Assert.Equal("example-provider-a/example-a-guided",
                    saved.RootElement.GetProperty("SelectedModelId").GetString());
            }

            using (var reloadJsonStore = new JsonFileUserPreferencesStore(filePath, TimeSpan.Zero))
            {
                var reloaded = new MockUiStateStore(reloadJsonStore);
                Assert.Equal("example-provider-a/example-a-guided", reloaded.Settings.SelectedModelId);
                Assert.Equal(ExtendedThinkingLevel.High, reloaded.Settings.ExtendedThinkingLevel);
                Assert.Equal(CaptureSource.FullScreen, reloaded.Settings.CaptureSource);
                Assert.False(reloaded.Settings.FocusSharedWindowOnStart);
                Assert.Equal(AppearanceTheme.Dark, reloaded.Settings.Theme);
                Assert.Equal(CloseBehavior.CloseApplication, reloaded.Settings.CloseBehavior);
                Assert.Equal('K', reloaded.Settings.Shortcut.Key);
                Assert.Equal(42, reloaded.Settings.SessionIconOpacity.Value);
                Assert.Equal(130, reloaded.Settings.SessionIconSize.Value);
                Assert.Equal(OverlayIconColor.Black, reloaded.Settings.SessionIconColor);
                Assert.Equal(new OverlayPosition(1180, 112), reloaded.SessionOverlayPosition);
                Assert.Equal(new WindowPlacement(180, 96, 1120, 630), reloaded.MainWindowPlacement);
                Assert.Empty(reloaded.ConfiguredCredentials);
            }
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void CorruptOrTruncatedJson_BacksUpCorruptFileAndFallsBackToDefaults()
    {
        var filePath = CreateTempSettingsPath(out var tempDir);
        try
        {
            var corruptPayload = "{ \"SchemaVersion\": 1, \"Theme\": \"Dark\", ";
            File.WriteAllText(filePath, corruptPayload);

            using var jsonStore = new JsonFileUserPreferencesStore(filePath, TimeSpan.Zero);
            var store = new MockUiStateStore(jsonStore);

            Assert.Equal(
                AppSettings.Defaults with
                {
                    SelectedModelId = "example-provider-a/example-a-guided",
                    ExtendedThinkingLevel = ExtendedThinkingLevel.Low
                },
                store.Settings);
            Assert.Null(store.SessionOverlayPosition);
            Assert.Null(store.MainWindowPlacement);
            var backup = Assert.Single(Directory.GetFiles(tempDir, "settings.*.corrupt"));
            Assert.Equal(corruptPayload, File.ReadAllText(backup));
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void Load_RejectsOversizedAndDeepFilesAndKeepsSeparateBackups()
    {
        var path = CreateTempSettingsPath(out var directory);
        const int oversizedLength = 256 * 1024 + 1;
        try
        {
            using (var stream = File.Create(path))
            {
                stream.SetLength(oversizedLength);
            }

            using var preferences = new JsonFileUserPreferencesStore(path);
            Assert.Null(preferences.Load());
            var oversizedBackup = Assert.Single(Directory.GetFiles(directory, "settings.*.corrupt"));
            Assert.Equal(oversizedLength, new FileInfo(oversizedBackup).Length);

            var deepJson = """{"Unknown":""" + new string('[', 17) + "0" + new string(']', 17) + "}";
            File.WriteAllText(path, deepJson);
            Assert.Null(preferences.Load());
            var deepBackup = Assert.Single(Directory.GetFiles(directory, "settings.*.corrupt"), file => file != oversizedBackup);
            Assert.Matches(@"^settings\.\d{17}\.[a-f0-9]{32}\.corrupt$", Path.GetFileName(deepBackup));
            Assert.Equal(deepJson, File.ReadAllText(deepBackup));

            File.WriteAllText(path, """{"SelectedModelId":"\uD800"}""");
            Assert.Null(preferences.Load());
            Assert.Equal(3, Directory.GetFiles(directory, "settings.*.corrupt").Length);
        }
        finally
        {
            SafeDeleteDirectory(directory);
        }
    }

    [Fact]
    public async Task ConcurrentStores_UseDistinctTemporaryFilesAndPublishWholeSnapshots()
    {
        var path = CreateTempSettingsPath(out var directory);
        try
        {
            File.WriteAllText(path + ".tmp", "unrelated sidecar");
            var observedFiles = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
            var observedBoth = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var watcher = new FileSystemWatcher(directory, "settings.*.tmp") { NotifyFilter = NotifyFilters.FileName };
            watcher.Created += (_, e) =>
            {
                observedFiles.TryAdd(e.Name!, 0);
                if (observedFiles.Count >= 2)
                {
                    observedBoth.TrySetResult();
                }
            };
            watcher.EnableRaisingEvents = true;

            using var first = new JsonFileUserPreferencesStore(path, TimeSpan.FromHours(1));
            using var second = new JsonFileUserPreferencesStore(path, TimeSpan.FromHours(1));
            first.Save(new PersistedUserState { Settings = AppSettings.Defaults with { Theme = AppearanceTheme.Dark } });
            second.Save(new PersistedUserState { Settings = AppSettings.Defaults with { Theme = AppearanceTheme.Light } });

            var ct = TestContext.Current.CancellationToken;
            Assert.All(await Task.WhenAll(Task.Run(first.Flush, ct), Task.Run(second.Flush, ct)), result => Assert.True(result));
            await observedBoth.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            Assert.Equal(2, observedFiles.Count);
            Assert.All(observedFiles.Keys, name => Assert.Matches(@"^settings\.[a-f0-9]{32}\.tmp$", name));
            Assert.Contains(first.Load()!.Settings.Theme, new[] { AppearanceTheme.Dark, AppearanceTheme.Light });
            Assert.Equal(path + ".tmp", Assert.Single(Directory.GetFiles(directory, "settings.*.tmp")));
            Assert.Equal("unrelated sidecar", File.ReadAllText(path + ".tmp"));
        }
        finally
        {
            SafeDeleteDirectory(directory);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadAndWrite_RefuseReparsePoints(bool linkDirectory)
    {
        var path = CreateTempSettingsPath(out var directory);
        var outside = Directory.CreateDirectory(Path.Combine(directory, "outside")).FullName;
        var target = Path.Combine(outside, "settings.json");
        const string original = """{"Theme":"Dark"}""";
        File.WriteAllText(target, original);
        var link = linkDirectory ? Path.Combine(directory, "redirect") : path;
        try
        {
            try
            {
                if (linkDirectory)
                {
                    if (OperatingSystem.IsWindows())
                    {
                        CreateWindowsJunction(link, outside);
                    }
                    else
                    {
                        Directory.CreateSymbolicLink(link, outside);
                    }

                    path = Path.Combine(link, "settings.json");
                }
                else
                {
                    File.CreateSymbolicLink(link, target);
                }
            }
            catch (IOException exception) when (OperatingSystem.IsWindows() && (exception.HResult & 0xffff) == 1314)
            {
                Assert.Skip("Creating a symbolic link requires Windows Developer Mode or the symbolic-link privilege.");
            }

            using var preferences = new JsonFileUserPreferencesStore(path, TimeSpan.FromHours(1));
            Assert.Null(preferences.Load());
            preferences.Save(new PersistedUserState());
            Assert.False(preferences.Flush());
            Assert.Equal(original, File.ReadAllText(target));
            Assert.True(File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint));
            Assert.Equal(target, Assert.Single(Directory.GetFiles(outside)));
        }
        finally
        {
            if (linkDirectory && Directory.Exists(link))
            {
                Directory.Delete(link);
            }
            else if (!linkDirectory)
            {
                File.Delete(link);
            }

            SafeDeleteDirectory(directory);
        }
    }

    internal static void CreateWindowsJunction(string link, string target)
    {
        // NTFS junctions exercise the directory reparse-point check without requiring symlink privileges.
        var command = new System.Diagnostics.ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            "/d /v:off /c mklink /j \"%DESKMATE_TEST_LINK%\" \"%DESKMATE_TEST_TARGET%\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true
        };
        command.Environment["DESKMATE_TEST_LINK"] = link;
        command.Environment["DESKMATE_TEST_TARGET"] = target;
        using var process = System.Diagnostics.Process.Start(command)!;
        Assert.True(process.WaitForExit(5000));
        Assert.Equal(0, process.ExitCode);
    }

    [Fact]
    public void FailedFlush_RetainsLatestAcknowledgementsAndReportsEachCriticalWrite()
    {
        var path = CreateTempSettingsPath(out var directory);
        try
        {
            // A file at the parent path simulates an unwritable location without relying on host ACLs.
            var occupiedDirectory = Path.Combine(directory, "occupied");
            File.WriteAllText(occupiedDirectory, "sentinel");
            path = Path.Combine(occupiedDirectory, "settings.json");
            using var preferences = new JsonFileUserPreferencesStore(path, TimeSpan.FromHours(1));
            using var state = new MockUiStateStore(preferences);
            Assert.True(preferences.Flush());
            var errors = 0;
            state.PersistenceError += () => errors++;

            state.MarkModelDisclosureAcknowledged("example-a-guided");
            Assert.True(state.HasAcknowledgedModelDisclosure("example-a-guided"));
            Assert.Equal(1, errors);
            Assert.False(preferences.Flush());

            state.ClearProviderDisclosureAcknowledgements("example-provider-a");
            Assert.False(state.HasAcknowledgedModelDisclosure("example-a-guided"));
            Assert.Equal(2, errors);
            Assert.False(preferences.Flush());
            Assert.Equal("sentinel", File.ReadAllText(occupiedDirectory));

            File.Delete(occupiedDirectory);
            Assert.True(state.FlushPreferences());
            Assert.Empty(preferences.Load()!.AcknowledgedDisclosureModelIds);
            Assert.Equal(2, errors);
        }
        finally
        {
            SafeDeleteDirectory(directory);
        }
    }

    [Fact]
    public void FailedAtomicReplace_KeepsOriginalAndCleansUpOwnedTemporaryFile()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("This case uses Windows file sharing to deny replacement.");
        }

        var path = CreateTempSettingsPath(out var directory);
        try
        {
            File.WriteAllText(path, """{"Theme":"Dark"}""");
            using var preferences = new JsonFileUserPreferencesStore(path, TimeSpan.FromHours(1));
            preferences.Save(new PersistedUserState { Settings = AppSettings.Defaults with { Theme = AppearanceTheme.Light } });

            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.False(preferences.Flush());
                Assert.Empty(Directory.GetFiles(directory, "settings.*.tmp"));
                Assert.Equal("""{"Theme":"Dark"}""", File.ReadAllText(path));
            }

            Assert.True(preferences.Flush());
            Assert.Equal(AppearanceTheme.Light, preferences.Load()!.Settings.Theme);
        }
        finally
        {
            SafeDeleteDirectory(directory);
        }
    }

    [Fact]
    public async Task FailedAutomaticWrite_ReachesSharedStateErrorEvent()
    {
        var path = CreateTempSettingsPath(out var directory);
        try
        {
            Directory.CreateDirectory(path);
            using var preferences = new JsonFileUserPreferencesStore(path, TimeSpan.FromMilliseconds(10));
            using var state = new MockUiStateStore(preferences);
            var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            state.PersistenceError += () => failed.TrySetResult();

            state.SetTheme(AppearanceTheme.Dark);
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(AppearanceTheme.Dark, state.Settings.Theme);
        }
        finally
        {
            SafeDeleteDirectory(directory);
        }
    }

    [Fact]
    public void LegacySettingsJson_WithoutFocusSharedWindowOnStart_DefaultsToTrue()
    {
        var filePath = CreateTempSettingsPath(out var tempDir);
        try
        {
            const string legacyJson = """
            {
              "SchemaVersion": 1,
              "SelectedModelId": "example-a-guided",
              "ExtendedThinkingLevel": "Medium",
              "CaptureSource": "Window",
              "Theme": "Light",
              "CloseBehavior": "HideToTray",
              "ShortcutKey": "G",
              "SessionIconOpacity": 100,
              "SessionIconSize": 100,
              "SessionIconColor": "White"
            }
            """;
            File.WriteAllText(filePath, legacyJson);

            using var jsonStore = new JsonFileUserPreferencesStore(filePath, TimeSpan.Zero);
            var store = new MockUiStateStore(jsonStore);

            Assert.True(store.Settings.FocusSharedWindowOnStart);
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void MissingFile_ReturnsNullAndBootsWithDefaults()
    {
        var filePath = CreateTempSettingsPath(out var tempDir);
        try
        {
            Assert.False(File.Exists(filePath));
            using var jsonStore = new JsonFileUserPreferencesStore(filePath, TimeSpan.Zero);
            var store = new MockUiStateStore(jsonStore);

            Assert.Null(jsonStore.Load());
            Assert.Equal(
                AppSettings.Defaults with
                {
                    SelectedModelId = "example-provider-a/example-a-guided",
                    ExtendedThinkingLevel = ExtendedThinkingLevel.Low
                },
                store.Settings);
            Assert.Null(store.SessionOverlayPosition);
            Assert.Null(store.MainWindowPlacement);
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void InvalidOrOutOfRangeFields_AreSanitizedViaDomainValidators()
    {
        var filePath = CreateTempSettingsPath(out var tempDir);
        try
        {
            var json = """
            {
              "SchemaVersion": 1,
              "SelectedModelId": "unknown-removed-model",
              "ExtendedThinkingLevel": "Extreme",
              "CaptureSource": "NoSuchCapture",
              "Theme": "NeonPurple",
              "CloseBehavior": "StayForever",
              "ShortcutKey": "Ctrl+Space",
              "SessionIconOpacity": 2,
              "SessionIconSize": 999,
              "SessionIconColor": "Red",
              "MainWindowPlacement": { "X": 100, "Y": 100, "Width": -50, "Height": 0 }
            }
            """;
            File.WriteAllText(filePath, json);

            using var jsonStore = new JsonFileUserPreferencesStore(filePath, TimeSpan.Zero);
            var store = new MockUiStateStore(jsonStore);

            Assert.Equal("example-provider-a/example-a-guided", store.Settings.SelectedModelId);
            Assert.Equal(ExtendedThinkingLevel.Low, store.Settings.ExtendedThinkingLevel);
            Assert.Equal(CaptureSource.Window, store.Settings.CaptureSource);
            Assert.Equal(AppearanceTheme.System, store.Settings.Theme);
            Assert.Equal(CloseBehavior.HideToTray, store.Settings.CloseBehavior);
            Assert.Equal('G', store.Settings.Shortcut.Key);
            Assert.Equal(OpacityPercent.Minimum, store.Settings.SessionIconOpacity.Value);
            Assert.Equal(OverlaySizePercent.Maximum, store.Settings.SessionIconSize.Value);
            Assert.Equal(OverlayIconColor.White, store.Settings.SessionIconColor);
            Assert.Null(store.MainWindowPlacement);
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void KnownModelWithUnsupportedOrNonThinkingLevel_NormalizesToCatalogRule()
    {
        var filePath = CreateTempSettingsPath(out var tempDir);
        try
        {
            File.WriteAllText(
                filePath,
                """
                {
                  "SchemaVersion": 1,
                  "SelectedModelId": "example-b-guided",
                  "ExtendedThinkingLevel": "High"
                }
                """);

            using var nonThinkingJson = new JsonFileUserPreferencesStore(filePath, TimeSpan.Zero);
            var nonThinkingStore = new MockUiStateStore(nonThinkingJson);
            Assert.Equal("example-provider-b/example-b-guided", nonThinkingStore.Settings.SelectedModelId);
            Assert.Null(nonThinkingStore.Settings.ExtendedThinkingLevel);

            File.WriteAllText(
                filePath,
                """
                {
                  "SchemaVersion": 1,
                  "SelectedModelId": "example-a-guided",
                  "ExtendedThinkingLevel": "Bogus"
                }
                """);

            using var adjustableJson = new JsonFileUserPreferencesStore(filePath, TimeSpan.Zero);
            var adjustableStore = new MockUiStateStore(adjustableJson);
            Assert.Equal("example-provider-a/example-a-guided", adjustableStore.Settings.SelectedModelId);
            Assert.Equal(ExtendedThinkingLevel.Low, adjustableStore.Settings.ExtendedThinkingLevel);
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void DebouncedSave_CoalescesAndWritesImmediatelyOnFlush()
    {
        var filePath = CreateTempSettingsPath(out var tempDir);
        try
        {
            using var jsonStore = new JsonFileUserPreferencesStore(filePath, TimeSpan.FromSeconds(10));
            var store = new MockUiStateStore(jsonStore);

            store.SetSessionIconOpacity(55);
            store.SetSessionIconOpacity(72);
            store.SetSessionIconSize(125);
            store.SetTheme(AppearanceTheme.Light);

            // Long debounce hasn't fired yet; Flush writes final coalesced snapshot immediately and atomically.
            Assert.False(File.Exists(filePath));
            store.FlushPreferences();

            Assert.True(File.Exists(filePath));
            Assert.False(File.Exists(filePath + ".tmp"));

            using var doc = JsonDocument.Parse(File.ReadAllText(filePath));
            Assert.Equal(72, doc.RootElement.GetProperty("SessionIconOpacity").GetInt32());
            Assert.Equal(125, doc.RootElement.GetProperty("SessionIconSize").GetInt32());
            Assert.Equal("Light", doc.RootElement.GetProperty("Theme").GetString());
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void Dispose_FlushesPendingDebouncedWrite_AndIsSafeOnRepeatedDisposeOrLateCalls()
    {
        var filePath = CreateTempSettingsPath(out var tempDir);
        try
        {
            var jsonStore = new JsonFileUserPreferencesStore(filePath, TimeSpan.FromSeconds(10));
            var store = new MockUiStateStore(jsonStore);

            store.SetTheme(AppearanceTheme.Dark);
            store.SetSessionIconOpacity(45);
            Assert.False(File.Exists(filePath));

            jsonStore.Dispose();

            // Dispose flushes the pending snapshot immediately and disposes the timer cleanly.
            Assert.True(File.Exists(filePath));
            using (var doc = JsonDocument.Parse(File.ReadAllText(filePath)))
            {
                Assert.Equal("Dark", doc.RootElement.GetProperty("Theme").GetString());
                Assert.Equal(45, doc.RootElement.GetProperty("SessionIconOpacity").GetInt32());
            }

            // Repeated Dispose/Flush/Save after disposal must never throw ObjectDisposedException.
            jsonStore.Save(new PersistedUserState());
            jsonStore.Flush();
            jsonStore.Dispose();
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void OffScreenAndDisconnectedMonitorPlacement_ClampsOverlayAndMainWindowToWorkingArea()
    {
        var primaryDisplay = new OverlayDisplayBounds(0, 0, 1920, 1040, 1.0d);

        // Restored overlay from a disconnected right-hand monitor clamps cleanly inside primary work area.
        var clampedOverlay = SessionOverlayWindow.ResolveInitialPosition(
            new PixelPoint(3200, 1500),
            primaryDisplay,
            sizePercent: 125); // 70px
        Assert.Equal(new PixelPoint(1920 - 70, 1040 - 70), clampedOverlay);

        // Restored main window larger than work area and on a disconnected monitor clamps size & position cleanly.
        var restored = WindowSizing.RestorePlacement(
            new WindowPlacement(3000, -400, 2600, 1500),
            workAreaX: 0,
            workAreaY: 0,
            workAreaWidthPixels: 1920,
            workAreaHeightPixels: 1040,
            scalingFactor: 1.0d,
            minWidth: 768,
            minHeight: 432);

        Assert.Equal(1920, restored.Width);
        Assert.Equal(1040, restored.Height);
        Assert.Equal(0, restored.PositionX);
        Assert.Equal(0, restored.PositionY);

        // Smaller-than-minimum saved size clamps up to minimum 768x432.
        var enlarged = WindowSizing.RestorePlacement(
            new WindowPlacement(50, 60, 400, 200),
            workAreaX: 0,
            workAreaY: 0,
            workAreaWidthPixels: 1920,
            workAreaHeightPixels: 1040,
            scalingFactor: 1.0d,
            minWidth: 768,
            minHeight: 432);
        Assert.Equal(768, enlarged.Width);
        Assert.Equal(432, enlarged.Height);
        Assert.Equal(50, enlarged.PositionX);
        Assert.Equal(60, enlarged.PositionY);
    }

    [Theory]
    [InlineData(-32000, -32000, 960, 540, WindowState.Minimized, true, false)]
    [InlineData(200, 100, 960, 540, WindowState.Minimized, true, false)]
    [InlineData(200, 100, 960, 540, WindowState.Normal, false, false)]
    [InlineData(2500, 100, 960, 540, WindowState.Normal, true, false)]
    [InlineData(-1200, 100, 960, 540, WindowState.Normal, true, false)]
    [InlineData(200, 100, 960, 540, WindowState.Normal, true, true)]
    public void ShouldPersistPlacement_RejectsMinimizedHiddenAndOffScreenBounds(
        int x,
        int y,
        double width,
        double height,
        WindowState state,
        bool isVisible,
        bool expected)
    {
        var actual = WindowSizing.ShouldPersistPlacement(
            x,
            y,
            width,
            height,
            state,
            isVisible,
            workAreaX: 0,
            workAreaY: 0,
            workAreaWidthPixels: 1920,
            workAreaHeightPixels: 1040,
            scalingFactor: 1.0d);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(SessionState.Idle, false)]
    [InlineData(SessionState.Preflight, false)]
    [InlineData(SessionState.SelectingSource, true)]
    [InlineData(SessionState.Disclosure, true)]
    [InlineData(SessionState.ReselectingSource, true)]
    [InlineData(SessionState.Connecting, false)]
    [InlineData(SessionState.Active, false)]
    [InlineData(SessionState.Interrupted, false)]
    [InlineData(SessionState.Stopping, false)]
    public void HomeViewLogic_SubduesHeroStartButtonDuringSourceSelectionAndDisclosure(
        SessionState state,
        bool expectedSubdued)
    {
        Assert.Equal(expectedSubdued, HomeViewLogic.ShouldSubdueHeroStartButton(state));
    }

    [Theory]
    [InlineData(AppearanceTheme.System, nameof(ThemeVariant.Default))]
    [InlineData(AppearanceTheme.Light, nameof(ThemeVariant.Light))]
    [InlineData(AppearanceTheme.Dark, nameof(ThemeVariant.Dark))]
    public void ThemeVariantPolicy_MapsAllAppearanceThemes(AppearanceTheme theme, string expectedVariantKey)
    {
        var mapped = ThemeVariantPolicy.ToAvaloniaVariant(theme);
        Assert.Equal(expectedVariantKey, mapped.Key.ToString());
    }
}
