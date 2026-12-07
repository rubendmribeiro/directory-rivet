using System.Security.Principal;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DirectoryRivet;

public partial class MainWindow : Window
{
    private readonly Button addButton;
    private readonly Button refreshButton;
    private readonly Button syncButton;
    private Preferences preferences = Preferences.Load();
    private IDirectoryService service = new WindowsDirectory();
    private DirectoryConnection? connection;
    private DirectoryUser[] users = [];
    private bool demo;
    private bool busy;
    private bool searchOpen;

    public MainWindow() : this(false) { }

    internal MainWindow(bool startDemo)
    {
        InitializeComponent();
        preferences.ApplyTheme();
        var connect = ActionButton("Connect", "server-stack", "Primary", () => OpenConnection());
        var tryDemo = ActionButton("Try demo", null, "QuietButton", async () => await StartDemo());
        tryDemo.Margin = new Thickness(6, 0, 0, 0);
        LandingButtons.Children.Add(connect);
        LandingButtons.Children.Add(tryDemo);
        syncButton = IconButton("Start Entra Connect sync", "arrow-path-rounded-square", async button =>
            await RunToolbar(button, Sync));
        refreshButton = IconButton("Refresh users", "arrow-path", async button =>
            await RunToolbar(button, Reload));
        addButton = IconButton("New user", "plus", () => OpenNewUser());
        foreach (var button in new[] { syncButton, refreshButton, addButton }) Tools.Children.Add(button);

        SourceInitialized += (_, _) => DesktopWindow.RoundMainWindow(this, Frame);
        StateChanged += (_, _) =>
        {
            var maximized = WindowState == WindowState.Maximized;
            MaximizeIcon.NameOfIcon = maximized ? "square-2-stack" : "stop";
            AutomationProperties.SetName(MaximizeButton, maximized ? "Restore" : "Maximize");
        };
        Loaded += async (_, _) =>
        {
            if (startDemo) await StartDemo();
            else if (preferences.Profile.Domain.Length != 0)
                await ConnectFromLanding(preferences.Profile);
        };
        PreviewMouseDown += (_, args) =>
        {
            if (searchOpen && !SearchBox.IsMouseOver && string.IsNullOrWhiteSpace(FilterText.Text))
                SetSearch(false);
        };
    }

    private async Task StartDemo()
    {
        if (busy) return;
        var simulated = new DemoDirectory();
        await RunToolbar(null, async () =>
        {
            var target = await simulated.Connect(DemoDirectory.Profile);
            var rows = await simulated.Users(target);
            demo = true;
            SetDirectory(simulated, target, rows);
        });
    }

    private Task ConnectFromLanding(DirectoryProfile profile) => RunToolbar(null, async () =>
    {
        var real = new WindowsDirectory();
        var target = await real.Connect(profile);
        SetDirectory(real, target, await real.Users(target));
    });

    private void SetDirectory(IDirectoryService provider, DirectoryConnection target, DirectoryUser[] rows)
    {
        service = provider;
        connection = target;
        Landing.Visibility = Visibility.Collapsed;
        Toolbar.Visibility = Table.Visibility = Visibility.Visible;
        DomainLabel.Text = demo ? $"{target.Domain}   ·   Demo" : target.Domain;
        DomainButton.ToolTip = target.Controller;
        FilterText.Clear();
        SetSearch(false);
        SetUsers(rows);
        AnimatePage(PageContent);
    }

    private void OpenConnection()
    {
        if (busy) return;
        var profile = preferences.Profile;
        var form = new FormWindow(this, "Settings", width: 510, drawer: true);
        form.Body.Children.Add(Txt("Active Directory", 13, "Text", true));
        using (var identity = WindowsIdentity.GetCurrent())
            form.Hint(identity.Name);
        var domain = form.TextField("Domain DNS name", profile.Domain.Length > 0
            ? profile.Domain : Environment.GetEnvironmentVariable("USERDNSDOMAIN")?.ToLowerInvariant() ?? "");
        var dc = form.TextField("Domain controller (optional)", profile.Controller);
        dc.ToolTip = "Leave empty to discover a writable controller.";
        form.Body.Children.Add(Line());
        var syncSection = Txt("Microsoft Entra Connect", 13, "Text", true);
        syncSection.Margin = new Thickness(0, 10, 0, 6);
        form.Body.Children.Add(syncSection);
        var syncHost = form.TextField("Sync server (optional)", profile.SyncServer);
        syncHost.ToolTip = "Enter the server's full DNS name, or . if installed on this computer.";
        var syncAutomatic = form.Check("Start a delta sync after creating a user", profile.SyncOnCreate);
        form.Body.Children.Add(Line());
        var appearance = form.Choice("Appearance", Enum.GetValues<Appearance>(), (int)preferences.Theme);
        appearance.Margin = new Thickness(0, 0, 0, 6);
        if (demo) form.Hint("Connecting to a domain ends the demo session.");
        DirectoryConnection? target = null;
        DirectoryUser[]? rows = null;
        IDirectoryService? provider = null;
        var commit = form.FooterButton("Connect", "Primary", async () => await form.Execute(async () =>
        {
            var updated = new DirectoryProfile(domain.Text.Trim(), dc.Text.Trim(), syncHost.Text.Trim(), syncAutomatic.IsChecked == true).Validate();
            var candidate = new WindowsDirectory();
            var current = await candidate.Connect(updated);
            var inventory = await candidate.Users(current);
            var settings = new Preferences(updated, (Appearance)(appearance.SelectedItem ?? Appearance.Dark));
            settings.Save();
            preferences = settings;
            (provider, target, rows) = (candidate, current, inventory);
        }));
        commit.IsDefault = true;
        form.FooterButton("Apply theme", "QuietButton", () =>
        {
            try
            {
                var settings = preferences with { Theme = (Appearance)(appearance.SelectedItem ?? Appearance.Dark) };
                settings.Save();
                preferences = settings;
                preferences.ApplyTheme();
                form.Complete();
            }
            catch (Exception failure) { form.ShowError(ErrorText(failure)); }
        }, leading: true);
        if (form.ShowDialog() != true) return;
        preferences.ApplyTheme();
        if (provider is null || target is null || rows is null) return;
        demo = false;
        Feedback.Visibility = Visibility.Collapsed;
        SetDirectory(provider, target, rows);
        UpdateButtons();
    }

    private async Task RunToolbar(Button? trigger, Func<Task> action)
    {
        if (busy) return;
        busy = true;
        Feedback.Visibility = Visibility.Collapsed;
        UpdateButtons();
        var spin = RefreshSpin.Start(trigger);
        var landingBusy = connection is null;
        if (landingBusy) ShowFeedback("Connecting…");
        try
        {
            await action();
            if (landingBusy) Feedback.Visibility = Visibility.Collapsed;
        }
        catch (Exception failure) { ShowFeedback(ErrorText(failure), error: true); }
        finally
        {
            if (spin is not null) await spin.Finish();
            busy = false;
            UpdateButtons();
        }
    }

    private DirectoryProfile CurrentProfile => demo ? DemoDirectory.Profile : preferences.Profile;

    private void UpdateButtons()
    {
        SettingsButton.IsEnabled = Landing.IsEnabled = DomainButton.IsEnabled = !busy;
        addButton.IsEnabled = refreshButton.IsEnabled = UserList.IsEnabled = !busy;
        var canSync = CurrentProfile.SyncServer.Length != 0;
        syncButton.IsEnabled = !busy && canSync;
        syncButton.ToolTip = canSync ? "Start Entra Connect sync" : "Set the Entra Connect server in Settings";
        ToolTipService.SetShowOnDisabled(syncButton, true);
    }

    private async Task Reload() => SetUsers(await service.Users(connection!));

    private async Task Sync()
    {
        await service.Sync(CurrentProfile.SyncServer);
        ShowFeedback("Entra Connect delta sync started.");
    }

    private void SetUsers(IEnumerable<DirectoryUser> rows)
    {
        users = rows.OrderBy(user => user.Label, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(user => user.Login, StringComparer.CurrentCultureIgnoreCase).ToArray();
        FilterUsers();
    }

    private void FilterUsers()
    {
        if (FilterText is null || UserList is null || NoUsers is null) return;
        var phrase = FilterText.Text.Trim();
        var matched = phrase.Length == 0 ? users : users.Where(user => Matches(phrase, user.Label, user.Login, user.Upn, user.Email)).ToArray();
        UserList.ItemsSource = matched;
        NoUsers.Visibility = matched.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static bool Matches(string phrase, params string[] values) =>
        values.Any(value => value.Contains(phrase, StringComparison.CurrentCultureIgnoreCase));

    private void ShowFeedback(string message, bool error = false)
    {
        Feedback.Text = message;
        Feedback.SetResourceReference(TextBlock.ForegroundProperty, error ? "Alert" : "Muted");
        Feedback.Visibility = Visibility.Visible;
    }

    private void SetSearch(bool show)
    {
        if (searchOpen == show) return;
        searchOpen = show;
        var start = SearchBox.ActualWidth;
        SearchBox.BeginAnimation(WidthProperty, null);
        SearchBox.Width = show ? 190 : 30;
        FilterText.Visibility = show ? Visibility.Visible : Visibility.Hidden;
        FilterText.IsTabStop = FilterText.IsHitTestVisible = show;
        if (SystemParameters.ClientAreaAnimation)
            SearchBox.BeginAnimation(WidthProperty, new DoubleAnimation(start, SearchBox.Width, TimeSpan.FromMilliseconds(190))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
            });
        if (show) FilterText.Focus();
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) => FilterUsers();
    private void ToggleSearch(object sender, RoutedEventArgs e)
    {
        if (searchOpen) FilterText.Clear();
        SetSearch(!searchOpen);
    }
    private void SearchFocusLost(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus != SearchToggle && string.IsNullOrWhiteSpace(FilterText.Text)) SetSearch(false);
    }
    private void OpenSettings(object sender, RoutedEventArgs e) => OpenConnection();
    private void OpenUsers(object sender, RoutedEventArgs e) => AnimatePage(PageContent);
    private void MinimizeWindow(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void MaximizeWindow(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();

    private void OpenUserRow(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is DirectoryUser user) OpenDetails(user);
    }

    private void OpenUserActions(object sender, RoutedEventArgs e)
    {
        if (busy || connection is not { } target || sender is not Button { DataContext: DirectoryUser user } anchor) return;
        var menu = new ContextMenu { Style = StyleFor("UserActionMenu"), PlacementTarget = anchor,
            Placement = PlacementMode.Bottom, HorizontalOffset = -115 };
        AddItem("View", "user", () => OpenDetails(user));
        AddItem(user.Enabled ? "Disable" : "Enable", "power", async () =>
        {
            await RunToolbar(refreshButton, async () =>
            {
                var enable = !user.Enabled;
                await service.SetEnabled(target, user.Id, enable);
                SetUsers(users.Select(row => row.Id == user.Id ? row with { Enabled = enable } : row));
            });
        });
        AddItem("Delete", "trash", async () =>
        {
            var confirmation = new FormWindow(this, "Delete user", target.Domain, width: 455);
            confirmation.Body.Children.Add(Txt($"Delete {user.Label} ({user.LogonName}) from Active Directory?"));
            confirmation.FooterButton("Delete", "DangerButton", () => confirmation.Complete(), "trash");
            if (confirmation.ShowDialog() != true) return;
            await RunToolbar(refreshButton, async () =>
            {
                await service.Delete(target, user.Id);
                SetUsers(users.Where(row => row.Id != user.Id));
            });
        }, "Danger");
        anchor.ContextMenu = menu;
        menu.IsOpen = true;

        void AddItem(string title, string icon, Action action, string ink = "Text")
        {
            var glyph = new Hero { NameOfIcon = icon, Width = 15, Height = 15 };
            glyph.SetResourceReference(Hero.InkProperty, ink == "Danger" ? "Danger" : "Muted");
            var item = new MenuItem { Header = Txt(title, 12, ink), Icon = glyph };
            AutomationProperties.SetName(item, title);
            item.Click += (_, _) => { menu.IsOpen = false; action(); };
            menu.Items.Add(item);
        }
    }

    private void OpenSelectedUser(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || e.OriginalSource is DependencyObject origin &&
            ButtonBaseAncestor(origin) is not null) return;
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(UserList, source) is ListBoxItem { DataContext: DirectoryUser user })
            OpenDetails(user);
    }

    private static ButtonBase? ButtonBaseAncestor(DependencyObject? element)
    {
        while (element is Visual visual)
        {
            if (visual is ButtonBase button) return button;
            element = VisualTreeHelper.GetParent(visual);
        }
        return null;
    }
    private void UserListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.OriginalSource is ButtonBase || UserList.SelectedItem is not DirectoryUser user) return;
        e.Handled = true;
        OpenDetails(user);
    }

    internal static Button ActionButton(string label, string? icon, string? style, Action action) =>
        ActionButton(label, icon, style, _ => action());

    internal static Button ActionButton(string label, string? icon, string? style, Action<Button> action)
    {
        var button = new Button();
        if (style is not null) button.Style = StyleFor(style);
        AutomationProperties.SetName(button, label);
        button.Content = GlyphLabel(label, icon, button, 12);
        button.Click += (_, _) => action(button);
        return button;
    }

    internal static Button IconButton(string label, string icon, Action action) => IconButton(label, icon, _ => action());

    internal static Button IconButton(string label, string icon, Action<Button> action)
    {
        var button = new Button { Style = StyleFor("IconOnly"), ToolTip = label };
        AutomationProperties.SetName(button, label);
        var glyph = new Hero { NameOfIcon = icon };
        glyph.SetBinding(Hero.InkProperty, new Binding(nameof(Control.Foreground)) { Source = button });
        button.Content = glyph;
        button.Click += (_, _) => action(button);
        return button;
    }

    private static FrameworkElement GlyphLabel(string label, string? icon, Control source, double size)
    {
        var text = Txt(label, size, "Text", wrap: false);
        text.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Control.Foreground)) { Source = source });
        if (icon is null) return text;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var glyph = new Hero { NameOfIcon = icon, Width = 15, Height = 15, Margin = new Thickness(0, 0, 7, 0) };
        glyph.SetBinding(Hero.InkProperty, new Binding(nameof(Control.Foreground)) { Source = source });
        row.Children.Add(glyph);
        row.Children.Add(text);
        return row;
    }

    internal static TextBlock Txt(string value, double size = 13, string ink = "Text", bool bold = false, bool wrap = true)
    {
        var text = new TextBlock { Text = value, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
        text.SetResourceReference(TextBlock.ForegroundProperty, ink);
        return text;
    }

    internal static Border Line()
    {
        var line = new Border { Height = 1 };
        line.SetResourceReference(Border.BackgroundProperty, "Line");
        return line;
    }

    internal static Style StyleFor(string name) => (Style)Application.Current.FindResource(name);
    internal static Brush Brush(string name) => (Brush)Application.Current.FindResource(name);
    internal static string ErrorText(Exception failure) => failure.GetBaseException().Message;

    private static void AnimatePage(FrameworkElement content)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var shift = new TranslateTransform();
        content.RenderTransform = shift;
        var duration = TimeSpan.FromMilliseconds(170);
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(5, 0, duration) { EasingFunction = easing });
        content.BeginAnimation(OpacityProperty, new DoubleAnimation(.55, 1, duration) { EasingFunction = easing });
    }
}
