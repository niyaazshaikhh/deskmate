using Avalonia;
using Avalonia.Input;
using DeskMate.App.Views;
using DeskMate.App.Views.Dialogs;
using DeskMate.App.Views.Overlay;
using DeskMate.Application;
using DeskMate.Domain;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class SettingsInteractionTests
{
    [Fact]
    public void DefaultMicrophonePreference_IsOffByDefaultAndNotifiesOnChanges()
    {
        using var store = new MockUiStateStore();
        var notifications = new List<bool>();
        store.SettingsChanged += settings => notifications.Add(settings.DefaultMicrophoneOn);

        Assert.False(AppSettings.Defaults.DefaultMicrophoneOn);
        Assert.False(store.Settings.DefaultMicrophoneOn);
        Assert.NotEqual(AppSettings.Defaults, AppSettings.Defaults with { DefaultMicrophoneOn = true });

        store.SetDefaultMicrophoneOn(true);
        store.SetDefaultMicrophoneOn(true);
        store.SetDefaultMicrophoneOn(false);

        Assert.Equal([true, false], notifications);
        Assert.False(store.Settings.DefaultMicrophoneOn);
    }

    [Fact]
    public void ShortcutRecorder_IgnoresModifiersAndAppliesOneFixedCtrlAltKey()
    {
        var current = new SessionShortcut('G');
        var conflicts = new HashSet<char> { 'R' };

        var modifier = ShortcutRecordingLogic.Process(Key.LeftCtrl, KeyModifiers.Control, current, conflicts);
        Assert.Equal(ShortcutRecordStatus.WaitingForKey, modifier.Status);
        Assert.Equal(current, modifier.Shortcut);

        var letter = ShortcutRecordingLogic.Process(Key.K, KeyModifiers.Control | KeyModifiers.Alt, current, conflicts);
        Assert.Equal(ShortcutRecordStatus.Applied, letter.Status);
        Assert.Equal(new SessionShortcut('K'), letter.Shortcut);

        var digit = ShortcutRecordingLogic.Process(Key.D5, KeyModifiers.None, current, conflicts);
        Assert.Equal(ShortcutRecordStatus.Applied, digit.Status);
        Assert.Equal(new SessionShortcut('5'), digit.Shortcut);
    }

    [Fact]
    public void ShortcutRecorder_ConflictPreservesCurrentBindingForRetry()
    {
        var current = new SessionShortcut('G');
        var result = ShortcutRecordingLogic.Process(Key.R, KeyModifiers.None, current, new HashSet<char> { 'R' });

        Assert.Equal(ShortcutRecordStatus.Conflict, result.Status);
        Assert.Equal(current, result.Shortcut);
        Assert.Contains("current shortcut is unchanged", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ShortcutRecorder_StopsOnUnsupportedKeyOrExtraModifier()
    {
        var current = new SessionShortcut('G');
        var punctuation = ShortcutRecordingLogic.Process(Key.Space, KeyModifiers.None, current, new HashSet<char>());
        var shifted = ShortcutRecordingLogic.Process(Key.A, KeyModifiers.Shift, current, new HashSet<char>());

        Assert.Equal(ShortcutRecordStatus.Invalid, punctuation.Status);
        Assert.Equal(current, punctuation.Shortcut);
        Assert.Equal(ShortcutRecordStatus.Invalid, shifted.Status);
        Assert.Equal(current, shifted.Shortcut);
    }

    [Fact]
    public void ShortcutRecorder_IgnoresFixedCtrlAndAltModifiersBeforeKeyPress()
    {
        var current = new SessionShortcut('G');
        var conflicts = new HashSet<char> { 'R' };

        foreach (var fixedModifier in new[] { Key.LeftCtrl, Key.RightCtrl, Key.LeftAlt, Key.RightAlt })
        {
            var result = ShortcutRecordingLogic.Process(fixedModifier, KeyModifiers.Control | KeyModifiers.Alt, current, conflicts);
            Assert.Equal(ShortcutRecordStatus.WaitingForKey, result.Status);
            Assert.Equal(current, result.Shortcut);
        }

        var applied = ShortcutRecordingLogic.Process(Key.M, KeyModifiers.Control | KeyModifiers.Alt, current, conflicts);
        Assert.Equal(ShortcutRecordStatus.Applied, applied.Status);
        Assert.Equal(new SessionShortcut('M'), applied.Shortcut);
    }

    [Fact]
    public void ShortcutRecorder_RejectsDisallowedModifierKeysAndCtrlOrAltOnlyCombinations()
    {
        var current = new SessionShortcut('G');
        var conflicts = new HashSet<char> { 'R' };

        var cases = new[]
        {
            (Key.LeftShift, KeyModifiers.None),
            (Key.LeftShift, KeyModifiers.Shift),
            (Key.LWin, KeyModifiers.None),
            (Key.RWin, KeyModifiers.Meta),
            (Key.K, KeyModifiers.Control),
            (Key.K, KeyModifiers.Alt),
            (Key.K, KeyModifiers.Meta),
            (Key.K, KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift),
            (Key.Tab, KeyModifiers.None),
            (Key.Enter, KeyModifiers.None)
        };

        foreach (var (key, modifiers) in cases)
        {
            var result = ShortcutRecordingLogic.Process(key, modifiers, current, conflicts);
            Assert.Equal(ShortcutRecordStatus.Invalid, result.Status);
            Assert.Equal(current, result.Shortcut);
            Assert.Contains("unchanged", result.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ShortcutRecorder_CancelsOnEscapeAndPreservesCurrentShortcut()
    {
        var current = new SessionShortcut('G');
        var conflicts = new HashSet<char> { 'R' };

        var bareEscape = ShortcutRecordingLogic.Process(Key.Escape, KeyModifiers.None, current, conflicts);
        var modifiedEscape = ShortcutRecordingLogic.Process(Key.Escape, KeyModifiers.Control | KeyModifiers.Alt, current, conflicts);

        Assert.Equal(ShortcutRecordStatus.Cancelled, bareEscape.Status);
        Assert.Equal(current, bareEscape.Shortcut);
        Assert.Contains("cancelled", bareEscape.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(ShortcutRecordStatus.Cancelled, modifiedEscape.Status);
        Assert.Equal(current, modifiedEscape.Shortcut);
    }

    [Fact]
    public void ShortcutRecorder_ReplacesBindingImmediatelySyncsStoreAndPreservesReplacedOnConflict()
    {
        var store = new DeskMate.Application.MockUiStateStore();
        AppSettings? observed = null;
        store.SettingsChanged += updated => observed = updated;
        var conflicts = new HashSet<char> { 'R' };

        Assert.Equal('G', store.Settings.Shortcut.Key);

        var applied = ShortcutRecordingLogic.Process(Key.K, KeyModifiers.None, store.Settings.Shortcut, conflicts);
        Assert.Equal(ShortcutRecordStatus.Applied, applied.Status);
        var newShortcut = Assert.IsType<SessionShortcut>(applied.Shortcut);
        store.SetShortcut(newShortcut);

        Assert.NotNull(observed);
        Assert.Equal("Ctrl + Alt + K", observed!.Shortcut.ToString());
        Assert.Equal('K', store.Settings.Shortcut.Key);
        Assert.NotEqual('G', store.Settings.Shortcut.Key);

        var conflictAfterReplace = ShortcutRecordingLogic.Process(Key.R, KeyModifiers.Control | KeyModifiers.Alt, store.Settings.Shortcut, conflicts);
        Assert.Equal(ShortcutRecordStatus.Conflict, conflictAfterReplace.Status);
        Assert.Equal(new SessionShortcut('K'), conflictAfterReplace.Shortcut);
    }

    [Fact]
    public void MockApiKeyValidator_RejectsEmptyMalformedAndControlCharacterInputWithoutReflection()
    {
        Assert.Equal(MockApiKeyValidationResult.Empty, MockApiKeyValidator.Validate("   "));
        Assert.Equal(MockApiKeyValidationResult.Malformed, MockApiKeyValidator.Validate("short"));
        Assert.Equal(MockApiKeyValidationResult.ControlCharacter, MockApiKeyValidator.Validate("abcd\n1234"));
        Assert.Equal(MockApiKeyValidationResult.Malformed, MockApiKeyValidator.Validate("valid key 123"));
        Assert.Equal(MockApiKeyValidationResult.Accepted, MockApiKeyValidator.Validate("mock.key_1234"));
    }

    [Theory]
    [InlineData(-5000, 5000, -1920, 0, 1920, 1040, 96, 96, -1920, 944)]
    [InlineData(5000, -5000, 0, 0, 1600, 900, 64, 64, 1536, 0)]
    [InlineData(20, 20, -100, 50, 400, 300, 64, 64, 20, 50)]
    public void OverlayBounds_ClampFullOverlayInsideUsableWorkArea(
        int requestedX,
        int requestedY,
        int workX,
        int workY,
        int workWidth,
        int workHeight,
        int overlayWidth,
        int overlayHeight,
        int expectedX,
        int expectedY)
    {
        var position = SessionOverlayWindow.ClampPosition(
            requestedX,
            requestedY,
            workX,
            workY,
            workWidth,
            workHeight,
            overlayWidth,
            overlayHeight);

        Assert.Equal(new PixelPoint(expectedX, expectedY), position);
    }

    [Fact]
    public void OverlayBounds_RejectWorkAreaSmallerThanTheIcon()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SessionOverlayWindow.ClampPosition(0, 0, 0, 0, 40, 40, 64, 64));
    }

    [Theory]
    [InlineData(-20d, 10)]
    [InlineData(0d, 10)]
    [InlineData(9.4d, 10)]
    [InlineData(10d, 10)]
    [InlineData(54.6d, 55)]
    [InlineData(100d, 100)]
    [InlineData(140d, 100)]
    [InlineData(double.NaN, 100)]
    public void OpacityPreview_ClampsRangeBetweenMinimumTenAndHundred(double rawValue, int expectedPercent)
    {
        Assert.Equal(expectedPercent, OpacityPreviewLogic.ClampPercent(rawValue));
    }

    [Fact]
    public void OpacityPreview_EvaluatesIdleAndActiveFloatingLifecycleCleanly()
    {
        Assert.Equal(
            OpacityPreviewAction.HideTemporaryPreview,
            OpacityPreviewLogic.Evaluate(hasActiveSessionOverlay: false, isAdjustingTrigger: false, pointerPressed: false));

        Assert.Equal(
            OpacityPreviewAction.ShowTemporaryPreviewHoldOpen,
            OpacityPreviewLogic.Evaluate(hasActiveSessionOverlay: false, isAdjustingTrigger: true, pointerPressed: true));

        Assert.Equal(
            OpacityPreviewAction.ShowTemporaryPreviewAndScheduleHide,
            OpacityPreviewLogic.Evaluate(hasActiveSessionOverlay: false, isAdjustingTrigger: true, pointerPressed: false));

        Assert.Equal(
            OpacityPreviewAction.UpdateActiveOverlayOnly,
            OpacityPreviewLogic.Evaluate(hasActiveSessionOverlay: true, isAdjustingTrigger: true, pointerPressed: true));

        Assert.Equal(
            OpacityPreviewAction.UpdateActiveOverlayOnly,
            OpacityPreviewLogic.Evaluate(hasActiveSessionOverlay: true, isAdjustingTrigger: false, pointerPressed: false));
    }

    [Fact]
    public void OpacityPreview_BroadcastsClampedOpacityUpdatesAcrossStoreAndOverlay()
    {
        var store = new DeskMate.Application.MockUiStateStore();
        double? observedOpacity = null;
        void Handler(double opacity) => observedOpacity = opacity;
        SessionOverlayWindow.SessionOpacityChanged += Handler;
        try
        {
            var clamped = OpacityPreviewLogic.ClampPercent(4d);
            store.SetSessionIconOpacity(clamped);
            SessionOverlayWindow.SetSessionOpacity(clamped);

            Assert.Equal(10, store.Settings.SessionIconOpacity.Value);
            Assert.Equal(0.1d, observedOpacity);

            SessionOverlayWindow.SetSessionOpacity(65);
            Assert.Equal(0.65d, observedOpacity);
        }
        finally
        {
            SessionOverlayWindow.SetSessionOpacity(100);
            SessionOverlayWindow.SessionOpacityChanged -= Handler;
        }
    }

    [Theory]
    [InlineData(0d, true, 10)]
    [InlineData(4.2d, true, 10)]
    [InlineData(9.9d, true, 10)]
    [InlineData(10d, false, 10)]
    [InlineData(50d, false, 50)]
    [InlineData(100d, false, 100)]
    public void OpacitySlider_VisualZeroToHundredScaleCoercesBelowTenBackToTen(
        double sliderValue,
        bool expectedCoerced,
        int expectedPercent)
    {
        var coerced = OpacityPreviewLogic.ShouldCoerceSliderValue(sliderValue, out var percent);

        Assert.Equal(expectedCoerced, coerced);
        Assert.Equal(expectedPercent, percent);
    }

    [Theory]
    [InlineData(0, "View, edit, or add keys securely · No keys configured")]
    [InlineData(1, "View, edit, or add keys securely · 1 provider configured")]
    [InlineData(2, "View, edit, or add keys securely · 2 providers configured")]
    public void SettingsApiCardStatus_FormatsNonSecretCountsWithoutSecrets(int configuredCount, string expectedStatus)
    {
        Assert.Equal(expectedStatus, SettingsView.FormatApiKeyCardStatus(configuredCount));
    }

    [Fact]
    public void ApiKeySetupLogic_PreservesExistingAndUnrelatedCredentialsAcrossValidationAndReplacement()
    {
        var store = new DeskMate.Application.MockUiStateStore();
        var initialA = ApiKeySetupLogic.TryValidateAndSave(store, "example-provider-a", "initial.valid_key_A");
        var initialB = ApiKeySetupLogic.TryValidateAndSave(store, "example-provider-b", "initial.valid_key_B");

        Assert.True(initialA.Succeeded);
        Assert.True(initialB.Succeeded);
        Assert.Equal(1, store.GetProviderCredentialRevision("example-provider-a"));
        Assert.Equal(1, store.GetProviderCredentialRevision("example-provider-b"));

        const string invalidSecretWithControl = "secretValue\n1234";
        var controlFailure = ApiKeySetupLogic.TryValidateAndSave(store, "example-provider-a", invalidSecretWithControl);
        const string invalidShortSecret = "bad!secret";
        var malformedFailure = ApiKeySetupLogic.TryValidateAndSave(store, "example-provider-a", invalidShortSecret);
        var emptyFailure = ApiKeySetupLogic.TryValidateAndSave(store, "example-provider-a", "   ");

        Assert.False(controlFailure.Succeeded);
        Assert.False(malformedFailure.Succeeded);
        Assert.False(emptyFailure.Succeeded);
        Assert.DoesNotContain("secretValue", controlFailure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(invalidShortSecret, malformedFailure.Message, StringComparison.Ordinal);

        Assert.True(store.HasConfiguredCredential("example-provider-a"));
        Assert.Equal(1, store.GetProviderCredentialRevision("example-provider-a"));
        Assert.True(store.HasConfiguredCredential("example-provider-b"));
        Assert.Equal(1, store.GetProviderCredentialRevision("example-provider-b"));

        var replacedA = ApiKeySetupLogic.TryValidateAndSave(store, "example-provider-a", "replacement.valid_key_123456");
        Assert.True(replacedA.Succeeded);
        Assert.Equal(2, replacedA.SavedCredential?.Revision);
        Assert.Equal(DeskMate.Application.ConfiguredProviderCredential.FixedMaskPlaceholder, replacedA.SavedCredential?.MaskedPlaceholder);
        Assert.Equal(1, store.GetProviderCredentialRevision("example-provider-b"));
    }

    [Fact]
    public void OverlayPlacement_ResolvesDefaultTopRightAndSurvivesHideAndShowWithClamping()
    {
        var store = new DeskMate.Application.MockUiStateStore();
        var display = new OverlayDisplayBounds(
            WorkAreaX: 0,
            WorkAreaY: 0,
            WorkAreaWidth: 1920,
            WorkAreaHeight: 1032,
            Scaling: 1.25);

        var initial = SessionOverlayWindow.ResolveInitialPosition(store, display);
        Assert.Equal(new PixelPoint(1820, 110), initial);
        Assert.Null(store.SessionOverlayPosition);

        var committed = SessionOverlayWindow.CommitDraggedPosition(
            new PixelPoint(2100, 990),
            display,
            store);
        Assert.Equal(new PixelPoint(1850, 962), committed);
        Assert.Equal(new DeskMate.Application.OverlayPosition(1850, 962), store.SessionOverlayPosition);

        var restored = SessionOverlayWindow.ResolveInitialPosition(store, display);
        Assert.Equal(new PixelPoint(1850, 962), restored);
    }

    [Fact]
    public void OverlayPlacement_MultiMonitorClampKeepsIconInsideTargetScreenWorkingArea()
    {
        var store = new DeskMate.Application.MockUiStateStore();
        var secondaryDisplay = new OverlayDisplayBounds(
            WorkAreaX: 1920,
            WorkAreaY: 0,
            WorkAreaWidth: 1600,
            WorkAreaHeight: 860,
            Scaling: 1d);

        var clampedTopLeft = SessionOverlayWindow.ClampToDisplay(new PixelPoint(1900, -25), secondaryDisplay);
        Assert.Equal(new PixelPoint(1920, 0), clampedTopLeft);

        var committedBottomRight = SessionOverlayWindow.CommitDraggedPosition(
            new PixelPoint(3510, 840),
            secondaryDisplay,
            store);
        Assert.Equal(new PixelPoint(3464, 804), committedBottomRight);
        Assert.Equal(new PixelPoint(3464, 804), SessionOverlayWindow.ResolveInitialPosition(store, secondaryDisplay));
    }

    [Fact]
    public void OpacityPreview_HoldsOpenWhileDraggingPreviewEvenWhenSliderReleased()
    {
        Assert.Equal(
            OpacityPreviewAction.ShowTemporaryPreviewHoldOpen,
            OpacityPreviewLogic.Evaluate(
                hasActiveSessionOverlay: false,
                isAdjustingTrigger: false,
                pointerPressed: false,
                draggingPreview: true));

        Assert.Equal(
            OpacityPreviewAction.HideTemporaryPreview,
            OpacityPreviewLogic.Evaluate(
                hasActiveSessionOverlay: false,
                isAdjustingTrigger: false,
                pointerPressed: false,
                draggingPreview: false));
    }

    [Fact]
    public void OverlayDrag_NeverActivatesOrRestoresMainWindowForActiveOrPreviewOverlays()
    {
        var store = new DeskMate.Application.MockUiStateStore();
        var display = new OverlayDisplayBounds(
            WorkAreaX: 0,
            WorkAreaY: 0,
            WorkAreaWidth: 1920,
            WorkAreaHeight: 1032,
            Scaling: 1d);

        var activeOutcome = SessionOverlayWindow.EvaluateDragOutcome(
            new PixelPoint(2050, 990),
            display,
            store,
            isTemporaryPreview: false);
        Assert.Equal(new PixelPoint(1864, 976), activeOutcome.FinalPosition);
        Assert.True(activeOutcome.PersistedToStore);
        Assert.False(activeOutcome.ShouldActivateOwner);
        Assert.False(activeOutcome.ShouldRestoreOwnerWindow);
        Assert.False(activeOutcome.ShouldResumePreviewAutoHide);

        var repeatedOutcome = SessionOverlayWindow.EvaluateDragOutcome(
            new PixelPoint(2050, 990),
            display,
            store,
            isTemporaryPreview: false);
        Assert.False(repeatedOutcome.PersistedToStore);
        Assert.False(repeatedOutcome.ShouldActivateOwner);
        Assert.False(repeatedOutcome.ShouldRestoreOwnerWindow);

        var previewOutcome = SessionOverlayWindow.EvaluateDragOutcome(
            new PixelPoint(420, 310),
            display,
            store,
            isTemporaryPreview: true);
        Assert.Equal(new PixelPoint(420, 310), previewOutcome.FinalPosition);
        Assert.True(previewOutcome.PersistedToStore);
        Assert.False(previewOutcome.ShouldActivateOwner);
        Assert.False(previewOutcome.ShouldRestoreOwnerWindow);
        Assert.True(previewOutcome.ShouldResumePreviewAutoHide);
        Assert.Equal(new PixelPoint(420, 310), SessionOverlayWindow.ResolveInitialPosition(store, display));
    }

    [Fact]
    public void OverlayLifecycle_CloseAllOpenOverlaysIsSafeWhenNoneAreOpen()
    {
        Assert.Equal(0, SessionOverlayWindow.CloseAllOpenOverlays());
    }

    [Theory]
    [InlineData(20d, 75, 42d)]
    [InlineData(75d, 75, 42d)]
    [InlineData(100d, 100, 56d)]
    [InlineData(150d, 150, 84d)]
    [InlineData(240d, 150, 84d)]
    [InlineData(double.NaN, 100, 56d)]
    public void OverlaySize_ClampsRangeAndScalesDimensionsProportionally(
        double rawValue,
        int expectedPercent,
        double expectedTileSize)
    {
        var clamped = OpacityPreviewLogic.ClampSizePercent(rawValue);
        Assert.Equal(expectedPercent, clamped);

        var metrics = SessionOverlayWindow.CalculateScaledDimensions(clamped);
        Assert.Equal(expectedPercent, metrics.SizePercent);
        Assert.Equal(expectedTileSize, metrics.TileSize);
        Assert.True(metrics.CornerRadius > 0);
        Assert.True(metrics.MarkWidth > 0 && metrics.MarkHeight > 0);
        Assert.True(metrics.DotSize > 0);
    }

    [Fact]
    public void OverlayPlacement_ClampsScaledOverlayDimensionsInsideWorkingArea()
    {
        var store = new DeskMate.Application.MockUiStateStore();
        var display = new OverlayDisplayBounds(
            WorkAreaX: 0,
            WorkAreaY: 0,
            WorkAreaWidth: 1920,
            WorkAreaHeight: 1032,
            Scaling: 1.25);

        store.SetSessionIconSize(75);
        var smallClamped = SessionOverlayWindow.CommitDraggedPosition(new PixelPoint(1900, 1000), display, store);
        Assert.Equal(new PixelPoint(1868, 980), smallClamped);

        store.SetSessionIconSize(150);
        var enlargedClamped = SessionOverlayWindow.ClampToDisplay(smallClamped, display, store.Settings.SessionIconSize.Value);
        Assert.Equal(new PixelPoint(1815, 927), enlargedClamped);
    }

    [Fact]
    public void OverlayAppearance_BroadcastsClampedSizeColorAndOpacity()
    {
        OverlayAppearanceState? observed = null;
        void Handler(OverlayAppearanceState state) => observed = state;
        SessionOverlayWindow.SessionAppearanceChanged += Handler;
        try
        {
            SessionOverlayWindow.SetSessionAppearance(4, 240, OverlayIconColor.Black);
            Assert.NotNull(observed);
            Assert.Equal(10, observed!.Value.OpacityPercent);
            Assert.Equal(150, observed.Value.SizePercent);
            Assert.Equal(OverlayIconColor.Black, observed.Value.Color);
        }
        finally
        {
            SessionOverlayWindow.SetSessionAppearance(100, 100, OverlayIconColor.White);
            SessionOverlayWindow.SessionAppearanceChanged -= Handler;
        }
    }

    [Theory]
    [InlineData(100, 100, OverlayIconColor.White, "Opacity 100% · Size 100% · White")]
    [InlineData(45, 130, OverlayIconColor.Black, "Opacity 45% · Size 130% · Black")]
    public void SettingsSessionIconCard_FormatsSummaryWithoutSecrets(
        int opacityPercent,
        int sizePercent,
        OverlayIconColor color,
        string expected)
    {
        Assert.Equal(expected, SettingsView.FormatSessionIconCardStatus(opacityPercent, sizePercent, color));
    }
}
