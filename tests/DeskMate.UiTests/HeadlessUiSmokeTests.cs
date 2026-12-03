using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeskMate.App;
using DeskMate.App.Controls;
using DeskMate.App.Motion;
using DeskMate.App.Storage;
using DeskMate.App.Views;
using DeskMate.App.Views.Dialogs;
using DeskMate.App.Views.Installer;
using DeskMate.App.Views.Overlay;
using DeskMate.Application;
using DeskMate.Application.Audio;
using DeskMate.Application.Capture;
using DeskMate.Application.Catalog;
using DeskMate.Application.Credentials;
using DeskMate.Application.History;
using DeskMate.Application.Hotkeys;
using DeskMate.Application.Network;
using DeskMate.Application.Providers;
using DeskMate.Application.Session;
using DeskMate.Application.Updates;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using DeskMate.Domain.Updates;
using System.Net;
using System.Runtime.CompilerServices;
using Xunit;

namespace DeskMate.UiTests;

public sealed class HeadlessUiSmokeTests
{
    [AvaloniaFact]
    public async Task HomeLivePromptEnterSendsOnlyWithoutModifiersAndReturnsFocus()
    {
        using var state = new MockUiStateStore();
        var model = Assert.IsType<ModelCatalogEntry>(state.FindInstalledModel("example-b-guided"));
        state.SetDefaultModelFromSettings(model.QualifiedId);
        state.SelectCaptureSourceFromCapturePage(CaptureSource.FullScreen);
        Assert.True(state.SaveProviderCredential(model.ProviderId!, "test-key", out _));
        state.MarkModelDisclosureAcknowledged(model.QualifiedId);

        var scope = new CaptureScopeGuard();
        var coordinator = new MockSessionCoordinator(state, scope);
        await using var screen = new MockScreenCaptureService(scope);
        using var microphone = new MockAudioCaptureService();
        using var playback = new MockAudioPlaybackService();
        var registry = new ModelProtocolAdapterRegistry();
        registry.Register(new MockLiveUiAdapter());
        var home = new HomeView();
        home.Initialize(state, sessionCoordinator: coordinator, screenCapture: screen, usesLiveCapture: true,
            protocolAdapters: registry, audioPlayback: playback, audioCapture: microphone);
        var window = new Window { Content = home, Width = 960, Height = 700 };
        var token = TestContext.Current.CancellationToken;
        try
        {
            window.Show();
            home.FindControl<Button>("StartSessionButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            while (home.CurrentSessionState != SessionState.Active)
            {
                await Task.Delay(30, deadline.Token);
            }

            var prompt = home.FindControl<TextBox>("LivePromptInput")!;
            var mic = home.FindControl<Button>("LiveMicrophoneButton")!;
            Assert.Equal("Unmute microphone", mic.Content);
            Assert.Equal(0, microphone.StartAttempts);
            mic.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Mute microphone", mic.Content);

            prompt.Text = "  keyboard question  ";
            Assert.True(prompt.Focus());
            PressKey(window, Key.Enter, RawInputModifiers.Shift, PhysicalKey.Enter);
            Assert.Equal("  keyboard question  ", prompt.Text);
            PressKey(window, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter);
            Assert.True(string.IsNullOrEmpty(prompt.Text));
            Assert.True(prompt.IsFocused);

            var reply = home.FindControl<TextBlock>("LiveReplyText")!;
            while (string.IsNullOrEmpty(reply.Text))
            {
                await Task.Delay(30, deadline.Token);
            }

            Assert.Contains("prompt (17 chars)", reply.Text);
        }
        finally
        {
            home.ForceEndSessionOnExit();
            home.DisposeOnShellClosed();
            window.Close();
        }

        Assert.False(microphone.IsCapturing);
        Assert.False(playback.IsPlaying);
    }

    [AvaloniaTheory]
    [InlineData(false, true, true, null, 0, false)]
    [InlineData(true, true, true, null, 1, true)]
    [InlineData(true, false, true, null, 0, false)]
    [InlineData(true, true, true, "Windows denied microphone access.", 1, false)]
    [InlineData(true, true, false, "Microphone unavailable.", 0, false)]
    public async Task Home_DefaultMicrophonePreferenceAppliesOnlyAfterActivation(
        bool defaultOn, bool modelSupportsAudio, bool deviceSupported, string? failure, int attempts, bool microphoneOn)
    {
        using var state = new MockUiStateStore();
        var model = Assert.IsType<ModelCatalogEntry>(state.FindInstalledModel(
            modelSupportsAudio ? "example-b-guided" : "example-a-guided"));
        var provider = Assert.Single(state.Providers, provider => provider.Id == model.ProviderId);
        state.SetDefaultModelFromSettings(model.QualifiedId);
        state.SelectCaptureSourceFromCapturePage(CaptureSource.FullScreen);
        Assert.True(state.SaveProviderCredential(provider.Id, "test-key", out _));
        state.MarkModelDisclosureAcknowledged(model.QualifiedId);

        var scope = new CaptureScopeGuard();
        var coordinator = new MockSessionCoordinator(state, scope);
        await using var screen = new MockScreenCaptureService(scope);
        using var microphone = new MockAudioCaptureService(deviceSupported, failure);
        using var playback = new MockAudioPlaybackService();
        var client = new DelayedLiveUiClient();
        var registry = new ModelProtocolAdapterRegistry();
        registry.Register(new MockLiveUiAdapter(provider.ProtocolAdapter, client));
        var home = new HomeView();
        home.Initialize(state, sessionCoordinator: coordinator, screenCapture: screen, usesLiveCapture: true,
            protocolAdapters: registry, audioPlayback: playback, audioCapture: microphone);
        var window = new Window { Content = home, Width = 960, Height = 700 };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));

        try
        {
            window.Show();
            state.SetDefaultMicrophoneOn(defaultOn);
            Assert.Equal(SessionState.Idle, home.CurrentSessionState);
            Assert.Equal(0, microphone.StartAttempts);

            home.FindControl<Button>("StartSessionButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await client.ConnectionStarted.Task.WaitAsync(deadline.Token);
            Assert.Equal(SessionState.Connecting, home.CurrentSessionState);
            Assert.Equal(0, microphone.StartAttempts);
            Assert.False(microphone.IsCapturing);

            client.AllowConnection.TrySetResult();
            var activeDetails = home.FindControl<TextBlock>("ActiveStateDetails")!;
            while (home.CurrentSessionState != SessionState.Active || !activeDetails.IsVisible)
            {
                await Task.Delay(10, deadline.Token);
            }

            var toggle = home.FindControl<Button>("LiveMicrophoneButton")!;
            var notice = home.FindControl<TextBlock>("LiveAudioNotice")!;
            Assert.Equal(attempts, microphone.StartAttempts);
            Assert.Equal(microphoneOn, microphone.IsCapturing);
            Assert.Equal(modelSupportsAudio && deviceSupported, toggle.IsVisible);
            Assert.Equal(microphoneOn ? "Mute microphone" : "Unmute microphone", toggle.Content);
            Assert.Equal(failure is not null, notice.IsVisible);
            Assert.Contains(microphoneOn ? "Microphone On" : "Microphone Off", activeDetails.Text);
            if (failure is not null)
            {
                Assert.Contains(failure, notice.Text);
                Assert.True(screen.IsCapturing);
            }

            if (microphoneOn)
            {
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(microphone.IsCapturing);
                Assert.True(state.Settings.DefaultMicrophoneOn);
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(microphone.IsCapturing);
            }

            Assert.True(home.StopSessionFromShell());
            Assert.Equal(SessionState.Stopping, home.CurrentSessionState);
            Assert.False(microphone.IsCapturing);
            Assert.Equal(defaultOn, state.Settings.DefaultMicrophoneOn);
        }
        finally
        {
            client.AllowConnection.TrySetResult();
            home.ForceEndSessionOnExit();
            home.DisposeOnShellClosed();
            window.Close();
        }

        Assert.False(microphone.IsCapturing);
    }

    private sealed class MockLiveUiAdapter(string adapterId = "example-live-bidi", IModelSessionClient? client = null)
        : IModelProtocolAdapter
    {
        public string AdapterId => adapterId;
        public bool IsLive => true;
        public bool SupportsLiveAudio => true;
        public bool SupportsScreenFrames => true;
        public bool SupportsExtendedThinking => true;
        public bool CanHandle(ProviderCatalogEntry provider, ModelCatalogEntry model) => provider.ProtocolAdapter == AdapterId;
        public IModelSessionClient CreateSessionClient() => client ?? new MockModelSessionClient();
    }

    private sealed class DelayedLiveUiClient : IModelSessionClient
    {
        private readonly MockModelSessionClient _client = new();

        public TaskCompletionSource ConnectionStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AllowConnection { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ModelInteractionStatus InteractionStatus => _client.InteractionStatus;

        public async Task ConnectAsync(ModelSessionStartRequest request, CancellationToken cancellationToken = default)
        {
            ConnectionStarted.TrySetResult();
            await AllowConnection.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            await _client.ConnectAsync(request, cancellationToken).ConfigureAwait(false);
        }

        public Task SendTextAsync(string text, bool interruptActiveGeneration = false, CancellationToken cancellationToken = default) =>
            _client.SendTextAsync(text, interruptActiveGeneration, cancellationToken);

        public Task SendScreenFrameAsync(ReadOnlyMemory<byte> encodedImage, string mimeType, CancellationToken cancellationToken = default) =>
            _client.SendScreenFrameAsync(encodedImage, mimeType, cancellationToken);

        public Task SendAudioChunkAsync(ReadOnlyMemory<byte> pcmBytes, string mimeType, CancellationToken cancellationToken = default) =>
            _client.SendAudioChunkAsync(pcmBytes, mimeType, cancellationToken);

        public IAsyncEnumerable<ModelSessionEvent> ReceiveEventsAsync(CancellationToken cancellationToken = default) =>
            _client.ReceiveEventsAsync(cancellationToken);

        public Task DisconnectAsync(CancellationToken cancellationToken = default) => _client.DisconnectAsync(cancellationToken);
        public ValueTask DisposeAsync() => _client.DisposeAsync();
    }

    [AvaloniaFact]
    public void ProviderDisclosureDialog_LocalTestingIdentifiesLiveSharingAndProviderTerms()
    {
        var dialog = new ProviderDisclosureDialog(new ProviderDisclosureContext(
            "test-provider", "Test provider (local testing)", "test-model", "Test model",
            CaptureSource.FullScreen, false, "Unverified", "https://example.com/current-terms",
            IsLocalTesting: true, ProviderDataUse: "Paid requests can incur charges."));

        Assert.Contains("Live API", dialog.FindControl<TextBlock>("RecipientText")!.Text);
        Assert.Contains("Windows Main monitor", dialog.FindControl<TextBlock>("SourceText")!.Text);
        Assert.Equal("Microphone audio: Off", dialog.FindControl<TextBlock>("MicrophoneText")!.Text);
        var sharing = dialog.FindControl<TextBlock>("ContentSharingText")!.Text;
        Assert.Contains("sends JPEG frames", sharing);
        Assert.Contains("Start sessions with microphone on", sharing);
        Assert.Contains("incur charges", dialog.FindControl<TextBlock>("ProviderDataUseText")!.Text);
        Assert.Equal("Open provider terms and data-use policy ↗", dialog.FindControl<Button>("TermsLinkButton")!.Content);
        dialog.Close();
    }

    [AvaloniaFact]
    public void ApiKeySetupDialog_ShowsPreviewCredentialStatus()
    {
        using var store = new MockUiStateStore();
        Assert.True(store.SaveProviderCredential("example-provider-a", "sample-key", out _));
        var dialog = new ApiKeySetupDialog(store);
        try
        {
            dialog.Show();
            Dispatcher.UIThread.RunJobs();
            var providers = dialog.FindControl<StackPanel>("ConfiguredProvidersList")!;
            Assert.Contains(providers.GetVisualDescendants().OfType<TextBlock>(),
                block => block.Text == "Configured (preview · in-memory only)");
            Assert.DoesNotContain(dialog.GetVisualDescendants().OfType<TextBlock>(),
                block => block.Text?.Contains("DeskMate stores this key", StringComparison.Ordinal) == true);
        }
        finally
        {
            dialog.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void ApiKeySetupDialog_SavesTrimmedInputAndClearsDraftWhenSavingAndClosing()
    {
        using var store = new MockUiStateStore();
        var dialog = new ApiKeySetupDialog(store);
        try
        {
            dialog.Show();
            Dispatcher.UIThread.RunJobs();
            var input = dialog.FindControl<TextBox>("ApiKeyInput")!;
            dialog.FindControl<Button>("EmptyAddApiKeyButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var keyHelp = Assert.Single(dialog.GetVisualDescendants().OfType<HyperlinkButton>(),
                button => Equals(button.Content, "About API keys and billing"));
            Assert.True(keyHelp.IsEffectivelyVisible);
            Assert.Equal(AppLinks.CredentialGuideUri, keyHelp.NavigateUri);
            input.Text = "  sample-key  ";
            dialog.FindControl<Button>("SaveButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Assert.True(string.IsNullOrEmpty(input.Text));
            Assert.True(store.TryGetProviderSecret("example-provider-a", out var saved));
            Assert.Equal("sample-key", saved);

            var providers = dialog.FindControl<StackPanel>("ConfiguredProvidersList")!;
            var remove = Assert.Single(providers.GetVisualDescendants().OfType<Button>(), button => Equals(button.Content, "Remove"));
            remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(store.HasConfiguredCredential("example-provider-a"));
            Assert.Empty(providers.Children);

            dialog.FindControl<Button>("EmptyAddApiKeyButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            input.Text = "discarded-draft";
            dialog.Close();
            Assert.True(string.IsNullOrEmpty(input.Text));
            Assert.Empty(store.ConfiguredCredentials);
        }
        finally
        {
            dialog.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task FailedDisclosureWrite_ShowsNonBlockingWarningAfterTheModalCloses()
    {
        var directory = Directory.CreateTempSubdirectory("DeskMatePreferencesUi-").FullName;
        try
        {
            var blockedParent = System.IO.Path.Combine(directory, "occupied");
            File.WriteAllText(blockedParent, "sentinel");
            var preferences = new JsonFileUserPreferencesStore(System.IO.Path.Combine(blockedParent, "settings.json"), TimeSpan.FromHours(1));
            using var services = new AppServices(
                preferencesStore: preferences,
                modelCatalogService: new DeskMate.Application.Catalog.MockModelCatalogService(TimeSpan.Zero),
                updateCheckService: new DeskMate.Application.Updates.MockUpdateCheckService(TimeSpan.Zero),
                globalHotkeyService: NullGlobalHotkeyService.Instance,
                credentialVault: new InMemoryCredentialVault(),
                historyRepository: new InMemoryHistoryRepository(),
                screenCaptureService: new MockScreenCaptureService(new CaptureScopeGuard()));
            var window = new MainWindow(services);
            try
            {
                window.Show();
                var dialog = new Window();
                var modal = window.ShowModalDialogAsync<bool>(_ => dialog, suppressedResult: false);
                var toast = window.FindControl<Border>("ToastOverlay")!;
                services.SharedState.MarkModelDisclosureAcknowledged("example-a-guided");
                Dispatcher.UIThread.RunJobs();
                Assert.False(toast.IsVisible);

                dialog.Close(true);
                Assert.True(await modal);
                Dispatcher.UIThread.RunJobs();
                Assert.True(toast.IsVisible);
                Assert.Contains("warning", toast.Classes);
                Assert.Equal("Couldn't save settings. Recent changes may be lost after restart.",
                    window.FindControl<TextBlock>("ToastTextBlock")!.Text);
                Assert.True(window.IsEnabled);
            }
            finally
            {
                window.ActiveModalWindow?.Close();
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaFact]
    public void MainWindow_RendersLightAndDarkThemes_WithExpectedBrushes()
    {
        var app = Avalonia.Application.Current ?? throw new InvalidOperationException("Avalonia application is not initialized.");
        var originalTheme = app.RequestedThemeVariant;
        var window = new MainWindow();

        try
        {
            app.RequestedThemeVariant = ThemeVariant.Light;
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var lightFrame = window.CaptureRenderedFrame();
            Assert.NotNull(lightFrame);
            Assert.Equal(WindowTransparencyLevel.None, Assert.Single(window.TransparencyLevelHint));
            Assert.Equal(Color.Parse("#F3F5F8"), Assert.IsAssignableFrom<ISolidColorBrush>(window.Background).Color);
            Assert.True(window.TryFindResource("WindowSurfaceBrush", window.ActualThemeVariant, out var lightWindowResource));
            Assert.IsAssignableFrom<LinearGradientBrush>(lightWindowResource);
            var lightSurface = ResolveBrushColor(window, "CardSurfaceBrush");
            var lightInk = ResolveBrushColor(window, "PrimaryTextBrush");

            app.RequestedThemeVariant = ThemeVariant.Dark;
            Dispatcher.UIThread.RunJobs();

            var darkFrame = window.CaptureRenderedFrame();
            Assert.NotNull(darkFrame);
            Assert.Equal(Color.Parse("#17191E"), Assert.IsAssignableFrom<ISolidColorBrush>(window.Background).Color);
            Assert.True(window.TryFindResource("WindowSurfaceBrush", window.ActualThemeVariant, out var darkWindowResource));
            Assert.IsAssignableFrom<ISolidColorBrush>(darkWindowResource);
            var darkSurface = ResolveBrushColor(window, "CardSurfaceBrush");
            var darkInk = ResolveBrushColor(window, "PrimaryTextBrush");

            Assert.NotEqual(lightSurface, darkSurface);
            Assert.NotEqual(lightInk, darkInk);
        }
        finally
        {
            app.RequestedThemeVariant = originalTheme;
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void MainWindow_KeyboardShortcuts_NavigateAllSixViewsAndHistoryBack()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var pageContent = window.FindControl<ContentControl>("PageContent")!;
            Assert.IsType<HomeView>(pageContent.Content);

            PressKey(window, Key.D2, RawInputModifiers.Control, PhysicalKey.Digit2);
            Assert.IsType<ModelView>(pageContent.Content);

            PressKey(window, Key.D3, RawInputModifiers.Control, PhysicalKey.Digit3);
            Assert.IsType<CaptureView>(pageContent.Content);

            PressKey(window, Key.D4, RawInputModifiers.Control, PhysicalKey.Digit4);
            Assert.IsType<HistoryView>(pageContent.Content);

            PressKey(window, Key.D5, RawInputModifiers.Control, PhysicalKey.Digit5);
            Assert.IsType<SettingsView>(pageContent.Content);

            PressKey(window, Key.D6, RawInputModifiers.Control, PhysicalKey.Digit6);
            Assert.IsType<AboutView>(pageContent.Content);

            PressKey(window, Key.D1, RawInputModifiers.Control, PhysicalKey.Digit1);
            Assert.IsType<HomeView>(pageContent.Content);

            PressKey(window, Key.OemComma, RawInputModifiers.Control, PhysicalKey.Comma);
            Assert.IsType<SettingsView>(pageContent.Content);

            // Alt+Left navigates back through NavigationHistory (Settings -> Home -> About).
            PressKey(window, Key.Left, RawInputModifiers.Alt, PhysicalKey.ArrowLeft);
            Assert.IsType<HomeView>(pageContent.Content);

            PressKey(window, Key.Left, RawInputModifiers.Alt, PhysicalKey.ArrowLeft);
            Assert.IsType<AboutView>(pageContent.Content);
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void SettingsView_ComboBoxes_OpenAndResolveThemedResourcesInLightAndDark()
    {
        var app = Avalonia.Application.Current ?? throw new InvalidOperationException("Avalonia application is not initialized.");
        var originalTheme = app.RequestedThemeVariant;
        var window = new MainWindow();

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            PressKey(window, Key.D5, RawInputModifiers.Control, PhysicalKey.Digit5);
            var settingsView = Assert.IsType<SettingsView>(window.FindControl<ContentControl>("PageContent")!.Content);

            var closeSelector = settingsView.FindControl<ComboBox>("CloseBehaviorSelector")!;
            var modelSelector = settingsView.FindControl<ComboBox>("DefaultModelSelector")!;
            var captureSelector = settingsView.FindControl<ComboBox>("DefaultCaptureSelector")!;

            Assert.Equal(2, closeSelector.Items.Count);
            Assert.Equal(2, captureSelector.Items.Count);
            Assert.True(modelSelector.Items.Count >= 2);

            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                app.RequestedThemeVariant = theme;
                Dispatcher.UIThread.RunJobs();

                foreach (var selector in new[] { closeSelector, modelSelector, captureSelector })
                {
                    selector.IsDropDownOpen = true;
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(selector.IsDropDownOpen);

                    _ = ResolveBrushColor(settingsView, "PopupBackground");
                    _ = ResolveBrushColor(settingsView, "PopupBorderBrush");
                    _ = ResolveBrushColor(settingsView, "PrimaryTextBrush");

                    selector.IsDropDownOpen = false;
                    Dispatcher.UIThread.RunJobs();
                }
            }
        }
        finally
        {
            app.RequestedThemeVariant = originalTheme;
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void MainWindow_Escape_DismissesOpenSettingsComboBox()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            PressKey(window, Key.OemComma, RawInputModifiers.Control, PhysicalKey.Comma);
            var settingsView = Assert.IsType<SettingsView>(window.FindControl<ContentControl>("PageContent")!.Content);
            var closeSelector = settingsView.FindControl<ComboBox>("CloseBehaviorSelector")!;

            closeSelector.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(closeSelector.IsDropDownOpen);

            PressKey(window, Key.Escape, RawInputModifiers.None, PhysicalKey.Escape);
            Assert.False(closeSelector.IsDropDownOpen);
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void MainWindow_Escape_ClosesOpenHistoryInspector()
    {
        using var store = CreatePopulatedHistoryStore();
        var window = new MainWindow(store);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            PressKey(window, Key.D4, RawInputModifiers.Control, PhysicalKey.Digit4);
            var historyView = Assert.IsType<HistoryView>(window.FindControl<ContentControl>("PageContent")!.Content);

            // Saved history opens full-width with no inspector close button rendered.
            Assert.Null(FindCloseDetailsButton(historyView));

            var firstRow = historyView.GetVisualDescendants()
                .OfType<Button>()
                .First(button => button.Classes.Contains("history-row"));
            firstRow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.NotNull(FindCloseDetailsButton(historyView));

            PressKey(window, Key.Escape, RawInputModifiers.None, PhysicalKey.Escape);
            Assert.Null(FindCloseDetailsButton(historyView));
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void InstallerWindow_MissingTermsBlocksAcceptanceEvenWhenInvokedDirectly()
    {
        var directory = Directory.CreateTempSubdirectory("DeskMateInstallerMissingTerms-").FullName;
        var installer = new InstallerWindow(MockModelCatalog.Providers, directory);
        try
        {
            installer.Show();
            var primary = installer.FindControl<Button>("PrimaryButton")!;
            primary.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Contains(installer.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == "Terms unavailable");
            Assert.False(primary.IsEnabled);
            Assert.True(installer.FindControl<Button>("DeclineButton")!.IsEnabled);
            primary.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(installer.MockTermsAccepted);
            Assert.False(installer.MockAgeConfirmed);
            Assert.Equal("I Accept", primary.Content);
        }
        finally
        {
            installer.Close();
            Directory.Delete(directory, recursive: true);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void InstallerWindow_ClearsMaskedDraftOnContinueBackEscapeAndClose()
    {
        var directory = Directory.CreateTempSubdirectory("DeskMateInstallerDraft-").FullName;
        File.WriteAllText(System.IO.Path.Combine(directory, "TERMS.md"), "# Terms fixture\n\nRead these test terms.");
        var installer = new InstallerWindow(MockModelCatalog.Providers, directory);
        try
        {
            installer.Show();
            var primary = installer.FindControl<Button>("PrimaryButton")!;
            var back = installer.FindControl<Button>("BackButton")!;
            Click(primary);
            Assert.True(primary.IsEnabled);
            Click(primary);
            Assert.True(installer.MockTermsAccepted);
            Assert.True(installer.MockAgeConfirmed);
            Click(primary);

            var draft = EnterSample();
            Click(primary);
            Assert.True(string.IsNullOrEmpty(draft.Text));
            Click(back);
            draft = EnterSample();
            Click(back);
            Assert.True(string.IsNullOrEmpty(draft.Text));
            Click(primary);

            draft = EnterSample();
            PressKey(installer, Key.Escape, RawInputModifiers.None, PhysicalKey.Escape);
            Assert.True(string.IsNullOrEmpty(draft.Text));
            Click(primary);

            draft = EnterSample();
            installer.Close();
            Assert.True(string.IsNullOrEmpty(draft.Text));
        }
        finally
        {
            if (installer.IsVisible)
            {
                installer.Close();
            }

            Directory.Delete(directory, recursive: true);
            Dispatcher.UIThread.RunJobs();
        }

        static void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }

        TextBox EnterSample()
        {
            var input = Assert.Single(installer.GetVisualDescendants().OfType<TextBox>(),
                box => box.PasswordChar != '\0');
            Assert.True(string.IsNullOrEmpty(input.Text));
            Assert.False(input.IsUndoEnabled);
            input.Text = "sample-preview-key";
            return input;
        }
    }

    [AvaloniaFact]
    public void InstallerWindow_MountsLightAndDarkThemes_AndResolvesLogoBrushes()
    {
        var app = Avalonia.Application.Current ?? throw new InvalidOperationException("Avalonia application is not initialized.");
        var originalTheme = app.RequestedThemeVariant;
        var installer = new InstallerWindow();

        try
        {
            app.RequestedThemeVariant = ThemeVariant.Light;
            installer.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.NotNull(installer.CaptureRenderedFrame());
            Assert.Equal(Color.Parse("#000000"), ResolveBrushColor(installer, "DeskMateMarkOuterBrush"));
            Assert.Equal(Color.Parse("#FFFFFF"), ResolveBrushColor(installer, "DeskMateMarkEyeBrush"));

            app.RequestedThemeVariant = ThemeVariant.Dark;
            Dispatcher.UIThread.RunJobs();

            Assert.NotNull(installer.CaptureRenderedFrame());
            Assert.Equal(Color.Parse("#FFFFFF"), ResolveBrushColor(installer, "DeskMateMarkOuterBrush"));
            Assert.Equal(Color.Parse("#000000"), ResolveBrushColor(installer, "DeskMateMarkEyeBrush"));

            var markPaths = installer.GetVisualDescendants().OfType<Canvas>()
                .Where(canvas => (int)canvas.Width == 11000 && (int)canvas.Height == 8500)
                .SelectMany(canvas => canvas.Children.OfType<Avalonia.Controls.Shapes.Path>())
                .ToArray();
            Assert.Equal(3, markPaths.Length);
            Assert.Equal(Color.Parse("#FFFFFF"), Assert.IsAssignableFrom<ISolidColorBrush>(markPaths[0].Fill).Color);
            Assert.Equal(Color.Parse("#000000"), Assert.IsAssignableFrom<ISolidColorBrush>(markPaths[1].Fill).Color);
        }
        finally
        {
            app.RequestedThemeVariant = originalTheme;
            installer.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void SessionIconSettingsDialog_LiveBindings_ClampOpacityAndSize()
    {
        var store = new MockUiStateStore();
        var dialog = new SessionIconSettingsDialog(store, ownerWindow: null);

        try
        {
            dialog.Show();
            Dispatcher.UIThread.RunJobs();

            var opacitySlider = dialog.FindControl<Slider>("OpacitySlider")!;
            var opacityText = dialog.FindControl<TextBlock>("OpacityValueText")!;
            var sizeSlider = dialog.FindControl<Slider>("SizeSlider")!;
            var sizeText = dialog.FindControl<TextBlock>("SizeValueText")!;

            opacitySlider.Value = 3;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(10, opacitySlider.Value);
            Assert.Equal(10, store.Settings.SessionIconOpacity.Value);
            Assert.Equal("10%", opacityText.Text);

            sizeSlider.Value = 50;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(75, sizeSlider.Value);
            Assert.Equal(75, store.Settings.SessionIconSize.Value);
            Assert.Equal("75%", sizeText.Text);

            sizeSlider.Value = 200;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(150, sizeSlider.Value);
            Assert.Equal(150, store.Settings.SessionIconSize.Value);
            Assert.Equal("150%", sizeText.Text);
        }
        finally
        {
            dialog.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void SessionOverlayWindow_RightClick_DoesNotDragOrAlterSavedPosition()
    {
        var store = new MockUiStateStore();
        store.SetSessionOverlayPosition(320, 140);
        var expectedSavedPosition = store.SessionOverlayPosition;
        var overlay = new SessionOverlayWindow(owner: null, isTemporaryPreview: true, stateStore: store);
        var dragStarted = false;
        var dragCompleted = false;
        overlay.DragStarted += (_, _) => dragStarted = true;
        overlay.DragCompleted += (_, _) => dragCompleted = true;

        try
        {
            overlay.Show();
            Dispatcher.UIThread.RunJobs();
            var initialPosition = overlay.Position;

            overlay.MouseDown(new Point(28, 28), MouseButton.Right, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            overlay.MouseUp(new Point(28, 28), MouseButton.Right, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.False(dragStarted);
            Assert.False(dragCompleted);
            Assert.Equal(initialPosition, overlay.Position);
            Assert.Equal(expectedSavedPosition, store.SessionOverlayPosition);
        }
        finally
        {
            overlay.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void SessionOverlayWindow_ContextMenu_ResolvesLightAndDarkThemes_OpenRestore_AndEscapeDismissal()
    {
        var app = Avalonia.Application.Current ?? throw new InvalidOperationException("Avalonia application is not initialized.");
        var originalTheme = app.RequestedThemeVariant;
        var mainWindow = new MainWindow();
        var overlay = new SessionOverlayWindow(mainWindow, isTemporaryPreview: true);

        try
        {
            mainWindow.Show();
            overlay.Show();
            Dispatcher.UIThread.RunJobs();

            var tile = overlay.FindControl<Border>("OverlayTile")!;
            var menu = Assert.IsType<ContextMenu>(tile.ContextMenu);
            Assert.Equal(4, menu.Items.Count);
            var openItem = Assert.IsType<MenuItem>(menu.Items[0]);
            var stopItem = Assert.IsType<MenuItem>(menu.Items[1]);
            Assert.IsType<Separator>(menu.Items[2]);
            var closeItem = Assert.IsType<MenuItem>(menu.Items[3]);

            Assert.True(openItem.IsEnabled);
            Assert.False(stopItem.IsEnabled);
            Assert.True(closeItem.IsEnabled);

            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                app.RequestedThemeVariant = theme;
                Dispatcher.UIThread.RunJobs();

                menu.Open(tile);
                Dispatcher.UIThread.RunJobs();
                Assert.True(menu.IsOpen);
                Assert.True(overlay.IsContextMenuOpen);

                _ = ResolveBrushColor(menu, "PopupBackground");
                _ = ResolveBrushColor(menu, "PopupBorderBrush");
                _ = ResolveBrushColor(menu, "PrimaryTextBrush");
                _ = ResolveBrushColor(menu, "HoverCardSurfaceBrush");
                _ = ResolveBrushColor(menu, "AccessibleTertiaryTextBrush");
                _ = ResolveBrushColor(menu, "DangerHoverSurfaceBrush");
                _ = ResolveBrushColor(menu, "DangerHoverTextBrush");

                PressKey(TopLevel.GetTopLevel(menu) ?? overlay, Key.Escape, RawInputModifiers.None, PhysicalKey.Escape);
                Assert.False(overlay.IsContextMenuOpen);
            }

            // Right-click on the overlay must open ContextMenu reliably without dragging.
            overlay.MouseDown(new Point(28, 28), MouseButton.Right, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            overlay.MouseUp(new Point(28, 28), MouseButton.Right, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(overlay.IsContextMenuOpen);
            PressKey(TopLevel.GetTopLevel(menu) ?? overlay, Key.Escape, RawInputModifiers.None, PhysicalKey.Escape);
            Assert.False(overlay.IsContextMenuOpen);

            // Clicking "Open DeskMate" restores a hidden/minimized MainWindow via the shared shell handler.
            mainWindow.WindowState = WindowState.Minimized;
            mainWindow.Hide();
            Dispatcher.UIThread.RunJobs();
            Assert.False(mainWindow.IsVisible);

            menu.Open(tile);
            Dispatcher.UIThread.RunJobs();
            openItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.True(mainWindow.IsVisible);
            Assert.Equal(WindowState.Normal, mainWindow.WindowState);
            Assert.False(overlay.IsContextMenuOpen);
        }
        finally
        {
            app.RequestedThemeVariant = originalTheme;
            overlay.Close();
            mainWindow.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void SessionOverlayWindow_ContextMenu_ActiveSession_EnablesStopAndInvokesSharedStopAndClose()
    {
        var store = new MockUiStateStore();
        store.SetCloseBehavior(DeskMate.Domain.CloseBehavior.HideToTray);
        var coordinator = new DeskMate.Application.Session.MockSessionCoordinator(store);
        coordinator.PreviewActive(
            "example-a-guided",
            DeskMate.Domain.CaptureSource.Window,
            microphoneEnabled: false,
            DateTimeOffset.UtcNow.AddSeconds(-5));

        var host = new HeadlessTestShellHost(coordinator);
        var shellActions = new DesktopShellActionHandler(host);
        var overlay = new SessionOverlayWindow(owner: null, isTemporaryPreview: false, stateStore: store, shellActions: shellActions);
        host.AttachOverlay(overlay);

        try
        {
            overlay.Show();
            Dispatcher.UIThread.RunJobs();

            var tile = overlay.FindControl<Border>("OverlayTile")!;
            var menu = Assert.IsType<ContextMenu>(tile.ContextMenu);
            var stopItem = Assert.IsType<MenuItem>(menu.Items[1]);
            var closeItem = Assert.IsType<MenuItem>(menu.Items[3]);

            menu.Open(tile);
            Dispatcher.UIThread.RunJobs();
            Assert.True(stopItem.IsEnabled);

            stopItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(DeskMate.Domain.Session.SessionState.Stopping, coordinator.State);
            Assert.False(stopItem.IsEnabled);

            // Restore Active session, then trigger Close DeskMate even with HideToTray active.
            coordinator.CompleteStopping();
            coordinator.PreviewActive(
                "example-a-guided",
                DeskMate.Domain.CaptureSource.Window,
                microphoneEnabled: false,
                DateTimeOffset.UtcNow.AddSeconds(-5));
            shellActions.NotifySessionStateChanged();
            Dispatcher.UIThread.RunJobs();
            Assert.True(stopItem.IsEnabled);

            menu.Open(tile);
            Dispatcher.UIThread.RunJobs();
            closeItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.True(shellActions.IsShuttingDown);
            Assert.Equal(DeskMate.Domain.Session.SessionState.Idle, coordinator.State);
            Assert.False(overlay.IsVisible);
        }
        finally
        {
            overlay.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void SessionOverlayWindow_ZeroFlashLifecycle_RevealsOnVerifiedX64_AndFailsClosedWhenExclusionFails()
    {
        var store = new MockUiStateStore();
        store.SetSessionOverlayPosition(-9999, 99999);
        store.SetSessionIconOpacity(80);

        var verifiedOverlay = new SessionOverlayWindow(
            owner: null,
            isTemporaryPreview: false,
            stateStore: store,
            shellActions: null,
            requireCaptureExclusion: true,
            excludeOverlayOverride: _ => true,
            x64VerifiedOverride: true,
            architectureOverride: System.Runtime.InteropServices.Architecture.X64);

        var verifiedTile = verifiedOverlay.FindControl<Border>("OverlayTile")!;
        // Before Show()/Opened, Window.Opacity remains configured while the root visual stays hidden (zero-flash).
        Assert.Equal(0.8d, verifiedOverlay.Opacity, precision: 3);
        Assert.False(verifiedTile.IsVisible);
        Assert.Equal(0d, verifiedTile.Opacity);
        Assert.False(verifiedOverlay.IsCaptureExclusionVerified);
        Assert.False(verifiedOverlay.IsClosed);

        var failedOverlay = new SessionOverlayWindow(
            owner: null,
            isTemporaryPreview: false,
            stateStore: store,
            shellActions: null,
            requireCaptureExclusion: true,
            excludeOverlayOverride: _ => false,
            x64VerifiedOverride: true,
            architectureOverride: System.Runtime.InteropServices.Architecture.X64);
        var failedTile = failedOverlay.FindControl<Border>("OverlayTile")!;

        try
        {
            verifiedOverlay.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.True(verifiedOverlay.IsCaptureExclusionVerified);
            Assert.True(verifiedOverlay.IsVisible);
            Assert.False(verifiedOverlay.IsClosed);
            Assert.True(verifiedOverlay.Topmost);
            Assert.Equal(0.8d, verifiedOverlay.Opacity, precision: 3);
            Assert.True(verifiedTile.IsVisible);
            Assert.Equal(1d, verifiedTile.Opacity, precision: 3);
            Assert.True(verifiedOverlay.Position.X >= 0 && verifiedOverlay.Position.Y >= 0);

            failedOverlay.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.False(failedOverlay.IsCaptureExclusionVerified);
            Assert.False(failedTile.IsVisible);
            Assert.Equal(0d, failedTile.Opacity);
            Assert.False(failedOverlay.IsVisible);
            Assert.True(failedOverlay.IsClosed);
        }
        finally
        {
            verifiedOverlay.Close();
            failedOverlay.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void SettingsView_DefaultMicrophoneToggle_DefaultsOffAndSynchronizesWithStore()
    {
        using var store = new MockUiStateStore();
        var settingsView = new SettingsView();
        var window = new Window { Content = settingsView, Width = 960, Height = 700 };
        settingsView.Initialize(store, window);
        try
        {
            window.Show();
            var toggle = settingsView.FindControl<ToggleSwitch>("DefaultMicrophoneOnToggle")!;
            Assert.Equal("Start sessions with microphone on", AutomationProperties.GetName(toggle));
            Assert.Contains("becomes active", AutomationProperties.GetHelpText(toggle));
            Assert.False(toggle.IsChecked == true);

            toggle.IsChecked = true;
            Assert.True(store.Settings.DefaultMicrophoneOn);
            store.SetDefaultMicrophoneOn(false);
            Assert.False(toggle.IsChecked == true);

            window.Content = null;
            store.SetDefaultMicrophoneOn(true);
            Assert.False(toggle.IsChecked == true);
            window.Content = settingsView;
            Assert.True(toggle.IsChecked);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SettingsView_DeveloperToggle_DefaultsOff_AndUpdatesStoreCleanly()
    {
        var store = new MockUiStateStore();
        var window = new MainWindow(store);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var settingsView = new SettingsView();
            settingsView.Initialize(store, window);
            window.PageContent.Content = settingsView;
            Dispatcher.UIThread.RunJobs();

            var checkbox = settingsView.FindControl<CheckBox>("AllowUnsignedLocalPacksCheckBox")!;
            Assert.NotNull(checkbox);
            Assert.False(checkbox.IsChecked == true);
            Assert.False(store.Settings.AllowUnsignedLocalPacks);

            checkbox.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(store.Settings.AllowUnsignedLocalPacks);

            checkbox.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Assert.False(store.Settings.AllowUnsignedLocalPacks);
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void HomeView_SourceSelectionButtonsShareCanonicalGeometry_AndSubdueHeroStartDuringDisclosure()
    {
        var store = new MockUiStateStore();
        store.SelectModelFromModelPage("example-a-guided");
        Assert.True(store.SaveProviderCredential("example-provider-a", "sample-key", out _));

        var window = new MainWindow(store);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var homeView = Assert.IsType<HomeView>(window.FindControl<ContentControl>("PageContent")!.Content);
            var heroStart = homeView.FindControl<Button>("StartSessionButton")!;
            var cancelSource = homeView.FindControl<Button>("CancelSourceButton")!;
            var continueSource = homeView.FindControl<Border>("SourceSelectionPanel")!
                .GetVisualDescendants()
                .OfType<Button>()
                .First(button => Equals(button.Content, "Continue"));
            foreach (var button in new[] { cancelSource, continueSource })
            {
                Assert.Contains("card-action", button.Classes);
                Assert.Equal(40d, button.Height);
                Assert.Equal(40d, button.MinHeight);
                Assert.Equal(new CornerRadius(20), button.CornerRadius);
                Assert.Equal(13d, button.FontSize);
            }

            Assert.True(heroStart.IsEnabled);

            Assert.True(HomeViewLogic.ShouldSubdueHeroStartButton(DeskMate.Domain.Session.SessionState.SelectingSource));
            Assert.True(HomeViewLogic.ShouldSubdueHeroStartButton(DeskMate.Domain.Session.SessionState.Disclosure));
            Assert.True(HomeViewLogic.ShouldSubdueHeroStartButton(DeskMate.Domain.Session.SessionState.ReselectingSource));
            Assert.False(HomeViewLogic.ShouldSubdueHeroStartButton(DeskMate.Domain.Session.SessionState.Idle));

            heroStart.IsEnabled = false;
            Dispatcher.UIThread.RunJobs();
            Assert.False(heroStart.IsEnabled);

            heroStart.IsEnabled = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(heroStart.IsEnabled);
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void MainWindow_WithHydratedJsonStore_PreservesRestoredSettingsAcrossRestart()
    {
        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DeskMateUiPersist_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var filePath = System.IO.Path.Combine(tempDir, "settings.json");

        try
        {
            using (var jsonStore = new JsonFileUserPreferencesStore(filePath, TimeSpan.Zero))
            {
                var store = new MockUiStateStore(jsonStore);
                var firstWindow = new MainWindow(store);
                try
                {
                    firstWindow.Show();
                    Dispatcher.UIThread.RunJobs();

                    store.SetTheme(DeskMate.Domain.AppearanceTheme.Dark);
                    store.SetDefaultCaptureSourceFromSettings(DeskMate.Domain.CaptureSource.FullScreen);
                    store.SetCloseBehavior(DeskMate.Domain.CloseBehavior.CloseApplication);
                    store.SetSessionIconOpacity(64);
                    store.FlushPreferences();
                }
                finally
                {
                    firstWindow.Close();
                    Dispatcher.UIThread.RunJobs();
                }
            }

            using (var reloadJson = new JsonFileUserPreferencesStore(filePath, TimeSpan.Zero))
            {
                var reloadedStore = new MockUiStateStore(reloadJson);
                var secondWindow = new MainWindow(reloadedStore);
                try
                {
                    secondWindow.Show();
                    Dispatcher.UIThread.RunJobs();

                    PressKey(secondWindow, Key.D5, RawInputModifiers.Control, PhysicalKey.Digit5);
                    var settingsView = Assert.IsType<SettingsView>(secondWindow.FindControl<ContentControl>("PageContent")!.Content);
                    var closeSelector = settingsView.FindControl<ComboBox>("CloseBehaviorSelector")!;
                    var captureSelector = settingsView.FindControl<ComboBox>("DefaultCaptureSelector")!;

                    Assert.Equal(1, closeSelector.SelectedIndex);   // Close the application
                    Assert.Equal(1, captureSelector.SelectedIndex); // Capture full Screen
                    Assert.Equal(DeskMate.Domain.AppearanceTheme.Dark, reloadedStore.Settings.Theme);
                    Assert.Equal(64, reloadedStore.Settings.SessionIconOpacity.Value);
                }
                finally
                {
                    secondWindow.Close();
                    SessionOverlayWindow.CloseAllOpenOverlays();
                    Dispatcher.UIThread.RunJobs();
                }
            }
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [AvaloniaFact]
    public void MainWindow_SingleContentControl_RapidSectionSwitchesLeaveIdentityClean()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var pageContent = window.FindControl<ContentControl>("PageContent")!;
            Assert.Equal(typeof(ContentControl), pageContent.GetType());

            var initialHome = Assert.IsType<HomeView>(pageContent.Content);

            // Rapidly cycle across all six sections; single-presenter swaps detach the prior page immediately.
            PressKey(window, Key.D2, RawInputModifiers.Control, PhysicalKey.Digit2);
            var modelView = Assert.IsType<ModelView>(pageContent.Content);
            Assert.Null(TopLevel.GetTopLevel(initialHome));

            PressKey(window, Key.D3, RawInputModifiers.Control, PhysicalKey.Digit3);
            Assert.Null(TopLevel.GetTopLevel(modelView));
            PressKey(window, Key.D4, RawInputModifiers.Control, PhysicalKey.Digit4);
            PressKey(window, Key.D5, RawInputModifiers.Control, PhysicalKey.Digit5);
            PressKey(window, Key.D6, RawInputModifiers.Control, PhysicalKey.Digit6);
            PressKey(window, Key.D1, RawInputModifiers.Control, PhysicalKey.Digit1);

            Assert.IsType<HomeView>(pageContent.Content);
            var activeView = Assert.IsAssignableFrom<Control>(pageContent.Content);
            Assert.Equal(1d, activeView.Opacity);
            Assert.Null(activeView.RenderTransform);
            Assert.Null(activeView.Transitions);

            // Single ContentControl presenter leaves only one view in the visual tree, and Buttons have zero flickering BrushTransitions.
            var navTab = window.FindControl<Button>("HomeTab")!;
            Assert.Null(navTab.Transitions);
            Assert.Null(navTab.RenderTransform);
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task ModalDialogs_WithMotionWiring_PreserveDialogResultsAndClearDimOverlay()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var confirmTask = window.ShowModalBoolDialogAsync(_ => new ConfirmCloseSessionDialog());
            Dispatcher.UIThread.RunJobs();
            var confirmDialog = Assert.Single(window.OwnedWindows.OfType<ConfirmCloseSessionDialog>());
            confirmDialog.FindControl<Button>("ConfirmExitButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.True(await confirmTask);
            Assert.False(window.IsModalOpen);

            var thinkingTask = window.ShowModalDialogAsync<ExtendedThinkingLevel?>(
                _ => new ThinkingLevelDialog(ExtendedThinkingLevel.Low),
                suppressedResult: null);
            Dispatcher.UIThread.RunJobs();
            var thinkingDialog = Assert.Single(window.OwnedWindows.OfType<ThinkingLevelDialog>());
            thinkingDialog.FindControl<Button>("HighOption")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            thinkingDialog.FindControl<Button>("ApplyButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(ExtendedThinkingLevel.High, await thinkingTask);
            Assert.False(window.IsModalOpen);
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void ActivePulseStyles_AndMinimizeRestoreCycle_RenderWithoutAnimatorErrors()
    {
        var app = Avalonia.Application.Current ?? throw new InvalidOperationException("Avalonia application is not initialized.");
        var originalTheme = app.RequestedThemeVariant;
        var window = new MainWindow();
        SessionOverlayWindow? overlay = null;
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(WindowDecorations.BorderOnly, window.WindowDecorations);
            Assert.True(window.ExtendClientAreaToDecorationsHint);
            Assert.Equal(0d, window.ExtendClientAreaTitleBarHeightHint);
            Assert.False(window.CanMaximize);
            Assert.Null(window.FindControl<Border>("WindowShadowBorder"));

            var shellRoot = window.FindControl<Grid>("ShellVisualRoot")!;
            Assert.Equal(1d, shellRoot.Opacity);
            Assert.Null(shellRoot.RenderTransform);

            var minimizeButton = window.FindControl<Button>("MinimizeCaptionButton")!;
            minimizeButton.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(WindowState.Minimized, window.WindowState);
            Assert.Equal(1d, shellRoot.Opacity);
            Assert.Null(shellRoot.RenderTransform);

            window.WindowState = WindowState.Normal;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1d, shellRoot.Opacity);
            Assert.Null(shellRoot.RenderTransform);

            // Verify Border.active-pulse and Ellipse.active-pulse apply cleanly in Light & Dark without missing animators.
            PressKey(window, Key.D3, RawInputModifiers.Control, PhysicalKey.Digit3);
            var captureView = Assert.IsType<CaptureView>(window.FindControl<ContentControl>("PageContent")!.Content);
            var captureDot = captureView.FindControl<Border>("CaptureStatusDot")!;

            overlay = new SessionOverlayWindow(window, isTemporaryPreview: false);
            overlay.Show();
            Dispatcher.UIThread.RunJobs();
            var overlayDot = overlay.FindControl<Ellipse>("StatusDot")!;

            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                app.RequestedThemeVariant = theme;
                captureDot.Classes.Set("active-pulse", true);
                overlayDot.Classes.Set("active-pulse", true);
                Dispatcher.UIThread.RunJobs();
                Assert.NotNull(window.CaptureRenderedFrame());
                Assert.NotNull(overlay.CaptureRenderedFrame());
            }

            captureDot.Classes.Set("active-pulse", false);
            overlayDot.Classes.Set("active-pulse", false);
        }
        finally
        {
            app.RequestedThemeVariant = originalTheme;
            overlay?.Close();
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task WindowMotion_NonReducedOverride_HandlesConcurrentExitEnterAndPopupRegistration()
    {
        MotionPolicy.RegisterGlobalPopupMotion();

        var window = new MainWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var motionTarget = new Border();
            var exitTask = WindowMotion.AnimateExitAsync(
                motionTarget,
                MotionTokens.DialogExit,
                MotionTokens.DialogExitToTransform,
                reducedMotionOverride: false);

            Assert.True(WindowMotion.IsExitRunning(motionTarget));

            var duplicateExit = await WindowMotion.AnimateExitAsync(
                motionTarget,
                MotionTokens.DialogExit,
                MotionTokens.DialogExitToTransform,
                reducedMotionOverride: false);
            Assert.False(duplicateExit);

            var enterTask = WindowMotion.AnimateEnterAsync(
                motionTarget,
                MotionTokens.DialogEnter,
                MotionTokens.DialogEnterFromTransform,
                reducedMotionOverride: false);
            Dispatcher.UIThread.RunJobs();

            Assert.False(await exitTask);
            Assert.True(await enterTask);
            Assert.False(WindowMotion.IsExitRunning(motionTarget));
            Assert.Equal(1d, motionTarget.Opacity);
            Assert.Null(motionTarget.RenderTransform);
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void SharedGraphicsAssets_ReuseCachedInstancesAcrossRepeatedCalls()
    {
        var geometryA = LucideIcon.GetOrParseGeometry("TestShieldAlert", "M12 22s8-4 8-11V5l-8-3-8 3v6c0 7 8 11 8 11ZM12 8v4M12 16h.01");
        var geometryB = LucideIcon.GetOrParseGeometry("TestShieldAlert", "M12 22s8-4 8-11V5l-8-3-8 3v6c0 7 8 11 8 11ZM12 8v4M12 16h.01");
        Assert.Same(geometryA, geometryB);

        var firstWindow = new Window();
        var secondWindow = new Window();
        try
        {
            DeskMateWindowIcon.Apply(firstWindow);
            DeskMateWindowIcon.Apply(secondWindow);
            Assert.NotNull(firstWindow.Icon);
            Assert.Same(firstWindow.Icon, secondWindow.Icon);
        }
        finally
        {
            firstWindow.Close();
            secondWindow.Close();
        }
    }

    [AvaloniaFact]
    public void HistoryView_PopulatedList_UsesVirtualizingStackPanelInsideInternalScrollViewer()
    {
        using var store = CreatePopulatedHistoryStore();
        var window = new MainWindow(store);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            PressKey(window, Key.D4, RawInputModifiers.Control, PhysicalKey.Digit4);
            var historyView = Assert.IsType<HistoryView>(window.FindControl<ContentControl>("PageContent")!.Content);

            var itemsControl = historyView.GetVisualDescendants().OfType<ItemsControl>().Single();
            Assert.IsType<VirtualizingStackPanel>(itemsControl.ItemsPanelRoot);

            // Confirm Up/Down keyboard traversal continues working with VirtualizingStackPanel.
            var firstRow = historyView.GetVisualDescendants().OfType<Button>().First(button => button.Classes.Contains("history-row"));
            firstRow.Focus();
            Dispatcher.UIThread.RunJobs();
            PressKey(window, Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown);

            var secondRow = historyView.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("history-row")).Skip(1).First();
            Assert.True(secondRow.IsFocused);
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void HistoryUpdatesVisibleRowsAndHomeActivityAndHydratesOnRestart()
    {
        var directory = Directory.CreateTempSubdirectory("DeskMateHistoryUi-");
        try
        {
            var path = System.IO.Path.Combine(directory.FullName, "history.db");
            var now = DateTimeOffset.UtcNow;
            var record = MockHistory.Records[0] with
            {
                StartedAtUtc = now.AddMinutes(-2), EndedAtUtc = now,
                Events = [new(now.AddMinutes(-2), HistoryLifecycleKind.SessionActivated), new(now, HistoryLifecycleKind.SessionEnded)]
            };
            using (var store = new MockUiStateStore(NullUserPreferencesStore.Instance, catalogService: null,
                       historyRepository: new SqliteHistoryRepository(path)))
            {
                var window = new MainWindow(store);
                try
                {
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    var page = window.FindControl<ContentControl>("PageContent")!;
                    var home = Assert.IsType<HomeView>(page.Content);
                    var recent = home.FindControl<TextBlock>("HomeRecentHint")!;
                    Assert.Equal("No sessions yet", recent.Text);
                    Assert.True(store.RecordCompletedSession(record, now));
                    Assert.Equal("1 saved session", recent.Text);

                    PressKey(window, Key.D4, RawInputModifiers.Control, PhysicalKey.Digit4);
                    var history = Assert.IsType<HistoryView>(page.Content);
                    var rows = Assert.Single(history.GetVisualDescendants().OfType<ItemsControl>());
                    Assert.Single(rows.Items);
                    Assert.True(store.RecordCompletedSession(record with { Id = "second-session" }, now));
                    Dispatcher.UIThread.RunJobs();
                    rows = Assert.Single(history.GetVisualDescendants().OfType<ItemsControl>());
                    Assert.Equal(2, rows.Items.Count);
                    if (!HomeView.IsDebugBuild)
                    {
                        Assert.DoesNotContain(history.GetVisualDescendants().OfType<Button>(),
                            button => button.Classes.Contains("history-mode-tab"));
                    }

                    PressKey(window, Key.D1, RawInputModifiers.Control, PhysicalKey.Digit1);
                    Assert.Equal("2 saved sessions", recent.Text);
                }
                finally
                {
                    window.Close();
                    Dispatcher.UIThread.RunJobs();
                }
            }

            using var restarted = new MockUiStateStore(NullUserPreferencesStore.Instance, catalogService: null,
                historyRepository: new SqliteHistoryRepository(path));
            Assert.Equal(2, restarted.HistoryRecords.Count);
            var reopenedWindow = new MainWindow(restarted);
            try
            {
                reopenedWindow.Show();
                Dispatcher.UIThread.RunJobs();
                var home = Assert.IsType<HomeView>(reopenedWindow.FindControl<ContentControl>("PageContent")!.Content);
                Assert.Equal("2 saved sessions", home.FindControl<TextBlock>("HomeRecentHint")!.Text);
            }
            finally
            {
                reopenedWindow.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public void HistoryRecovery_ShowsAStartupWarningAndLeavesHomeUsable()
    {
        var directory = Directory.CreateTempSubdirectory("DeskMateHistoryRecoveryUi-");
        try
        {
            var path = System.IO.Path.Combine(directory.FullName, "history.db");
            File.WriteAllText(path, new string('x', 1024));
            using var store = new MockUiStateStore(NullUserPreferencesStore.Instance, catalogService: null,
                historyRepository: new SqliteHistoryRepository(path));
            var window = new MainWindow(store);
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                var warning = window.FindControl<Border>("ToastOverlay")!;
                Assert.True(warning.IsVisible);
                Assert.Contains("warning", warning.Classes);
                Assert.Contains("damaged history database", window.FindControl<TextBlock>("ToastTextBlock")!.Text);
                var home = Assert.IsType<HomeView>(window.FindControl<ContentControl>("PageContent")!.Content);
                Assert.Equal("No sessions yet", home.FindControl<TextBlock>("HomeRecentHint")!.Text);
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

#if DEBUG
    [AvaloniaFact]
    public void HistoryDebugPreviews_KeepSavedHistorySeparate()
    {
        using var store = CreatePopulatedHistoryStore();
        var window = new MainWindow(store);
        try
        {
            window.Show();
            PressKey(window, Key.D4, RawInputModifiers.Control, PhysicalKey.Digit4);
            var view = Assert.IsType<HistoryView>(window.FindControl<ContentControl>("PageContent")!.Content);
            var empty = Assert.Single(view.GetVisualDescendants().OfType<Button>(), button => Equals(button.Content, "Empty"));
            var populated = Assert.Single(view.GetVisualDescendants().OfType<Button>(), button => Equals(button.Content, "Populated"));
            empty.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Empty(view.GetVisualDescendants().OfType<ItemsControl>());
            Assert.Equal(2, store.HistoryRecords.Count);
            populated.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var row = view.GetVisualDescendants().OfType<Button>().First(button => button.Classes.Contains("history-row"));
            row.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.NotNull(FindCloseDetailsButton(view));
            Assert.Null(store.SelectedHistorySessionId);
            populated.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Null(FindCloseDetailsButton(view));
            Assert.Equal(2, store.HistoryRecords.Count);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }
#endif

    [AvaloniaFact]
    public async Task DetachedViews_UnsubscribeFromSharedStore_AndAreCollectible()
    {
        using var sharedStore = new MockUiStateStore();
        var weakHistory = AttachAndDetachHistoryView(sharedStore);
        var cancellation = TestContext.Current.CancellationToken;
        for (var i = 0; i < 20 && weakHistory.IsAlive; i++)
        {
            // Avalonia releases closed-window composition references on a later dispatcher turn.
            await Task.Delay(50, cancellation);
            Dispatcher.UIThread.RunJobs();
            await Task.Run(static () =>
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
            }, cancellation);
        }

        Dispatcher.UIThread.RunJobs();

        Assert.False(weakHistory.IsAlive);
        Assert.NotNull(sharedStore.Settings);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AttachAndDetachHistoryView(MockUiStateStore sharedStore)
    {
        var host = new Window { Width = 960, Height = 540 };
        var view = new HistoryView();
        view.Initialize(sharedStore);
        host.Content = view;
        host.Show();
        Dispatcher.UIThread.RunJobs();

        view.DisposeView();
        host.Content = null;
        host.Close();
        Dispatcher.UIThread.RunJobs();

        return new WeakReference(view);
    }

    [AvaloniaFact]
    public void MainWindow_PageContent_RetainsResponsivePaddingAndHeaderDividerAlignment()
    {
        var window = new MainWindow();
        try
        {
            window.Width = 960;
            window.Height = 540;
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var pageContent = window.FindControl<ContentControl>("PageContent")!;
            Assert.Equal(typeof(ContentControl), pageContent.GetType());
            var headerDivider = window.FindControl<Border>("HeaderDivider")!;

            Assert.False(pageContent.ClipToBounds);
            Assert.Equal(ResponsiveBreakpoints.ContentMaxWidth, pageContent.MaxWidth);
            Assert.Equal(new Thickness(36, 20, 36, 24), pageContent.Margin);
            Assert.Equal(new Thickness(36, 0), headerDivider.Margin);

            // Height-only compact (< 500px high, >= 880px wide) keeps 36px horizontal inset aligned with header.
            window.Width = 960;
            window.Height = 480;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("compact", window.Classes);
            Assert.DoesNotContain("compact-width", window.Classes);
            Assert.Equal(new Thickness(36, 12, 36, 16), pageContent.Margin);
            Assert.Equal(new Thickness(36, 0), headerDivider.Margin);

            // Narrow + short compact (768x432) tightens both horizontal and vertical margins evenly.
            window.Width = 768;
            window.Height = 432;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("compact", window.Classes);
            Assert.Contains("compact-width", window.Classes);
            Assert.Equal(new Thickness(20, 12, 20, 16), pageContent.Margin);
            Assert.Equal(new Thickness(20, 0), headerDivider.Margin);
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void HomeView_StretchesInsidePaddedHost_AndAlignsDebugStateSwitcherWithCards()
    {
        var window = new MainWindow();
        try
        {
            window.Width = 960;
            window.Height = 540;
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var pageContent = window.FindControl<ContentControl>("PageContent")!;
            Assert.Equal(typeof(ContentControl), pageContent.GetType());
            var homeView = Assert.IsType<HomeView>(pageContent.Content);
            var homeContent = homeView.FindControl<StackPanel>("HomeContent")!;
            var supportCardsGrid = homeView.FindControl<Grid>("SupportCardsGrid")!;
            var stateSwitcherHost = homeView.FindControl<StackPanel>("StateSwitcherHost")!;
            var scrollViewer = window.FindControl<ScrollViewer>("PageScrollViewer")!;

            Assert.Equal(VerticalAlignment.Stretch, homeView.VerticalAlignment);
            Assert.Equal(VerticalAlignment.Center, homeContent.VerticalAlignment);
            Assert.True(scrollViewer.Extent.Height <= scrollViewer.Viewport.Height + 1d);

#if DEBUG
            Assert.True(stateSwitcherHost.IsVisible);
            Assert.InRange(Math.Abs(stateSwitcherHost.Bounds.Right - supportCardsGrid.Bounds.Right), 0d, 1d);
            Assert.True(stateSwitcherHost.Bounds.Top <= 1d);
#else
            Assert.False(stateSwitcherHost.IsVisible);
#endif
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void ModelView_ToolbarControls_ShareCenterAlignmentAndStyledDebugPill()
    {
        var window = new MainWindow();
        try
        {
            window.Width = 960;
            window.Height = 540;
            window.Show();
            Dispatcher.UIThread.RunJobs();

            PressKey(window, Key.D2, RawInputModifiers.Control, PhysicalKey.Digit2);
            var modelView = Assert.IsType<ModelView>(window.FindControl<ContentControl>("PageContent")!.Content);
            Dispatcher.UIThread.RunJobs();

            var subtitle = modelView.FindControl<TextBlock>("ModelToolbarSubtitle")!;
            var refresh = modelView.FindControl<Button>("RefreshCatalogButton")!;
            var debugPanel = modelView.FindControl<StackPanel>("DebugRegistryPreviewPanel")!;
            var offlineToggle = modelView.FindControl<ToggleButton>("MockOfflineToggle")!;
            var simulateButton = modelView.FindControl<Button>("MockSimulateUpdateButton")!;

            Assert.Equal(VerticalAlignment.Center, subtitle.VerticalAlignment);
            Assert.Equal(VerticalAlignment.Center, refresh.VerticalAlignment);

#if DEBUG
            Assert.True(debugPanel.IsVisible);
            Assert.Equal(VerticalAlignment.Center, offlineToggle.VerticalAlignment);
            Assert.Equal(VerticalAlignment.Center, simulateButton.VerticalAlignment);
            Assert.Equal(32d, offlineToggle.Bounds.Height);
            Assert.Equal(32d, simulateButton.Bounds.Height);
            Assert.NotNull(offlineToggle.Background);
            Assert.NotEqual(Colors.Transparent, Assert.IsAssignableFrom<ISolidColorBrush>(offlineToggle.Background).Color);
            Assert.NotNull(offlineToggle.BorderBrush);
            Assert.NotEqual(Colors.Transparent, Assert.IsAssignableFrom<ISolidColorBrush>(offlineToggle.BorderBrush).Color);
#else
            Assert.False(debugPanel.IsVisible);
#endif
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void AboutView_AllUpdateStates_FitAboveFoldAtDesignFrame()
    {
        using var services = AppServices.CreateInMemory();
        var mockUpdater = Assert.IsType<MockUpdateCheckService>(services.UpdateCheckService);
        var window = new MainWindow(services);
        try
        {
            window.Width = 960;
            window.Height = 540;
            window.Show();
            Dispatcher.UIThread.RunJobs();

            PressKey(window, Key.D6, RawInputModifiers.Control, PhysicalKey.Digit6);
            var aboutView = Assert.IsType<AboutView>(window.FindControl<ContentControl>("PageContent")!.Content);
            Dispatcher.UIThread.RunJobs();

            var scrollViewer = window.FindControl<ScrollViewer>("PageScrollViewer")!;
            var websiteTile = aboutView.FindControl<Button>("WebsiteLinkButton")!;
            var supportButton = aboutView.FindControl<Button>("SupportButton")!;
            var updateButton = aboutView.FindControl<Button>("UpdateButton")!;
            var recheckButton = aboutView.FindControl<Button>("RecheckUpdateButton")!;
            var updateAvailableBadge = aboutView.FindControl<Border>("UpdateAvailableBadge")!;
            var updateAvailablePanel = aboutView.FindControl<Grid>("UpdateAvailablePanel")!;
            var updateFeedback = aboutView.FindControl<TextBlock>("UpdateFeedback")!;
            var mockDebugPanel = aboutView.FindControl<StackPanel>("MockUpdateDebugPanel")!;

#if DEBUG
            Assert.True(mockDebugPanel.IsVisible);
#else
            Assert.False(mockDebugPanel.IsVisible);
#endif

            // Idle state must fit completely inside 960x540 viewport without pushing Website or Support down.
            Assert.True(updateButton.IsVisible);
            Assert.False(recheckButton.IsVisible);
            Assert.True(
                scrollViewer.Extent.Height <= scrollViewer.Viewport.Height + 1d,
                $"Idle AboutView overflowed 960x540 viewport: Extent={scrollViewer.Extent.Height:0.##}, Viewport={scrollViewer.Viewport.Height:0.##}");
            var idleWebsiteBottom = websiteTile.TranslatePoint(new Point(0, websiteTile.Bounds.Height), scrollViewer)!.Value.Y;
            var idleSupportBottom = supportButton.TranslatePoint(new Point(0, supportButton.Bounds.Height), scrollViewer)!.Value.Y;
            Assert.True(idleWebsiteBottom <= scrollViewer.Viewport.Height);
            Assert.True(idleSupportBottom <= scrollViewer.Viewport.Height);

            Assert.Equal("Run preview check", updateButton.Content);
            updateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(AboutView.PreviewUpdateNotice, updateFeedback.Text);
            Assert.True(updateFeedback.IsVisible);
            Assert.DoesNotContain("update-status-success", updateFeedback.Classes);

            // Trigger UpdateAvailable: replaces redundant Check button with compact Download + Release notes row + header recheck icon.
            mockUpdater.MockOutcome = AppUpdateStatus.UpdateAvailable;
            updateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.False(updateButton.IsVisible);
            Assert.True(recheckButton.IsVisible);
            Assert.True(updateAvailableBadge.IsVisible);
            Assert.True(updateAvailablePanel.IsVisible);
            Assert.StartsWith("Simulated update", aboutView.FindControl<TextBlock>("UpdateAvailableBadgeText")!.Text);
            Assert.True(
                scrollViewer.Extent.Height <= scrollViewer.Viewport.Height + 1d,
                $"UpdateAvailable AboutView overflowed 960x540 viewport: Extent={scrollViewer.Extent.Height:0.##}, Viewport={scrollViewer.Viewport.Height:0.##}");
            var availableWebsiteBottom = websiteTile.TranslatePoint(new Point(0, websiteTile.Bounds.Height), scrollViewer)!.Value.Y;
            var availableSupportBottom = supportButton.TranslatePoint(new Point(0, supportButton.Bounds.Height), scrollViewer)!.Value.Y;
            Assert.True(availableWebsiteBottom <= scrollViewer.Viewport.Height);
            Assert.True(availableSupportBottom <= scrollViewer.Viewport.Height);
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void ModelView_BrowseCountMatchesCardsAndInstallFailuresUseReadableWarningToasts()
    {
        var unavailable = MockModelCatalog.RegistryProviders[0] with { InstallState = ProviderInstallState.Unavailable };
        var available = MockModelCatalog.RegistryProviders[1];
        var conflicting = MockModelCatalog.RegistryProviders[2];
        var catalog = new MockModelCatalogService(TimeSpan.Zero,
            builtInProviders: [conflicting], registryProviders: [unavailable, available, conflicting]);
        using var state = new MockUiStateStore(NullUserPreferencesStore.Instance, catalog,
            new InMemoryCredentialVault(), new InMemoryHistoryRepository());
        using var services = AppServices.CreateInMemory(state);
        var window = new MainWindow(services) { Width = 768, Height = 432 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            PressKey(window, Key.D2, RawInputModifiers.Control, PhysicalKey.Digit2);
            var model = Assert.IsType<ModelView>(window.FindControl<ContentControl>("PageContent")!.Content);
            var browseHelp = model.FindControl<StackPanel>("BrowseHelpPanel")!;
            Assert.False(browseHelp.IsVisible);
            model.FindControl<Button>("BrowseTabButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.True(browseHelp.IsEffectivelyVisible);
            var registryHelp = Assert.Single(browseHelp.Children.OfType<HyperlinkButton>());
            Assert.Equal(AppLinks.RegistryGuideUri, registryHelp.NavigateUri);
            var cards = model.FindControl<StackPanel>("ModelCards")!;
            var badge = model.FindControl<TextBlock>("BrowseBadgeText")!;
            Assert.Equal(3, cards.Children.Count);
            Assert.Equal("3", badge.Text);
            var unavailableButton = Assert.Single(cards.GetVisualDescendants().OfType<Button>(),
                button => Equals(button.Content, "Adapter unavailable"));
            Assert.False(unavailableButton.IsEnabled);

            var conflictingDownload = Assert.Single(cards.GetVisualDescendants().OfType<Button>(),
                button => AutomationProperties.GetName(button) == $"Download {conflicting.DisplayName}");
            conflictingDownload.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            var toast = window.FindControl<Border>("ToastOverlay")!;
            var toastText = window.FindControl<TextBlock>("ToastTextBlock")!;
            Assert.True(toast.IsVisible);
            Assert.Contains("warning", toast.Classes);
            Assert.Equal(CatalogInstallResult.IdentityConflict.ErrorMessage, toastText.Text);
            Assert.True(window.TryFindResource("IconAlertTriangle", window.ActualThemeVariant, out var warningIcon));
            Assert.Same(warningIcon, Assert.Single(toast.GetVisualDescendants().OfType<LucideIcon>()).IconData);

            const string longWarning = "Verification failed — manifest did not match registry identity or schema. Refresh the provider catalog and try the download again.";
            window.ShowToast(longWarning, isWarning: true);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(longWarning, toastText.Text);
            Assert.Equal(TextWrapping.Wrap, toastText.TextWrapping);
            Assert.Equal(TextTrimming.None, toastText.TextTrimming);
            Assert.True(toastText.Bounds.Height > 2 * toastText.FontSize);

            var download = Assert.Single(cards.GetVisualDescendants().OfType<Button>(),
                button => AutomationProperties.GetName(button) == $"Download {available.DisplayName}");
            download.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Provider installed", toastText.Text);
            Assert.DoesNotContain("warning", toast.Classes);
            Assert.Equal("3", badge.Text);
            Assert.Contains(cards.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Installed");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task ModelView_UnexpectedInstallErrorClearsBusyCardAndShowsWarning()
    {
        const string warningMessage = "Provider operation failed. Try again.";
        var token = TestContext.Current.CancellationToken;
        var tempRoot = Directory.CreateTempSubdirectory("DeskMateCatalogErrorUi_");
        try
        {
            var providersDir = System.IO.Path.Combine(tempRoot.FullName, "providers");
            const string registryIndex = """
                {
                  "schemaVersion": 1,
                  "publishedAtUtc": "2026-12-03T00:00:00Z",
                  "providers": [
                    {
                      "providerId": "fixture-provider",
                      "displayName": "Fixture provider",
                      "version": "1.0.0",
                      "minAppVersion": "0.1.0",
                      "summary": "Registry error fixture.",
                      "manifestUrl": "https://registry.deskmate.dev/fixture.json",
                      "manifestSha256": "0000000000000000000000000000000000000000000000000000000000000000",
                      "models": [{"id": "fixture-model", "displayName": "Fixture model", "description": "Registry error fixture.", "capabilities": ["Text"]}]
                    }
                  ]
                }
                """;
            using var handler = new FailingRegistryDownload(registryIndex);
            using var downloader = new VerifiedHttpDownloader(handler);
            var registry = new ModelProtocolAdapterRegistry();
            var verifier = new EcdsaAdapterPackVerifier();
            var validator = new ProviderManifestValidator(registry, "0.1.0");
            using var host = new ExternalModelPackLoader(registry, verifier, validator, providersDir);
            var catalog = new RemoteModelCatalogService(host, verifier, validator, downloader,
                new Uri("https://registry.deskmate.dev/index.json"), System.IO.Path.Combine(tempRoot.FullName, "registry-cache.json"),
                providersDir);
            await catalog.RefreshCatalogAsync(token);
            Assert.Equal(ProviderInstallState.Available, Assert.Single(catalog.RemoteCatalogProviders).InstallState);

            using var state = new MockUiStateStore(NullUserPreferencesStore.Instance, catalog,
                new InMemoryCredentialVault(), new InMemoryHistoryRepository());
            using var services = AppServices.CreateInMemory(state);
            var window = new MainWindow(services);
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                PressKey(window, Key.D2, RawInputModifiers.Control, PhysicalKey.Digit2);
                var model = Assert.IsType<ModelView>(window.FindControl<ContentControl>("PageContent")!.Content);
                model.FindControl<Button>("BrowseTabButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();

                var cards = model.FindControl<StackPanel>("ModelCards")!;
                ProviderInstallState? stateBeforeError = null;
                var showedBusyButton = false;
                handler.BeforeFailure = () =>
                {
                    stateBeforeError = catalog.RemoteCatalogProviders[0].InstallState;
                    showedBusyButton = cards.GetVisualDescendants().OfType<Button>()
                        .Any(button => Equals(button.Content, "Downloading...") && !button.IsEnabled);
                };
                Assert.Single(cards.GetVisualDescendants().OfType<Button>(), button =>
                    AutomationProperties.GetName(button) == "Download Fixture provider")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(ProviderInstallState.Downloading, stateBeforeError);
                Assert.True(showedBusyButton);
                Assert.Equal(ProviderInstallState.Available, Assert.Single(catalog.RemoteCatalogProviders).InstallState);
                var download = Assert.Single(cards.GetVisualDescendants().OfType<Button>(), button =>
                    AutomationProperties.GetName(button) == "Download Fixture provider");
                Assert.True(download.IsEnabled);
                Assert.Contains("warning", window.FindControl<Border>("ToastOverlay")!.Classes);
                Assert.Equal(warningMessage, window.FindControl<TextBlock>("ToastTextBlock")!.Text);
                Assert.False(Directory.Exists(providersDir));
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            tempRoot.Delete(recursive: true);
        }
    }

    private sealed class FailingRegistryDownload(string index) : HttpMessageHandler
    {
        public Action? BeforeFailure { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (request.RequestUri!.AbsolutePath == "/index.json")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = request,
                    Content = new StringContent(index)
                });
            }

            BeforeFailure?.Invoke();
            throw new InvalidOperationException("Internal downloader test detail.");
        }
    }

    [AvaloniaFact]
    public async Task ModelView_InstalledTab_RendersUnifiedFlatListWithNoGroupHeaders()
    {
        using var services = AppServices.CreateInMemory();
        var window = new MainWindow(services);
        try
        {
            window.Width = 960;
            window.Height = 540;
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var installed = await services.ModelCatalogService.InstallProviderAsync("example-provider-c", TestContext.Current.CancellationToken);
            Assert.True(installed.Succeeded);
            Dispatcher.UIThread.RunJobs();

            PressKey(window, Key.D2, RawInputModifiers.Control, PhysicalKey.Digit2);
            var modelView = Assert.IsType<ModelView>(window.FindControl<ContentControl>("PageContent")!.Content);
            Dispatcher.UIThread.RunJobs();

            var modelCards = modelView.FindControl<StackPanel>("ModelCards")!;
            Assert.Equal(services.SharedState.InstalledModels.Count, modelCards.Children.Count);
            Assert.True(modelCards.Children.Count >= 3);
            Assert.All(modelCards.Children, child =>
            {
                var card = Assert.IsType<Border>(child);
                Assert.Contains("model-card", card.Classes);
            });

            var removeButtons = modelCards.GetVisualDescendants()
                .OfType<Button>()
                .Where(button => button.Classes.Contains("model-action-danger"))
                .ToList();
            Assert.Single(removeButtons);
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task SettingsView_DefaultModelDropdown_SynchronizesTwoWayAndRebuildsOnCatalogChanges()
    {
        using var services = AppServices.CreateInMemory();
        var window = new MainWindow(services);
        try
        {
            window.Width = 960;
            window.Height = 540;
            window.Show();
            Dispatcher.UIThread.RunJobs();

            PressKey(window, Key.D5, RawInputModifiers.Control, PhysicalKey.Digit5);
            var settingsView = Assert.IsType<SettingsView>(window.FindControl<ContentControl>("PageContent")!.Content);
            var modelSelector = settingsView.FindControl<ComboBox>("DefaultModelSelector")!;
            Dispatcher.UIThread.RunJobs();

            // Startup guarantees a valid default model when installed models exist.
            var initialSelected = Assert.IsType<SettingsModelOption>(modelSelector.SelectedItem);
            Assert.Equal("example-provider-a/example-a-guided", initialSelected.Id);
            Assert.Equal(services.SharedState.InstalledModels.Count, modelSelector.Items.Count);

            // Installing a new registry provider rebuilds SettingsView's dropdown dynamically.
            var installed = await services.ModelCatalogService.InstallProviderAsync("example-provider-c", TestContext.Current.CancellationToken);
            Assert.True(installed.Succeeded);
            Dispatcher.UIThread.RunJobs();

            var rebuiltOptions = modelSelector.Items.OfType<SettingsModelOption>().ToList();
            Assert.Equal(services.SharedState.InstalledModels.Count, rebuiltOptions.Count);
            Assert.Contains(rebuiltOptions, option => option.Id == "example-provider-c/example-c-vision");

            // Switching default via ModelView updates SharedState -> reflects immediately in SettingsView.
            services.SharedState.SelectModelFromModelPage("example-c-vision");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("example-provider-c/example-c-vision", Assert.IsType<SettingsModelOption>(modelSelector.SelectedItem).Id);

            // Selecting a different installed model in SettingsView syncs back to SharedState -> ModelView.
            var birchOption = rebuiltOptions.First(option => option.Id == "example-provider-b/example-b-guided");
            modelSelector.SelectedItem = birchOption;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("example-provider-b/example-b-guided", services.SharedState.Settings.SelectedModelId);

            PressKey(window, Key.D2, RawInputModifiers.Control, PhysicalKey.Digit2);
            var modelView = Assert.IsType<ModelView>(window.FindControl<ContentControl>("PageContent")!.Content);
            Dispatcher.UIThread.RunJobs();

            var selectedDefaultButton = modelView.GetVisualDescendants()
                .OfType<Button>()
                .FirstOrDefault(button => button.Classes.Contains("is-default"));
            Assert.NotNull(selectedDefaultButton);
            Assert.Equal("example-provider-b/example-b-guided", selectedDefaultButton.Tag as string);

            // Removing the selected registry provider shrinks the dropdown and falls back safely.
            services.SharedState.SelectModelFromModelPage("example-c-vision");
            PressKey(window, Key.D5, RawInputModifiers.Control, PhysicalKey.Digit5);
            settingsView = Assert.IsType<SettingsView>(window.FindControl<ContentControl>("PageContent")!.Content);
            modelSelector = settingsView.FindControl<ComboBox>("DefaultModelSelector")!;
            Dispatcher.UIThread.RunJobs();

            var removed = await services.ModelCatalogService.RemoveProviderAsync("example-provider-c", TestContext.Current.CancellationToken);
            Assert.True(removed);
            Dispatcher.UIThread.RunJobs();

            Assert.DoesNotContain(modelSelector.Items.OfType<SettingsModelOption>(), option => option.Id == "example-provider-c/example-c-vision");
            Assert.Equal("example-provider-a/example-a-guided", services.SharedState.Settings.SelectedModelId);
            Assert.Equal("example-provider-a/example-a-guided", Assert.IsType<SettingsModelOption>(modelSelector.SelectedItem).Id);
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task MainWindow_GlobalHotkey_TriggersStandaloneDialogsInBackground_AndRestoresOnlyForBlockingSetup()
    {
        var fakeHotkey = new FakeGlobalHotkeyService();
        var scopeGuard = new CaptureScopeGuard();
        using var services = new AppServices(
            NullUserPreferencesStore.Instance,
            new MockModelCatalogService(TimeSpan.Zero),
            new MockUpdateCheckService(TimeSpan.Zero),
            fakeHotkey,
            windowPickerService: new MockWindowPickerService(),
            captureScopeGuard: scopeGuard,
            credentialVault: new InMemoryCredentialVault(),
            historyRepository: new InMemoryHistoryRepository(),
            screenCaptureService: new MockScreenCaptureService(scopeGuard));
        Assert.True(services.SharedState.SaveProviderCredential("example-provider-a", "sample-key", out _));
        services.SharedState.SelectModelFromModelPage("example-a-guided");

        var window = new MainWindow(services);
        try
        {
            window.Width = 960;
            window.Height = 540;
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(services.SharedState.Settings.Shortcut, fakeHotkey.RegisteredShortcut);

            // While global OS hotkey owns Ctrl+Alt+G, in-window KeyDown must NOT double-fire preflight.
            PressKey(window, Key.D5, RawInputModifiers.Control, PhysicalKey.Digit5);
            Assert.IsType<SettingsView>(window.FindControl<ContentControl>("PageContent")!.Content);

            PressKey(window, Key.G, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.G);
            Assert.Equal(SessionState.Idle, services.SessionCoordinator.State);
            Assert.IsType<SettingsView>(window.FindControl<ContentControl>("PageContent")!.Content);

            // Firing global hotkey while minimized opens standalone WindowPickerDialog WITHOUT restoring MainWindow.
            window.WindowState = WindowState.Minimized;
            Dispatcher.UIThread.RunJobs();

            fakeHotkey.SimulatePressed();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(WindowState.Minimized, window.WindowState);
            Assert.IsType<SettingsView>(window.FindControl<ContentControl>("PageContent")!.Content);
            Assert.Equal(SessionState.SelectingSource, services.SessionCoordinator.State);
            Assert.Empty(window.OwnedWindows.OfType<WindowPickerDialog>());
            Assert.False(window.FindControl<Border>("ModalDimOverlay")!.IsVisible);

            var standalonePicker = Assert.IsType<WindowPickerDialog>(window.ActiveModalWindow);
            Assert.Null(standalonePicker.Owner);
            Assert.True(standalonePicker.Topmost);
            Assert.False(standalonePicker.ShowInTaskbar);
            Assert.Equal(WindowStartupLocation.Manual, standalonePicker.WindowStartupLocation);

            // Pressing the global hotkey again reuses SingleModalGate without spawning a duplicate picker or waking MainWindow.
            fakeHotkey.SimulatePressed();
            Dispatcher.UIThread.RunJobs();
            Assert.Same(standalonePicker, window.ActiveModalWindow);
            Assert.Equal(WindowState.Minimized, window.WindowState);

            // Picking a window opens ProviderDisclosureDialog standalone while MainWindow stays minimized.
            var firstCard = Assert.IsType<Button>(standalonePicker.FindControl<UniformGrid>("WindowCardsGrid")!.Children[0]);
            firstCard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            standalonePicker.FindControl<Button>("ShareWindowButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(SessionState.Disclosure, services.SessionCoordinator.State);
            Assert.Equal(WindowState.Minimized, window.WindowState);
            Assert.Empty(window.OwnedWindows.OfType<ProviderDisclosureDialog>());
            var standaloneDisclosure = Assert.IsType<ProviderDisclosureDialog>(window.ActiveModalWindow);
            Assert.Null(standaloneDisclosure.Owner);
            Assert.True(standaloneDisclosure.Topmost);
            Assert.False(standaloneDisclosure.ShowInTaskbar);

            // Confirming standalone disclosure connects and starts SessionOverlayWindow without restoring MainWindow.
            var confirmButton = standaloneDisclosure.GetVisualDescendants()
                .OfType<Button>()
                .First(button => Equals(button.Content, "Confirm & Start Session"));
            confirmButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Null(window.ActiveModalWindow);
            Assert.Equal(SessionState.Connecting, services.SessionCoordinator.State);
            Assert.Equal(WindowState.Minimized, window.WindowState);

            await Task.Delay(950);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(SessionState.Active, services.SessionCoordinator.State);
            Assert.True(services.ScreenCaptureService.IsCapturing);
            Assert.True(SessionOverlayWindow.HasActiveSessionOverlay);
            Assert.Equal(WindowState.Minimized, window.WindowState);

            // Pressing the global shortcut while Active stops the session cleanly.
            fakeHotkey.SimulatePressed();
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(350);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(SessionState.Idle, services.SessionCoordinator.State);
            Assert.False(services.ScreenCaptureService.IsCapturing);

            // Repeat session with FullScreen skips WindowPickerDialog and connects directly without restoring MainWindow.
            services.SharedState.SetDefaultCaptureSourceFromSettings(CaptureSource.FullScreen);
            Dispatcher.UIThread.RunJobs();
            fakeHotkey.SimulatePressed();
            Dispatcher.UIThread.RunJobs();

            Assert.Null(window.ActiveModalWindow);
            Assert.Equal(WindowState.Minimized, window.WindowState);
            Assert.Equal(SessionState.Connecting, services.SessionCoordinator.State);

            fakeHotkey.SimulatePressed();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(SessionState.Idle, services.SessionCoordinator.State);

            // Blocking setup errors (missing credential / model) restore MainWindow so user sees full setup UI.
            services.SharedState.RemoveProviderCredential("example-provider-a", out _);
            Dispatcher.UIThread.RunJobs();
            fakeHotkey.SimulatePressed();
            Dispatcher.UIThread.RunJobs();

            Assert.NotEqual(WindowState.Minimized, window.WindowState);
            Assert.True(window.IsVisible);
            Assert.Single(window.OwnedWindows.OfType<ApiKeySetupDialog>());
        }
        finally
        {
            if (window.ActiveModalWindow is { IsVisible: true } activeModal)
            {
                activeModal.Close();
            }

            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void WindowPickerDialog_PopulatesCandidatesAndHandlesSelectionAndEmptyState()
    {
        var mockPicker = new MockWindowPickerService();
        var emptyPicker = new MockWindowPickerService(Array.Empty<OpenWindowCandidate>());
        var owner = new Window { Width = 960, Height = 540 };
        owner.Show();

        try
        {
            var dialog = new WindowPickerDialog(mockPicker);
            OpenWindowCandidate? result = null;
            var closed = false;
            dialog.Closed += (_, _) => closed = true;

            _ = dialog.ShowDialog<OpenWindowCandidate?>(owner).ContinueWith(
                task => result = task.Result,
                TaskScheduler.FromCurrentSynchronizationContext());
            Dispatcher.UIThread.RunJobs();

            var cardsGrid = dialog.FindControl<UniformGrid>("WindowCardsGrid")!;
            var shareButton = dialog.FindControl<Button>("ShareWindowButton")!;
            var emptyPanel = dialog.FindControl<Border>("EmptyStatePanel")!;
            var currentBanner = dialog.FindControl<Border>("CurrentWindowBanner")!;
            var localPreviewNotice = dialog.FindControl<TextBlock>("LocalPreviewNotice")!;

            foreach (var size in new[] { new Size(768, 432), new Size(960, 540) })
            {
                dialog.Width = size.Width;
                dialog.Height = size.Height;
                Dispatcher.UIThread.RunJobs();
                dialog.UpdateLayout();
                Assert.True(localPreviewNotice.IsVisible);
                Assert.Equal("On-device thumbnails · Nothing sent before a session", localPreviewNotice.Text);
                Assert.Single(localPreviewNotice.TextLayout.TextLines);
            }

            Assert.False(currentBanner.IsVisible);
            Assert.False(emptyPanel.IsVisible);
            Assert.Equal(4, cardsGrid.Children.Count);
            Assert.False(shareButton.IsEnabled);

            var firstCard = Assert.IsType<Button>(cardsGrid.Children[0]);
            firstCard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.True(shareButton.IsEnabled);
            Assert.Contains("selected", firstCard.Classes);
            Assert.NotNull(dialog.SelectedCandidate);

            shareButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.True(closed);
            Assert.NotNull(result);
            Assert.Equal("DeskMate.sln — Visual Studio Code", result!.Title);

            var emptyDialog = new WindowPickerDialog(emptyPicker);
            emptyDialog.ShowDialog(owner);
            Dispatcher.UIThread.RunJobs();
            Assert.True(emptyDialog.FindControl<Border>("EmptyStatePanel")!.IsVisible);
            emptyDialog.Close();
            Dispatcher.UIThread.RunJobs();

            // Quick-action bar displays when a current third-party working window is detected and confirms in 1 click.
            var currentWorking = new OpenWindowCandidate(0x1002, "Pull Requests · DeskMate — Firefox", "firefox", IsMinimized: false);
            var quickDialog = new WindowPickerDialog(mockPicker, currentWorking);
            OpenWindowCandidate? quickResult = null;
            quickDialog.Closed += (_, _) => { };
            _ = quickDialog.ShowDialog<OpenWindowCandidate?>(owner).ContinueWith(
                task => quickResult = task.Result,
                TaskScheduler.FromCurrentSynchronizationContext());
            Dispatcher.UIThread.RunJobs();

            Assert.True(quickDialog.FindControl<Border>("CurrentWindowBanner")!.IsVisible);
            Assert.Equal("Pull Requests · DeskMate — Firefox", quickDialog.FindControl<TextBlock>("CurrentWindowTitleText")!.Text);
            quickDialog.FindControl<Button>("ShareCurrentWindowButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(currentWorking, quickResult);
        }
        finally
        {
            owner.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void CaptureView_FocusSharedWindowCheckBox_SyncsTwoWayAndFitsCleanly()
    {
        using var services = AppServices.CreateInMemory();
        var window = new MainWindow(services);
        try
        {
            window.Width = 960;
            window.Height = 540;
            window.Show();
            Dispatcher.UIThread.RunJobs();

            PressKey(window, Key.D3, RawInputModifiers.Control, PhysicalKey.Digit3);
            var captureView = Assert.IsType<CaptureView>(window.FindControl<ContentControl>("PageContent")!.Content);
            var checkBox = captureView.FindControl<CheckBox>("FocusSharedWindowCheckBox")!;

            Assert.True(services.SharedState.Settings.FocusSharedWindowOnStart);
            Assert.True(checkBox.IsChecked);

            checkBox.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Assert.False(services.SharedState.Settings.FocusSharedWindowOnStart);
            Assert.Equal(CaptureSource.Window, services.SharedState.Settings.CaptureSource);

            services.SharedState.SetFocusSharedWindowOnStart(true);
            Dispatcher.UIThread.RunJobs();
            Assert.True(checkBox.IsChecked);

            // Verify zero vertical overflow at 960x540 and clean render at 768x432 compact breakpoint.
            var pageScroll = window.FindControl<ScrollViewer>("PageScrollViewer")!;
            Assert.True(captureView.Bounds.Height <= pageScroll.Viewport.Height + 1d);
            Assert.NotNull(window.CaptureRenderedFrame());

            window.Width = 768;
            window.Height = 432;
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(window.CaptureRenderedFrame());
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void MainWindow_GlobalHotkey_ShareCurrentWindow_AndPostSelectionFocusRespectSettings()
    {
        var currentWorking = new OpenWindowCandidate(0x1001, "DeskMate.sln — Visual Studio Code", "Code", IsMinimized: false, ProcessId: 1001);
        var otherMinimized = new OpenWindowCandidate(0x1004, "Terminal — PowerShell", "pwsh", IsMinimized: true, ProcessId: 1004);
        var scopeGuard = new CaptureScopeGuard();
        var mockPicker = new MockWindowPickerService(currentForegroundWindow: currentWorking, scopeGuard: scopeGuard);
        var fakeHotkey = new FakeGlobalHotkeyService();
        using var services = new AppServices(
            NullUserPreferencesStore.Instance,
            new MockModelCatalogService(TimeSpan.Zero),
            new MockUpdateCheckService(TimeSpan.Zero),
            fakeHotkey,
            windowPickerService: mockPicker,
            captureScopeGuard: scopeGuard,
            credentialVault: new InMemoryCredentialVault(),
            historyRepository: new InMemoryHistoryRepository(),
            screenCaptureService: new MockScreenCaptureService(scopeGuard));
        Assert.True(services.SharedState.SaveProviderCredential("example-provider-a", "sample-key", out _));
        services.SharedState.SelectModelFromModelPage("example-a-guided");

        var window = new MainWindow(services);
        try
        {
            window.Width = 960;
            window.Height = 540;
            window.Show();
            Dispatcher.UIThread.RunJobs();

            // 1) FocusSharedWindowOnStart == true focuses chosen window when user picks a different (even minimized) window.
            window.WindowState = WindowState.Minimized;
            Dispatcher.UIThread.RunJobs();
            fakeHotkey.SimulatePressed();
            Dispatcher.UIThread.RunJobs();

            var picker1 = Assert.IsType<WindowPickerDialog>(window.ActiveModalWindow);
            Assert.True(picker1.FindControl<Border>("CurrentWindowBanner")!.IsVisible);
            var minimizedCard = picker1.FindControl<UniformGrid>("WindowCardsGrid")!.Children
                .OfType<Button>()
                .First(button => Equals(button.Tag, otherMinimized));
            minimizedCard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            picker1.FindControl<Button>("ShareWindowButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            var disclosure = Assert.IsType<ProviderDisclosureDialog>(window.ActiveModalWindow);
            var confirmButton = disclosure.GetVisualDescendants()
                .OfType<Button>()
                .First(button => Equals(button.Content, "Confirm & Start Session"));
            confirmButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal([otherMinimized.Handle], mockPicker.FocusedWindowHandles);

            // Cancel connecting cleanly back to Idle.
            fakeHotkey.SimulatePressed();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(SessionState.Idle, services.SessionCoordinator.State);

            // 2) An acknowledged session retains foreground focus before locking to a different chosen window.
            services.SharedState.SetFocusSharedWindowOnStart(false);
            mockPicker.FocusedWindowHandles.Clear();
            Dispatcher.UIThread.RunJobs();

            fakeHotkey.SimulatePressed();
            Dispatcher.UIThread.RunJobs();

            var picker2 = Assert.IsType<WindowPickerDialog>(window.ActiveModalWindow);
            Assert.True(picker2.FindControl<Border>("CurrentWindowBanner")!.IsVisible);
            var otherCard = picker2.FindControl<UniformGrid>("WindowCardsGrid")!.Children
                .OfType<Button>()
                .First(button => Equals(button.Tag, otherMinimized));
            otherCard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            picker2.FindControl<Button>("ShareWindowButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Null(window.ActiveModalWindow);
            Assert.Equal(SessionState.Connecting, services.SessionCoordinator.State);
            Assert.Equal(otherMinimized, services.SessionCoordinator.SelectedWindowTarget);
            Assert.Equal([currentWorking.Handle], mockPicker.FocusedWindowHandles);
            Assert.Equal(otherMinimized.Handle, scopeGuard.CurrentLock!.LockedWindowHandle);
        }
        finally
        {
            if (window.ActiveModalWindow is { IsVisible: true } activeModal)
            {
                activeModal.Close();
            }

            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void MainWindow_FullScreenStartShowsOwnedDisclosureOnlyOnFirstConfirmation()
    {
        using var services = AppServices.CreateInMemory();
        Assert.True(services.SharedState.SaveProviderCredential("example-provider-a", "sample-key", out _));
        services.SharedState.SelectModelFromModelPage("example-a-guided");
        services.SharedState.SetDefaultCaptureSourceFromSettings(CaptureSource.FullScreen);
        var window = new MainWindow(services);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var home = Assert.IsType<HomeView>(window.FindControl<ContentControl>("PageContent")!.Content);
            var start = home.FindControl<Button>("StartSessionButton")!;
            var cancelConnection = home.FindControl<Button>("CancelConnectionButton")!;
            start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(SessionState.Disclosure, services.SessionCoordinator.State);
            var dialog = Assert.Single(window.OwnedWindows.OfType<ProviderDisclosureDialog>());
            var confirm = dialog.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, "Confirm & Start Session"));
            confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(SessionState.Connecting, services.SessionCoordinator.State);

            cancelConnection.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(SessionState.Idle, services.SessionCoordinator.State);
            start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(SessionState.Connecting, services.SessionCoordinator.State);
            Assert.Null(window.ActiveModalWindow);
            Assert.Empty(window.OwnedWindows.OfType<ProviderDisclosureDialog>());
            Assert.True(cancelConnection.IsVisible);
        }
        finally
        {
            window.ActiveModalWindow?.Close();
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void MainWindow_StartSession_WithWindowCapture_OpensPickerAndLocksTargetIntoDisclosure()
    {
        using var services = AppServices.CreateInMemory();
        Assert.True(services.SharedState.SaveProviderCredential("example-provider-a", "sample-key", out _));
        services.SharedState.SelectModelFromModelPage("example-a-guided");
        services.SharedState.SetDefaultCaptureSourceFromSettings(CaptureSource.Window);

        var window = new MainWindow(services);
        try
        {
            window.Width = 960;
            window.Height = 540;
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var homeView = Assert.IsType<HomeView>(window.FindControl<ContentControl>("PageContent")!.Content);
            var startButton = homeView.FindControl<Button>("StartSessionButton")!;
            startButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(SessionState.SelectingSource, services.SessionCoordinator.State);
            var picker = Assert.Single(window.OwnedWindows.OfType<WindowPickerDialog>());

            var secondCard = Assert.IsType<Button>(picker.FindControl<UniformGrid>("WindowCardsGrid")!.Children[1]);
            secondCard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            picker.FindControl<Button>("ShareWindowButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(SessionState.Disclosure, services.SessionCoordinator.State);
            Assert.NotNull(services.SessionCoordinator.SelectedWindowTarget);
            Assert.Equal("Pull Requests · DeskMate — Firefox", services.SessionCoordinator.SelectedWindowTarget!.Title);

            var disclosure = Assert.Single(window.OwnedWindows.OfType<ProviderDisclosureDialog>());
            Assert.Equal(
                "Selected source: Window · Pull Requests · DeskMate — Firefox",
                disclosure.FindControl<TextBlock>("SourceText")!.Text);
            PressKey(disclosure, Key.Escape, RawInputModifiers.None, PhysicalKey.Escape);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(SessionState.Idle, services.SessionCoordinator.State);
            Assert.Null(services.SessionCoordinator.SelectedWindowTarget);
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public Task MainWindow_WindowSession_EngagesScopeLock_AndHandlesLossWhileMinimized() =>
        AssertWindowSessionHandlesLossInBackgroundAsync(minimize: true);

    [AvaloniaFact]
    public Task MainWindow_WindowSession_EngagesScopeLock_AndHandlesLossWhileHidden() =>
        AssertWindowSessionHandlesLossInBackgroundAsync(minimize: false);

    private static async Task AssertWindowSessionHandlesLossInBackgroundAsync(bool minimize)
    {
        OpenWindowCandidate[] candidates =
        [
            new(0x1001, "DeskMate.sln — Visual Studio Code", "Code", IsMinimized: false, ProcessId: 1001),
            new(0x1002, "Pull Requests · DeskMate — Firefox", "firefox", IsMinimized: false, ProcessId: 1002)
        ];
        var scopeGuard = new CaptureScopeGuard();
        var pickerService = new MockWindowPickerService(() => Volatile.Read(ref candidates), TimeSpan.Zero, scopeGuard: scopeGuard);
        using var services = new AppServices(
            NullUserPreferencesStore.Instance,
            new MockModelCatalogService(TimeSpan.Zero),
            new MockUpdateCheckService(TimeSpan.Zero),
            NullGlobalHotkeyService.Instance,
            windowPickerService: pickerService,
            captureScopeGuard: scopeGuard,
            credentialVault: new InMemoryCredentialVault(),
            historyRepository: new InMemoryHistoryRepository(),
            screenCaptureService: new MockScreenCaptureService(scopeGuard));
        Assert.True(services.SharedState.SaveProviderCredential("example-provider-a", "sample-key", out _));
        services.SharedState.SelectModelFromModelPage("example-a-guided");
        services.SharedState.SetDefaultCaptureSourceFromSettings(CaptureSource.Window);

        var window = new MainWindow(services);
        try
        {
            window.Width = 960;
            window.Height = 540;
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var homeView = Assert.IsType<HomeView>(window.FindControl<ContentControl>("PageContent")!.Content);
            homeView.FindControl<Button>("StartSessionButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            var picker = Assert.Single(window.OwnedWindows.OfType<WindowPickerDialog>());
            var secondCard = Assert.IsType<Button>(picker.FindControl<UniformGrid>("WindowCardsGrid")!.Children[1]);
            secondCard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Contains(
                "DeskMate locks capture to this window only",
                picker.FindControl<TextBlock>("SelectionHintText")!.Text);

            picker.FindControl<Button>("ShareWindowButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            var disclosure = Assert.Single(window.OwnedWindows.OfType<ProviderDisclosureDialog>());
            var confirmButton = disclosure.GetVisualDescendants()
                .OfType<Button>()
                .First(button => Equals(button.Content, "Confirm & Start Session"));
            confirmButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.True(scopeGuard.IsWindowLocked);
            Assert.Equal(0x1002, scopeGuard.CurrentLock!.LockedWindowHandle);
            Assert.Equal(1002, scopeGuard.CurrentLock.LockedProcessId);

            for (var attempt = 0; attempt < 25 && services.SessionCoordinator.State != SessionState.Active; attempt++)
            {
                await Task.Delay(100, TestContext.Current.CancellationToken);
                Dispatcher.UIThread.RunJobs();
            }

            Assert.Equal(SessionState.Active, services.SessionCoordinator.State);

            var scopeNotice = homeView.FindControl<TextBlock>("SessionGuidanceScopeNotice")!;
            Assert.True(scopeNotice.IsVisible);
            Assert.Contains(homeView.GetVisualDescendants().OfType<TextBlock>(),
                block => block.IsEffectivelyVisible && block.Text == "Session preview · No provider is connected.");
            Assert.Equal(
                "Locked to this window only — DeskMate cannot access other windows during the session.",
                scopeNotice.Text);

            if (minimize)
            {
                window.WindowState = WindowState.Minimized;
                Assert.Equal(WindowState.Minimized, window.WindowState);
            }
            else
            {
                window.Hide();
                Assert.False(window.IsVisible);
            }

            Dispatcher.UIThread.RunJobs();
            Volatile.Write(ref candidates, [candidates[0]]);
            for (var attempt = 0; attempt < 25 && services.SessionCoordinator.State == SessionState.Active; attempt++)
            {
                await Task.Delay(100, TestContext.Current.CancellationToken);
                Dispatcher.UIThread.RunJobs();
            }

            Assert.False(scopeGuard.IsWindowLocked);
            Assert.Null(services.SessionCoordinator.SelectedWindowTarget);
            Assert.Equal(CaptureSource.Window, services.SessionCoordinator.SelectedSource);
            Assert.Equal(SessionState.Interrupted, services.SessionCoordinator.State);
            Assert.Equal(SessionFailureCode.CaptureSourceLost, services.SessionCoordinator.Failure);
            Assert.False(services.ScreenCaptureService.IsCapturing);
        }
        finally
        {
            if (window.ActiveModalWindow is { IsVisible: true } activeModal)
            {
                activeModal.Close();
            }

            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void EmptyReleaseCatalog_RendersCleanlyAcrossModelSettingsHomeAndHistoryCopy()
    {
        var emptyCatalog = new DeskMate.Application.Catalog.MockModelCatalogService(
            TimeSpan.Zero,
            builtInProviders: Array.Empty<ProviderCatalogEntry>(),
            registryProviders: Array.Empty<ProviderCatalogEntry>());
        var emptyStore = new MockUiStateStore(
            NullUserPreferencesStore.Instance,
            emptyCatalog,
            new InMemoryCredentialVault(),
            new InMemoryHistoryRepository());
        var services = AppServices.CreateInMemory(emptyStore);
        var window = new MainWindow(services);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.Null(emptyStore.Settings.SelectedModelId);
            Assert.Empty(emptyStore.InstalledModels);

            var navTabs = window.FindControl<StackPanel>("NavigationTabs")!.Children.OfType<Button>().ToArray();

            // 1. ModelView shows empty-state onboarding card with Browse button.
            navTabs.Single(b => (string?)b.Tag == "Model").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var modelView = window.GetVisualDescendants().OfType<ModelView>().Single();
            var modelCards = modelView.FindControl<StackPanel>("ModelCards")!;
            Assert.Single(modelCards.Children);
            var cardTexts = modelCards.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.Contains("No models installed yet", cardTexts);

            // 2. SettingsView disables empty DefaultModelSelector with clean placeholder.
            navTabs.Single(b => (string?)b.Tag == "Settings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var settingsView = window.GetVisualDescendants().OfType<SettingsView>().Single();
            var modelCombo = settingsView.FindControl<ComboBox>("DefaultModelSelector")!;
            Assert.False(modelCombo.IsEnabled);
            Assert.Equal("No models installed", modelCombo.PlaceholderText);

            // 3. HistoryView uses production subtitle without "session previews".
            navTabs.Single(b => (string?)b.Tag == "History").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var historyView = window.GetVisualDescendants().OfType<HistoryView>().Single();
            var historyTexts = historyView.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.Contains("Review sessions from the last 90 days.", historyTexts);
            Assert.DoesNotContain(historyTexts, text => text is not null && text.Contains("session previews", StringComparison.OrdinalIgnoreCase));

            // 4. ApiKeySetupDialog handles 0 installed providers without crashes or false "all configured" claims.
            var keyDialog = new ApiKeySetupDialog(emptyStore);
            Assert.Equal("No providers installed", keyDialog.FindControl<TextBlock>("ConfiguredCountText")!.Text);
            Assert.False(keyDialog.FindControl<Button>("AddApiKeyButton")!.IsEnabled);
            Assert.False(keyDialog.FindControl<Button>("EmptyAddApiKeyButton")!.IsEnabled);
            keyDialog.Close();
        }
        finally
        {
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
            services.Dispose();
        }
    }

    [AvaloniaFact]
    public void MainWindow_TrayPresenceAndBackgroundHotkey_HideRestoresOnlyForBlockingSetup()
    {
        var fakeHotkey = new FakeGlobalHotkeyService();
        var guard = new CaptureScopeGuard();
        var store = new MockUiStateStore(
            NullUserPreferencesStore.Instance,
            new DeskMate.Application.Catalog.MockModelCatalogService(TimeSpan.Zero),
            new InMemoryCredentialVault(),
            new InMemoryHistoryRepository());
        store.SetCloseBehavior(CloseBehavior.HideToTray);
        store.SetDefaultCaptureSourceFromSettings(CaptureSource.FullScreen);
        store.SaveProviderCredential("example-provider-a", "demo-key", out _);
        store.MarkModelDisclosureAcknowledged("example-provider-a/example-a-guided");

        var services = new AppServices(
            NullUserPreferencesStore.Instance,
            store.CatalogService,
            new DeskMate.Application.Updates.MockUpdateCheckService(TimeSpan.Zero),
            fakeHotkey,
            store,
            captureScopeGuard: guard,
            windowPickerService: new MockWindowPickerService(scopeGuard: guard),
            screenCaptureService: new MockScreenCaptureService(guard),
            audioPlaybackService: new DeskMate.Application.Audio.MockAudioPlaybackService(),
            audioCaptureService: new DeskMate.Application.Audio.MockAudioCaptureService());
        var window = new MainWindow(services)
        {
            IsTrayAvailable = true
        };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.ShellActions.HasLiveSystemTray);

            // Closing with HideToTray & live tray hides MainWindow instead of shutting down.
            window.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.IsVisible);

            // FullScreen background hotkey with acknowledged model & credential starts connecting without restoring MainWindow.
            fakeHotkey.SimulatePressed();
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.IsVisible);
            Assert.Equal(DeskMate.Domain.Session.SessionState.Connecting, services.SessionCoordinator.State);

            // Stop session via hotkey keeps MainWindow tucked in tray since tray is live.
            fakeHotkey.SimulatePressed();
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.IsVisible);
        }
        finally
        {
            window.IsTrayAvailable = false;
            window.Close();
            SessionOverlayWindow.CloseAllOpenOverlays();
            Dispatcher.UIThread.RunJobs();
            services.Dispose();
        }
    }

    private sealed class FakeGlobalHotkeyService : IGlobalHotkeyService
    {
        private bool _suspended;

        public event EventHandler? HotkeyPressed;
        public event EventHandler<string>? RegistrationFailed
        {
            add { }
            remove { }
        }

        public bool IsSupported => true;
        public SessionShortcut? RegisteredShortcut { get; private set; }
        public string? LastRegistrationError => null;

        public bool TryRegister(SessionShortcut shortcut, out string? errorReason)
        {
            RegisteredShortcut = shortcut;
            errorReason = null;
            return true;
        }

        public void Unregister() => RegisteredShortcut = null;

        public void SetSuspended(bool suspended) => _suspended = suspended;

        public void SimulatePressed()
        {
            if (!_suspended && RegisteredShortcut is not null)
            {
                HotkeyPressed?.Invoke(this, EventArgs.Empty);
            }
        }

        public void Dispose() => RegisteredShortcut = null;
    }

    private sealed class HeadlessTestShellHost(DeskMate.Application.Session.MockSessionCoordinator coordinator) : IDesktopShellHost
    {
        private SessionOverlayWindow? _overlay;

        public DeskMate.Domain.Session.SessionState CurrentSessionState => coordinator.State;
        public bool HasLiveSystemTray => false;
        public void AttachOverlay(SessionOverlayWindow overlay) => _overlay = overlay;
        public void ShowRestoreAndActivateMainWindow() { }
        public void EnsureMainWindowVisibleIfNoTray() { }

        public bool StopActiveOrConnectingSession()
        {
            if (coordinator.State is DeskMate.Domain.Session.SessionState.Active or DeskMate.Domain.Session.SessionState.Interrupted)
            {
                coordinator.BeginStopping(DateTimeOffset.UtcNow);
                return true;
            }

            if (coordinator.State == DeskMate.Domain.Session.SessionState.Connecting)
            {
                coordinator.CancelConnecting();
                return true;
            }

            return false;
        }

        public void FinalizeSessionForShutdown()
        {
            if (coordinator.State != DeskMate.Domain.Session.SessionState.Idle)
            {
                coordinator.ResetPreview(DateTimeOffset.UtcNow);
            }
        }

        public void CloseAllWindowsAndShutdown() => _overlay?.Close();
    }

    private static void PressKey(TopLevel window, Key key, RawInputModifiers modifiers, PhysicalKey physicalKey)
    {
        window.KeyPress(key, modifiers, physicalKey, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static MockUiStateStore CreatePopulatedHistoryStore()
    {
        var store = new MockUiStateStore();
        foreach (var record in MockHistory.Records)
        {
            Assert.True(store.RecordCompletedSession(record, MockHistory.SnapshotUtc));
        }

        return store;
    }

    private static Button? FindCloseDetailsButton(HistoryView historyView) =>
        historyView.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(button => button.Classes.Contains("history-close-btn"));

    private static Color ResolveBrushColor(Control control, string key)
    {
        Assert.True(
            control.TryFindResource(key, control.ActualThemeVariant, out var resource),
            $"Expected resource '{key}' to resolve for theme '{control.ActualThemeVariant}'.");
        var brush = Assert.IsAssignableFrom<ISolidColorBrush>(resource);
        return brush.Color;
    }
}
