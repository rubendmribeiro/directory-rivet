using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace DirectoryRivet;

public partial class MainWindow
{
    private DirectoryComputer[]? computerInventory;

    private async Task ReloadComputers()
    {
        SetComputers(await service.Computers(connection!));
    }

    private void SetComputers(IEnumerable<DirectoryComputer> computers)
    {
        computerInventory = computers.OrderBy(computer => computer.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (computersPage) ComputerTable.Visibility = Visibility.Visible;
        FilterComputers();
    }

    private async void OpenNewComputer()
    {
        if (connection is not { } target || busy) return;
        var form = new FormWindow(this, "New computer", target.Domain, width: 525, drawer: true);
        var name = form.TextField("Computer name");
        var container = form.Field("Organizational unit or container", CreateContainerSelector());
        DirectoryComputer? result = null;
        var create = form.FooterButton("Create computer", "Primary", async button => await form.Execute(async () =>
        {
            var input = new NewDirectoryComputer(name.Text.Trim(), (container.SelectedItem as ContainerChoice)?.Container.Dn ?? "");
            result = await service.CreateComputer(target, input);
        }, button));
        create.IsDefault = true;
        create.IsEnabled = false;
        form.Loaded += async (_, _) =>
        {
            using (new ButtonProgress(create, "Loading organizational units"))
            {
                try
                {
                    var destinations = await service.ComputerContainers(target);
                    if (!form.IsVisible) return;
                    SetContainers(container, destinations, target.DefaultComputersContainer);
                }
                catch (Exception failure)
                {
                    if (form.IsVisible) form.ShowError(ErrorText(failure));
                }
            }
            create.IsEnabled = container.IsEnabled;
        };
        if (form.ShowDialog() != true || result is null) return;
        FilterText.Clear();
        if (computerInventory is not { } current)
        {
            await RunToolbar(refreshButton, async () =>
            {
                try { await ReloadComputers(); }
                catch (Exception failure)
                {
                    throw new InvalidOperationException("Computer account created. The computer list could not be loaded. " + ErrorText(failure));
                }
            });
            if (computerInventory is null) return;
        }
        else SetComputers(current.Where(computer => computer.Id != result.Id).Append(result));
        if (computerInventory.FirstOrDefault(computer => computer.Id == result.Id) is { } created)
            ComputerList.ScrollIntoView(created);
        ShowFeedback("Computer account created.");
    }

    private void FilterComputers()
    {
        if (ComputerList is null || NoComputers is null) return;
        var term = FilterText.Text.Trim();
        var matches = (computerInventory ?? []).Where(computer => Matches(term, computer.Name, computer.Dns)).ToArray();
        ComputerList.ItemsSource = matches;
        NoComputers.Visibility = matches.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenComputerRow(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is DirectoryComputer computer) OpenComputer(computer);
    }

    private void OpenSelectedComputer(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || e.OriginalSource is not DependencyObject source || ButtonBaseAncestor(source) is not null) return;
        if (ItemsControl.ContainerFromElement(ComputerList, source) is ListBoxItem { DataContext: DirectoryComputer computer })
            OpenComputer(computer);
    }

    private void ComputerListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.OriginalSource is ButtonBase || ComputerList.SelectedItem is not DirectoryComputer computer) return;
        e.Handled = true;
        OpenComputer(computer);
    }

    private void OpenComputer(DirectoryComputer computer)
    {
        if (connection is not { } target || busy) return;
        var form = new FormWindow(this, computer.Name, target.Domain, "Close", width: 555, drawer: true);
        var general = new StackPanel();
        var assignments = new StackPanel();
        SetTabs(form, ("General", "computer-desktop", general), ("Assignments", "users", assignments));
        form.Loaded += async (_, _) => await LoadComputer();
        form.ShowDialog();

        async Task LoadComputer()
        {
            general.Children.Clear();
            assignments.Children.Clear();
            general.Children.Add(Txt("Loading computer…", 12, "Muted"));
            assignments.Children.Add(Txt("Loading assignments…", 12, "Muted"));
            form.ClearError();
            try
            {
                var detail = await service.Computer(target, computer.Id);
                if (!form.IsVisible) return;
                var device = detail.Computer;
                if (computerInventory is not null && computerInventory.Any(row => row.Id == device.Id && row != device))
                {
                    computerInventory = computerInventory.Select(row => row.Id == device.Id ? device : row).ToArray();
                    FilterComputers();
                }
                general.Children.Clear();
                assignments.Children.Clear();
                general.Children.Add(DetailLine("DNS name", device.Dns));
                general.Children.Add(DetailLine("Status", device.Enabled ? "Enabled" : "Disabled"));
                general.Children.Add(DetailLine("Assignments", device.AssignmentCount.ToString()));

                if (device.AssignmentCount == 0)
                {
                    assignments.Children.Add(Txt("No assignment.", 12, "Muted"));
                    return;
                }

                assignments.Children.Add(ResourceRow("user", detail.ManagerLabel, "Managed by"));
                var remove = ActionButton("Remove assignment", "trash", "DangerButton", Unassign);
                remove.HorizontalAlignment = HorizontalAlignment.Left;
                remove.Margin = new Thickness(0, 7, 0, 0);
                assignments.Children.Add(remove);

                async void Unassign()
                {
                    var confirm = new FormWindow(form, "Remove computer assignment", computer.Name, width: 450);
                    confirm.Body.Children.Add(Txt($"Remove the assignment for {detail.ManagerLabel}?"));
                    confirm.FooterButton("Remove", "DangerButton", async () =>
                        await confirm.Execute(() => service.Unassign(target, computer.Id, device.ManagedBy)), "trash");
                    if (confirm.ShowDialog() != true) return;
                    if (computerInventory is not null)
                    {
                        computerInventory = computerInventory.Select(row => row.Id == device.Id ? device with { ManagedBy = "" } : row).ToArray();
                        FilterComputers();
                    }
                    await LoadComputer();
                }
            }
            catch (Exception failure)
            {
                if (!form.IsVisible) return;
                general.Children.Clear();
                assignments.Children.Clear();
                general.Children.Add(ActionButton("Retry", "arrow-path", null, async () => await LoadComputer()));
                form.ShowError(ErrorText(failure));
            }
        }
    }
}
