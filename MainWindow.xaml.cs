using System.IO;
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
    private readonly Button landingConnect;
    private Preferences preferences;
    private readonly IDirectoryService service;
    private DirectoryConnection? connection;
    private DirectoryUser[] users = [];
    private bool computersPage;
    private bool busy;
    private bool searchOpen;

    public MainWindow() : this(new WindowsDirectory(), Preferences.Load()) { }

    internal MainWindow(IDirectoryService service, Preferences preferences)
    {
        this.service = service;
        this.preferences = preferences;
        InitializeComponent();
        preferences.ApplyTheme();
        landingConnect = ActionButton("Connect", "server-stack", "Primary", () => OpenConnection(settings: false));
        LandingButtons.Children.Add(landingConnect);
        syncButton = IconButton("Start Entra Connect sync", "arrow-path-rounded-square", async button =>
            await RunToolbar(button, Sync));
        refreshButton = IconButton("Refresh users", "arrow-path", async button =>
            await RunToolbar(button, () => computersPage ? ReloadComputers() : Reload()));
        addButton = IconButton("New user", "plus", () =>
        {
            if (computersPage) OpenNewComputer();
            else OpenNewUser();
        });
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
            if (this.preferences.Profile.Domain.Length != 0)
                await ConnectFromLanding(this.preferences.Profile);
        };
        PreviewMouseDown += (_, args) =>
        {
            if (searchOpen && !SearchBox.IsMouseOver && string.IsNullOrWhiteSpace(FilterText.Text))
                SetSearch(false);
        };
    }

    private Task ConnectFromLanding(DirectoryProfile profile) => RunToolbar(null, async () =>
    {
        using var progress = new ButtonProgress(landingConnect, "Connecting");
        var target = await service.Connect(profile);
        SetDirectory(target, await service.Users(target));
        if (computersPage) await ReloadComputers();
    });

    private void SetDirectory(DirectoryConnection target, DirectoryUser[] rows)
    {
        connection = target;
        computerInventory = null;
        Landing.Visibility = Visibility.Collapsed;
        Toolbar.Visibility = Visibility.Visible;
        DomainLabel.Text = target.Domain;
        DomainButton.ToolTip = target.Controller;
        FilterText.Clear();
        SetSearch(false);
        SetUsers(rows);
        ShowPage();
    }

    private void OpenConnection(bool settings)
    {
        if (busy) return;
        var profile = preferences.Profile;
        var form = new FormWindow(this, settings ? "Settings" : "Connect to Active Directory", width: 510, drawer: true);
        if (settings) form.Body.Children.Add(Txt("Active Directory", 13, "Text", true));
        using (var identity = WindowsIdentity.GetCurrent())
            form.Hint(identity.Name);
        var domain = form.TextField("Domain DNS name", profile.Domain.Length > 0
            ? profile.Domain : Environment.GetEnvironmentVariable("USERDNSDOMAIN")?.ToLowerInvariant() ?? "");
        var dc = form.TextField("Domain controller (optional)", profile.Controller);
        dc.ToolTip = "Leave empty to discover a writable controller.";
        TextBox? syncHost = null;
        CheckBox? syncAutomatic = null;
        if (settings)
        {
            form.Body.Children.Add(Line());
            var syncSection = Txt("Microsoft Entra Connect", 13, "Text", true);
            syncSection.Margin = new Thickness(0, 10, 0, 6);
            form.Body.Children.Add(syncSection);
            syncAutomatic = form.Check("Start a delta sync after creating a user", profile.SyncOnCreate);
            syncHost = new TextBox { Text = profile.SyncServer, ToolTip = "Use . to run sync on this computer." };
            form.Body.Children.Add(new Expander
            {
                Style = StyleFor("SetupDisclosure"), Header = Txt("Use a different sync server", 12, "Muted"),
                IsExpanded = profile.SyncServer.Length > 0, Margin = new Thickness(0, 0, 0, 8),
                Content = Field("Sync server DNS name", syncHost)
            });
            form.Body.Children.Add(Line());
            AddAppearance(form);
        }
        DirectoryConnection? target = null;
        DirectoryUser[]? rows = null;
        var savedSettings = true;
        var commit = form.FooterButton("Connect", "Primary", async button => await form.Execute(async () =>
        {
            var updated = new DirectoryProfile(domain.Text.Trim(), dc.Text.Trim(), syncHost?.Text.Trim() ?? profile.SyncServer,
                syncAutomatic?.IsChecked ?? profile.SyncOnCreate).Validate();
            var current = await service.Connect(updated, form.ShowSetupProgress);
            var inventory = await service.Users(current);
            var updatedPreferences = preferences with { Profile = updated };
            try { updatedPreferences.Save(); }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { savedSettings = false; }
            preferences = updatedPreferences;
            (target, rows) = (current, inventory);
        }, button));
        commit.IsDefault = true;
        if (form.ShowDialog() != true || target is null || rows is null) return;
        Feedback.Visibility = Visibility.Collapsed;
        SetDirectory(target, rows);
        UpdateButtons();
        if (computersPage) _ = RunToolbar(refreshButton, ReloadComputers);
        if (!savedSettings) ShowFeedback("Connected. Settings could not be saved for the next launch.", error: true);
    }

    private void AddAppearance(FormWindow form)
    {
        var appearance = form.Choice("Appearance", Enum.GetValues<Appearance>(), (int)preferences.Theme);
        var reverting = false;
        appearance.SelectionChanged += (_, _) =>
        {
            if (reverting || appearance.SelectedItem is not Appearance theme || theme == preferences.Theme) return;
            try
            {
                var settings = preferences with { Theme = theme };
                settings.Save();
                preferences = settings;
                preferences.ApplyTheme();
                form.ClearError();
            }
            catch (Exception failure)
            {
                reverting = true;
                appearance.SelectedItem = preferences.Theme;
                reverting = false;
                form.ShowError(ErrorText(failure));
            }
        };
    }

    private async Task RunToolbar(Button? trigger, Func<Task> action)
    {
        if (busy) return;
        busy = true;
        Feedback.Visibility = Visibility.Collapsed;
        UpdateButtons();
        var spin = RefreshSpin.Start(trigger);
        try { await action(); }
        catch (Exception failure) { ShowFeedback(ErrorText(failure), error: true); }
        finally
        {
            if (spin is not null) await spin.Finish();
            busy = false;
            UpdateButtons();
        }
    }

    private DirectoryProfile CurrentProfile => preferences.Profile;

    private void UpdateButtons()
    {
        SettingsButton.IsEnabled = Landing.IsEnabled = DomainButton.IsEnabled = !busy;
        UsersButton.IsEnabled = ComputersButton.IsEnabled = !busy;
        addButton.IsEnabled = refreshButton.IsEnabled = UserList.IsEnabled = ComputerList.IsEnabled = !busy;
        syncButton.IsEnabled = !busy && connection is not null;
    }

    private async Task Reload() => SetUsers(await service.Users(connection!));

    private async Task Sync()
    {
        await service.Sync(connection!, CurrentProfile.SyncServer);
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

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (computersPage) FilterComputers();
        else FilterUsers();
    }
    private void ToggleSearch(object sender, RoutedEventArgs e)
    {
        if (searchOpen) FilterText.Clear();
        SetSearch(!searchOpen);
    }
    private void SearchFocusLost(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus != SearchToggle && string.IsNullOrWhiteSpace(FilterText.Text)) SetSearch(false);
    }
    private void OpenSettings(object sender, RoutedEventArgs e) => OpenConnection(settings: true);
    private void OpenUsers(object sender, RoutedEventArgs e) => Navigate(computers: false);

    private async void OpenComputers(object sender, RoutedEventArgs e)
    {
        Navigate(computers: true);
        if (connection is not null && computerInventory is null) await RunToolbar(refreshButton, ReloadComputers);
    }

    private void Navigate(bool computers)
    {
        if (busy || computersPage == computers) return;
        computersPage = computers;
        FilterText.Clear();
        SetSearch(false);
        Feedback.Visibility = Visibility.Collapsed;
        ShowPage();
    }

    private void ShowPage()
    {
        PageTitle.Text = computersPage ? "Computers" : "Users";
        SetNavigationState(UsersButton, !computersPage);
        SetNavigationState(ComputersButton, computersPage);
        Table.Visibility = connection is not null && !computersPage ? Visibility.Visible : Visibility.Collapsed;
        ComputerTable.Visibility = connection is not null && computersPage && computerInventory is not null
            ? Visibility.Visible : Visibility.Collapsed;
        syncButton.Visibility = computersPage ? Visibility.Collapsed : Visibility.Visible;
        var add = computersPage ? "New computer" : "New user";
        addButton.ToolTip = add;
        AutomationProperties.SetName(addButton, add);
        var find = computersPage ? "Find computers" : "Find users";
        SearchToggle.ToolTip = find;
        AutomationProperties.SetName(SearchToggle, find);
        AutomationProperties.SetName(FilterText, find);
        var refresh = computersPage ? "Refresh computers" : "Refresh users";
        refreshButton.ToolTip = refresh;
        AutomationProperties.SetName(refreshButton, refresh);
        if (computersPage) FilterComputers();
        else FilterUsers();
        AnimatePage(PageContent);
    }

    private static void SetNavigationState(Button button, bool selected)
    {
        if (selected)
        {
            button.SetResourceReference(Control.BackgroundProperty, "Hover");
            button.SetResourceReference(Control.ForegroundProperty, "Text");
        }
        else
        {
            button.ClearValue(Control.BackgroundProperty);
            button.ClearValue(Control.ForegroundProperty);
        }
    }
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
                computerInventory = null;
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
