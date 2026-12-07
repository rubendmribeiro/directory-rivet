using System.Globalization;
using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;

namespace DirectoryRivet;

internal sealed record DirectoryProfile(string Domain = "", string Controller = "", string SyncServer = "", bool SyncOnCreate = false)
{
    public DirectoryProfile Validate()
    {
        if (!IsDnsName(Domain)) throw new ArgumentException("Enter the AD domain DNS name, such as corp.example.com.");
        if (Controller.Length != 0 && !IsDnsName(Controller))
            throw new ArgumentException("Enter the domain controller's full DNS name.");
        if (SyncServer.Length != 0 && SyncServer != "." && !IsDnsName(SyncServer))
            throw new ArgumentException("Enter the Entra Connect server's full DNS name, or . for this computer.");
        return this;
    }

    private static bool IsDnsName(string host) => host.Contains('.') && Uri.CheckHostName(host) == UriHostNameType.Dns;
}

internal sealed record DirectoryConnection(string Domain, string Controller, string DefaultContainer, string[] UpnSuffixes, string DefaultComputersContainer);
internal sealed record DirectoryUser(Guid Id, string Name, string Display, string Login, string Upn, string Email, bool Enabled)
{
    public string Label => string.IsNullOrWhiteSpace(Display) ? Name : Display;
    public string LogonName => string.IsNullOrWhiteSpace(Upn) ? Login : Upn;
}
internal sealed record DirectoryGroup(Guid Id, string Name, string Dn, string Category);
internal sealed record DirectoryComputer(Guid Id, string Name, string Dns, string ManagedBy, bool Enabled = true)
{
    public string Label => string.IsNullOrEmpty(Dns) ? Name : Dns;
    public int AssignmentCount => string.IsNullOrEmpty(ManagedBy) ? 0 : 1;
}
internal sealed record DirectoryComputerDetail(DirectoryComputer Computer, string ManagerLabel);
internal sealed record DirectoryContainer(string Name, string Dn, string[] UpnSuffixes);
internal sealed record DirectoryChoices(DirectoryGroup[] Groups, DirectoryComputer[] Computers, DirectoryContainer[] Containers);
internal sealed record DirectoryUserDetail(DirectoryUser User, string Dn, DirectoryGroup[] Groups, DirectoryComputer[] Computers,
    string First = "", string Last = "", Guid? PrimaryGroupId = null);
internal sealed record DirectoryUserEdit(string? First, string? Last, string? Display, string? Email)
{
    public void Validate()
    {
        if (First?.Length > 64 || Last?.Length > 64 || Display?.Length > 256)
            throw new ArgumentException("One of the name fields is too long.");
        if (Email is { Length: > 0 } address &&
            (!MailAddress.TryCreate(address, out var mail) || !string.Equals(address, mail.Address, StringComparison.Ordinal)))
            throw new ArgumentException("Enter a valid email address.");
    }
}
internal sealed record DirectoryCreateResult(Guid Id, string[] Issues);
internal sealed record DirectoryGroupEditResult(Guid[] Added, Guid[] Removed, string[] Issues);
internal sealed record NewDirectoryComputer(string Name, string Container)
{
    private static readonly Regex NamePattern = new("^[A-Za-z0-9](?:[A-Za-z0-9-]{0,13}[A-Za-z0-9])?$", RegexOptions.CultureInvariant);

    public void Validate()
    {
        if (!NamePattern.IsMatch(Name) || Name.All(char.IsAsciiDigit))
            throw new ArgumentException("Enter a Windows computer name up to 15 characters, using letters, digits and internal hyphens.");
        if (string.IsNullOrWhiteSpace(Container))
            throw new ArgumentException("Select the destination OU or container.");
    }
}
internal sealed record NewDirectoryUser(string First, string Last, string Display, string Email, string Login, string Suffix,
    string Container, string Password, Guid[] Groups, Guid? Computer)
{
    private static readonly Regex LoginPattern = new("^[A-Za-z0-9][A-Za-z0-9._-]{0,19}$", RegexOptions.CultureInvariant);

    public void Validate()
    {
        if (First.Length == 0 || Last.Length == 0 || Display.Length == 0)
            throw new ArgumentException("Enter a first name, last name and display name.");
        if (Display.Length > 256 || First.Length > 64 || Last.Length > 64)
            throw new ArgumentException("One of the name fields is too long.");
        if (!MailAddress.TryCreate(Email, out var address) || !string.Equals(Email, address.Address, StringComparison.Ordinal))
            throw new ArgumentException("Enter a valid email address.");
        if (!LoginPattern.IsMatch(Login) || Login.EndsWith('.'))
            throw new ArgumentException("Use up to 20 letters, digits, dots, underscores or hyphens for the user logon name.");
        if (Suffix.Length == 0 || Container.Length == 0)
            throw new ArgumentException("Select the sign-in suffix and the destination OU or container.");
        if (Password.Length == 0)
            throw new ArgumentException("Enter a temporary password.");
    }

    public static string SuggestedLogin(string first, string last)
    {
        var name = new string((first + "." + last).Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .Select(char.ToLowerInvariant)
            .Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_').ToArray()).Trim('.', '-', '_');
        return name[..Math.Min(name.Length, 20)].TrimEnd('.');
    }
}

internal interface IDirectoryService
{
    Task<DirectoryConnection> Connect(DirectoryProfile profile, Action? onInstallingRsat = null);
    Task<DirectoryUser[]> Users(DirectoryConnection connection);
    Task<DirectoryChoices> Choices(DirectoryConnection connection);
    Task<DirectoryGroup[]> Groups(DirectoryConnection connection);
    Task<DirectoryComputer[]> Computers(DirectoryConnection connection);
    Task<DirectoryComputerDetail> Computer(DirectoryConnection connection, Guid computer);
    Task<DirectoryContainer[]> ComputerContainers(DirectoryConnection connection);
    Task<DirectoryComputer> CreateComputer(DirectoryConnection connection, NewDirectoryComputer computer);
    Task<DirectoryUserDetail> Details(DirectoryConnection connection, Guid user);
    Task<DirectoryCreateResult> Create(DirectoryConnection connection, NewDirectoryUser user);
    Task EditUser(DirectoryConnection connection, Guid user, DirectoryUserEdit edit);
    Task<DirectoryGroupEditResult> EditGroups(DirectoryConnection connection, Guid user, Guid[] add, Guid[] remove);
    Task Assign(DirectoryConnection connection, Guid user, Guid computer);
    Task Unassign(DirectoryConnection connection, Guid computer, string expectedManager);
    Task SetEnabled(DirectoryConnection connection, Guid user, bool enabled);
    Task Delete(DirectoryConnection connection, Guid user);
    Task Sync(DirectoryConnection connection, string serverOverride);
}
