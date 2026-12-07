using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DirectoryRivet;

internal sealed class RefreshSpin
{
    private const int RotationMilliseconds = 480;
    private readonly RotateTransform rotation = new();
    private readonly Stopwatch timer = Stopwatch.StartNew();

    private RefreshSpin(Hero glyph)
    {
        glyph.RenderTransformOrigin = new Point(.5, .5);
        glyph.RenderTransform = rotation;
        rotation.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(RotationMilliseconds))
            { RepeatBehavior = RepeatBehavior.Forever });
    }

    internal static RefreshSpin? Start(Button? button)
    {
        if (!SystemParameters.ClientAreaAnimation) return null;
        var glyph = button?.Content as Hero ?? (button?.Content as DockPanel)?.Children.OfType<Hero>().FirstOrDefault();
        return glyph is null ? null : new RefreshSpin(glyph);
    }

    internal async Task Finish()
    {
        var elapsed = timer.Elapsed.TotalMilliseconds;
        var end = Math.Max(1, Math.Ceiling(elapsed / RotationMilliseconds)) * RotationMilliseconds;
        await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, end - elapsed)));
        rotation.BeginAnimation(RotateTransform.AngleProperty, null);
    }
}
