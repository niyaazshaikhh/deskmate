using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using DeskMate.App.Motion;
using DeskMate.Application.Updates;
using DeskMate.Domain.Updates;

namespace DeskMate.App.Views;

public partial class AboutView : UserControl
{
    public const string PreviewUpdateNotice = "Preview build · Live update checks are not connected yet";
    private IUpdateCheckService _updateCheckService = new MockUpdateCheckService(TimeSpan.Zero);
    private MainWindow? _ownerWindow;
    private CancellationTokenSource? _updateCheckCts;
    private AppUpdateInfo? _pendingAvailableUpdate;
    private bool UsesMockUpdates => _updateCheckService is MockUpdateCheckService;

    private static bool IsDebugMode =>
#if DEBUG
        true;
#else
        false;
#endif

    public AboutView()
    {
        InitializeComponent();
        VersionBadge.Text = FormatAssemblyVersion(typeof(AboutView).Assembly.GetName().Version);
        RestoreIdleUpdateButton();
        ConfigureExternalLinkMetadata();
        ConfigureDebugControls();
        DetachedFromVisualTree += OnAboutDetachedFromVisualTree;
    }

    private void OnAboutDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e) =>
        CancelPendingUpdateCheck();

    private void ConfigureExternalLinkMetadata()
    {
        ApplyDestinationMetadata(GithubLinkButton, "GitHub", AppLinks.GitHubUrl);
        ApplyDestinationMetadata(LinkedInLinkButton, "LinkedIn", AppLinks.LinkedInUrl);
        ApplyDestinationMetadata(XLinkButton, "X", AppLinks.XUrl);
        ApplyDestinationMetadata(YouTubeLinkButton, "YouTube", AppLinks.YouTubeUrl);
        ApplyDestinationMetadata(WebsiteLinkButton, "Website", AppLinks.WebsiteUrl);
        ApplyDestinationMetadata(SupportButton, "Buy me a coffee", AppLinks.SupportUrl);
    }

    private void ConfigureDebugControls()
    {
#if DEBUG
        RefreshDebugOutcomeLabel();
        MockUpdateDebugPanel.IsVisible = _updateCheckService is MockUpdateCheckService;
#else
        MockUpdateDebugPanel.IsVisible = false;
#endif
    }

    private static void ApplyDestinationMetadata(Control button, string label, string url)
    {
        button.Tag = url;
        ToolTip.SetTip(button, AppLinks.FormatDestinationToolTip(label, url, IsDebugMode));
        AutomationProperties.SetName(
            button,
            AppLinks.FormatDestinationAccessibleName(label, url, IsDebugMode));
    }

    public static string FormatAssemblyVersion(Version? version) =>
        version is null
            ? string.Empty
            : $"v{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";

    public void Initialize(string version) =>
        Initialize(version, _updateCheckService, _ownerWindow);

    public void Initialize(
        string version,
        IUpdateCheckService updateCheckService,
        MainWindow? ownerWindow = null)
    {
        _updateCheckService = updateCheckService ?? throw new ArgumentNullException(nameof(updateCheckService));
        _ownerWindow = ownerWindow;
        VersionBadge.Text = string.IsNullOrWhiteSpace(version)
            ? FormatAssemblyVersion(typeof(AboutView).Assembly.GetName().Version)
            : version;
        RestoreIdleUpdateButton();
        ConfigureDebugControls();
    }

    private async void OnCheckUpdatesClick(object? sender, RoutedEventArgs e)
    {
        if (_updateCheckCts is not null)
        {
            return;
        }

        var versionText = string.IsNullOrWhiteSpace(VersionBadge.Text)
            ? FormatAssemblyVersion(typeof(AboutView).Assembly.GetName().Version)
            : VersionBadge.Text;

        var cts = new CancellationTokenSource();
        _updateCheckCts = cts;
        SetCheckingUiState(versionText);

        try
        {
            var result = await CheckForUpdatesSafelyAsync(_updateCheckService, versionText, cts.Token);
            if (!cts.IsCancellationRequested)
            {
                ApplyUpdateResult(result);
            }
        }
        catch (OperationCanceledException)
        {
            RestoreIdleUpdateButton();
        }
        finally
        {
            if (ReferenceEquals(_updateCheckCts, cts))
            {
                _updateCheckCts = null;
            }

            cts.Dispose();
        }
    }

    public static async Task<AppUpdateCheckResult> CheckForUpdatesSafelyAsync(
        IUpdateCheckService service, string version, CancellationToken ct)
    {
        try
        {
            return await service.CheckForUpdatesAsync(version, ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not
            (OperationCanceledException or OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return new AppUpdateCheckResult(AppUpdateStatus.OfflineOrError, version);
        }
    }

    private void SetCheckingUiState(string currentVersion)
    {
        _pendingAvailableUpdate = null;
        RecheckUpdateButton.IsVisible = false;
        UpdateAvailablePanel.IsVisible = false;
        UpdateAvailableBadge.IsVisible = false;
        UpdateHelperText.IsVisible = false;
        UpdateButton.IsVisible = true;
        UpdateButton.IsEnabled = false;
        UpdateButton.Content = UsesMockUpdates ? "Running preview..." : "Checking...";
        UpdateFeedback.Classes.Remove("update-status-success");
        UpdateFeedback.Classes.Remove("update-status-error");
        UpdateFeedback.Text = UsesMockUpdates ? "Running the local update preview..." : "Checking for updates...";
        UpdateFeedback.IsVisible = true;
        AutomationProperties.SetName(UpdateButton, UsesMockUpdates ? "Running the local update preview" : $"Checking for updates for {currentVersion}");
    }

    private void RestoreIdleUpdateButton()
    {
        RecheckUpdateButton.IsVisible = false;
        UpdateAvailablePanel.IsVisible = false;
        UpdateAvailableBadge.IsVisible = false;
        UpdateFeedback.IsVisible = false;
        UpdateFeedback.Text = string.Empty;
        UpdateHelperText.Text = UsesMockUpdates ? PreviewUpdateNotice : "Updates are checked and installed manually.";
        UpdateHelperText.IsVisible = true;
        UpdateButton.IsVisible = true;
        UpdateButton.IsEnabled = true;
        var actionLabel = UsesMockUpdates ? "Run preview check" : "Check for updates";
        UpdateButton.Content = actionLabel;
        AutomationProperties.SetName(UpdateButton, actionLabel);
    }

    private void ApplyUpdateResult(AppUpdateCheckResult result)
    {
        UpdateButton.IsEnabled = true;
        UpdateFeedback.Classes.Remove("update-status-success");
        UpdateFeedback.Classes.Remove("update-status-error");

        switch (result.Status)
        {
            case AppUpdateStatus.UpToDate:
                _pendingAvailableUpdate = null;
                RestoreIdleUpdateButton();
                UpdateHelperText.IsVisible = false;
                if (!result.IsPreview)
                {
                    UpdateFeedback.Classes.Add("update-status-success");
                }
                UpdateFeedback.Text = result.IsPreview ? PreviewUpdateNotice : "DeskMate is up to date";
                UpdateFeedback.IsVisible = true;
                break;

            case AppUpdateStatus.UpdateAvailable when result.AvailableUpdate is { } available:
                var wasUpdateButtonFocused = UpdateButton.IsFocused;
                _pendingAvailableUpdate = available;
                var formattedVersion = available.Version.StartsWith('v')
                    ? available.Version
                    : $"v{available.Version}";
                UpdateAvailableBadgeText.Text = result.IsPreview
                    ? $"Simulated update ({formattedVersion})"
                    : $"Update available ({formattedVersion})";
                MockDownloadUpdateButton.Content = result.IsPreview ? "Preview download" : "Download";
                AutomationProperties.SetName(MockDownloadUpdateButton, result.IsPreview ? "Preview installer download" : "Download installer");
                AutomationProperties.SetName(RecheckUpdateButton, result.IsPreview ? "Run preview check again" : "Check for updates again");
                UpdateAvailableBadge.IsVisible = true;
                UpdateHelperText.IsVisible = false;
                UpdateFeedback.IsVisible = false;
                UpdateFeedback.Text = string.Empty;
                ReleaseNotesLinkButton.Tag = available.ReleaseNotesUrl;
                ToolTip.SetTip(ReleaseNotesLinkButton, AppLinks.FormatDestinationToolTip("Release notes", available.ReleaseNotesUrl, IsDebugMode));
                UpdateButton.IsVisible = false;
                RecheckUpdateButton.IsVisible = true;
                UpdateAvailablePanel.IsVisible = true;
                WindowMotion.AnimatePanelEnter(UpdateAvailablePanel, MotionTokens.PanelEnter, MotionTokens.PanelEnterFromTransform);
                if (wasUpdateButtonFocused)
                {
                    MockDownloadUpdateButton.Focus();
                }
                break;

            case AppUpdateStatus.OfflineOrError:
                _pendingAvailableUpdate = null;
                RecheckUpdateButton.IsVisible = false;
                UpdateAvailablePanel.IsVisible = false;
                UpdateAvailableBadge.IsVisible = false;
                UpdateHelperText.IsVisible = false;
                UpdateButton.IsVisible = true;
                UpdateButton.Content = "Try again";
                AutomationProperties.SetName(UpdateButton, result.IsPreview ? "Run preview check again" : "Try again to check for updates");
                UpdateFeedback.Classes.Add("update-status-error");
                UpdateFeedback.Text = string.IsNullOrWhiteSpace(result.ErrorMessage)
                    ? "Couldn't check for updates. Check your internet connection and try again."
                    : result.ErrorMessage;
                UpdateFeedback.IsVisible = true;
                break;

            case AppUpdateStatus.Unconfigured:
                _pendingAvailableUpdate = null;
                RestoreIdleUpdateButton();
                UpdateHelperText.IsVisible = false;
                UpdateFeedback.Text = string.IsNullOrWhiteSpace(result.ErrorMessage)
                    ? (UsesMockUpdates ? PreviewUpdateNotice : "Automatic update endpoint is not configured.")
                    : result.ErrorMessage;
                UpdateFeedback.IsVisible = true;
                break;

            default:
                _pendingAvailableUpdate = null;
                RestoreIdleUpdateButton();
                break;
        }
    }

    private async void OnMockDownloadUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (_pendingAvailableUpdate is null)
        {
            return;
        }

        var formattedVersion = _pendingAvailableUpdate.Version.StartsWith('v')
            ? _pendingAvailableUpdate.Version
            : $"v{_pendingAvailableUpdate.Version}";

        if (_updateCheckService is RemoteUpdateCheckService remoteUpdater)
        {
            if (_updateCheckCts is not null)
            {
                return;
            }

            var cts = new CancellationTokenSource();
            _updateCheckCts = cts;
            MockDownloadUpdateButton.IsEnabled = false;
            UpdateAvailableBadge.IsVisible = false;
            UpdateFeedback.Classes.Remove("update-status-error");
            UpdateFeedback.Classes.Remove("update-status-success");
            UpdateFeedback.Text = $"Downloading and verifying {formattedVersion}...";
            UpdateFeedback.IsVisible = true;

            try
            {
                var downloadResult = await remoteUpdater.DownloadAndVerifyInstallerAsync(
                    _pendingAvailableUpdate,
                    cancellationToken: cts.Token);
                if (cts.IsCancellationRequested)
                {
                    return;
                }

                if (downloadResult.Succeeded)
                {
                    UpdateFeedback.Classes.Add("update-status-success");
                    UpdateFeedback.Text = $"Verified {formattedVersion} (SHA-256 & Authenticode). Ready for manual install.";
                    _ownerWindow?.ShowToast($"Verified installer {formattedVersion}");
                }
                else
                {
                    UpdateFeedback.Classes.Add("update-status-error");
                    UpdateFeedback.Text = downloadResult.ErrorMessage ?? "Installer verification failed.";
                    _ownerWindow?.ShowToast("Installer verification failed");
                }
            }
            catch (OperationCanceledException)
            {
                UpdateFeedback.Text = "Update download cancelled.";
            }
            finally
            {
                MockDownloadUpdateButton.IsEnabled = true;
                if (ReferenceEquals(_updateCheckCts, cts))
                {
                    _updateCheckCts = null;
                }

                cts.Dispose();
            }

            return;
        }

        UpdateAvailableBadge.IsVisible = false;
        UpdateFeedback.Classes.Remove("update-status-error");
        UpdateFeedback.Classes.Remove("update-status-success");
        UpdateFeedback.Text = $"Download preview for {formattedVersion}. No file was fetched.";
        UpdateFeedback.IsVisible = true;
        _ownerWindow?.ShowToast("Installer download previewed");
    }

    private void OnCycleMockUpdateOutcomeClick(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        if (_updateCheckService is not MockUpdateCheckService mockService)
        {
            return;
        }

        mockService.MockOutcome = mockService.MockOutcome switch
        {
            AppUpdateStatus.UpToDate => AppUpdateStatus.UpdateAvailable,
            AppUpdateStatus.UpdateAvailable => AppUpdateStatus.OfflineOrError,
            _ => AppUpdateStatus.UpToDate
        };
        RefreshDebugOutcomeLabel();
        OnCheckUpdatesClick(sender, e);
#endif
    }

#if DEBUG
    private void RefreshDebugOutcomeLabel()
    {
        if (_updateCheckService is MockUpdateCheckService mockService)
        {
            var label = mockService.MockOutcome switch
            {
                AppUpdateStatus.UpdateAvailable => "Update available",
                AppUpdateStatus.OfflineOrError => "Offline / error",
                _ => "Up to date"
            };
            MockUpdateCycleButton.Content = $"Mock state: {label}";
            ToolTip.SetTip(MockUpdateCycleButton, "Cycle simulated manual update check result (Debug only)");
        }
    }
#endif

    private void OnPlaceholderLinkClick(object? sender, RoutedEventArgs e)
    {
        var destination = (sender as Control)?.Tag as string;
        LinkFeedback.Text = AppLinks.FormatLinkClickFeedback(destination, IsDebugMode);
        LinkFeedback.Opacity = 1;
    }

    private void CancelPendingUpdateCheck() =>
        _updateCheckCts?.Cancel();
}
