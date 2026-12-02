using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace DeskMate.App.Controls;

/// <summary>
/// Renders Lucide geometry in a stable 24×24 coordinate space and caches parsed SVG path geometries
/// so repeated navigations and control instantiations never re-parse immutable geometry strings.
/// </summary>
public sealed class LucideIcon : UserControl
{
    private static readonly ConcurrentDictionary<string, Geometry> ParsedGeometryCache = new(StringComparer.Ordinal);

    private readonly ShapePath _path;

    public static readonly StyledProperty<Geometry?> IconDataProperty =
        AvaloniaProperty.Register<LucideIcon, Geometry?>(nameof(IconData));

    public Geometry? IconData
    {
        get => GetValue(IconDataProperty);
        set => SetValue(IconDataProperty, value);
    }

    public LucideIcon()
    {
        _path = new ShapePath
        {
            Width = 24,
            Height = 24,
            Stretch = Stretch.None,
            Fill = Brushes.Transparent,
            Stroke = Foreground,
            StrokeThickness = 2,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round
        };

        var canvas = new Canvas
        {
            Width = 24,
            Height = 24,
            Children = { _path }
        };

        Content = new Viewbox
        {
            Stretch = Stretch.Uniform,
            Child = canvas
        };
    }

    /// <summary>Returns a shared cached <see cref="Geometry"/> for raw SVG path data.</summary>
    public static Geometry GetOrParseGeometry(string pathData)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pathData);
        return ParsedGeometryCache.GetOrAdd(pathData, static data => Geometry.Parse(data));
    }

    /// <summary>Returns a shared cached <see cref="Geometry"/> keyed by an explicit icon identifier.</summary>
    public static Geometry GetOrParseGeometry(string cacheKey, string pathData)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(pathData);
        return ParsedGeometryCache.GetOrAdd(cacheKey, _ => Geometry.Parse(pathData));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IconDataProperty)
        {
            _path.Data = change.GetNewValue<Geometry?>();
        }
        else if (change.Property == ForegroundProperty)
        {
            _path.Stroke = change.GetNewValue<IBrush?>();
        }
    }
}
