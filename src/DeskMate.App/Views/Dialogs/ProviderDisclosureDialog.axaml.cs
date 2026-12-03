using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DeskMate.App;
using DeskMate.App.Motion;
using DeskMate.Application.Session;
using DeskMate.Domain;

namespace DeskMate.App.Views.Dialogs;

public partial class ProviderDisclosureDialog : Window
{
    private readonly Uri? _termsUri;
    private Window? _standaloneReferenceWindow;
    private bool _isStandalone;
    private bool _standaloneResult;
    private bool _allowClose;
    private bool _isClosing;

    public ProviderDisclosureDialog()
    {
        InitializeComponent();
        DeskMateWindowIcon.Apply(this);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        ResponsiveWindowSizing.FitToPrimaryWorkArea(this);
        Closed += OnDialogClosed;
    }

    public ProviderDisclosureDialog(ProviderDisclosureContext context) : this()
    {
        ProviderModelText.Text = $"{context.ProviderName} · {context.ModelName}";
        SourceText.Text = $"Selected source: {context.SourceLabel}";
        var isLiveOrRelease = context.IsLocalTesting || context.IsLiveExternalProvider || !HomeView.IsDebugBuild;
        MicrophoneText.Text = $"Microphone audio: {(context.MicrophoneEnabled ? (isLiveOrRelease ? "On" : "On (mock state)") : "Off")}";
        if (context.IsLocalTesting || context.IsLiveExternalProvider)
        {
            RecipientText.Text = context.IsLocalTesting
                ? $"Recipient: {context.ProviderName} · Live API"
                : $"Recipient: {context.ProviderName} · External provider API";
            ProviderDataUseText.Text = context.ProviderDataUse ?? ProviderDataUseText.Text;
            const string microphoneSharing = "For models with live audio, DeskMate sends microphone audio while unmuted. If you enabled Start sessions with microphone on in Settings, it can start unmuted once the session is active.";
            var sharing = context.IsLocalTesting
                ? "Local professional testing only. By continuing, confirm you are 18 or older, your plan and region are eligible under the provider terms, and you will share only non-sensitive test content. While active, DeskMate sends JPEG frames from the selected source and the prompts you submit."
                : "By continuing, confirm you are 18 or older and your account, region, and intended use meet the provider’s terms. The integration can send your prompts and frames from the selected source. Provider charges may apply. Avoid sharing sensitive or confidential content.";
            ContentSharingText.Text = $"{sharing} {microphoneSharing}";
            if (Uri.TryCreate(context.TermsUrl, UriKind.Absolute, out var terms) && terms.Scheme == Uri.UriSchemeHttps &&
                ProviderEndpointPolicy.HasOrigin(terms) && ProviderEndpointPolicy.IsPublicHost(terms))
            {
                _termsUri = terms;
                TermsLinkButton.Content = "Open provider terms and data-use policy ↗";
            }
        }
    }

    /// <summary>
    /// Shows provider disclosure as a standalone unowned popup centered in the active monitor's
    /// working area when triggered from the background session shortcut.
    /// </summary>
    public Task<bool> ShowStandaloneAsync(Window? referenceWindow = null)
    {
        _isStandalone = true;
        _standaloneReferenceWindow = referenceWindow;
        _standaloneResult = false;
        return WindowMotion.ShowStandaloneDialogAsync(this, () => _standaloneResult, referenceWindow);
    }

    private void BeginClose(bool result)
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        _standaloneResult = result;
        _ = WindowMotion.CloseDialogWithResultAsync(
            this,
            result,
            () => _allowClose = true,
            () => (Owner as MainWindow)?.SetModalDimOverlayVisible(false));
    }

    private async void OnTermsLinkClick(object? sender, RoutedEventArgs e)
    {
        if (_termsUri is null)
        {
            TermsLinkFeedback.IsVisible = true;
            return;
        }

        if (!await Launcher.LaunchUriAsync(_termsUri))
        {
            TermsLinkFeedback.Text = "Could not open the provider terms in your browser.";
            TermsLinkFeedback.IsVisible = true;
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => BeginClose(false);

    private void OnConfirmClick(object? sender, RoutedEventArgs e) => BeginClose(true);

    private void OnDialogOpened(object? sender, EventArgs e)
    {
        if (_isStandalone)
        {
            ResponsiveWindowSizing.CenterInActiveWorkArea(this, _standaloneReferenceWindow);
        }
        else
        {
            ResponsiveWindowSizing.FitToActiveWorkArea(this, Owner as Window);
        }

        MotionPolicy.ApplyTo(this);
        if (Owner is MainWindow mainWindow)
        {
            mainWindow.SetModalDimOverlayVisible(true);
        }

        _ = WindowMotion.AnimateEnterAsync(
            Content as Visual ?? this,
            MotionTokens.DialogEnter,
            MotionTokens.DialogEnterFromTransform);
        DisclosureContentScroll.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        var isAppOrOsShutdown = e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown;
        if (!_allowClose && !isAppOrOsShutdown && !MotionPolicy.ShouldSuppressTransitions())
        {
            e.Cancel = true;
            BeginClose(false);
            return;
        }

        base.OnClosing(e);
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        _isClosing = true;
        WindowMotion.CancelInFlight(Content as Visual ?? this);
        Closed -= OnDialogClosed;
        if (Owner is MainWindow mainWindow)
        {
            mainWindow.SetModalDimOverlayVisible(false);
        }
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is not Button)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            BeginClose(false);
        }
    }
}
