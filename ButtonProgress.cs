using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace DirectoryRivet;

internal sealed class ButtonProgress : IDisposable
{
    private readonly Button button;
    private readonly object? content;
    private readonly double minimumWidth;
    private readonly string help;
    private readonly RotateTransform rotation = new();

    public ButtonProgress(Button button, string status)
    {
        this.button = button;
        content = button.Content;
        minimumWidth = button.MinWidth;
        help = AutomationProperties.GetHelpText(button);
        var spinner = new Path
        {
            Width = 16, Height = 16, StrokeThickness = 1.65,
            Data = Geometry.Parse("M8,1.5 A6.5,6.5 0 1 1 2.4,4.7"),
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            RenderTransform = rotation, RenderTransformOrigin = new Point(.5, .5)
        };
        spinner.SetBinding(Shape.StrokeProperty, new Binding(nameof(Button.Foreground)) { Source = button });
        if (SystemParameters.ClientAreaAnimation)
            rotation.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(700))
            {
                RepeatBehavior = RepeatBehavior.Forever
            });
        button.MinWidth = Math.Max(minimumWidth, button.ActualWidth);
        button.Content = spinner;
        AutomationProperties.SetHelpText(button, status);
    }

    public void Dispose()
    {
        rotation.BeginAnimation(RotateTransform.AngleProperty, null);
        button.Content = content;
        button.MinWidth = minimumWidth;
        AutomationProperties.SetHelpText(button, help);
    }
}
