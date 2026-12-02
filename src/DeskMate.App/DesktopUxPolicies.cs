using Avalonia.Input;
using Avalonia.Styling;
using DeskMate.Application.Session;
using DeskMate.Domain;
using DeskMate.Domain.Session;

namespace DeskMate.App;

/// <summary>Maps persisted domain theme choices cleanly onto Avalonia theme variants.</summary>
public static class ThemeVariantPolicy
{
    public static ThemeVariant ToAvaloniaVariant(AppearanceTheme theme) => theme switch
    {
        AppearanceTheme.Light => ThemeVariant.Light,
        AppearanceTheme.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default
    };
}

public enum EscapeLayerAction
{
    None = 0,
    CloseModal = 1,
    CancelShortcutRecording = 2,
    CloseComboBox = 3,
    CloseHistoryInspector = 4
}

/// <summary>Resolves layered Escape dismissal priority for the main desktop shell.</summary>
public static class LayeredEscapePolicy
{
    public static EscapeLayerAction ResolveLayer(
        bool hasOpenModal,
        bool isShortcutRecording,
        bool hasOpenComboBox,
        bool hasOpenHistoryInspector)
    {
        if (hasOpenModal)
        {
            return EscapeLayerAction.CloseModal;
        }

        if (isShortcutRecording)
        {
            return EscapeLayerAction.CancelShortcutRecording;
        }

        if (hasOpenComboBox)
        {
            return EscapeLayerAction.CloseComboBox;
        }

        if (hasOpenHistoryInspector)
        {
            return EscapeLayerAction.CloseHistoryInspector;
        }

        return EscapeLayerAction.None;
    }
}

/// <summary>Routes window-level navigation shortcuts and suppression checks.</summary>
public static class WindowShortcutRouter
{
    private static readonly string[] OrderedTabs = ["Home", "Model", "Capture", "History", "Settings", "About"];

    public static bool ShouldSuppressWindowShortcuts(
        bool isModalOpen,
        bool isShortcutRecording,
        bool isTextEntryFocused) =>
        isModalOpen || isShortcutRecording || isTextEntryFocused;

    public static bool TryResolveNavigationTab(Key key, KeyModifiers modifiers, out string tabName)
    {
        if (modifiers != KeyModifiers.Control)
        {
            tabName = string.Empty;
            return false;
        }

        if (key == Key.OemComma)
        {
            tabName = "Settings";
            return true;
        }

        var index = key switch
        {
            Key.D1 or Key.NumPad1 => 0,
            Key.D2 or Key.NumPad2 => 1,
            Key.D3 or Key.NumPad3 => 2,
            Key.D4 or Key.NumPad4 => 3,
            Key.D5 or Key.NumPad5 => 4,
            Key.D6 or Key.NumPad6 => 5,
            _ => -1
        };

        tabName = index >= 0 ? OrderedTabs[index] : string.Empty;
        return index >= 0;
    }
}

/// <summary>Result of evaluating a main-window close request.</summary>
public enum MainWindowCloseDisposition
{
    CloseNormally = 0,
    PromptConfirmSessionExit = 1,
    HideToBackground = 2,
    ForceShutdownImmediately = 3
}

/// <summary>Determines when closing the main window hides to background, requires confirmation, or shuts down.</summary>
public static class ExitGuardPolicy
{
    public static bool ShouldConfirmClose(CloseBehavior closeBehavior, SessionState sessionState) =>
        closeBehavior == CloseBehavior.CloseApplication &&
        sessionState is SessionState.Active or SessionState.Connecting;

    public static MainWindowCloseDisposition ResolveCloseDisposition(
        CloseBehavior closeBehavior,
        SessionState sessionState,
        bool isForceShutdown,
        bool isApplicationOrOsShutdown,
        bool hasRestoreSurface)
    {
        if (isForceShutdown || isApplicationOrOsShutdown)
        {
            return MainWindowCloseDisposition.ForceShutdownImmediately;
        }

        if (ShouldConfirmClose(closeBehavior, sessionState))
        {
            return MainWindowCloseDisposition.PromptConfirmSessionExit;
        }

        if (closeBehavior == CloseBehavior.HideToTray && hasRestoreSurface)
        {
            return MainWindowCloseDisposition.HideToBackground;
        }

        return MainWindowCloseDisposition.CloseNormally;
    }
}

/// <summary>Re-entrancy gate ensuring only one modal dialog owns focus and backdrop state at a time.</summary>
public sealed class SingleModalGate
{
    public bool IsOpen { get; private set; }

    public bool TryEnter()
    {
        if (IsOpen)
        {
            return false;
        }

        IsOpen = true;
        return true;
    }

    public void Exit() => IsOpen = false;
}

/// <summary>
/// Pure routing policy determining when the global session shortcut runs standalone in the background
/// versus when DeskMate must restore <see cref="MainWindow"/> for blocking setup steps.
/// </summary>
public static class BackgroundShortcutPolicy
{
    public static bool IsBackgroundTrigger(bool isVisible, bool isMinimized, bool isActive) =>
        !isVisible || isMinimized || !isActive;

    public static bool ShouldRestoreMainWindowForPreflight(SessionPreflightOutcome outcome, bool triggeredFromBackground) =>
        triggeredFromBackground &&
        outcome is SessionPreflightOutcome.ModelSelectionRequired or SessionPreflightOutcome.ApiSetupRequired;

    public static bool ShouldRestoreMainWindowForSessionState(SessionState state, bool triggeredFromBackground) =>
        triggeredFromBackground &&
        state is not (SessionState.SelectingSource or SessionState.Disclosure or SessionState.Connecting or SessionState.Active);
}

/// <summary>
/// Pure post-selection focus target resolver deciding whether DeskMate focuses the chosen window
/// or restores focus to the previous third-party working app once sharing starts.
/// </summary>
public static class PostSelectionFocusPolicy
{
    public static nint? ResolveTargetHandle(
        bool focusSharedWindowOnStart,
        nint selectedWindowHandle,
        nint? currentWorkingWindowHandle) =>
        focusSharedWindowOnStart
            ? selectedWindowHandle != nint.Zero ? selectedWindowHandle : null
            : currentWorkingWindowHandle is { } currentHandle && currentHandle != nint.Zero
                ? currentHandle
                : null;
}
