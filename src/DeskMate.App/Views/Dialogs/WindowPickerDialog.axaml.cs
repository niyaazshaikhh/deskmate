using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using DeskMate.App.Controls;
using DeskMate.App.Motion;
using DeskMate.Application.Capture;

namespace DeskMate.App.Views.Dialogs;

public partial class WindowPickerDialog : Window
{
    private const int ThumbnailMaxWidth = 320;
    private const int ThumbnailMaxHeight = 180;
    private const int AppIconSize = 32;
    private const int MaxConcurrentCaptures = 4;

    private readonly IWindowPickerService _windowPickerService;
    private readonly OpenWindowCandidate? _currentWorkingWindow;
    private readonly List<Bitmap> _ownedBitmaps = [];
    private readonly List<CardVisualEntry> _cards = [];

    private CancellationTokenSource? _loadCts;
    private OpenWindowCandidate? _selectedCandidate;
    private OpenWindowCandidate? _standaloneResult;
    private Window? _standaloneReferenceWindow;
    private bool _isStandalone;
    private bool _allowClose;
    private bool _isClosing;
    private bool _isClosed;

    public WindowPickerDialog() : this(new MockWindowPickerService(), currentWorkingWindow: null)
    {
    }

    public WindowPickerDialog(
        IWindowPickerService windowPickerService,
        OpenWindowCandidate? currentWorkingWindow = null)
    {
        _windowPickerService = windowPickerService ?? throw new ArgumentNullException(nameof(windowPickerService));
        _currentWorkingWindow = currentWorkingWindow;
        InitializeComponent();
        DeskMateWindowIcon.Apply(this);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        ResponsiveWindowSizing.FitToPrimaryWorkArea(this);
        InitializeCurrentWindowBanner();
        Closed += OnDialogClosed;
    }

    /// <summary>Gets the currently selected candidate window in tests or inspection.</summary>
    public OpenWindowCandidate? SelectedCandidate => _selectedCandidate;

    /// <summary>Gets the active third-party window detected immediately before the shortcut opened the picker.</summary>
    public OpenWindowCandidate? CurrentWorkingWindow => _currentWorkingWindow;

    /// <summary>
    /// Shows the picker as a standalone unowned popup centered in the active monitor's working area
    /// so background global hotkey sessions do not restore the main window.
    /// </summary>
    public Task<OpenWindowCandidate?> ShowStandaloneAsync(Window? referenceWindow = null)
    {
        _isStandalone = true;
        _standaloneReferenceWindow = referenceWindow;
        _standaloneResult = null;
        return WindowMotion.ShowStandaloneDialogAsync(this, () => _standaloneResult, referenceWindow);
    }

    private sealed record CardVisualEntry(
        OpenWindowCandidate Candidate,
        Button Button,
        Image ThumbnailImage,
        StackPanel PlaceholderPanel,
        TextBlock PlaceholderLabel,
        Image IconImage,
        LucideIcon FallbackIcon);

    private void BeginClose(OpenWindowCandidate? result)
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        _standaloneResult = result;
        CancelPendingLoads();
        _ = WindowMotion.CloseDialogWithResultAsync(
            this,
            result,
            () => _allowClose = true,
            () => (Owner as MainWindow)?.SetModalDimOverlayVisible(false));
    }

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
        UpdateGridColumns(WindowsScrollViewer.Bounds.Width);
        if (Owner is MainWindow mainWindow)
        {
            mainWindow.SetModalDimOverlayVisible(true);
        }

        _ = WindowMotion.AnimateEnterAsync(
            Content as Visual ?? this,
            MotionTokens.DialogEnter,
            MotionTokens.DialogEnterFromTransform);

        _ = RefreshWindowsAsync();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        var isAppOrOsShutdown = e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown;
        if (!_allowClose && !isAppOrOsShutdown && !MotionPolicy.ShouldSuppressTransitions())
        {
            e.Cancel = true;
            BeginClose(null);
            return;
        }

        base.OnClosing(e);
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        _isClosing = true;
        _isClosed = true;
        ClearOwnedCardsAndBitmaps();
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

    private void OnRefreshClick(object? sender, RoutedEventArgs e) => _ = RefreshWindowsAsync();

    private void OnCloseClick(object? sender, RoutedEventArgs e) => BeginClose(null);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => BeginClose(null);

    private void OnShareWindowClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedCandidate is not null)
        {
            BeginClose(_selectedCandidate);
        }
    }

    private void OnShareCurrentWindowClick(object? sender, RoutedEventArgs e)
    {
        if (_currentWorkingWindow is null)
        {
            return;
        }

        _selectedCandidate = _currentWorkingWindow;
        BeginClose(_currentWorkingWindow);
    }

    private void InitializeCurrentWindowBanner()
    {
        if (_currentWorkingWindow is null)
        {
            CurrentWindowBanner.IsVisible = false;
            return;
        }

        CurrentWindowTitleText.Text = _currentWorkingWindow.Title;
        CurrentWindowBanner.IsVisible = true;
    }

    private async Task LoadCurrentWindowIconAsync(OpenWindowCandidate currentWindow, CancellationToken ct)
    {
        try
        {
            var iconBytes = await _windowPickerService.GetAppIconAsync(currentWindow.Handle, AppIconSize, ct);
            if (iconBytes is not { BgraPixels.Length: > 0, Width: > 0, Height: > 0 } ||
                ct.IsCancellationRequested || _isClosing || _isClosed)
            {
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested || _isClosing || _isClosed)
                {
                    return;
                }

                var iconBitmap = CreateWriteableBitmap(iconBytes, AlphaFormat.Unpremul);
                _ownedBitmaps.Add(iconBitmap);
                CurrentWindowIconImage.Source = iconBitmap;
                CurrentWindowIconImage.IsVisible = true;
                CurrentWindowFallbackIcon.IsVisible = false;
            });
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void OnScrollViewerSizeChanged(object? sender, SizeChangedEventArgs e) =>
        UpdateGridColumns(e.NewSize.Width);

    private void UpdateGridColumns(double availableWidth)
    {
        var columns = availableWidth switch
        {
            <= 0 => 3,
            >= 540 => 3,
            >= 340 => 2,
            _ => 1
        };

        if (WindowCardsGrid.Columns != columns)
        {
            WindowCardsGrid.Columns = columns;
        }
    }

    private async Task RefreshWindowsAsync()
    {
        if (_isClosing || _isClosed)
        {
            return;
        }

        var previouslySelectedHandle = _selectedCandidate?.Handle;
        ClearOwnedCardsAndBitmaps();

        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var ct = cts.Token;

        if (_currentWorkingWindow is { } currentWindow)
        {
            _ = LoadCurrentWindowIconAsync(currentWindow, ct);
        }

        SetSelectedCandidate(null);
        EmptyStatePanel.IsVisible = false;
        WindowsScrollViewer.IsVisible = false;
        LoadingStatePanel.IsVisible = true;
        RefreshButton.IsEnabled = false;

        IReadOnlyList<OpenWindowCandidate> windows;
        try
        {
            windows = await _windowPickerService.GetOpenWindowsAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch
        {
            windows = Array.Empty<OpenWindowCandidate>();
        }
        finally
        {
            if (!_isClosed)
            {
                RefreshButton.IsEnabled = true;
            }
        }

        if (ct.IsCancellationRequested || _isClosing || _isClosed)
        {
            return;
        }

        LoadingStatePanel.IsVisible = false;
        if (windows.Count == 0)
        {
            WindowsScrollViewer.IsVisible = false;
            EmptyStatePanel.IsVisible = true;
            EmptyRefreshButton.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
            return;
        }

        EmptyStatePanel.IsVisible = false;
        WindowsScrollViewer.IsVisible = true;

        Button? restoredCardButton = null;
        foreach (var candidate in windows)
        {
            var entry = CreateWindowCard(candidate);
            _cards.Add(entry);
            WindowCardsGrid.Children.Add(entry.Button);

            if (previouslySelectedHandle is not null && candidate.Handle == previouslySelectedHandle.Value)
            {
                SetSelectedCandidate(candidate);
                restoredCardButton = entry.Button;
            }
        }

        if (restoredCardButton is not null)
        {
            restoredCardButton.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
        }
        else if (_cards.Count > 0)
        {
            _cards[0].Button.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
        }

        await LoadCardMediaAsync(_cards.ToArray(), ct);
    }

    private async Task LoadCardMediaAsync(IReadOnlyList<CardVisualEntry> entries, CancellationToken ct)
    {
        using var gate = new SemaphoreSlim(MaxConcurrentCaptures, MaxConcurrentCaptures);

        var tasks = entries.Select(async entry =>
        {
            try
            {
                await gate.WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                if (ct.IsCancellationRequested || _isClosing || _isClosed)
                {
                    return;
                }

                var iconTask = _windowPickerService.GetAppIconAsync(entry.Candidate.Handle, AppIconSize, ct);
                var thumbTask = entry.Candidate.IsMinimized
                    ? Task.FromResult<WindowThumbnailBytes?>(null)
                    : _windowPickerService.CaptureThumbnailAsync(
                        entry.Candidate.Handle,
                        ThumbnailMaxWidth,
                        ThumbnailMaxHeight,
                        ct);

                await Task.WhenAll(iconTask, thumbTask);
                if (ct.IsCancellationRequested || _isClosing || _isClosed)
                {
                    return;
                }

                var iconBytes = await iconTask;
                var thumbBytes = await thumbTask;

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (ct.IsCancellationRequested || _isClosing || _isClosed)
                    {
                        return;
                    }

                    if (iconBytes is { BgraPixels.Length: > 0, Width: > 0, Height: > 0 })
                    {
                        var iconBitmap = CreateWriteableBitmap(iconBytes, AlphaFormat.Unpremul);
                        _ownedBitmaps.Add(iconBitmap);
                        entry.IconImage.Source = iconBitmap;
                        entry.IconImage.IsVisible = true;
                        entry.FallbackIcon.IsVisible = false;
                    }

                    if (thumbBytes is { BgraPixels.Length: > 0, Width: > 0, Height: > 0 })
                    {
                        var thumbBitmap = CreateWriteableBitmap(thumbBytes, AlphaFormat.Opaque);
                        _ownedBitmaps.Add(thumbBitmap);
                        entry.ThumbnailImage.Source = thumbBitmap;
                        entry.ThumbnailImage.IsVisible = true;
                        entry.PlaceholderPanel.IsVisible = false;
                    }
                    else if (!entry.Candidate.IsMinimized)
                    {
                        entry.PlaceholderLabel.Text = "Preview unavailable";
                    }
                });
            }
            catch (OperationCanceledException)
            {
                // Cancellation on refresh or close is expected.
            }
            catch
            {
                if (!ct.IsCancellationRequested && !_isClosing && !_isClosed && !entry.Candidate.IsMinimized)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!ct.IsCancellationRequested && !_isClosing && !_isClosed)
                        {
                            entry.PlaceholderLabel.Text = "Preview unavailable";
                        }
                    });
                }
            }
            finally
            {
                gate.Release();
            }
        });

        try
        {
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation on close or refresh.
        }
    }

    private CardVisualEntry CreateWindowCard(OpenWindowCandidate candidate)
    {
        var windowIconGeometry = this.FindResource("IconWindow") as Geometry;
        var mutedBrush = this.FindResource("MutedSurfaceBrush") as IBrush;
        var cardBorderBrush = this.FindResource("BorderBrush") as IBrush;
        var primaryTextBrush = this.FindResource("PrimaryTextBrush") as IBrush;
        var secondaryTextBrush = this.FindResource("SecondaryTextBrush") as IBrush;

        var thumbImage = new Image
        {
            Stretch = Stretch.Uniform,
            IsVisible = false
        };
        RenderOptions.SetBitmapInterpolationMode(thumbImage, BitmapInterpolationMode.HighQuality);

        var placeholderIcon = new LucideIcon
        {
            Width = 24,
            Height = 24,
            IconData = windowIconGeometry,
            Foreground = secondaryTextBrush,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        var placeholderLabel = new TextBlock
        {
            Text = candidate.IsMinimized ? "Minimized" : "Capturing preview...",
            FontSize = 11.5,
            FontWeight = FontWeight.Medium,
            Foreground = secondaryTextBrush,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        var placeholderPanel = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 6,
            Children = { placeholderIcon, placeholderLabel }
        };

        var previewGrid = new Grid
        {
            Children = { thumbImage, placeholderPanel }
        };

        if (candidate.IsMinimized)
        {
            previewGrid.Children.Add(new Border
            {
                Background = this.FindResource("CardSurfaceBrush") as IBrush,
                BorderBrush = cardBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(6, 2),
                Margin = new Thickness(6),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Child = new TextBlock
                {
                    Text = "Minimized",
                    FontSize = 10,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = secondaryTextBrush
                }
            });
        }

        var previewFrame = new Border
        {
            Height = 116,
            CornerRadius = new CornerRadius(8),
            Background = mutedBrush,
            BorderBrush = cardBorderBrush,
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Child = previewGrid
        };

        var iconImage = new Image
        {
            Width = 16,
            Height = 16,
            Stretch = Stretch.Uniform,
            IsVisible = false,
            VerticalAlignment = VerticalAlignment.Center
        };
        RenderOptions.SetBitmapInterpolationMode(iconImage, BitmapInterpolationMode.HighQuality);

        var fallbackIcon = new LucideIcon
        {
            Width = 16,
            Height = 16,
            IconData = windowIconGeometry,
            Foreground = secondaryTextBrush,
            VerticalAlignment = VerticalAlignment.Center
        };

        var iconHost = new Grid
        {
            Width = 16,
            Height = 16,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { iconImage, fallbackIcon }
        };

        var titleText = new TextBlock
        {
            Text = candidate.Title,
            FontSize = 12.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = primaryTextBrush,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };

        var processText = new TextBlock
        {
            Text = candidate.ProcessName,
            FontSize = 11,
            Foreground = secondaryTextBrush,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };

        var textStack = new StackPanel
        {
            Spacing = 1,
            Children = { titleText, processText }
        };

        var footerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("18,*"),
            ColumnSpacing = 8,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(iconHost, 0);
        Grid.SetColumn(textStack, 1);
        footerGrid.Children.Add(iconHost);
        footerGrid.Children.Add(textStack);

        var cardBody = new StackPanel
        {
            Spacing = 8,
            Children = { previewFrame, footerGrid }
        };

        var cardButton = new Button
        {
            Classes = { "window-candidate-card" },
            Content = cardBody,
            Tag = candidate
        };

        var accessibleName = candidate.IsMinimized
            ? $"{candidate.Title}, {candidate.ProcessName}, Minimized"
            : $"{candidate.Title}, {candidate.ProcessName}";
        AutomationProperties.SetName(cardButton, accessibleName);
        ToolTip.SetTip(cardButton, candidate.Title);

        cardButton.Click += (_, _) => SetSelectedCandidate(candidate);
        cardButton.DoubleTapped += (_, _) =>
        {
            SetSelectedCandidate(candidate);
            BeginClose(candidate);
        };
        cardButton.KeyDown += (_, args) => OnCardKeyDown(cardButton, candidate, args);

        return new CardVisualEntry(
            candidate,
            cardButton,
            thumbImage,
            placeholderPanel,
            placeholderLabel,
            iconImage,
            fallbackIcon);
    }

    private void OnCardKeyDown(Button cardButton, OpenWindowCandidate candidate, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (_selectedCandidate == candidate)
            {
                BeginClose(candidate);
            }
            else
            {
                SetSelectedCandidate(candidate);
            }

            return;
        }

        if (_cards.Count == 0)
        {
            return;
        }

        var currentIndex = _cards.FindIndex(entry => ReferenceEquals(entry.Button, cardButton));
        if (currentIndex < 0)
        {
            return;
        }

        var columns = Math.Max(1, WindowCardsGrid.Columns);
        var nextIndex = e.Key switch
        {
            Key.Right => Math.Min(_cards.Count - 1, currentIndex + 1),
            Key.Left => Math.Max(0, currentIndex - 1),
            Key.Down => Math.Min(_cards.Count - 1, currentIndex + columns),
            Key.Up => Math.Max(0, currentIndex - columns),
            _ => -1
        };

        if (nextIndex >= 0 && nextIndex != currentIndex)
        {
            e.Handled = true;
            var target = _cards[nextIndex];
            SetSelectedCandidate(target.Candidate);
            target.Button.Focus(NavigationMethod.Directional, KeyModifiers.None);
            target.Button.BringIntoView();
        }
    }

    private void SetSelectedCandidate(OpenWindowCandidate? candidate)
    {
        _selectedCandidate = candidate;
        foreach (var entry in _cards)
        {
            entry.Button.Classes.Set("selected", candidate is not null && entry.Candidate.Handle == candidate.Handle);
        }

        ShareWindowButton.IsEnabled = candidate is not null;
        SelectionHintText.Text = candidate is not null
            ? $"Selected: {candidate.Title} · DeskMate locks capture to this window only."
            : "Select a window above — once shared, DeskMate locks capture to that window only.";
    }

    private void CancelPendingLoads()
    {
        if (_loadCts is null)
        {
            return;
        }

        try
        {
            _loadCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _loadCts.Dispose();
        _loadCts = null;
    }

    private void ClearOwnedCardsAndBitmaps()
    {
        CancelPendingLoads();

        CurrentWindowIconImage.Source = null;
        CurrentWindowIconImage.IsVisible = false;
        CurrentWindowFallbackIcon.IsVisible = true;

        foreach (var entry in _cards)
        {
            entry.ThumbnailImage.Source = null;
            entry.IconImage.Source = null;
        }

        _cards.Clear();
        WindowCardsGrid.Children.Clear();

        foreach (var bitmap in _ownedBitmaps)
        {
            bitmap.Dispose();
        }

        _ownedBitmaps.Clear();
    }

    private static WriteableBitmap CreateWriteableBitmap(WindowThumbnailBytes imageBytes, AlphaFormat alphaFormat)
    {
        var bitmap = new WriteableBitmap(
            new PixelSize(imageBytes.Width, imageBytes.Height),
            new Vector(96, 96),
            Avalonia.Platform.PixelFormat.Bgra8888,
            alphaFormat);

        using var locked = bitmap.Lock();
        var rowBytesToCopy = Math.Min(imageBytes.Stride, locked.RowBytes);
        for (var y = 0; y < imageBytes.Height; y++)
        {
            Marshal.Copy(
                imageBytes.BgraPixels,
                y * imageBytes.Stride,
                nint.Add(locked.Address, y * locked.RowBytes),
                rowBytesToCopy);
        }

        return bitmap;
    }

    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            BeginClose(null);
        }
    }
}
