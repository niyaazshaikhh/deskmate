using Avalonia.Controls;
using Avalonia.Automation;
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

    private void OnWindowSourceClick(object? sender, RoutedEventArgs e)
    {
        _state.SelectCaptureSourceFromCapturePage(CaptureSource.Window);
        UpdateSelection();
    }

    private void OnFullScreenSourceClick(object? sender, RoutedEventArgs e)
    {
        _state.SelectCaptureSourceFromCapturePage(CaptureSource.FullScreen);
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        var windowSelected = _state.Settings.CaptureSource == CaptureSource.Window;
        SetSelected(WindowCard, windowSelected);
        SetSelected(FullScreenCard, !windowSelected);
        WindowDefaultBadge.IsVisible = windowSelected;
        FullScreenDefaultBadge.IsVisible = !windowSelected;
        WindowSelectLabel.Text = windowSelected ? "Default" : "Set as default";
        FullScreenSelectLabel.Text = windowSelected ? "Set as default" : "Default";
        AutomationProperties.SetName(WindowCard, windowSelected ? "Capture a Window, selected as the default source" : "Set Capture a Window as the default source");
        AutomationProperties.SetName(FullScreenCard, windowSelected ? "Set Capture full Screen as the default source" : "Capture full Screen, selected as the default source");
    }

    private static void SetSelected(Button card, bool selected)
    {
        card.Classes.Remove("selected");
        if (selected)
        {
            card.Classes.Add("selected");
        }
    }
}
