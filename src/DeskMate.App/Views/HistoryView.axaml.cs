using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeskMate.App.Controls;
using DeskMate.App.Motion;
using DeskMate.Application;
using DeskMate.Domain;

namespace DeskMate.App.Views;

public enum HistoryTimelineVisualKind
{
    Endpoint,
    Operational,
    Warning,
    Success,
    Error
}

public sealed record HistorySessionStatusInfo(string Label, bool IsInterrupted, bool HasFailure);

/// <summary>
/// Pure formatting and status-classification helpers for History rows and the on-demand timeline inspector.
/// Keeps view rendering, theme styling, and unit tests aligned around approved operational metadata only.
/// </summary>
public static class HistoryViewLogic
{
    public const string RetentionFooterCopy =
        "90-day retention · operational events only, no transcript or captured media";

    public const string SelectRowHintCopy = "Select a session to inspect its timeline";
    public const string CloseInspectorHintCopy = "Click selected row again or press Esc to close";

    public static string FormatSessionBadge(string recordId) => recordId switch
    {
        "mock-session-2026-11-28-a" => "Session #0142",
        "mock-session-2026-11-21-b" => "Session #0139",
        var id when Guid.TryParseExact(id, "N", out _) => $"Session {id[..8]}",
        _ => recordId
    };

    public static string ResolveCaptureLabel(HistoryCaptureKind kind) => kind switch
    {
        HistoryCaptureKind.Window => "Window",
        HistoryCaptureKind.FullScreen => "Main display",
        _ => kind.ToString()
    };

    public static HistorySessionStatusInfo ResolveSessionStatus(HistoryRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (record.Events.Any(e => e.Kind == HistoryLifecycleKind.ConnectionFailed))
        {
            return new HistorySessionStatusInfo("Connection failed", IsInterrupted: false, HasFailure: true);
        }

        var interrupted = record.Events.Any(e => e.Kind == HistoryLifecycleKind.SessionInterrupted);
        if (!interrupted)
        {
            return new HistorySessionStatusInfo("Completed", IsInterrupted: false, HasFailure: false);
        }

        var resumed = record.Events.Any(e => e.Kind == HistoryLifecycleKind.SessionResumed);
        return new HistorySessionStatusInfo(
            resumed ? "Interrupted & resumed" : "Interrupted",
            IsInterrupted: true,
            HasFailure: false);
    }

    public static HistoryTimelineVisualKind ResolveTimelineVisualKind(HistoryLifecycleKind kind) => kind switch
    {
        HistoryLifecycleKind.SessionActivated or HistoryLifecycleKind.SessionEnded => HistoryTimelineVisualKind.Endpoint,
        HistoryLifecycleKind.SessionInterrupted => HistoryTimelineVisualKind.Warning,
        HistoryLifecycleKind.SessionResumed => HistoryTimelineVisualKind.Success,
        HistoryLifecycleKind.ConnectionFailed => HistoryTimelineVisualKind.Error,
        _ => HistoryTimelineVisualKind.Operational
    };

    public static string FormatElapsedOffset(DateTimeOffset sessionStartUtc, DateTimeOffset eventUtc)
    {
        var delta = eventUtc >= sessionStartUtc ? eventUtc - sessionStartUtc : TimeSpan.Zero;
        return delta.TotalHours >= 1
            ? string.Format(
                CultureInfo.InvariantCulture,
                "+{0}:{1:00}:{2:00}",
                (int)delta.TotalHours,
                delta.Minutes,
                delta.Seconds)
            : string.Format(
                CultureInfo.InvariantCulture,
                "+{0:00}:{1:00}",
                delta.Minutes,
                delta.Seconds);
    }

    public static string ResolveEventTitle(HistoryLifecycleKind kind) => kind switch
    {
        HistoryLifecycleKind.SessionActivated => "Session started",
        HistoryLifecycleKind.ConnectionSucceeded => "Connected to provider",
        HistoryLifecycleKind.CaptureStarted => "Capture started",
        HistoryLifecycleKind.SessionInterrupted => "Session interrupted",
        HistoryLifecycleKind.SessionResumed => "Session resumed",
        HistoryLifecycleKind.CaptureStopped => "Capture stopped",
        HistoryLifecycleKind.SessionEnded => "Session ended",
        HistoryLifecycleKind.ConnectionFailed => "Provider connection failed",
        _ => kind.ToString()
    };

    public static string ResolveEventDetail(
        HistoryLifecycleKind kind,
        DateTimeOffset sessionStartUtc,
        DateTimeOffset eventUtc)
    {
        var offset = FormatElapsedOffset(sessionStartUtc, eventUtc);
        var suffix = kind switch
        {
            HistoryLifecycleKind.SessionActivated => "Activation confirmed",
            HistoryLifecycleKind.ConnectionSucceeded => "Transport ready",
            HistoryLifecycleKind.CaptureStarted => "Capture feed active",
            HistoryLifecycleKind.SessionInterrupted => "Active timer paused",
            HistoryLifecycleKind.SessionResumed => "Connection & timer restored",
            HistoryLifecycleKind.CaptureStopped => "Capture source released",
            HistoryLifecycleKind.SessionEnded => "Session closed",
            HistoryLifecycleKind.ConnectionFailed => "Retry required before resume",
            _ => "Operational event"
        };

        return $"{offset} · {suffix}";
    }

    public static string FormatActiveDuration(TimeSpan activeDuration, bool includeActiveSuffix = true)
    {
        var minutes = Math.Max(1, (int)Math.Round(activeDuration.TotalMinutes));
        return includeActiveSuffix ? $"{minutes} min active" : $"{minutes} min";
    }

    public static string FormatStartTimestampWithZone(HistoryRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var local = ConvertToZone(record.StartedAtUtc, record.TimeZoneId);
        var tz = ResolveTimeZoneAbbreviation(record.TimeZoneId, local);
        return string.Format(CultureInfo.InvariantCulture, "{0:MMM d, yyyy · HH:mm} {1}", local, tz);
    }

    public static string FormatDateRangeWithZone(HistoryRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var startLocal = ConvertToZone(record.StartedAtUtc, record.TimeZoneId);
        var endLocal = ConvertToZone(record.EndedAtUtc, record.TimeZoneId);
        var tz = ResolveTimeZoneAbbreviation(record.TimeZoneId, startLocal);
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0:MMM d, yyyy · HH:mm} – {1:HH:mm} {2}",
            startLocal,
            endLocal,
            tz);
    }

    public static string FormatEventTimeWithZone(DateTimeOffset utc, string timeZoneId)
    {
        var local = ConvertToZone(utc, timeZoneId);
        var tz = ResolveTimeZoneAbbreviation(timeZoneId, local);
        return string.Format(CultureInfo.InvariantCulture, "{0:HH:mm:ss} {1}", local, tz);
    }

    public static DateTimeOffset ConvertToZone(DateTimeOffset utc, string timeZoneId)
    {
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            return TimeZoneInfo.ConvertTime(utc, zone);
        }
        catch (TimeZoneNotFoundException)
        {
            return utc;
        }
        catch (InvalidTimeZoneException)
        {
            return utc;
        }
    }

    public static string ResolveTimeZoneAbbreviation(string timeZoneId, DateTimeOffset localTime) => timeZoneId switch
    {
        "Asia/Kolkata" => "IST",
        "America/Los_Angeles" => TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles").IsDaylightSavingTime(localTime)
            ? "PDT"
            : "PST",
        _ => string.Format(CultureInfo.InvariantCulture, "UTC{0:+00;-00;+00}:{1:00}", localTime.Offset.Hours, Math.Abs(localTime.Offset.Minutes))
    };
}

public partial class HistoryView : UserControl
{
    private sealed record RowVisualEntry(
        HistoryRecord Record,
        Button RowButton,
        Grid FullContent,
        Grid CompactContent,
        EventHandler<RoutedEventArgs> ClickHandler);

    private MockUiStateStore? _state;
    private bool _isEmptyMode = true;
    private bool _subscribed;
    private bool _isCompactWidth;
    private string? _lastAnimatedInspectorSessionId;
    private bool _lastUseCompactRows;
    private HistoryRecord? _lastSelectedRecord;

    private Grid? _populatedLayoutGrid;
    private Border? _listCard;
    private Grid? _fullListHeaderRow;
    private Grid? _compactListHeaderRow;
    private TextBlock? _listFooterHintText;
    private TextBlock? _listFooterRetentionText;
    private Border? _inspectorHost;
    private ItemsControl? _rowsItemsControl;
    private IReadOnlyList<HistoryRecord> _currentRecords = [];
    private readonly Dictionary<string, RowVisualEntry> _realizedRows = new(StringComparer.Ordinal);
#if DEBUG
    private bool? _previewPopulated;
    private string? _previewSelectedId;
    private readonly Button _emptyPreviewButton;
    private readonly Button _populatedPreviewButton;
#endif

    private string? SelectedSessionId =>
#if DEBUG
        _previewPopulated.HasValue ? _previewSelectedId :
#endif
        _state?.SelectedHistorySessionId;

    private bool IsCompactWidth =>
        _isCompactWidth || Classes.Contains("compact-width");

    private string ResolveModelLabel(string modelId)
    {
#if DEBUG
        if (_previewPopulated == true)
        {
            return modelId switch
            {
                "example-a-guided" => "Aster Guided",
                "example-b-guided" => "Birch Guided",
                _ => modelId
            };
        }
#endif
        return _state?.FindInstalledModel(modelId)?.DisplayName ?? modelId;
    }

    public HistoryView()
    {
        InitializeComponent();
#if DEBUG
        _emptyPreviewButton = CreatePreviewButton("Empty", populated: false);
        _populatedPreviewButton = CreatePreviewButton("Populated", populated: true);
        var preview = new Border
        {
            VerticalAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(4),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                Children = { _emptyPreviewButton, _populatedPreviewButton }
            }
        };
        BindBrush(preview, Border.BackgroundProperty, "MutedSurfaceBrush");
        BindBrush(preview, Border.BorderBrushProperty, "BorderBrush");
        Grid.SetColumn(preview, 1);
        HistoryHeader.Children.Add(preview);
#endif
        AttachedToVisualTree += OnHistoryAttachedToVisualTree;
        DetachedFromVisualTree += OnHistoryDetachedFromVisualTree;
    }

    private void OnHistoryAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        SubscribeToStore();
        RenderHistory();
    }

    private void OnHistoryDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        UnsubscribeFromStore();
    }

    private void SubscribeToStore()
    {
        if (_state is null || _subscribed)
        {
            return;
        }

        _state.SelectedHistorySessionChanged += OnStoreHistorySelectionChanged;
        _state.HistoryChanged += OnHistoryChanged;
        _subscribed = true;
    }

    private void UnsubscribeFromStore()
    {
        if (_state is null || !_subscribed)
        {
            return;
        }

        _state.SelectedHistorySessionChanged -= OnStoreHistorySelectionChanged;
        _state.HistoryChanged -= OnHistoryChanged;
        _subscribed = false;
    }

    /// <summary>Releases store subscriptions and virtualized list visual references on shell shutdown.</summary>
    public void DisposeView()
    {
        UnsubscribeFromStore();
        ClearPopulatedReferences();
        HistoryStateContent.Content = null;
        AttachedToVisualTree -= OnHistoryAttachedToVisualTree;
        DetachedFromVisualTree -= OnHistoryDetachedFromVisualTree;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        // Track width crossing cleanly so resizing across 880px adapts full vs compact rows live.
        UpdateCompactWidthState(Classes.Contains("compact-width") || e.NewSize.Width < 808d);
    }

    public void RefreshResponsiveLayout()
    {
        var widthFallback = Bounds.Width > 0 && Bounds.Width < 808d;
        UpdateCompactWidthState(Classes.Contains("compact-width") || widthFallback);
    }

    private void UpdateCompactWidthState(bool nextCompactWidth)
    {
        if (nextCompactWidth == _isCompactWidth)
        {
            return;
        }

        _isCompactWidth = nextCompactWidth;
        if (!_isEmptyMode && _populatedLayoutGrid is not null)
        {
            UpdatePopulatedSelection(SelectedSessionId);
        }
    }

    public void Initialize(MockUiStateStore state)
    {
        ArgumentNullException.ThrowIfNull(state);

        UnsubscribeFromStore();
        _state = state;
        if (this.IsAttachedToVisualTree())
        {
            SubscribeToStore();
        }
        _state.ClearHistorySelection();
        RenderHistory();
    }

    private void OnHistoryChanged()
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            RenderHistory();
        }
        else
        {
            Dispatcher.UIThread.Post(RenderHistory);
        }
    }

#if DEBUG
    private Button CreatePreviewButton(string label, bool populated)
    {
        var button = new Button { Content = label, Classes = { "history-mode-tab" } };
        ToolTip.SetTip(button, "Preview this state. Select again to show saved history.");
        button.Click += (_, _) =>
        {
            _previewPopulated = _previewPopulated == populated ? null : populated;
            _previewSelectedId = null;
            RenderHistory();
        };
        return button;
    }
#endif

    private void OnStoreHistorySelectionChanged(string? _)
    {
        if (_isEmptyMode || _populatedLayoutGrid is null)
        {
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            UpdatePopulatedSelection(SelectedSessionId);
        }
        else
        {
            Dispatcher.UIThread.Post(() => UpdatePopulatedSelection(SelectedSessionId));
        }
    }

    private void OnHistoryKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || _isEmptyMode)
        {
            return;
        }

        if (e.Key == Key.Escape && SelectedSessionId is string openId)
        {
            e.Handled = true;
            CloseInspectorAndRestoreRowFocus(openId);
            return;
        }

        if (e.KeyModifiers == KeyModifiers.None &&
            e.Key is Key.Up or Key.Down or Key.Home or Key.End &&
            _currentRecords.Count > 0)
        {
            var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            var focusedEntry = _realizedRows.Values.FirstOrDefault(entry => ReferenceEquals(entry.RowButton, focused));
            if (focusedEntry is not null)
            {
                var index = -1;
                for (var i = 0; i < _currentRecords.Count; i++)
                {
                    if (StringComparer.Ordinal.Equals(_currentRecords[i].Id, focusedEntry.Record.Id))
                    {
                        index = i;
                        break;
                    }
                }

                if (index >= 0)
                {
                    var nextIndex = e.Key switch
                    {
                        Key.Down => Math.Min(_currentRecords.Count - 1, index + 1),
                        Key.Up => Math.Max(0, index - 1),
                        Key.Home => 0,
                        Key.End => _currentRecords.Count - 1,
                        _ => index
                    };
                    FocusRecordRowAt(nextIndex);
                    e.Handled = true;
                }
            }
        }
    }

    public bool CloseOpenInspector()
    {
        if (_isEmptyMode || SelectedSessionId is not string openId)
        {
            return false;
        }

        CloseInspectorAndRestoreRowFocus(openId);
        return true;
    }

    private void RenderHistory()
    {
        var records = _state?.HistoryRecords ?? [];
#if DEBUG
        records = _previewPopulated switch
        {
            true => MockHistory.Records,
            false => [],
            null => records
        };
        _emptyPreviewButton.Classes.Set("selected", _previewPopulated == false);
        _populatedPreviewButton.Classes.Set("selected", _previewPopulated == true);
        AutomationProperties.SetName(_emptyPreviewButton, _previewPopulated == false ? "Empty preview, selected" : "Empty preview");
        AutomationProperties.SetName(_populatedPreviewButton, _previewPopulated == true ? "Populated preview, selected" : "Populated preview");
#endif

        _isEmptyMode = records.Count == 0;
        if (_isEmptyMode)
        {
            if (_populatedLayoutGrid is not null || HistoryStateContent.Content is null)
            {
                ClearPopulatedReferences();
                HistoryStateContent.Content = BuildEmptyCard();
            }

            return;
        }

        if (!ReferenceEquals(records, _currentRecords))
        {
            ClearPopulatedReferences();
            BuildPopulatedLayout(records);
        }

        UpdatePopulatedSelection(SelectedSessionId);
        HistoryStateContent.Content = _populatedLayoutGrid;
    }

    private void ClearPopulatedReferences()
    {
        if (_rowsItemsControl is not null)
        {
            _rowsItemsControl.ContainerClearing -= OnRowContainerClearing;
            _rowsItemsControl.ItemsSource = null;
            _rowsItemsControl = null;
        }

        foreach (var entry in _realizedRows.Values)
        {
            entry.RowButton.Click -= entry.ClickHandler;
        }

        _realizedRows.Clear();
        _currentRecords = [];
        _lastSelectedRecord = null;
        _lastAnimatedInspectorSessionId = null;
        _populatedLayoutGrid = null;
        _listCard = null;
        _fullListHeaderRow = null;
        _compactListHeaderRow = null;
        _listFooterHintText = null;
        _listFooterRetentionText = null;
        _inspectorHost = null;
    }

    private Control BuildEmptyCard()
    {
        var card = new Border();
        card.Classes.Add("history-card-shell");

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto")
        };

        var iconShell = new Border
        {
            Width = 52,
            Height = 52,
            CornerRadius = new CornerRadius(26),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        iconShell.Classes.Add("history-muted-circle");

        var historyIcon = new LucideIcon
        {
            Width = 22,
            Height = 22,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IconData = ResolveIcon("IconHistory")
        };
        BindBrush(historyIcon, ForegroundProperty, "SecondaryTextBrush");
        iconShell.Child = historyIcon;

        var title = new TextBlock
        {
            Text = "No sessions yet",
            FontSize = 17,
            FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        title.Classes.Add("history-primary-text");

        var subtitle = new TextBlock
        {
            Text = "Start a session, and it will appear here after it ends.",
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 380,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        subtitle.Classes.Add("history-secondary-text");

        var centerStack = new StackPanel
        {
            Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(32, 40)
        };
        centerStack.Children.Add(iconShell);
        centerStack.Children.Add(title);
        centerStack.Children.Add(subtitle);

        var footerText = new TextBlock
        {
            Text = HistoryViewLogic.RetentionFooterCopy,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        footerText.Classes.Add("history-tertiary-text");

        var footerStrip = new Border
        {
            Padding = new Thickness(20, 11),
            Child = footerText
        };
        footerStrip.Classes.Add("history-footer-strip");

        Grid.SetRow(centerStack, 0);
        Grid.SetRow(footerStrip, 1);
        root.Children.Add(centerStack);
        root.Children.Add(footerStrip);

        card.Child = root;
        return card;
    }

    private void BuildPopulatedLayout(IReadOnlyList<HistoryRecord> records)
    {
        _currentRecords = records;

        _populatedLayoutGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,0"),
            ColumnSpacing = 0,
            VerticalAlignment = VerticalAlignment.Stretch
        };

        var listShell = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto")
        };

        // Header bar: switches cleanly between full-width column headings and compact list header
        _fullListHeaderRow = BuildFullListHeader();
        _compactListHeaderRow = BuildCompactListHeader(records.Count);
        _compactListHeaderRow.IsVisible = false;

        var headerContainer = new Grid();
        headerContainer.Children.Add(_fullListHeaderRow);
        headerContainer.Children.Add(_compactListHeaderRow);

        var headerBorder = new Border
        {
            Padding = new Thickness(25, 11),
            Child = headerContainer
        };
        headerBorder.Classes.Add("history-header-strip");

        // Virtualized list inside an internal constrained ScrollViewer (independent from right inspector)
        _rowsItemsControl = new ItemsControl
        {
            ItemsSource = records,
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            Template = new FuncControlTemplate<ItemsControl>((control, scope) =>
            {
                var presenter = new ItemsPresenter
                {
                    Name = "PART_ItemsPresenter",
                    Margin = new Thickness(10, 10),
                    [!ItemsPresenter.ItemsPanelProperty] = control[!ItemsControl.ItemsPanelProperty]
                };
                scope.Register("PART_ItemsPresenter", presenter);
                return new ScrollViewer
                {
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = presenter
                };
            }),
            ItemTemplate = new FuncDataTemplate<HistoryRecord>((record, _) =>
            {
                if (record is null)
                {
                    return null;
                }

                var entry = BuildSessionRow(record);
                _realizedRows[record.Id] = entry;
                ApplyRowVisualState(entry, _lastSelectedRecord, _lastUseCompactRows);
                return entry.RowButton;
            })
        };
        _rowsItemsControl.ContainerClearing += OnRowContainerClearing;

        // Bottom footer strip
        _listFooterHintText = new TextBlock
        {
            Text = HistoryViewLogic.SelectRowHintCopy,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        _listFooterHintText.Classes.Add("history-tertiary-text");

        _listFooterRetentionText = new TextBlock
        {
            Text = HistoryViewLogic.RetentionFooterCopy,
            FontSize = 12,
            TextAlignment = TextAlignment.Right,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        _listFooterRetentionText.Classes.Add("history-tertiary-text");

        var footerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 16
        };
        Grid.SetColumn(_listFooterHintText, 0);
        Grid.SetColumn(_listFooterRetentionText, 1);
        footerGrid.Children.Add(_listFooterHintText);
        footerGrid.Children.Add(_listFooterRetentionText);

        var footerBorder = new Border
        {
            Padding = new Thickness(20, 11),
            Child = footerGrid
        };
        footerBorder.Classes.Add("history-footer-strip");

        Grid.SetRow(headerBorder, 0);
        Grid.SetRow(_rowsItemsControl, 1);
        Grid.SetRow(footerBorder, 2);

        listShell.Children.Add(headerBorder);
        listShell.Children.Add(_rowsItemsControl);
        listShell.Children.Add(footerBorder);

        _listCard = new Border
        {
            VerticalAlignment = VerticalAlignment.Stretch,
            Child = listShell
        };
        _listCard.Classes.Add("history-card-shell");

        _inspectorHost = new Border
        {
            IsVisible = false,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        _inspectorHost.Classes.Add("history-card-shell");

        Grid.SetColumn(_listCard, 0);
        Grid.SetColumn(_inspectorHost, 1);
        _populatedLayoutGrid.Children.Add(_listCard);
        _populatedLayoutGrid.Children.Add(_inspectorHost);
    }

    private static Grid BuildFullListHeader()
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("1.75*,1.35*,0.95*,0.75*,1.65*,20"),
            ColumnSpacing = 12
        };

        var labels = new[] { "SESSION", "MODEL", "CAPTURE", "DURATION", "STARTED" };
        for (var i = 0; i < labels.Length; i++)
        {
            var text = new TextBlock { Text = labels[i] };
            text.Classes.Add("history-column-header");
            Grid.SetColumn(text, i);
            grid.Children.Add(text);
        }

        return grid;
    }

    private static Grid BuildCompactListHeader(int count)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8
        };

        var title = new TextBlock { Text = "RECENT SESSIONS" };
        title.Classes.Add("history-column-header");

        var summary = new TextBlock
        {
            Text = count == 1 ? "1 logged" : $"{count} logged",
            FontSize = 11.5,
            FontWeight = FontWeight.Medium,
            VerticalAlignment = VerticalAlignment.Center
        };
        summary.Classes.Add("history-tertiary-text");

        Grid.SetColumn(title, 0);
        Grid.SetColumn(summary, 1);
        grid.Children.Add(title);
        grid.Children.Add(summary);
        return grid;
    }

    private RowVisualEntry BuildSessionRow(HistoryRecord record)
    {
        var status = HistoryViewLogic.ResolveSessionStatus(record);
        var sessionLabel = HistoryViewLogic.FormatSessionBadge(record.Id);
        var modelLabel = ResolveModelLabel(record.ModelId);
        var captureLabel = HistoryViewLogic.ResolveCaptureLabel(record.CaptureKind);
        var durationShort = HistoryViewLogic.FormatActiveDuration(record.CumulativeActiveDuration, includeActiveSuffix: false);
        var startedText = HistoryViewLogic.FormatStartTimestampWithZone(record);

        var rowButton = new Button();
        rowButton.Classes.Add("history-row");

        // Shared chevron for full & compact views (placed cleanly inside whichever content grid is active)
        var fullChevron = CreateChevronIcon();
        var compactChevron = CreateChevronIcon();

        // Full-width row layout matching BuildFullListHeader columns cleanly
        var fullGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("1.75*,1.35*,0.95*,0.75*,1.65*,20"),
            ColumnSpacing = 12
        };

        var fullSessionStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        var fullStatusIcon = CreateStatusBadgeCircle(status, diameter: 26, iconSize: 13);
        fullStatusIcon.VerticalAlignment = VerticalAlignment.Center;

        var fullTitleStack = new StackPanel
        {
            Spacing = 1,
            VerticalAlignment = VerticalAlignment.Center
        };
        var fullSessionTitle = new TextBlock
        {
            Text = sessionLabel,
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold
        };
        fullSessionTitle.Classes.Add("history-primary-text");

        var fullStatusSub = new TextBlock
        {
            Text = status.Label,
            FontSize = 11.5
        };
        fullStatusSub.Classes.Add(status.IsInterrupted ? "history-warning-text" : "history-secondary-text");

        fullTitleStack.Children.Add(fullSessionTitle);
        fullTitleStack.Children.Add(fullStatusSub);
        fullSessionStack.Children.Add(fullStatusIcon);
        fullSessionStack.Children.Add(fullTitleStack);

        var modelCell = new TextBlock
        {
            Text = modelLabel,
            FontSize = 13,
            FontWeight = FontWeight.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        modelCell.Classes.Add("history-primary-text");

        var captureCell = new TextBlock
        {
            Text = captureLabel,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        captureCell.Classes.Add("history-secondary-text");

        var durationCell = new TextBlock
        {
            Text = durationShort,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        durationCell.Classes.Add("history-primary-text");

        var startedCell = new TextBlock
        {
            Text = startedText,
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        startedCell.Classes.Add("history-secondary-text");

        Grid.SetColumn(fullSessionStack, 0);
        Grid.SetColumn(modelCell, 1);
        Grid.SetColumn(captureCell, 2);
        Grid.SetColumn(durationCell, 3);
        Grid.SetColumn(startedCell, 4);
        Grid.SetColumn(fullChevron, 5);

        fullGrid.Children.Add(fullSessionStack);
        fullGrid.Children.Add(modelCell);
        fullGrid.Children.Add(captureCell);
        fullGrid.Children.Add(durationCell);
        fullGrid.Children.Add(startedCell);
        fullGrid.Children.Add(fullChevron);

        // Compact 2-line row layout used smoothly when the right detail inspector opens
        var compactGrid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            RowSpacing = 4,
            IsVisible = false
        };

        var compactTopRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8
        };

        var compactLeft = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center
        };
        compactLeft.Children.Add(CreateStatusBadgeCircle(status, diameter: 24, iconSize: 12));

        var compactSessionTitle = new TextBlock
        {
            Text = sessionLabel,
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        compactSessionTitle.Classes.Add("history-primary-text");
        compactLeft.Children.Add(compactSessionTitle);

        if (status.IsInterrupted || status.HasFailure)
        {
            var tagText = new TextBlock
            {
                Text = status.HasFailure ? "Failed" : "Interrupted",
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            tagText.Classes.Add(status.HasFailure ? "history-error-text" : "history-warning-text");
            compactLeft.Children.Add(tagText);
        }

        var compactRight = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        var compactDuration = new TextBlock
        {
            Text = durationShort,
            FontSize = 12.5,
            FontWeight = FontWeight.Medium,
            VerticalAlignment = VerticalAlignment.Center
        };
        compactDuration.Classes.Add("history-secondary-text");
        compactRight.Children.Add(compactDuration);
        compactRight.Children.Add(compactChevron);

        Grid.SetColumn(compactLeft, 0);
        Grid.SetColumn(compactRight, 1);
        compactTopRow.Children.Add(compactLeft);
        compactTopRow.Children.Add(compactRight);

        var compactMeta = new TextBlock
        {
            Text = $"{startedText} · {modelLabel} · {captureLabel}",
            FontSize = 12,
            Margin = new Thickness(32, 0, 0, 0),
            TextWrapping = TextWrapping.Wrap
        };
        compactMeta.Classes.Add("history-secondary-text");

        Grid.SetRow(compactTopRow, 0);
        Grid.SetRow(compactMeta, 1);
        compactGrid.Children.Add(compactTopRow);
        compactGrid.Children.Add(compactMeta);

        var contentHost = new Grid();
        contentHost.Children.Add(fullGrid);
        contentHost.Children.Add(compactGrid);

        rowButton.Content = contentHost;
        EventHandler<RoutedEventArgs> clickHandler = (_, _) => ToggleHistorySelection(record.Id);
        rowButton.Click += clickHandler;

        return new RowVisualEntry(record, rowButton, fullGrid, compactGrid, clickHandler);
    }

    private void OnRowContainerClearing(object? sender, ContainerClearingEventArgs e)
    {
        if (e.Container.DataContext is HistoryRecord record &&
            _realizedRows.TryGetValue(record.Id, out var entry))
        {
            entry.RowButton.Click -= entry.ClickHandler;
            _realizedRows.Remove(record.Id);
        }
    }

    private void UpdatePopulatedSelection(string? selectedId)
    {
        if (_populatedLayoutGrid is null || _inspectorHost is null || _fullListHeaderRow is null || _compactListHeaderRow is null)
        {
            return;
        }

        HistoryRecord? selectedRecord = null;
        if (!string.IsNullOrWhiteSpace(selectedId))
        {
            for (var i = 0; i < _currentRecords.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_currentRecords[i].Id, selectedId))
                {
                    selectedRecord = _currentRecords[i];
                    break;
                }
            }
        }

        var inspectorOpen = selectedRecord is not null;
        var compactWidth = IsCompactWidth;
        var useCompactRows = inspectorOpen || compactWidth;
        _lastSelectedRecord = selectedRecord;
        _lastUseCompactRows = useCompactRows;

        _populatedLayoutGrid.ColumnDefinitions = inspectorOpen
            ? new ColumnDefinitions(compactWidth ? "0.92*,1.25*" : "1*,1.15*")
            : new ColumnDefinitions("*,0");
        _populatedLayoutGrid.ColumnSpacing = inspectorOpen ? (compactWidth ? 12 : 16) : 0;

        _fullListHeaderRow.IsVisible = !useCompactRows;
        _compactListHeaderRow.IsVisible = useCompactRows;

        if (_listFooterHintText is not null)
        {
            _listFooterHintText.Text = inspectorOpen
                ? HistoryViewLogic.CloseInspectorHintCopy
                : HistoryViewLogic.SelectRowHintCopy;
        }

        if (_listFooterRetentionText is not null)
        {
            // Shown in the full-width list footer; moves cleanly to the inspector footer in split mode
            // and yields cleanly in compact width so left hint text never crowds or wraps awkwardly.
            _listFooterRetentionText.IsVisible = !inspectorOpen && !compactWidth;
        }

        foreach (var entry in _realizedRows.Values)
        {
            ApplyRowVisualState(entry, selectedRecord, useCompactRows);
        }

        if (selectedRecord is not null)
        {
            var detailCard = BuildDetailCard(selectedRecord);
            _inspectorHost.Child = detailCard;
            _inspectorHost.IsVisible = true;
            if (!StringComparer.Ordinal.Equals(_lastAnimatedInspectorSessionId, selectedRecord.Id))
            {
                _lastAnimatedInspectorSessionId = selectedRecord.Id;
                WindowMotion.AnimatePanelEnter(detailCard, MotionTokens.PanelEnter, MotionTokens.PanelEnterFromTransform);
            }
        }
        else
        {
            _lastAnimatedInspectorSessionId = null;
            _inspectorHost.IsVisible = false;
            _inspectorHost.Child = null;
        }
    }

    private void ApplyRowVisualState(
        RowVisualEntry entry,
        HistoryRecord? selectedRecord,
        bool useCompactRows)
    {
        var isSelected = selectedRecord is not null
            && StringComparer.Ordinal.Equals(entry.Record.Id, selectedRecord.Id);

        entry.FullContent.IsVisible = !useCompactRows;
        entry.CompactContent.IsVisible = useCompactRows;
        entry.RowButton.Classes.Set("selected", isSelected);

        var badge = HistoryViewLogic.FormatSessionBadge(entry.Record.Id);
        var status = HistoryViewLogic.ResolveSessionStatus(entry.Record);
        var model = ResolveModelLabel(entry.Record.ModelId);
        var capture = HistoryViewLogic.ResolveCaptureLabel(entry.Record.CaptureKind);
        var duration = HistoryViewLogic.FormatActiveDuration(entry.Record.CumulativeActiveDuration);
        var started = HistoryViewLogic.FormatStartTimestampWithZone(entry.Record);

        AutomationProperties.SetName(
            entry.RowButton,
            isSelected
                ? $"{badge}, {status.Label}, {model}, {capture}, {duration}, {started}, details open"
                : $"{badge}, {status.Label}, {model}, {capture}, {duration}, {started}, select to view timeline");
    }

    private Control BuildDetailCard(HistoryRecord record)
    {
        var status = HistoryViewLogic.ResolveSessionStatus(record);
        var sessionLabel = HistoryViewLogic.FormatSessionBadge(record.Id);
        var modelLabel = ResolveModelLabel(record.ModelId);
        var captureLabel = HistoryViewLogic.ResolveCaptureLabel(record.CaptureKind);
        var activeDuration = HistoryViewLogic.FormatActiveDuration(record.CumulativeActiveDuration);

        var shell = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto")
        };

        // 1. Inspector header: session ID + status badge + range/timezone + circular Close (×) button
        var headerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 12
        };

        var titleText = new TextBlock
        {
            Text = sessionLabel,
            FontSize = 18,
            FontWeight = FontWeight.Bold,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleText.Classes.Add("history-primary-text");

        var statusBadge = BuildStatusPill(status);
        var titleRow = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 10,
            LineSpacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleRow.Children.Add(titleText);
        titleRow.Children.Add(statusBadge);

        var dateRange = new TextBlock
        {
            Text = HistoryViewLogic.FormatDateRangeWithZone(record),
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap
        };
        dateRange.Classes.Add("history-secondary-text");

        var headerInfo = new StackPanel
        {
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center
        };
        headerInfo.Children.Add(titleRow);
        headerInfo.Children.Add(dateRange);

        var closeButton = new Button
        {
            VerticalAlignment = VerticalAlignment.Top
        };
        closeButton.Classes.Add("history-close-btn");
        AutomationProperties.SetName(closeButton, "Close details");
        ToolTip.SetTip(closeButton, "Close details (Esc)");

        var closeIcon = new LucideIcon
        {
            Width = 14,
            Height = 14,
            IconData = ResolveIcon("IconClose"),
            IsHitTestVisible = false
        };
        BindBrush(closeIcon, ForegroundProperty, "SecondaryTextBrush");
        closeButton.Content = closeIcon;
        closeButton.Click += (_, _) => CloseInspectorAndRestoreRowFocus(record.Id);

        Grid.SetColumn(headerInfo, 0);
        Grid.SetColumn(closeButton, 1);
        headerGrid.Children.Add(headerInfo);
        headerGrid.Children.Add(closeButton);

        var headerBorder = new Border
        {
            Padding = new Thickness(20, 16, 16, 14),
            Child = headerGrid
        };
        headerBorder.Classes.Add("history-header-strip");

        // 2. Metrics + timeline body (stays cleanly inside outer MainWindow shared scroll region)
        var bodyStack = new StackPanel
        {
            Spacing = 16,
            Margin = new Thickness(20, 16)
        };

        var metricsGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*"),
            ColumnSpacing = 8
        };
        var activeTile = BuildStatTile("ACTIVE TIME", activeDuration);
        var modelTile = BuildStatTile("MODEL", modelLabel);
        var captureTile = BuildStatTile("CAPTURE", captureLabel);
        Grid.SetColumn(activeTile, 0);
        Grid.SetColumn(modelTile, 1);
        Grid.SetColumn(captureTile, 2);
        metricsGrid.Children.Add(activeTile);
        metricsGrid.Children.Add(modelTile);
        metricsGrid.Children.Add(captureTile);
        bodyStack.Children.Add(metricsGrid);

        var timelineSectionHeader = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8
        };
        var timelineHeading = new TextBlock { Text = "OPERATIONAL TIMELINE" };
        timelineHeading.Classes.Add("history-column-header");
        var eventCountText = new TextBlock
        {
            Text = record.Events.Count == 1 ? "1 event" : $"{record.Events.Count} events",
            FontSize = 11.5,
            FontWeight = FontWeight.Medium,
            VerticalAlignment = VerticalAlignment.Center
        };
        eventCountText.Classes.Add("history-tertiary-text");

        Grid.SetColumn(timelineHeading, 0);
        Grid.SetColumn(eventCountText, 1);
        timelineSectionHeader.Children.Add(timelineHeading);
        timelineSectionHeader.Children.Add(eventCountText);
        bodyStack.Children.Add(timelineSectionHeader);

        var timelineStack = new StackPanel { Spacing = 0 };
        for (var i = 0; i < record.Events.Count; i++)
        {
            var item = record.Events[i];
            var isFirst = i == 0;
            var isLast = i == record.Events.Count - 1;
            timelineStack.Children.Add(BuildTimelineEntry(record, item, isFirst, isLast));
        }

        bodyStack.Children.Add(timelineStack);

        var bodyScroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = bodyStack
        };

        // 3. Retention footer pinned neatly at bottom of the inspector
        var footerText = new TextBlock
        {
            Text = HistoryViewLogic.RetentionFooterCopy,
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap
        };
        footerText.Classes.Add("history-tertiary-text");

        var footerBorder = new Border
        {
            Padding = new Thickness(20, 10),
            Child = footerText
        };
        footerBorder.Classes.Add("history-footer-strip");

        Grid.SetRow(headerBorder, 0);
        Grid.SetRow(bodyScroller, 1);
        Grid.SetRow(footerBorder, 2);
        shell.Children.Add(headerBorder);
        shell.Children.Add(bodyScroller);
        shell.Children.Add(footerBorder);

        return shell;
    }

    private Control BuildTimelineEntry(
        HistoryRecord record,
        HistoryLifecycleEvent item,
        bool isFirst,
        bool isLast)
    {
        var visualKind = HistoryViewLogic.ResolveTimelineVisualKind(item.Kind);

        var rowGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("20,*"),
            ColumnSpacing = 8
        };

        // Track column: 3 rows keep the connector stem cleanly stopped at the dot without crossing hollow rings
        var trackGrid = new Grid
        {
            RowDefinitions = new RowDefinitions("14,12,*")
        };

        if (!isFirst)
        {
            var topLine = new Border();
            topLine.Classes.Add("history-timeline-line");
            Grid.SetRow(topLine, 0);
            trackGrid.Children.Add(topLine);
        }

        var nodeMarker = CreateTimelineNode(visualKind);
        Grid.SetRow(nodeMarker, 1);
        trackGrid.Children.Add(nodeMarker);

        if (!isLast)
        {
            var bottomLine = new Border();
            bottomLine.Classes.Add("history-timeline-line");
            Grid.SetRow(bottomLine, 2);
            trackGrid.Children.Add(bottomLine);
        }

        // Event card/row content
        var contentGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 12
        };

        var labelStack = new StackPanel { Spacing = 1 };
        var title = new TextBlock
        {
            Text = HistoryViewLogic.ResolveEventTitle(item.Kind),
            FontSize = 13,
            FontWeight = visualKind is HistoryTimelineVisualKind.Endpoint
                or HistoryTimelineVisualKind.Warning
                or HistoryTimelineVisualKind.Success
                or HistoryTimelineVisualKind.Error
                ? FontWeight.SemiBold
                : FontWeight.Medium,
            TextWrapping = TextWrapping.Wrap
        };
        title.Classes.Add(visualKind switch
        {
            HistoryTimelineVisualKind.Warning => "history-warning-text",
            HistoryTimelineVisualKind.Error => "history-error-text",
            _ => "history-primary-text"
        });

        var detail = new TextBlock
        {
            Text = HistoryViewLogic.ResolveEventDetail(item.Kind, record.StartedAtUtc, item.OccurredAtUtc),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap
        };
        detail.Classes.Add("history-tertiary-text");

        labelStack.Children.Add(title);
        labelStack.Children.Add(detail);

        var timeText = new TextBlock
        {
            Text = HistoryViewLogic.FormatEventTimeWithZone(item.OccurredAtUtc, record.TimeZoneId),
            FontSize = 12,
            FontWeight = FontWeight.Medium,
            VerticalAlignment = VerticalAlignment.Top
        };
        timeText.Classes.Add("history-secondary-text");

        Grid.SetColumn(labelStack, 0);
        Grid.SetColumn(timeText, 1);
        contentGrid.Children.Add(labelStack);
        contentGrid.Children.Add(timeText);

        Control eventSurface = visualKind switch
        {
            HistoryTimelineVisualKind.Warning => CreateTintedBox(
                "WarningBrush",
                fillOpacity: 0.08,
                borderOpacity: 0.28,
                radius: new CornerRadius(9),
                padding: new Thickness(10, 7, 10, 8),
                margin: new Thickness(0, 2, 0, isLast ? 0 : 7),
                child: contentGrid),
            HistoryTimelineVisualKind.Success => CreateTintedBox(
                "SuccessBrush",
                fillOpacity: 0.06,
                borderOpacity: 0.22,
                radius: new CornerRadius(9),
                padding: new Thickness(10, 7, 10, 8),
                margin: new Thickness(0, 2, 0, isLast ? 0 : 7),
                child: contentGrid),
            HistoryTimelineVisualKind.Error => CreateTintedBox(
                "ErrorBrush",
                fillOpacity: 0.08,
                borderOpacity: 0.28,
                radius: new CornerRadius(9),
                padding: new Thickness(10, 7, 10, 8),
                margin: new Thickness(0, 2, 0, isLast ? 0 : 7),
                child: contentGrid),
            _ => new Border
            {
                Padding = new Thickness(6, 5, 6, 7),
                Margin = new Thickness(0, 2, 0, isLast ? 0 : 5),
                Child = contentGrid
            }
        };

        Grid.SetColumn(trackGrid, 0);
        Grid.SetColumn(eventSurface, 1);
        rowGrid.Children.Add(trackGrid);
        rowGrid.Children.Add(eventSurface);
        return rowGrid;
    }

    private Control CreateTimelineNode(HistoryTimelineVisualKind kind)
    {
        switch (kind)
        {
            case HistoryTimelineVisualKind.Operational:
            {
                var ring = new Border
                {
                    Width = 9,
                    Height = 9,
                    CornerRadius = new CornerRadius(4.5),
                    BorderThickness = new Thickness(2),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                BindBrush(ring, BackgroundProperty, "CardSurfaceBrush");
                BindBrush(ring, BorderBrushProperty, "SecondaryTextBrush");
                return ring;
            }
            default:
            {
                var brushKey = kind switch
                {
                    HistoryTimelineVisualKind.Warning => "WarningBrush",
                    HistoryTimelineVisualKind.Success => "SuccessBrush",
                    HistoryTimelineVisualKind.Error => "ErrorBrush",
                    _ => "PrimaryTextBrush"
                };

                var host = new Grid
                {
                    Width = 12,
                    Height = 12,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var halo = new Border
                {
                    Width = 12,
                    Height = 12,
                    CornerRadius = new CornerRadius(6),
                    Opacity = kind == HistoryTimelineVisualKind.Endpoint ? 0.14 : 0.22
                };
                BindBrush(halo, BackgroundProperty, brushKey);

                var core = new Border
                {
                    Width = 6,
                    Height = 6,
                    CornerRadius = new CornerRadius(3),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                BindBrush(core, BackgroundProperty, brushKey);

                host.Children.Add(halo);
                host.Children.Add(core);
                return host;
            }
        }
    }

    private Control BuildStatusPill(HistorySessionStatusInfo status)
    {
        var brushKey = status.HasFailure
            ? "ErrorBrush"
            : status.IsInterrupted
                ? "WarningBrush"
                : "SuccessBrush";

        var iconKey = status.HasFailure || status.IsInterrupted ? "IconAlertTriangle" : "IconCheck";

        var inner = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center
        };

        var icon = new LucideIcon
        {
            Width = 12,
            Height = 12,
            IconData = ResolveIcon(iconKey),
            VerticalAlignment = VerticalAlignment.Center
        };
        BindBrush(icon, ForegroundProperty, brushKey);

        var label = new TextBlock
        {
            Text = status.Label,
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        label.Classes.Add(status.HasFailure
            ? "history-error-text"
            : status.IsInterrupted
                ? "history-warning-text"
                : "history-success-text");

        inner.Children.Add(icon);
        inner.Children.Add(label);

        return CreateTintedBox(
            brushKey,
            fillOpacity: 0.08,
            borderOpacity: 0.30,
            radius: new CornerRadius(12),
            padding: new Thickness(9, 3),
            margin: new Thickness(0),
            child: inner);
    }

    private Control CreateStatusBadgeCircle(HistorySessionStatusInfo status, double diameter, double iconSize)
    {
        var brushKey = status.HasFailure
            ? "ErrorBrush"
            : status.IsInterrupted
                ? "WarningBrush"
                : "SuccessBrush";
        var iconKey = status.HasFailure || status.IsInterrupted ? "IconAlertTriangle" : "IconCheck";

        var icon = new LucideIcon
        {
            Width = iconSize,
            Height = iconSize,
            IconData = ResolveIcon(iconKey),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        BindBrush(icon, ForegroundProperty, brushKey);

        var host = new Grid
        {
            Width = diameter,
            Height = diameter
        };

        var fill = new Border
        {
            CornerRadius = new CornerRadius(diameter / 2),
            Opacity = 0.11,
            IsHitTestVisible = false
        };
        BindBrush(fill, BackgroundProperty, brushKey);

        host.Children.Add(fill);
        host.Children.Add(icon);
        return host;
    }

    private Control CreateTintedBox(
        string brushKey,
        double fillOpacity,
        double borderOpacity,
        CornerRadius radius,
        Thickness padding,
        Thickness margin,
        Control child)
    {
        var host = new Grid
        {
            Margin = margin
        };

        var fillLayer = new Border
        {
            CornerRadius = radius,
            Opacity = fillOpacity,
            IsHitTestVisible = false
        };
        BindBrush(fillLayer, BackgroundProperty, brushKey);

        var strokeLayer = new Border
        {
            CornerRadius = radius,
            BorderThickness = new Thickness(1),
            Opacity = borderOpacity,
            IsHitTestVisible = false
        };
        BindBrush(strokeLayer, BorderBrushProperty, brushKey);

        var contentWrapper = new Border
        {
            Padding = padding,
            Child = child
        };

        host.Children.Add(fillLayer);
        host.Children.Add(strokeLayer);
        host.Children.Add(contentWrapper);
        return host;
    }

    private static Control BuildStatTile(string caption, string value)
    {
        var tile = new Border();
        tile.Classes.Add("history-stat-tile");

        var captionBlock = new TextBlock
        {
            Text = caption,
            FontSize = 10.5,
            FontWeight = FontWeight.SemiBold,
            LetterSpacing = 0.5
        };
        captionBlock.Classes.Add("history-tertiary-text");

        var valueBlock = new TextBlock
        {
            Text = value,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        valueBlock.Classes.Add("history-primary-text");

        tile.Child = new StackPanel
        {
            Spacing = 3,
            Children = { captionBlock, valueBlock }
        };

        return tile;
    }

    private LucideIcon CreateChevronIcon() =>
        new()
        {
            Classes = { "history-chevron" },
            Width = 14,
            Height = 14,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            IconData = ResolveIcon("IconChevronRight"),
            IsHitTestVisible = false
        };

    private void ToggleHistorySelection(string sessionId)
    {
#if DEBUG
        if (_previewPopulated == true)
        {
            _previewSelectedId = _previewSelectedId == sessionId ? null : sessionId;
            UpdatePopulatedSelection(_previewSelectedId);
            return;
        }
#endif
        _state?.ToggleHistorySession(sessionId);
    }

    private void CloseInspectorAndRestoreRowFocus(string previousSessionId)
    {
#if DEBUG
        if (_previewPopulated == true)
        {
            _previewSelectedId = null;
            UpdatePopulatedSelection(null);
        }
        else
#endif
        {
            _state?.ClearHistorySelection();
        }

        if (_realizedRows.TryGetValue(previousSessionId, out var entry))
        {
            Dispatcher.UIThread.Post(() => entry.RowButton.Focus());
            return;
        }

        for (var i = 0; i < _currentRecords.Count; i++)
        {
            if (StringComparer.Ordinal.Equals(_currentRecords[i].Id, previousSessionId))
            {
                FocusRecordRowAt(i);
                return;
            }
        }
    }

    private void FocusRecordRowAt(int index)
    {
        if (_rowsItemsControl is null || index < 0 || index >= _currentRecords.Count)
        {
            return;
        }

        _rowsItemsControl.ScrollIntoView(index);
        var targetId = _currentRecords[index].Id;
        if (_realizedRows.TryGetValue(targetId, out var realizedImmediate))
        {
            realizedImmediate.RowButton.Focus();
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_realizedRows.TryGetValue(targetId, out var realized))
            {
                realized.RowButton.Focus();
                return;
            }

            var containerButton = _rowsItemsControl.ContainerFromIndex(index)?
                .GetVisualDescendants()
                .OfType<Button>()
                .FirstOrDefault(static button => button.Classes.Contains("history-row"));
            containerButton?.Focus();
        });
    }

    private void BindBrush(AvaloniaObject target, AvaloniaProperty property, string resourceKey) =>
        target.Bind(property, this.GetResourceObservable(resourceKey));

    private Geometry ResolveIcon(string resourceKey)
    {
        if (this.TryFindResource(resourceKey, out var local) && local is Geometry localGeometry)
        {
            return localGeometry;
        }

        if (Avalonia.Application.Current?.TryFindResource(resourceKey, out var appResource) == true &&
            appResource is Geometry appGeometry)
        {
            return appGeometry;
        }

        throw new InvalidOperationException($"Missing icon resource '{resourceKey}'.");
    }
}
