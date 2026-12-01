using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Data;
using Avalonia.Media;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace DeskMate.App.Controls;

/// <summary>Renders Lucide geometry in a stable 24×24 coordinate space.</summary>
public sealed class LucideIcon : UserControl
{
    public static readonly StyledProperty<Geometry?> IconDataProperty =
        AvaloniaProperty.Register<LucideIcon, Geometry?>(nameof(IconData));

    public Geometry? IconData
    {
        get => GetValue(IconDataProperty);
        set => SetValue(IconDataProperty, value);
    }

    public LucideIcon()
    {
        var path = new ShapePath
        {
            Width = 24,
            Height = 24,
            Stretch = Stretch.None,
            Fill = Brushes.Transparent,
            StrokeThickness = 2,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round
        };
        path.Bind(ShapePath.DataProperty, new Binding(nameof(IconData)) { Source = this });
        path.Bind(ShapePath.StrokeProperty, new Binding(nameof(Foreground)) { Source = this });

        var canvas = new Canvas
        {
            Width = 24,
            Height = 24,
            Children = { path }
        };

        Content = new Viewbox
        {
            Stretch = Stretch.Uniform,
            Child = canvas
        };
    }
}
