namespace DirectoryRivet;

internal sealed class DemoDirectory : IDirectoryService
{
    private const string DomainDn = "DC=corp,DC=example,DC=com";
    private const string StaffDn = "OU=Staff," + DomainDn;
    internal static readonly DirectoryProfile Profile = new("corp.example.com", "dc01.corp.example.com", "sync01.corp.example.com");
    private readonly Dictionary<Guid, DirectoryUserDetail> users = new();
    private readonly List<DirectoryComputer> computers = new();
    private readonly DirectoryGroup[] groups = new[] { "Domain Users", "Finance", "IT Operations", "Remote Access", "Service Desk" }
        .Select(name => new DirectoryGroup(Guid.NewGuid(), name, $"CN={name},CN=Users,{DomainDn}", "Security")).ToArray();

    public DemoDirectory()
    {
        AddExample("Alex Morgan", "alex.morgan");
        AddExample("Daniel Park", "daniel.park");
        AddExample("Jamie Clarke", "jamie.clarke");
        AddExample("Sam Rivera", "sam.rivera", enabled: false);
        AddExample("Taylor Brooks", "taylor.brooks");
        for (var index = 1; index <= 6; index++)
        {
            var name = $"WS-{index:000}";
            computers.Add(new(Guid.NewGuid(), name, name.ToLowerInvariant() + "." + Profile.Domain,
                index == 1 ? users.Values.First().Dn : ""));
        }
    }

    public async Task<DirectoryConnection> Connect(DirectoryProfile profile)
    {
        await Task.Delay(180);
        return new(Profile.Domain, Profile.Controller, StaffDn, [Profile.Domain, "example.com"]);
    }

    public async Task<DirectoryUser[]> Users(DirectoryConnection connection)
    {
        await Task.Delay(120);
        return users.Values.Select(item => item.User).ToArray();
    }

    public async Task<DirectoryChoices> Choices(DirectoryConnection connection)
    {
        await Task.Delay(160);
        return new(groups, computers.ToArray(), [new("Staff", StaffDn, []), new("Contractors", "OU=Contractors," + DomainDn, ["contractors.example.com"])]);
    }

    public async Task<DirectoryUserDetail> Details(DirectoryConnection connection, Guid user)
    {
        await Task.Delay(130);
        var item = users[user];
        return item with { Computers = computers.Where(computer => computer.ManagedBy == item.Dn).ToArray() };
    }

    public async Task<DirectoryCreateResult> Create(DirectoryConnection connection, NewDirectoryUser user)
    {
        user.Validate();
        await Task.Delay(280);
        if (users.Values.Any(item => string.Equals(item.User.Login, user.Login, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("This sign-in name already exists.");
        var id = Guid.NewGuid();
        var account = new DirectoryUser(id, user.Display, user.Display, user.Login, $"{user.Login}@{user.Suffix}", user.Email, true);
        users.Add(id, new(account, $"CN={user.Display},{user.Container}",
            groups.Where(group => group == groups[0] || user.Groups.Contains(group.Id)).ToArray(), []));
        if (user.Computer is { } computer)
        {
            try { await Assign(connection, id, computer); }
            catch (InvalidOperationException failure) { return new(id, [failure.Message]); }
        }
        return new(id, []);
    }

    public Task Assign(DirectoryConnection connection, Guid user, Guid computer)
    {
        var index = computers.FindIndex(item => item.Id == computer);
        var dn = users[user].Dn;
        if (computers[index].ManagedBy.Length != 0 && computers[index].ManagedBy != dn)
            throw new InvalidOperationException("This computer already has a Managed by assignment.");
        computers[index] = computers[index] with { ManagedBy = dn };
        return Task.CompletedTask;
    }

    public Task Sync(string server) => Task.Delay(520);

    public Task SetEnabled(DirectoryConnection connection, Guid user, bool enabled)
    {
        var item = users[user];
        users[user] = item with { User = item.User with { Enabled = enabled } };
        return Task.CompletedTask;
    }

    public Task Delete(DirectoryConnection connection, Guid user)
    {
        var dn = users[user].Dn;
        users.Remove(user);
        for (var index = 0; index < computers.Count; index++)
            if (computers[index].ManagedBy == dn) computers[index] = computers[index] with { ManagedBy = "" };
        return Task.CompletedTask;
    }

    private void AddExample(string name, string login, bool enabled = true)
    {
        var id = Guid.NewGuid();
        users.Add(id, new(new(id, name, name, login, login + "@" + Profile.Domain, login + "@example.com", enabled),
            $"CN={name},{StaffDn}", [groups[0]], []));
    }
}
