using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DeskMate.App.Views.Overlay;
using DeskMate.Application;
using DeskMate.Domain;

namespace DeskMate.App.Views;

public readonly record struct CaptureStatusInfo(string Label, bool IsActive);

public readonly record struct CaptureSelectionPresentation(
    string WindowActionLabel,
    string FullScreenActionLabel,
    string WindowAccessibleName,
    string FullScreenAccessibleName);

/// <summary>
/// Pure view-model logic for CaptureView selection labels, accessible descriptions, and mock session status.
/// Keeps UI behavior and shared-store assertions unit-testable without live OS capture hooks.
/// </summary>
public static class CaptureViewLogic
{
    public static CaptureStatusInfo ResolveStatus(bool isMockSessionActive) =>
        isMockSessionActive
            ? new CaptureStatusInfo("Capture active", IsActive: true)
            : new CaptureStatusInfo("Capture is off", IsActive: false);

    public static CaptureSelectionPresentation ResolveSelection(CaptureSource selectedSource)
    {
        var windowSelected = selectedSource == CaptureSource.Window;
        return new CaptureSelectionPresentation(
            WindowActionLabel: windowSelected ? "Current default" : "Set as default",
            FullScreenActionLabel: windowSelected ? "Set as default" : "Current default",
            WindowAccessibleName: windowSelected
                ? "Capture a Window, selected as the default source"
                : "Set Capture a Window as the default source",
            FullScreenAccessibleName: windowSelected
                ? "Set Capture full Screen as the default source"
                : "Capture full Screen, selected as the default source");
    }
}

public partial class CaptureView : UserControl
{
    private MockUiStateStore _state = null!;
    private MainWindow? _ownerWindow;

    public CaptureView()
    {
        InitializeComponent();
    }

    public void Initialize(MockUiStateStore state, MainWindow? ownerWindow = null)
    {
        _state = state;
        _ownerWindow = ownerWindow;
        UpdateSelection();
        UpdateCaptureStatus();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateCaptureStatus();
    }

    private void OnWindowCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            SelectWindowSource();
        }
    }

    private void OnFullScreenCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            SelectFullScreenSource();
        }
    }

    private void OnWindowSourceClick(object? sender, RoutedEventArgs e) => SelectWindowSource();

    private void OnFullScreenSourceClick(object? sender, RoutedEventArgs e) => SelectFullScreenSource();

    private void SelectWindowSource() => SelectCaptureSource(CaptureSource.Window);

    private void SelectFullScreenSource() => SelectCaptureSource(CaptureSource.FullScreen);

    private void SelectCaptureSource(CaptureSource source)
    {
        var changed = _state.Settings.CaptureSource != source;
        _state.SelectCaptureSourceFromCapturePage(source);
        UpdateSelection();
        if (changed)
        {
            _ownerWindow?.ShowToast("Default capture mode updated");
        }
    }

    private void UpdateCaptureStatus()
    {
        var status = CaptureViewLogic.ResolveStatus(SessionOverlayWindow.HasActiveSessionOverlay);
        CaptureStatusText.Text = status.Label;
        CaptureStatusDot.Bind(
            Border.BackgroundProperty,
            this.GetResourceObservable(status.IsActive ? "SuccessBrush" : "AccessibleTertiaryTextBrush"));
        CaptureStatusText.Bind(
            TextBlock.ForegroundProperty,
            this.GetResourceObservable(status.IsActive ? "PrimaryTextBrush" : "SecondaryTextBrush"));
        AutomationProperties.SetName(CaptureStatusPill, $"Capture status: {status.Label}");
    }

    private void UpdateSelection()
    {
        var selected = _state.Settings.CaptureSource;
        var windowSelected = selected == CaptureSource.Window;
        var presentation = CaptureViewLogic.ResolveSelection(selected);

        SetSelected(WindowCard, windowSelected);
        SetSelected(FullScreenCard, !windowSelected);
        SetSelected(WindowActionButton, windowSelected);
        SetSelected(FullScreenActionButton, !windowSelected);

        WindowDefaultBadge.IsVisible = windowSelected;
        FullScreenDefaultBadge.IsVisible = !windowSelected;
        WindowCheckIcon.IsVisible = windowSelected;
        FullScreenCheckIcon.IsVisible = !windowSelected;

        WindowSelectLabel.Text = presentation.WindowActionLabel;
        FullScreenSelectLabel.Text = presentation.FullScreenActionLabel;

        AutomationProperties.SetName(WindowCard, presentation.WindowAccessibleName);
        AutomationProperties.SetName(WindowActionButton, presentation.WindowAccessibleName);
        AutomationProperties.SetName(FullScreenCard, presentation.FullScreenAccessibleName);
        AutomationProperties.SetName(FullScreenActionButton, presentation.FullScreenAccessibleName);
    }

    private static void SetSelected(Control control, bool selected) =>
        control.Classes.Set("selected", selected);
}
