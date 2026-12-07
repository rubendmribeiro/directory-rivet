using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace DirectoryRivet;

internal sealed class WindowsDirectory : IDirectoryService
{
    private const string Bootstrap = """
        [Console]::InputEncoding = [Text.UTF8Encoding]::new($false)
        $stream = [Console]::In
        $source = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($stream.ReadLine()))
        & ([scriptblock]::Create($source)) -RequestJson ($stream.ReadToEnd())
        """;
    private static readonly string EncodedBootstrap = Convert.ToBase64String(Encoding.Unicode.GetBytes(Bootstrap));
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly Lazy<string> Script = new(() =>
    {
        using var script = typeof(WindowsDirectory).Assembly.GetManifestResourceStream("DirectoryRivet.DirectoryOperations.ps1")!;
        using var reader = new StreamReader(script);
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(reader.ReadToEnd()));
    });

    public async Task<DirectoryConnection> Connect(DirectoryProfile profile, Action<string>? progress = null)
    {
        profile.Validate();
        var request = new { Action = "connect", profile.Domain, profile.Controller };
        try { return await Call<DirectoryConnection>(request); }
        catch (DirectoryOperationException failure) when (failure.Code == "missing-rsat" && progress is not null)
        {
            progress("Installing Active Directory tools…");
            await Call<JsonElement>(new { Action = "install-rsat" }, installingRsat: true);
            progress("Connecting…");
            return await Call<DirectoryConnection>(request);
        }
    }

    public async Task<DirectoryUser[]> Users(DirectoryConnection connection) =>
        (await Call<UserList>(new { Action = "users", connection.Controller })).Items;

    public Task<DirectoryChoices> Choices(DirectoryConnection connection) =>
        Call<DirectoryChoices>(new { Action = "choices", connection.Controller, connection.DefaultContainer });

    public Task<DirectoryUserDetail> Details(DirectoryConnection connection, Guid user) =>
        Call<DirectoryUserDetail>(new { Action = "details", connection.Controller, User = user });

    public Task<DirectoryCreateResult> Create(DirectoryConnection connection, NewDirectoryUser user)
    {
        user.Validate();
        return Call<DirectoryCreateResult>(new { Action = "create", connection.Controller, User = user }, writing: true);
    }

    public Task Assign(DirectoryConnection connection, Guid user, Guid computer) =>
        Call<JsonElement>(new { Action = "assign", connection.Controller, User = user, Computer = computer }, writing: true);

    public Task SetEnabled(DirectoryConnection connection, Guid user, bool enabled) =>
        Call<JsonElement>(new { Action = "set-enabled", connection.Controller, User = user, Enabled = enabled }, writing: true);

    public Task Delete(DirectoryConnection connection, Guid user) =>
        Call<JsonElement>(new { Action = "delete", connection.Controller, User = user }, writing: true);

    public Task Sync(string server)
    {
        if (string.IsNullOrEmpty(server)) throw new InvalidOperationException("Set the Entra Connect server in Settings.");
        return Call<JsonElement>(new { Action = "sync", SyncServer = server }, writing: true);
    }

    private static async Task<T> Call<T>(object request, bool writing = false, bool installingRsat = false)
    {
        var executable = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        start.Environment["PSModulePath"] = Path.Combine(Path.GetDirectoryName(executable)!, "Modules");
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand", EncodedBootstrap })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Windows PowerShell could not start.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(installingRsat ? 900 : writing ? 120 : 75));
        var output = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            try
            {
                await process.StandardInput.WriteLineAsync(Script.Value.AsMemory(), timeout.Token);
                await process.StandardInput.FlushAsync(timeout.Token);
                await JsonSerializer.SerializeAsync(process.StandardInput.BaseStream, request, request.GetType(),
                    JsonOptions, timeout.Token);
            }
            finally { process.StandardInput.Close(); }
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            if (installingRsat)
                throw new TimeoutException("Windows took too long to install the Active Directory tools. Check the Windows optional features before retrying.");
            throw new TimeoutException(writing
                ? "The operation timed out. Verify the result before retrying."
                : "The directory did not respond in time. Check DNS, connectivity and Active Directory Web Services.");
        }
        var raw = await output;
        var diagnostics = await stderr;
        if (process.ExitCode != 0)
            throw new InvalidOperationException(diagnostics.Length == 0 ? "Windows PowerShell failed." : diagnostics.Trim());
        var response = JsonSerializer.Deserialize<Response<T>>(raw, JsonOptions);
        if (response?.Error is { Length: > 0 } error) throw new DirectoryOperationException(error, response.ErrorCode);
        return response is { Data: not null } ? response.Data : throw new InvalidOperationException("The directory returned no result.");
    }

    private sealed record UserList(DirectoryUser[] Items);
    private sealed record Response<T>(T? Data, string? Error, string? ErrorCode);

    private sealed class DirectoryOperationException(string message, string? code) : Exception(message)
    {
        public string? Code { get; } = code;
    }
}
