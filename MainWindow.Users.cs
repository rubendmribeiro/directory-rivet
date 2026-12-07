using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace DirectoryRivet;

public partial class MainWindow
{
    private async void OpenNewUser()
    {
        if (connection is not { } target || busy) return;
        var form = new FormWindow(this, "New user", target.Domain, width: 555, drawer: true);
        var identity = new StackPanel();
        var groups = new StackPanel();
        var computer = new StackPanel();
        SetTabs(form, ("General", "user", identity), ("Groups", "users", groups), ("Computer", "computer-desktop", computer));
        var first = new TextBox { MaxLength = 64 };
        var last = new TextBox { MaxLength = 64 };
        var display = new TextBox { MaxLength = 256 };
        var email = new TextBox { MaxLength = 254 };
        var login = new TextBox { MaxLength = 20 };
        var password = new PasswordBox();
        var suffix = new ComboBox();
        AutomationProperties.SetName(suffix, "Logon suffix");
        var ou = CreateContainerSelector();
        var nameFields = new Grid();
        nameFields.ColumnDefinitions.Add(new ColumnDefinition());
        nameFields.ColumnDefinitions.Add(new ColumnDefinition { Width = new(8) });
        nameFields.ColumnDefinitions.Add(new ColumnDefinition());
        var family = Field("Last name", last);
        Grid.SetColumn(family, 2);
        nameFields.Children.Add(Field("First name", first));
        nameFields.Children.Add(family);
        identity.Children.Add(nameFields);
        var logonFields = new Grid();
        logonFields.ColumnDefinitions.Add(new ColumnDefinition { Width = new(1, GridUnitType.Star) });
        logonFields.ColumnDefinitions.Add(new ColumnDefinition { Width = new(8) });
        logonFields.ColumnDefinitions.Add(new ColumnDefinition { Width = new(1, GridUnitType.Star) });
        Grid.SetColumn(suffix, 2);
        logonFields.Children.Add(login);
        logonFields.Children.Add(suffix);
        foreach (var field in new[]
        {
            Field("Display name", display), Field("Email", email), Field("User logon name", logonFields, login),
            Field("Organizational unit or container", ou), Field("Temporary password", password)
        }) identity.Children.Add(field);
        identity.Children.Add(Txt("The user will change this password at first sign-in.", 12, "Muted"));
        ou.SelectionChanged += (_, _) => UpdateSuffixes();
        UpdateSuffixes();

        void UpdateSuffixes()
        {
            var selected = suffix.SelectedItem as string;
            var unitSuffixes = (ou.SelectedItem as ContainerChoice)?.Container.UpnSuffixes ?? [];
            var allowed = target.UpnSuffixes.Concat(unitSuffixes)
                .Distinct(StringComparer.OrdinalIgnoreCase).Select(value => "@" + value).ToArray();
            suffix.ItemsSource = allowed;
            suffix.SelectedItem = allowed.FirstOrDefault(value => string.Equals(value, selected, StringComparison.OrdinalIgnoreCase))
                ?? allowed.FirstOrDefault();
        }
        var suggestedDisplay = "";
        var suggestedLogin = "";
        first.TextChanged += UpdateSuggestions;
        last.TextChanged += UpdateSuggestions;
        void UpdateSuggestions(object sender, TextChangedEventArgs args)
        {
            var nextDisplay = (first.Text.Trim() + " " + last.Text.Trim()).Trim();
            var nextLogin = NewDirectoryUser.SuggestedLogin(first.Text.Trim(), last.Text.Trim());
            if (display.Text == suggestedDisplay) display.Text = nextDisplay;
            if (login.Text == suggestedLogin) login.Text = nextLogin;
            suggestedDisplay = nextDisplay;
            suggestedLogin = nextLogin;
        }

        var selectedGroups = new HashSet<Guid>();
        ComputerPicker? computerPicker = null;
        DirectoryCreateResult? result = null;
        var create = form.FooterButton("Create user", "Primary", async () => await form.Execute(async () =>
        {
            var input = new NewDirectoryUser(first.Text.Trim(), last.Text.Trim(), display.Text.Trim(), email.Text.Trim(), login.Text.Trim(),
                (suffix.SelectedItem as string)?.TrimStart('@') ?? "", (ou.SelectedItem as ContainerChoice)?.Container.Dn ?? "",
                password.Password, selectedGroups.ToArray(), computerPicker?.Selected?.Id);
            input.Validate();
            result = await service.Create(target, input);
            password.Clear();
        }));
        create.IsDefault = true;
        create.IsEnabled = false;
        var loading = Txt("Loading groups, computers and organizational units…", 12, "Muted");
        identity.Children.Add(loading);
        groups.Children.Add(Txt("Loading groups…", 12, "Muted"));
        computer.Children.Add(Txt("Loading computers…", 12, "Muted"));
        form.Loaded += async (_, _) =>
        {
            try
            {
                var options = await service.Choices(target);
                if (!form.IsVisible) return;
                SetContainers(ou, options.Containers, target.DefaultContainer);
                identity.Children.Remove(loading);
                groups.Children.Clear();
                computer.Children.Clear();
                BuildGroupPicker(groups, options.Groups, selectedGroups);
                computerPicker = new ComputerPicker(computer, options.Computers);
                create.IsEnabled = ou.IsEnabled;
            }
            catch (Exception failure)
            {
                if (!form.IsVisible) return;
                identity.Children.Remove(loading);
                groups.Children.Clear();
                computer.Children.Clear();
                form.ShowError(ErrorText(failure));
            }
        };
        var confirmed = form.ShowDialog() == true;
        password.Clear();
        if (!confirmed || result is null) return;
        if (computerPicker?.Selected is not null) computerInventory = null;
        await RunToolbar(refreshButton, async () =>
        {
            var issues = result.Issues.ToList();
            try { await Reload(); }
            catch (Exception failure) { issues.Add("User list: " + ErrorText(failure)); }
            var profile = CurrentProfile;
            if (profile.SyncOnCreate && result.Issues.Length == 0)
            {
                try
                {
                    await service.Sync(target, profile.SyncServer);
                    if (issues.Count == 0) ShowFeedback("User created. Entra Connect delta sync started.");
                }
                catch (Exception failure) { issues.Add("Entra Connect sync: " + ErrorText(failure)); }
            }
            else if (issues.Count == 0) ShowFeedback("User created.");
            if (issues.Count > 0)
            {
                var lines = issues.Select(issue => issue.StartsWith("Account created.", StringComparison.Ordinal)
                    ? issue["Account created. ".Length..] : issue);
                ShowFeedback("User created with pending items." + Environment.NewLine + string.Join(Environment.NewLine, lines), error: true);
            }
        });
    }

    private void OpenDetails(DirectoryUser record)
    {
        if (connection is not { } target || busy) return;
        var form = new FormWindow(this, record.Label, record.Upn, "Close", width: 555, drawer: true);
        var general = new StackPanel();
        var groups = new StackPanel();
        var computers = new StackPanel();
        var retry = form.FooterButton("Retry", "QuietButton", () => { }, "arrow-path", leading: true);
        retry.Click += async (_, _) => await LoadDetails();
        retry.Visibility = Visibility.Collapsed;
        SetTabs(form, ("General", "user", general), ("Groups", "users", groups), ("Computers", "computer-desktop", computers));
        AddGeneral(record);
        form.Loaded += async (_, _) => await LoadDetails();
        form.ShowDialog();

        void AddGeneral(DirectoryUser user, DirectoryUserDetail? detail = null)
        {
            general.Children.Clear();
            if (detail is not null)
            {
                general.Children.Add(EditHeading("Profile", "Edit user", async () =>
                {
                    if (EditUser(form, target, detail)) await LoadDetails();
                }));
                general.Children.Add(DetailLine("First name", detail.First));
                general.Children.Add(DetailLine("Last name", detail.Last));
            }
            general.Children.Add(DetailLine("Display name", user.Label));
            general.Children.Add(DetailLine("User logon name", user.LogonName));
            general.Children.Add(DetailLine("Email", user.Email));
            general.Children.Add(DetailLine("Status", user.Enabled ? "Enabled" : "Disabled"));
            if (detail is not null) general.Children.Add(DetailLine("Directory path", detail.Dn));
        }

        async Task LoadDetails()
        {
            form.ClearError();
            retry.Visibility = Visibility.Collapsed;
            groups.Children.Clear();
            computers.Children.Clear();
            groups.Children.Add(Txt("Loading groups…", 12, "Muted"));
            computers.Children.Add(Txt("Loading computers…", 12, "Muted"));
            try
            {
                var recordDetail = await service.Details(target, record.Id);
                if (!form.IsVisible) return;
                groups.Children.Clear();
                computers.Children.Clear();
                form.Heading.Text = form.Title = recordDetail.User.Label;
                AddGeneral(recordDetail.User, recordDetail);
                if (users.Any(row => row.Id == record.Id && row != recordDetail.User))
                    SetUsers(users.Select(row => row.Id == record.Id ? recordDetail.User : row));
                groups.Children.Add(EditHeading("Group memberships", "Edit groups", async () =>
                {
                    if (EditGroups(form, target, recordDetail)) await LoadDetails();
                }));
                foreach (var group in recordDetail.Groups.OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase))
                    groups.Children.Add(ResourceRow("users", group.Name, GroupDetail(group, group.Id == recordDetail.PrimaryGroupId)));
                if (recordDetail.Groups.Length == 0) groups.Children.Add(Txt("No group memberships.", 12, "Muted"));
                foreach (var device in recordDetail.Computers.OrderBy(computer => computer.Name, StringComparer.CurrentCultureIgnoreCase))
                    computers.Children.Add(ResourceRow("computer-desktop", device.Name, device.Dns));
                if (recordDetail.Computers.Length == 0) computers.Children.Add(Txt("No computers assigned.", 12, "Muted"));
                var assign = ActionButton("Assign computer", "plus", null, async () =>
                {
                    if (AssignComputer(form, target, record)) await LoadDetails();
                });
                assign.HorizontalAlignment = HorizontalAlignment.Left;
                assign.Margin = new Thickness(0, 7, 0, 0);
                computers.Children.Add(assign);
            }
            catch (Exception failure)
            {
                if (!form.IsVisible) return;
                groups.Children.Clear();
                computers.Children.Clear();
                form.ShowError(ErrorText(failure));
                retry.Visibility = Visibility.Visible;
            }
        }
    }

    private bool EditUser(FormWindow owner, DirectoryConnection target, DirectoryUserDetail detail)
    {
        var form = new FormWindow(owner, "Edit user", detail.User.LogonName, width: 525, drawer: true);
        var first = form.TextField("First name", detail.First);
        var last = form.TextField("Last name", detail.Last);
        var display = form.TextField("Display name", detail.User.Display);
        var email = form.TextField("Email", detail.User.Email);
        var save = form.FooterButton("Save changes", "Primary", async () => await form.Execute(async () =>
        {
            var edit = new DirectoryUserEdit(Changed(first, detail.First), Changed(last, detail.Last),
                Changed(display, detail.User.Display), Changed(email, detail.User.Email));
            if (edit != new DirectoryUserEdit(null, null, null, null)) await service.EditUser(target, detail.User.Id, edit);
        }));
        save.IsDefault = true;
        return form.ShowDialog() == true;

        static string? Changed(TextBox input, string original) => input.Text == original ? null : input.Text.Trim();
    }

    private bool EditGroups(FormWindow owner, DirectoryConnection target, DirectoryUserDetail detail)
    {
        var form = new FormWindow(owner, "Edit groups", detail.User.LogonName, width: 525, drawer: true);
        var original = detail.Groups.Select(group => group.Id).ToHashSet();
        var selected = original.ToHashSet();
        var attempted = false;
        var save = form.FooterButton("Save groups", "Primary", async () => await form.Execute(async () =>
        {
            var add = selected.Except(original).ToArray();
            var remove = original.Except(selected).ToArray();
            if (add.Length == 0 && remove.Length == 0) return;
            attempted = true;
            var result = await service.EditGroups(target, detail.User.Id, add, remove);
            original.UnionWith(result.Added);
            original.ExceptWith(result.Removed);
            if (result.Issues.Length != 0) throw new InvalidOperationException(string.Join(Environment.NewLine, result.Issues));
        }));
        save.IsDefault = true;
        save.IsEnabled = false;
        var wait = Txt("Loading groups…", 12, "Muted");
        form.Body.Children.Add(wait);
        form.Loaded += async (_, _) =>
        {
            try
            {
                var options = await service.Groups(target);
                if (!form.IsVisible) return;
                form.Body.Children.Remove(wait);
                BuildGroupPicker(form.Body, options, selected, detail.PrimaryGroupId);
                save.IsEnabled = true;
            }
            catch (Exception failure)
            {
                if (!form.IsVisible) return;
                form.Body.Children.Remove(wait);
                form.ShowError(ErrorText(failure));
            }
        };
        form.ShowDialog();
        return attempted;
    }

    private static FrameworkElement EditHeading(string heading, string label, Action edit)
    {
        var button = IconButton(label, "pencil", edit);
        DockPanel.SetDock(button, Dock.Right);
        return new DockPanel { Margin = new Thickness(0, 0, 0, 5), Children = { button, Txt(heading, bold: true) } };
    }

    private bool AssignComputer(FormWindow owner, DirectoryConnection target, DirectoryUser user)
    {
        var form = new FormWindow(owner, "Assign computer", user.Label, width: 530, drawer: true);
        var loading = Txt("Loading computers…", 12, "Muted");
        form.Body.Children.Add(loading);
        ComputerPicker? picker = null;
        var save = form.FooterButton("Assign", "Primary", async () => await form.Execute(async () =>
        {
            if (picker?.Selected is not { } device) throw new InvalidOperationException("Select a computer.");
            await service.Assign(target, user.Id, device.Id);
        }));
        save.IsEnabled = false;
        form.Loaded += async (_, _) =>
        {
            try
            {
                var data = await service.Computers(target);
                if (!form.IsVisible) return;
                form.Body.Children.Remove(loading);
                picker = new ComputerPicker(form.Body, data, required: true);
                save.IsEnabled = true;
            }
            catch (Exception failure)
            {
                if (!form.IsVisible) return;
                form.Body.Children.Remove(loading);
                form.ShowError(ErrorText(failure));
            }
        };
        if (form.ShowDialog() != true) return false;
        computerInventory = null;
        return true;
    }

    private static void SetTabs(FormWindow form, params (string Title, string Icon, StackPanel Body)[] items)
    {
        var tabs = new TabControl { Style = StyleFor("DetailTabs"), Margin = new Thickness(13, 0, 0, 0) };
        foreach (var (title, icon, body) in items)
        {
            var tab = new TabItem { Style = StyleFor("DetailTab"), Tag = body };
            AutomationProperties.SetName(tab, title);
            tab.Header = GlyphLabel(title, icon, tab, 12);
            tabs.Items.Add(tab);
        }
        tabs.SelectionChanged += (_, args) =>
        {
            if (args.Source != tabs || tabs.SelectedItem is not TabItem { Tag: StackPanel current }) return;
            form.Body.Children.Clear();
            form.Body.Children.Add(current);
            if (form.BodyViewport.Children[0] is ScrollViewer scroll) scroll.ScrollToTop();
            AnimatePage(current);
        };
        form.HeaderBelow.Children.Add(tabs);
        tabs.SelectedIndex = 0;
    }

    private static FrameworkElement Field(string label, FrameworkElement input, FrameworkElement? labelledInput = null)
    {
        var caption = Txt(label, 12, "Text", true);
        caption.Margin = new Thickness(0, 0, 0, 4);
        AutomationProperties.SetLabeledBy(labelledInput ?? input, caption);
        return new StackPanel { Margin = new Thickness(0, 0, 0, 9), Children = { caption, input } };
    }

    private static FrameworkElement DetailLine(string label, string value)
    {
        var heading = Txt(label, 12, "Muted", wrap: false);
        heading.Width = 122;
        heading.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(heading, Dock.Left);
        return new DockPanel { Margin = new Thickness(0, 0, 0, 10), Children = { heading, Txt(value.Length == 0 ? "None" : value) } };
    }

    private static Border ResourceRow(string icon, string title, string? detail = null)
    {
        var glyph = new Hero { NameOfIcon = icon, Width = 15, Height = 15, Ink = Brush("Muted"), Margin = new Thickness(0, 0, 9, 0) };
        var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Txt(title, bold: true) } };
        if (!string.IsNullOrEmpty(detail)) content.Children.Add(Txt(detail, 11, "Muted"));
        return new Border
        {
            Background = Brush("Inset"), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 0, 4),
            Padding = new Thickness(9, 7, 9, 7), Child = new DockPanel { Children = { glyph, content } }
        };
    }

    private static void BuildGroupPicker(StackPanel panel, DirectoryGroup[] groups, HashSet<Guid> selected, Guid? primary = null)
    {
        var search = new TextBox();
        var count = Txt("0 selected", 12, "Muted");
        count.Margin = new Thickness(0, 0, 0, 7);
        var rows = new StackPanel();
        panel.Children.Add(Field("Find groups", search));
        panel.Children.Add(count);
        panel.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 370, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var sorted = groups.OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        search.TextChanged += (_, _) => Update();
        Update();

        void Update()
        {
            rows.Children.Clear();
            var matches = sorted.Where(group => Matches(search.Text.Trim(), group.Name, group.Dn)).Take(101).ToArray();
            foreach (var group in matches.Take(100))
            {
                var check = new CheckBox { IsChecked = selected.Contains(group.Id), IsEnabled = group.Id != primary };
                check.Checked += (_, _) => { selected.Add(group.Id); UpdateCount(); };
                check.Unchecked += (_, _) => { selected.Remove(group.Id); UpdateCount(); };
                rows.Children.Add(SelectionRow(check, group.Name, GroupDetail(group, group.Id == primary)));
            }
            if (matches.Length > 100) rows.Children.Add(Txt("Search to see more groups.", 12, "Muted"));
            if (matches.Length == 0) rows.Children.Add(Txt("No groups match.", 12, "Muted"));
            UpdateCount();
        }

        void UpdateCount() => count.Text = $"{selected.Count} selected";
    }

    private static string GroupDetail(DirectoryGroup group, bool primary = false) =>
        $"{(primary ? "Primary group  ·  " : "")}{group.Category}  ·  {group.Dn}";

    private static Border SelectionRow(CheckBox check, string title, string detail)
    {
        check.Style = StyleFor("SelectionCheckBox");
        check.Content = new StackPanel { Children = { Txt(title, bold: true), Txt(detail, 11, "Muted") } };
        AutomationProperties.SetName(check, title);
        return new Border { Background = Brush("Inset"), CornerRadius = new CornerRadius(6), Child = check,
            Margin = new Thickness(0, 0, 5, 4), Padding = new Thickness(8, 6, 8, 6) };
    }

    private sealed record ContainerChoice(DirectoryContainer Container, string DefaultDn)
    {
        public bool IsDefault => string.Equals(Container.Dn, DefaultDn, StringComparison.OrdinalIgnoreCase);
        public string Label => $"{Container.Name}  ·  {Container.Dn}";
    }

    private static ComboBox CreateContainerSelector()
    {
        var label = new FrameworkElementFactory(typeof(TextBlock));
        label.SetBinding(TextBlock.TextProperty, new Binding(nameof(ContainerChoice.Label)));
        label.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(ContainerChoice.Label)));
        label.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        return new ComboBox { ItemTemplate = new DataTemplate { VisualTree = label }, IsEnabled = false };
    }

    private static void SetContainers(ComboBox selector, DirectoryContainer[] options, string defaultDn)
    {
        var destinations = options.Select(value => new ContainerChoice(value, defaultDn))
            .OrderBy(value => value.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
        selector.ItemsSource = destinations;
        selector.SelectedItem = destinations.FirstOrDefault(value => value.IsDefault);
        selector.IsEnabled = destinations.Length > 0;
    }

    private sealed class ComputerPicker
    {
        public DirectoryComputer? Selected { get; private set; }

        public ComputerPicker(StackPanel panel, DirectoryComputer[] computers, bool required = false)
        {
            var available = computers.Where(computer => computer.ManagedBy.Length == 0)
                .OrderBy(computer => computer.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            var search = new TextBox();
            var chosen = Txt(required ? "Select an available computer." : "No computer selected.", 12, "Muted");
            var found = new TextBlock { Style = StyleFor("MutedText"), FontSize = 12 };
            var clear = ActionButton("Clear", null, "QuietButton", () => Selected = null);
            clear.Padding = new Thickness(8, 2, 8, 2);
            DockPanel.SetDock(clear, Dock.Right);
            var rows = new StackPanel();
            var checks = new List<(DirectoryComputer Computer, CheckBox Button)>();
            var updatingSelection = false;
            panel.Children.Add(Field("Find unassigned computers", search));
            panel.Children.Add(new DockPanel { Margin = new Thickness(0, 0, 0, 6), Children = { clear, chosen } });
            panel.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 370, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            clear.Click += (_, _) => UpdateSelection();
            search.TextChanged += (_, _) => Update();
            Update();

            void Update()
            {
                rows.Children.Clear();
                checks.Clear();
                var choices = available.Where(computer => Matches(search.Text.Trim(), computer.Name, computer.Dns)).Take(101).ToArray();
                foreach (var candidate in choices.Take(100))
                {
                    var check = new CheckBox { IsChecked = candidate.Id == Selected?.Id };
                    check.Checked += (_, _) =>
                    {
                        if (updatingSelection) return;
                        Selected = candidate;
                        UpdateSelection();
                    };
                    check.Unchecked += (_, _) =>
                    {
                        if (updatingSelection || Selected?.Id != candidate.Id) return;
                        Selected = null;
                        UpdateSelection();
                    };
                    checks.Add((candidate, check));
                    rows.Children.Add(SelectionRow(check, candidate.Name, candidate.Dns));
                }
                found.Text = choices.Length == 0 ? "No available computers match." : "Search to see more computers.";
                if (choices.Length is 0 or > 100) rows.Children.Add(found);
                UpdateSelection();
            }

            void UpdateSelection()
            {
                clear.Visibility = Selected is null ? Visibility.Collapsed : Visibility.Visible;
                chosen.Text = Selected?.Label ?? (required ? "Select an available computer." : "No computer selected.");
                updatingSelection = true;
                foreach (var (computer, check) in checks) check.IsChecked = computer.Id == Selected?.Id;
                updatingSelection = false;
            }
        }
    }
}
