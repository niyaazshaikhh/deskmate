using Avalonia;
using Avalonia.Input;
using DeskMate.App.Views;
using DeskMate.App.Views.Dialogs;
using DeskMate.App.Views.Overlay;
using DeskMate.Domain;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class SettingsInteractionTests
{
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
}
