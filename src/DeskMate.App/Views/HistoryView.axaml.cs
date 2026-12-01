using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using DeskMate.Application;
using DeskMate.App.Controls;
using DeskMate.Domain;

namespace DeskMate.App.Views;

public partial class HistoryView : UserControl
{
    private MockUiStateStore _state = null!;
    private string? _selectedRecordId;
    private bool _showPopulated;

    public HistoryView()
    {
        InitializeComponent();
        ShowEmptyState();
    }

    public void Initialize(MockUiStateStore state)
    {
        _state = state;
        _selectedRecordId = _state.History.FirstOrDefault()?.Id;
        ShowEmptyState();
    }

    private void OnEmptyViewClick(object? sender, RoutedEventArgs e) => ShowEmptyState();

    private void OnPopulatedViewClick(object? sender, RoutedEventArgs e) => ShowPopulatedState();

    private void ShowEmptyState()
    {
        _showPopulated = false;
        SetToggleState();
        HistoryStateContent.Content = new Border
        {
            Classes = { "history-empty-panel" },
            Child = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 10,
                Children =
                {
                    new Border
                    {
                        Classes = { "history-empty-icon-circle" },
                        Child = CreateIcon("IconHistory", "history-empty-icon")
                    },
                    new TextBlock
                    {
                        Text = "No sessions yet",
                        FontSize = 18,
                        FontWeight = FontWeight.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Classes = { "history-primary-copy" }
                    },
                    new TextBlock
                    {
                        Text = "Start a session, and it will appear here after it ends.",
                        FontSize = 13,
                        TextWrapping = TextWrapping.Wrap,
                        TextAlignment = TextAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        MaxWidth = 380,
                        Classes = { "history-secondary-copy" }
                    }
                }
            }
        };
    }

    private void ShowPopulatedState()
    {
        _showPopulated = true;
        SetToggleState();

        var records = _state.History.OrderByDescending(record => record.StartedAtUtc).ToArray();
        if (records.Length == 0)
        {
            ShowEmptyState();
            return;
        }

        if (records.All(record => !StringComparer.Ordinal.Equals(record.Id, _selectedRecordId)))
        {
            _selectedRecordId = records[0].Id;
        }

        var selected = records.First(record => StringComparer.Ordinal.Equals(record.Id, _selectedRecordId));
        var columns = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("1*,1.18*"),
            ColumnSpacing = 20,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        columns.Children.Add(BuildRecentSessions(records));
        var detail = BuildSessionDetails(selected, Array.IndexOf(records, selected));
        Grid.SetColumn(detail, 1);
        columns.Children.Add(detail);
        HistoryStateContent.Content = columns;
    }

    private Control BuildRecentSessions(IReadOnlyList<HistoryRecord> records)
    {
        var list = new StackPanel
        {
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Top
        };

        list.Children.Add(new TextBlock
        {
            Text = "Recent sessions",
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Classes = { "history-primary-copy" }
        });

        for (var index = 0; index < records.Count; index++)
        {
            var record = records[index];
            var modelName = MockModelCatalog.FindModel(record.ModelId)?.DisplayName ?? "Model unavailable";
            var durationLabel = FormatActiveDuration(record.CumulativeActiveDuration);
            var timestampLabel = FormatTimestampWithZone(record.StartedAtUtc, record.TimeZoneId);

            var badge = new Border
            {
                Classes = { "history-session-badge" },
                Child = CreateIcon("IconCheck", "history-badge-icon")
            };

            var middle = new StackPanel
            {
                Spacing = 2,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = $"Session #{142 - index:0000}",
                        FontSize = 14,
                        FontWeight = FontWeight.SemiBold,
                        Classes = { "history-primary-copy" }
                    },
                    new TextBlock
                    {
                        Text = modelName,
                        FontSize = 12,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Classes = { "history-secondary-copy" }
                    }
                }
            };
            Grid.SetColumn(middle, 1);

            var right = new StackPanel
            {
                Spacing = 2,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Children =
                {
                    new TextBlock
                    {
                        Text = durationLabel,
                        FontSize = 12.5,
                        FontWeight = FontWeight.Medium,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Classes = { "history-primary-copy" }
                    },
                    new TextBlock
                    {
                        Text = timestampLabel,
                        FontSize = 12,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Classes = { "history-secondary-copy" }
                    }
                }
            };
            Grid.SetColumn(right, 2);

            var rowGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                ColumnSpacing = 12,
                Children = { badge, middle, right }
            };

            var button = new Button
            {
                Content = rowGrid,
                Tag = record.Id
            };
            var rowSelected = StringComparer.Ordinal.Equals(record.Id, _selectedRecordId);
            AutomationProperties.SetName(
                button,
                $"{(rowSelected ? "Selected" : "Select")} session {142 - index:0000}, {modelName}, {durationLabel}");
            button.Classes.Add("history-session-row");
            if (rowSelected)
            {
                button.Classes.Add("selected");
            }

            button.Click += OnSessionClick;
            list.Children.Add(button);
        }

        list.Children.Add(new TextBlock
        {
            Text = "Select a session to view its details.",
            FontSize = 12,
            Margin = new Thickness(0, 2, 0, 0),
            Classes = { "history-tertiary-copy" }
        });

        return list;
    }

    private Control BuildSessionDetails(HistoryRecord record, int index)
    {
        var modelName = MockModelCatalog.FindModel(record.ModelId)?.DisplayName ?? "Model unavailable";
        var header = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock
                {
                    Text = $"Session #{142 - index:0000}",
                    FontSize = 18,
                    FontWeight = FontWeight.Bold,
                    Classes = { "history-primary-copy" }
                },
                new TextBlock
                {
                    Text = $"{FormatDateRangeWithZone(record.StartedAtUtc, record.EndedAtUtc, record.TimeZoneId)} · {CaptureLabel(record.CaptureKind)}",
                    FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { "history-secondary-copy" }
                }
            }
        };

        var divider = new Border
        {
            Classes = { "history-divider" },
            Margin = new Thickness(0, 8, 0, 8)
        };
        Grid.SetRow(divider, 1);

        var summaryGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            ColumnSpacing = 12
        };
        summaryGrid.Children.Add(MetadataCell("DURATION", FormatActiveDuration(record.CumulativeActiveDuration)));
        var modelCell = MetadataCell("MODEL", modelName);
        Grid.SetColumn(modelCell, 1);
        summaryGrid.Children.Add(modelCell);

        var summarySection = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new TextBlock
                {
                    Text = "Session summary",
                    FontSize = 13.5,
                    FontWeight = FontWeight.SemiBold,
                    Classes = { "history-primary-copy" }
                },
                summaryGrid
            }
        };
        Grid.SetRow(summarySection, 2);

        var activityHeader = new TextBlock
        {
            Text = "Essential activity",
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 10, 0, 6),
            Classes = { "history-primary-copy" }
        };
        Grid.SetRow(activityHeader, 3);

        var orderedEvents = record.Events.OrderBy(item => item.OccurredAtUtc).ToArray();
        var timeline = new StackPanel
        {
            Spacing = 0,
            VerticalAlignment = VerticalAlignment.Top
        };
        for (var i = 0; i < orderedEvents.Length; i++)
        {
            var item = orderedEvents[i];
            var isFirst = i == 0;
            var isLast = i == orderedEvents.Length - 1;
            var isInterrupted = item.Kind == HistoryLifecycleKind.SessionInterrupted;

            var connectorGrid = new Grid
            {
                RowDefinitions = new RowDefinitions("*,*")
            };
            if (!isFirst)
            {
                var topLine = new Border { Classes = { "history-timeline-line" } };
                Grid.SetRow(topLine, 0);
                connectorGrid.Children.Add(topLine);
            }
            if (!isLast)
            {
                var bottomLine = new Border { Classes = { "history-timeline-line" } };
                Grid.SetRow(bottomLine, 1);
                connectorGrid.Children.Add(bottomLine);
            }

            var dot = new Ellipse { Classes = { "history-timeline-dot" } };
            if (isFirst || isLast)
            {
                dot.Classes.Add("endpoint");
            }
            else if (isInterrupted)
            {
                dot.Classes.Add("warning");
            }
            Grid.SetRowSpan(dot, 2);
            connectorGrid.Children.Add(dot);

            var label = new TextBlock
            {
                Text = EventLabel(item.Kind),
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                Classes = { "history-primary-copy" }
            };
            Grid.SetColumn(label, 1);

            var time = new TextBlock
            {
                Text = FormatEventTime(item.OccurredAtUtc, record.TimeZoneId),
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Classes = { "history-timeline-time" }
            };
            Grid.SetColumn(time, 2);

            var eventRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("20,*,Auto"),
                ColumnSpacing = 8,
                MinHeight = 20,
                Children = { connectorGrid, label, time }
            };
            timeline.Children.Add(eventRow);
        }
        Grid.SetRow(timeline, 4);

        var footer = new TextBlock
        {
            Text = "90-day retention · operational events only, no transcript or captured media",
            FontSize = 11.5,
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Classes = { "history-tertiary-copy" }
        };
        Grid.SetRow(footer, 5);

        var content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*,Auto"),
            Children = { header, divider, summarySection, activityHeader, timeline, footer }
        };

        return new Border
        {
            Classes = { "history-detail-card" },
            Child = content
        };
    }

    private static Border MetadataCell(string label, string value)
    {
        return new Border
        {
            Classes = { "history-stat-tile" },
            Child = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock
                    {
                        Text = label,
                        FontSize = 11,
                        FontWeight = FontWeight.SemiBold,
                        Classes = { "history-tertiary-copy" }
                    },
                    new TextBlock
                    {
                        Text = value,
                        FontSize = 13.5,
                        FontWeight = FontWeight.Bold,
                        TextWrapping = TextWrapping.Wrap,
                        Classes = { "history-primary-copy" }
                    }
                }
            }
        };
    }

    private void OnSessionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string recordId })
        {
            _selectedRecordId = recordId;
            ShowPopulatedState();
        }
    }

    private void SetToggleState()
    {
        SetActive(EmptyViewButton, !_showPopulated);
        SetActive(PopulatedViewButton, _showPopulated);
        AutomationProperties.SetName(EmptyViewButton, $"Show empty History mock state{(!_showPopulated ? ", selected" : string.Empty)}");
        AutomationProperties.SetName(PopulatedViewButton, $"Show populated History mock state{(_showPopulated ? ", selected" : string.Empty)}");
    }

    private static void SetActive(Button button, bool active)
    {
        button.Classes.Remove("active");
        if (active)
        {
            button.Classes.Add("active");
        }
    }

    private static LucideIcon CreateIcon(string resourceKey, string styleClass) =>
        new()
        {
            IconData = Avalonia.Application.Current?.FindResource(resourceKey) as Geometry,
            Classes = { styleClass }
        };

    private static string FormatTimestampWithZone(DateTimeOffset utc, string timeZoneId)
    {
        var (local, abbr) = ConvertToZone(utc, timeZoneId);
        return $"{local.ToString("MMM d, yyyy · h:mm tt", CultureInfo.InvariantCulture)} {abbr}";
    }

    private static string FormatDateRangeWithZone(DateTimeOffset startUtc, DateTimeOffset endUtc, string timeZoneId)
    {
        var (startLocal, abbr) = ConvertToZone(startUtc, timeZoneId);
        var (endLocal, _) = ConvertToZone(endUtc, timeZoneId);
        return $"{startLocal.ToString("MMM d, yyyy · h:mm tt", CultureInfo.InvariantCulture)}–{endLocal.ToString("h:mm tt", CultureInfo.InvariantCulture)} {abbr}";
    }

    private static string FormatEventTime(DateTimeOffset utc, string timeZoneId)
    {
        var (local, _) = ConvertToZone(utc, timeZoneId);
        return local.ToString("h:mm:ss tt", CultureInfo.InvariantCulture);
    }

    private static (DateTimeOffset Local, string Abbreviation) ConvertToZone(DateTimeOffset utc, string timeZoneId)
    {
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            var local = TimeZoneInfo.ConvertTime(utc, zone);
            return (local, ResolveTimeZoneAbbreviation(timeZoneId, local, zone));
        }
        catch (TimeZoneNotFoundException)
        {
            return (utc, "UTC");
        }
        catch (InvalidTimeZoneException)
        {
            return (utc, "UTC");
        }
    }

    private static string ResolveTimeZoneAbbreviation(string timeZoneId, DateTimeOffset local, TimeZoneInfo zone) =>
        timeZoneId switch
        {
            "Asia/Kolkata" => "IST",
            "America/Los_Angeles" => zone.IsDaylightSavingTime(local) ? "PDT" : "PST",
            "UTC" => "UTC",
            _ => timeZoneId
        };

    private static string FormatActiveDuration(TimeSpan duration) =>
        duration.TotalHours >= 1
            ? $"{(int)duration.TotalHours} hr {duration.Minutes:00} min"
            : $"{(int)duration.TotalMinutes} min {duration.Seconds:00} sec";

    private static string CaptureLabel(HistoryCaptureKind captureKind) => captureKind switch
    {
        HistoryCaptureKind.Window => "Capture a Window",
        HistoryCaptureKind.FullScreen => "Capture full Screen",
        _ => "Unknown"
    };

    private static string EventLabel(HistoryLifecycleKind kind) => kind switch
    {
        HistoryLifecycleKind.SessionActivated => "Session started",
        HistoryLifecycleKind.ConnectionSucceeded => "Connection established",
        HistoryLifecycleKind.CaptureStarted => "Screen capture started",
        HistoryLifecycleKind.SessionInterrupted => "Session interrupted",
        HistoryLifecycleKind.SessionResumed => "Session resumed",
        HistoryLifecycleKind.CaptureStopped => "Screen capture stopped",
        HistoryLifecycleKind.SessionEnded => "Session ended",
        HistoryLifecycleKind.ConnectionFailed => "Connection failed",
        _ => "Session event"
    };
}
