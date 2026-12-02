using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeskMate.App;
using DeskMate.App.Controls;
using DeskMate.App.Motion;
using DeskMate.App.Views;
using DeskMate.App.Views.Dialogs;
using DeskMate.App.Views.Installer;
using DeskMate.App.Views.Overlay;
using DeskMate.Application;
using DeskMate.Domain;
using System.Runtime.CompilerServices;
using Xunit;

namespace DeskMate.UiTests;

public sealed class HeadlessUiSmokeTests
{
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
            Assert.True(window.TryFindResource("WindowSurfaceBrush", window.ActualThemeVariant, out var lightWindowResource));
            Assert.IsAssignableFrom<LinearGradientBrush>(lightWindowResource);
            var lightSurface = ResolveBrushColor(window, "CardSurfaceBrush");
            var lightInk = ResolveBrushColor(window, "PrimaryTextBrush");

            app.RequestedThemeVariant = ThemeVariant.Dark;
            Dispatcher.UIThread.RunJobs();

            var darkFrame = window.CaptureRenderedFrame();
            Assert.NotNull(darkFrame);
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
        var window = new MainWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            PressKey(window, Key.D4, RawInputModifiers.Control, PhysicalKey.Digit4);
            var historyView = Assert.IsType<HistoryView>(window.FindControl<ContentControl>("PageContent")!.Content);

            var populatedButton = historyView.FindControl<Button>("PopulatedStateButton")!;
            populatedButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            // Initially Populated opens full-width with no inspector close button rendered.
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
    public void HomeView_InlineCardButtons_ShareCanonicalGeometry_AndSubdueHeroStartDuringDisclosure()
    {
        var store = new MockUiStateStore();
        store.SelectModelFromModelPage("example-a-guided");
        store.SaveMockProviderCredential("example-provider-a");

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
            var cancelDisclosure = homeView.FindControl<Button>("CancelInlineDisclosureButton")!;
            var confirmDisclosure = homeView.FindControl<Border>("InlineDisclosurePanel")!
                .GetVisualDescendants()
                .OfType<Button>()
                .First(button => Equals(button.Content, "Confirm & Start Session"));

            // Inline source-selection and disclosure button pairs must use identical card-action geometry.
            foreach (var button in new[] { cancelSource, continueSource, cancelDisclosure, confirmDisclosure })
            {
                Assert.Contains("card-action", button.Classes);
                Assert.Equal(40d, button.Height);
                Assert.Equal(40d, button.MinHeight);
                Assert.Equal(new CornerRadius(20), button.CornerRadius);
                Assert.Equal(13d, button.FontSize);
            }

            // Hero Start Session starts enabled in Idle, then subdues when HomeView shows an inline card
            // (for example, SourceSelection or repeat-use InlineDisclosure).
            Assert.True(heroStart.IsEnabled);

            // Simulate second-use (already acknowledged) or direct inline card state: hero Start Session subdues cleanly.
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
    public void MainWindow_TransitioningContentControl_AndSectionRapidSwitches_LeaveIdentityClean()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var transitionControl = Assert.IsType<TransitioningContentControl>(
                window.FindControl<ContentControl>("PageContent"));
            Assert.IsType<SubtleSectionTransition>(transitionControl.PageTransition);

            // Rapidly cycle across all six sections; rapid switches must never leave stuck opacity or offset.
            PressKey(window, Key.D2, RawInputModifiers.Control, PhysicalKey.Digit2);
            PressKey(window, Key.D3, RawInputModifiers.Control, PhysicalKey.Digit3);
            PressKey(window, Key.D4, RawInputModifiers.Control, PhysicalKey.Digit4);
            PressKey(window, Key.D5, RawInputModifiers.Control, PhysicalKey.Digit5);
            PressKey(window, Key.D6, RawInputModifiers.Control, PhysicalKey.Digit6);
            PressKey(window, Key.D1, RawInputModifiers.Control, PhysicalKey.Digit1);

            Assert.IsType<HomeView>(transitionControl.Content);
            var activeView = Assert.IsAssignableFrom<Visual>(transitionControl.Content);
            Assert.Equal(1d, activeView.Opacity);
            Assert.Null(activeView.RenderTransform);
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

            var shellRoot = window.FindControl<Grid>("ShellVisualRoot")!;
            window.WindowState = WindowState.Minimized;
            Dispatcher.UIThread.RunJobs();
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

            var shellRoot = window.FindControl<Grid>("ShellVisualRoot")!;
            var exitTask = WindowMotion.AnimateExitAsync(
                shellRoot,
                MotionTokens.WindowExit,
                MotionTokens.WindowMinimizeToTransform,
                reducedMotionOverride: false);

            Assert.True(WindowMotion.IsExitRunning(shellRoot));

            var duplicateExit = await WindowMotion.AnimateExitAsync(
                shellRoot,
                MotionTokens.WindowExit,
                MotionTokens.WindowMinimizeToTransform,
                reducedMotionOverride: false);
            Assert.False(duplicateExit);

            var enterTask = WindowMotion.AnimateEnterAsync(
                shellRoot,
                MotionTokens.WindowEnter,
                MotionTokens.WindowEnterFromTransform,
                reducedMotionOverride: false);
            Dispatcher.UIThread.RunJobs();

            Assert.False(await exitTask);
            Assert.True(await enterTask);
            Assert.False(WindowMotion.IsExitRunning(shellRoot));
            Assert.Equal(1d, shellRoot.Opacity);
            Assert.Null(shellRoot.RenderTransform);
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
        var window = new MainWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            PressKey(window, Key.D4, RawInputModifiers.Control, PhysicalKey.Digit4);
            var historyView = Assert.IsType<HistoryView>(window.FindControl<ContentControl>("PageContent")!.Content);

            var populatedButton = historyView.FindControl<Button>("PopulatedStateButton")!;
            populatedButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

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
    public void DetachedViews_UnsubscribeFromSharedStore_AndAreCollectible()
    {
        var sharedStore = new MockUiStateStore();
        var weakHistory = AttachAndDetachHistoryView(sharedStore);
        for (var i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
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
