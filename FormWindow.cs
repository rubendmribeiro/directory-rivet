using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DirectoryRivet;

internal sealed class FormWindow : Window
{
    private readonly StackPanel footer;
    private readonly StackPanel leadingFooter = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock error;
    private readonly ProgressBar setupProgress;
    private readonly Border chrome;
    private readonly Border scrim;
    private readonly bool drawer;
    private readonly double preferredWidth;
    private bool saving;
    private bool dismissing;
    private bool alignmentQueued;
    public StackPanel Body { get; } = new();
    public Grid BodyViewport { get; } = new();
    public StackPanel HeaderBelow { get; } = new();
    public TextBlock Heading { get; }

    public FormWindow(Window owner, string title, string? description = null, string cancel = "Cancel",
        double width = 512, bool drawer = false)
    {
        Owner = owner;
        Title = title;
        Icon = owner.Icon;
        this.drawer = drawer;
        preferredWidth = width;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Width = owner.ActualWidth;
        Height = owner.ActualHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Language = owner.Language;
        var shell = new DockPanel { LastChildFill = true };
        chrome = new Border
        {
            Style = MainWindow.StyleFor("Card"), CornerRadius = new CornerRadius(drawer ? 12 : 15),
            Width = Math.Min(width, Math.Max(250, owner.ActualWidth - 32)),
            Margin = drawer ? new Thickness(0, 9, 9, 9) : new Thickness(16),
            MaxHeight = Math.Max(245, owner.ActualHeight - (drawer ? 18 : 32)),
            HorizontalAlignment = drawer ? HorizontalAlignment.Right : HorizontalAlignment.Center,
            VerticalAlignment = drawer ? VerticalAlignment.Stretch : VerticalAlignment.Center,
            Child = shell, Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 3, Opacity = .48 }
        };
        scrim = new Border();
        scrim.SetResourceReference(Border.BackgroundProperty, "Backdrop");
        scrim.MouseLeftButtonDown += (_, _) => Dismiss(false);
        var surface = new Grid { ClipToBounds = true, Children = { scrim, chrome } };
        Content = surface;

        footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(12, 8, 13, 9) };
        var bottom = new StackPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        var footerEdge = new Grid { Height = 2 };
        var footerLine = MainWindow.Line();
        footerLine.VerticalAlignment = VerticalAlignment.Bottom;
        footerEdge.Children.Add(footerLine);
        setupProgress = new ProgressBar { Visibility = Visibility.Collapsed, BorderThickness = new Thickness(0) };
        setupProgress.SetResourceReference(Control.BackgroundProperty, "Line");
        setupProgress.SetResourceReference(Control.ForegroundProperty, "Muted");
        AutomationProperties.SetName(setupProgress, "Installing Active Directory tools");
        footerEdge.Children.Add(setupProgress);
        bottom.Children.Add(footerEdge);
        error = MainWindow.Txt("", 12, "Alert");
        error.Visibility = Visibility.Collapsed;
        error.Margin = new Thickness(13, 8, 13, 0);
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Assertive);
        bottom.Children.Add(error);
        var footerRow = new DockPanel { LastChildFill = false };
        leadingFooter.Margin = new Thickness(13, 8, 0, 9);
        DockPanel.SetDock(footer, Dock.Right);
        footerRow.Children.Add(footer);
        footerRow.Children.Add(leadingFooter);
        bottom.Children.Add(footerRow);
        shell.Children.Add(bottom);

        var titleRow = new DockPanel { LastChildFill = true, Margin = new Thickness(13, drawer ? 12 : 9, 8, drawer ? 8 : 5) };
        var closeIcon = MainWindow.IconButton("Close", "x-mark", () => Dismiss(false));
        DockPanel.SetDock(closeIcon, Dock.Right);
        titleRow.Children.Add(closeIcon);
        Heading = MainWindow.Txt(Title, 17, "Text", true);
        var titleText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Heading } };
        titleRow.Children.Add(titleText);
        var heading = new StackPanel();
        DockPanel.SetDock(heading, Dock.Top);
        heading.Children.Add(titleRow);
        if (!string.IsNullOrEmpty(description))
        {
            var detail = MainWindow.Txt(description, 12, "Muted");
            detail.Margin = new Thickness(0, 2, 0, 0);
            titleText.Children.Add(detail);
        }
        heading.Children.Add(HeaderBelow);
        heading.Children.Add(MainWindow.Line());
        shell.Children.Add(heading);
        Body.Margin = new Thickness(13, 10, 13, 10);
        BodyViewport.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = Body });
        shell.Children.Add(BodyViewport);

        var close = MainWindow.ActionButton(cancel, null, "QuietButton", () => Dismiss(false));
        if (cancel == "Close") AutomationProperties.SetName(closeIcon, "Close drawer");
        close.IsCancel = true;
        footer.Children.Add(close);
        Closing += (_, args) => args.Cancel = saving;
        SourceInitialized += (_, _) => AlignWithOwner();
        DpiChanged += (_, _) => QueueAlignment();
        PreviewKeyDown += (_, key) =>
        {
            if (key.Key != Key.Escape) return;
            // An open dropdown closes itself; the form stays open.
            if (HasOpenDropDown(this)) return;
            key.Handled = true;
            Dismiss(false);
        };
        Loaded += (_, _) =>
        {
            AlignWithOwner();
            Body.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            if (!SystemParameters.ClientAreaAnimation) return;
            scrim.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
            if (drawer)
            {
                var slide = new TranslateTransform();
                chrome.RenderTransform = slide;
                slide.BeginAnimation(TranslateTransform.XProperty,
                    new DoubleAnimation(chrome.Width + 10, 0, TimeSpan.FromMilliseconds(240))
                    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }
            else
                chrome.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        };
    }

    public new bool? ShowDialog()
    {
        var owner = Owner;
        var background = owner switch
        {
            MainWindow main => main.AppSurface,
            FormWindow overlay => overlay.chrome,
            _ => owner.Content as FrameworkElement
        };
        var original = background?.Effect;
        owner.LocationChanged += OwnerLocationChanged;
        owner.SizeChanged += OwnerSizeChanged;
        owner.DpiChanged += OwnerDpiChanged;
        owner.StateChanged += OwnerLocationChanged;
        if (background is not null && RenderCapability.Tier >= 0x10000)
            background.Effect = new BlurEffect { Radius = 3, RenderingBias = RenderingBias.Performance };
        try { return base.ShowDialog(); }
        finally
        {
            owner.LocationChanged -= OwnerLocationChanged;
            owner.SizeChanged -= OwnerSizeChanged;
            owner.DpiChanged -= OwnerDpiChanged;
            owner.StateChanged -= OwnerLocationChanged;
            if (background is not null) background.Effect = original;
        }
    }

    private void OwnerLocationChanged(object? sender, EventArgs e) => QueueAlignment();
    private void OwnerSizeChanged(object sender, SizeChangedEventArgs e) => QueueAlignment();
    private void OwnerDpiChanged(object sender, DpiChangedEventArgs e) => QueueAlignment();

    private void QueueAlignment()
    {
        if (alignmentQueued) return;
        alignmentQueued = true;
        // WPF can resize the layered HWND while processing a DPI change.
        Dispatcher.InvokeAsync(() =>
        {
            alignmentQueued = false;
            if (IsVisible) AlignWithOwner();
        }, DispatcherPriority.Loaded);
    }

    private void AlignWithOwner()
    {
        var nativeClip = DesktopWindow.AlignWithOwner(this, Owner);
        var surface = (FrameworkElement)Content;
        if (nativeClip) surface.Clip = null;
        else DesktopWindow.ClipSurface(surface, this);
        chrome.Width = Math.Min(preferredWidth, Math.Max(250, Owner.ActualWidth - 32));
        chrome.MaxHeight = Math.Max(245, Owner.ActualHeight - (drawer ? 18 : 32));
    }

    internal void Complete() => Dismiss(true);

    internal void ShowError(string message)
    {
        error.Text = message;
        error.Visibility = Visibility.Visible;
    }

    internal void ClearError() => error.Visibility = Visibility.Collapsed;

    internal void ShowSetupProgress()
    {
        setupProgress.IsIndeterminate = true;
        setupProgress.Visibility = Visibility.Visible;
    }

    private void Dismiss(bool result)
    {
        if (saving || dismissing) return;
        if (!drawer || !SystemParameters.ClientAreaAnimation) { DialogResult = result; return; }
        dismissing = true;
        var slide = chrome.RenderTransform as TranslateTransform ?? new TranslateTransform();
        chrome.RenderTransform = slide;
        var exit = new DoubleAnimation(chrome.Width + 12, TimeSpan.FromMilliseconds(165))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        exit.Completed += (_, _) => { if (IsVisible) DialogResult = result; };
        scrim.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(165)));
        slide.BeginAnimation(TranslateTransform.XProperty, exit);
    }

    public TextBox TextField(string label, string value = "", bool readOnly = false) =>
        Field(label, new TextBox { Text = value, IsReadOnly = readOnly });

    public ComboBox Choice<T>(string label, IReadOnlyList<T> items, int selected, string? displayMember = null)
    {
        var combo = new ComboBox { ItemsSource = items, SelectedIndex = selected };
        if (displayMember is not null)
        {
            var display = new FrameworkElementFactory(typeof(TextBlock));
            display.SetBinding(TextBlock.TextProperty, new Binding(displayMember));
            display.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            combo.ItemTemplate = new DataTemplate { VisualTree = display };
        }
        return Field(label, combo);
    }

    public T Field<T>(string label, T input) where T : FrameworkElement
    {
        FieldGroup(label, input, input);
        return input;
    }

    public FrameworkElement FieldGroup(string label, FrameworkElement container, FrameworkElement input)
    {
        var group = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var caption = MainWindow.Txt(label, 12, "Text", true);
        caption.Margin = new Thickness(0, 0, 0, 4);
        AutomationProperties.SetLabeledBy(input, caption);
        caption.MouseLeftButtonUp += (_, _) => input.Focus();
        group.Children.Add(caption);
        group.Children.Add(container);
        Body.Children.Add(group);
        return group;
    }

    public CheckBox Check(string label, bool value)
    {
        var check = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 4, 0, 8) };
        Body.Children.Add(check);
        return check;
    }

    public void Hint(string text)
    {
        var hint = MainWindow.Txt(text, 12, "Muted");
        hint.Margin = new Thickness(0, 2, 0, 4);
        Body.Children.Add(hint);
    }

    public Button FooterButton(string label, string? style, Action action, string? icon = null, bool leading = false)
        => FooterButton(label, style, _ => action(), icon, leading);

    public Button FooterButton(string label, string? style, Action<Button> action, string? icon = null, bool leading = false)
    {
        var button = MainWindow.ActionButton(label, icon, style, action);
        if (!leading) button.Margin = new Thickness(5, 0, 0, 0);
        (leading ? leadingFooter : footer).Children.Add(button);
        return button;
    }

    public async Task Execute(Func<Task> save, Button? progressButton = null)
    {
        if (saving || dismissing) return;
        ClearError();
        var originalContent = progressButton?.Content;
        var originalMinimumWidth = progressButton?.MinWidth ?? 0;
        var originalHelp = progressButton is null ? "" : AutomationProperties.GetHelpText(progressButton);
        try
        {
            saving = true;
            if (progressButton is not null)
            {
                progressButton.MinWidth = Math.Max(originalMinimumWidth, progressButton.ActualWidth);
                progressButton.Content = CreateSpinner(progressButton);
                AutomationProperties.SetHelpText(progressButton, "Connecting");
            }
            Body.IsEnabled = false;
            HeaderBelow.IsEnabled = false;
            footer.IsEnabled = leadingFooter.IsEnabled = false;
            await save();
            saving = false;
            Dismiss(true);
        }
        catch (Exception exception)
        {
            ShowError(MainWindow.ErrorText(exception));
        }
        finally
        {
            saving = false;
            Body.IsEnabled = true;
            HeaderBelow.IsEnabled = true;
            footer.IsEnabled = leadingFooter.IsEnabled = true;
            setupProgress.Visibility = Visibility.Collapsed;
            setupProgress.IsIndeterminate = false;
            if (progressButton is not null)
            {
                progressButton.Content = originalContent;
                progressButton.MinWidth = originalMinimumWidth;
                AutomationProperties.SetHelpText(progressButton, originalHelp);
            }
        }
    }

    private static Path CreateSpinner(Button button)
    {
        var rotation = new RotateTransform();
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
        return spinner;
    }

    private static bool HasOpenDropDown(DependencyObject parent) =>
        parent is ComboBox { IsDropDownOpen: true } ||
        LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>().Any(HasOpenDropDown);

    public static bool Confirm(Window owner, string title, string detail, string? confirmLabel = null)
    {
        var form = new FormWindow(owner, title, null);
        form.Body.Children.Add(MainWindow.Txt(detail));
        form.FooterButton(confirmLabel ?? "Confirm", confirmLabel is null ? "DangerButton" : "Primary",
            () => form.Dismiss(true));
        return form.ShowDialog() == true;
    }
}
