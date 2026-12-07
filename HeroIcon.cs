using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DirectoryRivet;

public sealed class Hero : Viewbox
{
    public static readonly DependencyProperty NameOfIconProperty = DependencyProperty.Register(
        nameof(NameOfIcon), typeof(string), typeof(Hero), new PropertyMetadata("", Update));
    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(
        nameof(Ink), typeof(Brush), typeof(Hero), new PropertyMetadata(Brushes.Gray, Update));

    public string NameOfIcon { get => (string)GetValue(NameOfIconProperty); set => SetValue(NameOfIconProperty, value); }
    public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }

    static Hero()
    {
        WidthProperty.OverrideMetadata(typeof(Hero), new FrameworkPropertyMetadata(16d));
        HeightProperty.OverrideMetadata(typeof(Hero), new FrameworkPropertyMetadata(16d));
        VerticalAlignmentProperty.OverrideMetadata(typeof(Hero), new FrameworkPropertyMetadata(VerticalAlignment.Center));
        HorizontalAlignmentProperty.OverrideMetadata(typeof(Hero), new FrameworkPropertyMetadata(HorizontalAlignment.Center));
        IsHitTestVisibleProperty.OverrideMetadata(typeof(Hero), new FrameworkPropertyMetadata(false));
    }

    private static void Update(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        var icon = (Hero)target;
        icon.Child = HeroIcon.Draw(icon.NameOfIcon, icon.Ink);
    }
}

internal static partial class HeroIcon
{
    private static readonly Dictionary<string, (Geometry[] Shapes, TranslateTransform Center)> Cache = new(StringComparer.Ordinal);

    internal static Canvas Draw(string icon, Brush ink)
    {
        var canvas = new Canvas { Width = 24, Height = 24, UseLayoutRounding = false };
        if (!Paths.TryGetValue(icon, out var paths)) return canvas;
        if (!Cache.TryGetValue(icon, out var drawing))
        {
            var bounds = Rect.Empty;
            var shapes = paths.Select(path =>
            {
                var geometry = Geometry.Parse(path);
                geometry.Freeze();
                bounds.Union(geometry.Bounds);
                return geometry;
            }).ToArray();
            var center = new TranslateTransform(12 - (bounds.Left + bounds.Width / 2), 12 - (bounds.Top + bounds.Height / 2));
            center.Freeze();
            Cache[icon] = drawing = (shapes, center);
        }
        foreach (var geometry in drawing.Shapes)
            canvas.Children.Add(new Path { Data = geometry, Stroke = ink, StrokeThickness = icon == "rivet-mark" ? 2 : 1.65,
                RenderTransform = drawing.Center, StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round });
        return canvas;
    }
}
