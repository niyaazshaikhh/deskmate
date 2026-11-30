using System.Globalization;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using DeskMate.Application;
using DeskMate.Domain;
using Path = Avalonia.Controls.Shapes.Path;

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
                    CreateIcon("IconHistory", "SecondaryTextBrush", 34),
                    new TextBlock
                    {
                        Text = "No sessions yet",
                        FontSize = 19,
                        FontWeight = Avalonia.Media.FontWeight.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Classes = { "history-primary-copy" }
                    },
                    new TextBlock
                    {
                        Text = "Start a session, and it will appear here after it ends.",
                        FontSize = 15,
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
            ColumnDefinitions = new ColumnDefinitions("0.95*,1.45*"),
            ColumnSpacing = 16
        };
        columns.Children.Add(BuildRecentSessions(records));
        var detail = BuildSessionDetails(selected, Array.IndexOf(records, selected));
        Grid.SetColumn(detail, 1);
        columns.Children.Add(detail);
        HistoryStateContent.Content = columns;
    }

    private Control BuildRecentSessions(IReadOnlyList<HistoryRecord> records)
    {
        var list = new StackPanel { Spacing = 8 };
        list.Children.Add(new TextBlock
        {
            Text = "Recent sessions",
            FontSize = 19,
            FontWeight = Avalonia.Media.FontWeight.SemiBold,
            Margin = new Avalonia.Thickness(0, 0, 0, 4),
            Classes = { "history-primary-copy" }
        });

        for (var index = 0; index < records.Count; index++)
        {
            var record = records[index];
            var modelName = MockModelCatalog.FindModel(record.ModelId)?.DisplayName ?? "Model unavailable";
            var rowText = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            rowText.Children.Add(new TextBlock
            {
                Text = $"Session #{142 - index:0000}",
                FontSize = 15,
                FontWeight = Avalonia.Media.FontWeight.SemiBold,
                Classes = { "history-primary-copy" }
            });
            rowText.Children.Add(new TextBlock
            {
                Text = $"{FormatTimestamp(record.StartedAtUtc, record.TimeZoneId)} · {FormatActiveDuration(record.CumulativeActiveDuration)} active",
                FontSize = 12,
                Foreground = Brush("AccessibleTertiaryTextBrush"),
                TextWrapping = TextWrapping.Wrap
            });
            rowText.Children.Add(new TextBlock
            {
                Text = $"{modelName} · {CaptureLabel(record.CaptureKind)}",
                FontSize = 13,
                Foreground = Brush("SecondaryTextBrush"),
                TextWrapping = TextWrapping.Wrap
            });

            var rowGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("24,*"),
                ColumnSpacing = 8,
                Children = { CreateIcon("IconCheckCircle", "SuccessBrush", 19), rowText }
            };
            Grid.SetColumn(rowText, 1);

            var button = new Button
            {
                Content = rowGrid,
                Tag = record.Id,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            var rowSelected = StringComparer.Ordinal.Equals(record.Id, _selectedRecordId);
            Avalonia.Automation.AutomationProperties.SetName(
                button,
                $"{(rowSelected ? "Selected" : "Select")} session {142 - index:0000}, {modelName}, {FormatActiveDuration(record.CumulativeActiveDuration)} active");
            button.Classes.Add("history-session-row");
            if (rowSelected)
            {
                button.Classes.Add("selected");
            }

            button.Click += OnSessionClick;
            list.Children.Add(button);
        }

        var panel = new Border
        {
            Classes = { "content-card" },
            Child = list
        };
        return panel;
    }

    private Control BuildSessionDetails(HistoryRecord record, int index)
    {
        var modelName = MockModelCatalog.FindModel(record.ModelId)?.DisplayName ?? "Model unavailable";
        var content = new StackPanel { Spacing = 14 };
        content.Children.Add(new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock
                {
                    Text = $"Session #{142 - index:0000}",
                    FontSize = 19,
                    FontWeight = Avalonia.Media.FontWeight.SemiBold,
                    Classes = { "history-primary-copy" }
                },
                new TextBlock
                {
                    Text = $"{FormatTimestamp(record.StartedAtUtc, record.TimeZoneId)} – {FormatTime(record.EndedAtUtc, record.TimeZoneId)} · {record.TimeZoneId}",
                    FontSize = 13,
                    Foreground = Brush("SecondaryTextBrush"),
                    TextWrapping = TextWrapping.Wrap
                }
            }
        });

        var metadata = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 12,
            RowSpacing = 12
        };
        metadata.Children.Add(MetadataCell("CUMULATIVE ACTIVE", FormatActiveDuration(record.CumulativeActiveDuration)));
        var modelCell = MetadataCell("MODEL", modelName);
        Grid.SetColumn(modelCell, 1);
        metadata.Children.Add(modelCell);
        var captureCell = MetadataCell("CAPTURE", CaptureLabel(record.CaptureKind));
        Grid.SetRow(captureCell, 1);
        metadata.Children.Add(captureCell);
        content.Children.Add(metadata);

        content.Children.Add(new TextBlock
        {
            Text = "Essential activity",
            FontSize = 16,
            FontWeight = Avalonia.Media.FontWeight.SemiBold,
            Classes = { "history-primary-copy" }
        });
        var timeline = new StackPanel { Spacing = 8 };
        foreach (var item in record.Events.OrderBy(item => item.OccurredAtUtc))
        {
            var isInterrupted = item.Kind == HistoryLifecycleKind.SessionInterrupted;
            var eventRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("22,*"),
                ColumnSpacing = 8,
                Children =
                {
                    CreateIcon(isInterrupted ? "IconAlertCircle" : "IconCheckCircle", isInterrupted ? "WarningBrush" : "SuccessBrush", 17),
                    new StackPanel
                    {
                        Spacing = 2,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = EventLabel(item.Kind),
                                FontSize = 13,
                                Classes = { "history-primary-copy" }
                            },
                            new TextBlock
                            {
                                Text = FormatEventTime(item.OccurredAtUtc, record.TimeZoneId),
                                FontSize = 12,
                                Foreground = Brush("AccessibleTertiaryTextBrush")
                            }
                        }
                    }
                }
            };
            Grid.SetColumn(eventRow.Children[1], 1);
            timeline.Children.Add(eventRow);
        }

        content.Children.Add(timeline);
        return new Border
        {
            Classes = { "content-card" },
            Child = content
        };
    }

    private static Border MetadataCell(string label, string value)
    {
        var content = new StackPanel { Spacing = 3 };
        content.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11,
            FontWeight = Avalonia.Media.FontWeight.SemiBold,
            Foreground = Brush("AccessibleTertiaryTextBrush")
        });
        content.Children.Add(new TextBlock
        {
            Text = value,
            FontSize = 13,
            FontWeight = Avalonia.Media.FontWeight.Medium,
            Classes = { "history-primary-copy" },
            TextWrapping = TextWrapping.Wrap
        });

        return new Border
        {
            Background = Brush("MutedSurfaceBrush"),
            CornerRadius = new Avalonia.CornerRadius(10),
            Padding = new Avalonia.Thickness(10, 8),
            Child = content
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

    private static Path CreateIcon(string resourceKey, string brushKey, double size)
    {
        var icon = new Path
        {
            Data = Avalonia.Application.Current?.FindResource(resourceKey) as Geometry,
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Fill = Brushes.Transparent,
            Stroke = Brush(brushKey),
            StrokeThickness = 2,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        return icon;
    }

    private static IBrush Brush(string key) =>
        Avalonia.Application.Current?.TryFindResource(key, out var resource) == true && resource is IBrush brush
            ? brush
            : new SolidColorBrush(Colors.Black);

    private static string FormatTimestamp(DateTimeOffset utc, string timeZoneId) =>
        FormatZoned(utc, timeZoneId, "MMM d, yyyy · h:mm tt");

    private static string FormatTime(DateTimeOffset utc, string timeZoneId) =>
        FormatZoned(utc, timeZoneId, "h:mm tt");

    private static string FormatEventTime(DateTimeOffset utc, string timeZoneId) =>
        FormatZoned(utc, timeZoneId, "h:mm:ss tt");

    private static string FormatZoned(DateTimeOffset utc, string timeZoneId, string format)
    {
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            return TimeZoneInfo.ConvertTime(utc, zone).ToString(format, CultureInfo.InvariantCulture);
        }
        catch (TimeZoneNotFoundException)
        {
            return utc.ToString(format + " 'UTC'", CultureInfo.InvariantCulture);
        }
        catch (InvalidTimeZoneException)
        {
            return utc.ToString(format + " 'UTC'", CultureInfo.InvariantCulture);
        }
    }

    private static string FormatActiveDuration(TimeSpan duration) =>
        duration.TotalHours >= 1
            ? $"{(int)duration.TotalHours} hr {duration.Minutes:00} min"
            : $"{(int)duration.TotalMinutes} min {duration.Seconds:00} sec";

    private static string CaptureLabel(HistoryCaptureKind captureKind) => captureKind switch
    {
        HistoryCaptureKind.Window => "Window",
        HistoryCaptureKind.FullScreen => "Full Screen",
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
