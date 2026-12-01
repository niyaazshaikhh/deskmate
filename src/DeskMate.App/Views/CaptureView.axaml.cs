using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Interactivity;
using DeskMate.Application;
using DeskMate.Domain;

namespace DeskMate.App.Views;

public partial class CaptureView : UserControl
{
    private MockUiStateStore _state = null!;

    public CaptureView()
    {
        InitializeComponent();
    }

    public void Initialize(MockUiStateStore state)
    {
        _state = state;
        UpdateSelection();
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

    private void SelectWindowSource()
    {
        _state.SelectCaptureSourceFromCapturePage(CaptureSource.Window);
        UpdateSelection();
    }

    private void SelectFullScreenSource()
    {
        _state.SelectCaptureSourceFromCapturePage(CaptureSource.FullScreen);
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        var windowSelected = _state.Settings.CaptureSource == CaptureSource.Window;
        SetSelected(WindowCard, windowSelected);
        SetSelected(FullScreenCard, !windowSelected);
        SetSelected(WindowActionButton, windowSelected);
        SetSelected(FullScreenActionButton, !windowSelected);
        WindowDefaultBadge.IsVisible = windowSelected;
        FullScreenDefaultBadge.IsVisible = !windowSelected;
        WindowCheckIcon.IsVisible = windowSelected;
        FullScreenCheckIcon.IsVisible = !windowSelected;
        WindowSelectLabel.Text = windowSelected ? "Default" : "Set as default";
        FullScreenSelectLabel.Text = windowSelected ? "Set as default" : "Default";

        var windowName = windowSelected
            ? "Capture a Window, selected as the default source"
            : "Set Capture a Window as the default source";
        var fullScreenName = windowSelected
            ? "Set Capture full Screen as the default source"
            : "Capture full Screen, selected as the default source";
        AutomationProperties.SetName(WindowCard, windowName);
        AutomationProperties.SetName(WindowActionButton, windowName);
        AutomationProperties.SetName(FullScreenCard, fullScreenName);
        AutomationProperties.SetName(FullScreenActionButton, fullScreenName);
    }

    private static void SetSelected(Control control, bool selected)
    {
        control.Classes.Remove("selected");
        if (selected)
        {
            control.Classes.Add("selected");
        }
    }
}
