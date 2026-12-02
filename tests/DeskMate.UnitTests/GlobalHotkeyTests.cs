using DeskMate.App;
using DeskMate.App.Hotkeys;
using DeskMate.Application.Hotkeys;
using DeskMate.Application.Session;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class GlobalHotkeyTests
{
    [Fact]
    public void Controller_DeferredAttachment_RegistersDesiredShortcutWhenReadyAndRollsBackOnConflict()
    {
        var ready = false;
        var registered = new List<SessionShortcut>();
        var unregisteredCount = 0;
        var conflictingShortcuts = new HashSet<char> { 'K' };
        string? failedMessage = null;

        using var controller = new GlobalHotkeyRegistrationController(
            isSupported: true,
            isReady: () => ready,
            registerBackend: (SessionShortcut shortcut, out string? error) =>
            {
                if (conflictingShortcuts.Contains(shortcut.Key))
                {
                    error = $"{shortcut} is already in use by another app or Windows shortcut. Choose a different shortcut.";
                    return false;
                }

                registered.Add(shortcut);
                error = null;
                return true;
            },
            unregisterBackend: () => unregisteredCount++);
        controller.RegistrationFailed += (_, message) => failedMessage = message;

        var initial = new SessionShortcut('G');
        Assert.True(controller.TryRegister(initial, out var initialErr));
        Assert.Null(initialErr);
        Assert.Null(controller.RegisteredShortcut);
        Assert.Empty(registered);

        // Once the window HWND becomes ready, the deferred shortcut registers immediately.
        ready = true;
        Assert.True(controller.EnsureRegisteredWhenReady());
        Assert.Null(failedMessage);
        Assert.Equal(initial, controller.RegisteredShortcut);
        Assert.Equal([initial], registered);

        // Idempotent call with the already-registered shortcut performs zero backend churn.
        Assert.True(controller.TryRegister(initial, out var sameErr));
        Assert.Null(sameErr);
        Assert.Single(registered);
        Assert.Equal(0, unregisteredCount);

        // Re-registering to an available shortcut unregisters the previous binding cleanly.
        var updated = new SessionShortcut('H');
        Assert.True(controller.TryRegister(updated, out var updatedErr));
        Assert.Null(updatedErr);
        Assert.Equal(updated, controller.RegisteredShortcut);
        Assert.Equal(1, unregisteredCount);
        Assert.Equal([initial, updated], registered);

        // Switching to a conflicting OS shortcut fails, exposes error reason, and rolls back to 'Ctrl + Alt + H'.
        var conflicting = new SessionShortcut('K');
        Assert.False(controller.TryRegister(conflicting, out var conflictErr));
        Assert.Contains("Ctrl + Alt + K", conflictErr);
        Assert.Equal(conflictErr, controller.LastRegistrationError);
        Assert.Equal(updated, controller.RegisteredShortcut);
        Assert.Equal([initial, updated, updated], registered);
    }

    [Fact]
    public void Controller_SuspendAndResume_AllowsRecordingProbesAndSuppressesTriggersWhileSuspended()
    {
        var ready = true;
        SessionShortcut? activeOsBinding = null;
        var conflicting = new HashSet<char> { 'R' };
        var triggerCount = 0;

        using var controller = new GlobalHotkeyRegistrationController(
            isSupported: true,
            isReady: () => ready,
            registerBackend: (SessionShortcut shortcut, out string? error) =>
            {
                if (conflicting.Contains(shortcut.Key))
                {
                    error = $"{shortcut} conflict";
                    return false;
                }

                activeOsBinding = shortcut;
                error = null;
                return true;
            },
            unregisterBackend: () => activeOsBinding = null);
        controller.HotkeyPressed += (_, _) => triggerCount++;

        Assert.True(controller.TryRegister(new SessionShortcut('G'), out _));
        Assert.Equal(new SessionShortcut('G'), activeOsBinding);
        Assert.True(controller.NotifyHotkeyTriggered());
        Assert.Equal(1, triggerCount);

        // Suspending releases OS binding while keeping the trigger blocked.
        controller.SetSuspended(true);
        Assert.Null(activeOsBinding);
        Assert.Null(controller.RegisteredShortcut);
        Assert.False(controller.NotifyHotkeyTriggered());
        Assert.Equal(1, triggerCount);

        // Probing a conflicting shortcut while suspended surfaces conflict without losing prior desire.
        Assert.False(controller.TryRegister(new SessionShortcut('R'), out var probeErr));
        Assert.Contains("conflict", probeErr);
        Assert.Null(activeOsBinding);

        // Probing a free shortcut validates availability while staying suspended until exit from capture.
        Assert.True(controller.TryRegister(new SessionShortcut('M'), out var freeErr));
        Assert.Null(freeErr);
        Assert.Null(activeOsBinding);

        // Resuming activates the newly accepted shortcut immediately.
        controller.SetSuspended(false);
        Assert.Equal(new SessionShortcut('M'), controller.RegisteredShortcut);
        Assert.Equal(new SessionShortcut('M'), activeOsBinding);
        Assert.True(controller.NotifyHotkeyTriggered());
        Assert.Equal(2, triggerCount);

        // Dispose unregisters deterministically and suppresses later notifications.
        controller.Dispose();
        controller.Dispose();
        Assert.Null(activeOsBinding);
        Assert.Null(controller.RegisteredShortcut);
        Assert.False(controller.NotifyHotkeyTriggered());
        Assert.Equal(2, triggerCount);
    }

    [Theory]
    [InlineData('G', true, (uint)'G')]
    [InlineData('g', true, (uint)'G')]
    [InlineData('0', true, (uint)'0')]
    [InlineData('9', true, (uint)'9')]
    [InlineData('-', false, 0u)]
    [InlineData(' ', false, 0u)]
    public void WindowsService_VirtualKeyMapping_MatchesValidShortcutCharacters(
        char key,
        bool expectedSupported,
        uint expectedVk)
    {
        var supported = WindowsGlobalHotkeyService.TryGetWin32VirtualKey(key, out var vk);

        Assert.Equal(expectedSupported, supported);
        Assert.Equal(expectedVk, vk);
    }

    [Fact]
    public void WindowsService_FormatWin32Error_ExplainsOsConflictSeparatelyFromGenericFailure()
    {
        var shortcut = new SessionShortcut('G');
        var conflictMessage = WindowsGlobalHotkeyService.FormatWin32RegistrationError(shortcut, 1409);
        var genericMessage = WindowsGlobalHotkeyService.FormatWin32RegistrationError(shortcut, 5);

        Assert.Contains("Ctrl + Alt + G", conflictMessage);
        Assert.Contains("already in use", conflictMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Windows error 5", genericMessage);
    }

    [Theory]
    [InlineData(true, false, true, false)]
    [InlineData(false, false, false, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, true)]
    public void BackgroundShortcutPolicy_IsBackgroundTrigger_DetectsHiddenMinimizedOrInactive(
        bool isVisible,
        bool isMinimized,
        bool isActive,
        bool expectedBackground)
    {
        Assert.Equal(
            expectedBackground,
            BackgroundShortcutPolicy.IsBackgroundTrigger(isVisible, isMinimized, isActive));
    }

    [Fact]
    public void BackgroundShortcutPolicy_DoesNotRestoreMainWindowForSessionFlow_RestoresOnlyForBlockingSetup()
    {
        Assert.False(BackgroundShortcutPolicy.ShouldRestoreMainWindowForSessionState(SessionState.SelectingSource, triggeredFromBackground: true));
        Assert.False(BackgroundShortcutPolicy.ShouldRestoreMainWindowForSessionState(SessionState.Disclosure, triggeredFromBackground: true));
        Assert.False(BackgroundShortcutPolicy.ShouldRestoreMainWindowForSessionState(SessionState.Connecting, triggeredFromBackground: true));
        Assert.False(BackgroundShortcutPolicy.ShouldRestoreMainWindowForSessionState(SessionState.Active, triggeredFromBackground: true));

        Assert.False(BackgroundShortcutPolicy.ShouldRestoreMainWindowForPreflight(SessionPreflightOutcome.SourceSelectionRequired, triggeredFromBackground: true));
        Assert.True(BackgroundShortcutPolicy.ShouldRestoreMainWindowForPreflight(SessionPreflightOutcome.ModelSelectionRequired, triggeredFromBackground: true));
        Assert.True(BackgroundShortcutPolicy.ShouldRestoreMainWindowForPreflight(SessionPreflightOutcome.ApiSetupRequired, triggeredFromBackground: true));

        Assert.False(BackgroundShortcutPolicy.ShouldRestoreMainWindowForPreflight(SessionPreflightOutcome.ModelSelectionRequired, triggeredFromBackground: false));
        Assert.False(BackgroundShortcutPolicy.ShouldRestoreMainWindowForPreflight(SessionPreflightOutcome.ApiSetupRequired, triggeredFromBackground: false));
    }
}
