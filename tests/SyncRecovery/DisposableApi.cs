using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;

// This runner only accepts a binary. Neither the API nor the database endpoint can be supplied.
internal sealed class DisposableApi(bool wsl) : IAsyncDisposable
{
    private readonly string password = Guid.NewGuid().ToString("N");
    private readonly string tag = Guid.NewGuid().ToString("N");
    private string? database;
    private Process? api;
    public string DirectoryPath => Path.Combine(AppContext.BaseDirectory, "fixture-" + tag);
    public string Address { get; private set; } = "";

    public async Task StartAsync(string binary)
    {
        binary = Path.GetFullPath(binary);
        if (!File.Exists(binary) || Path.GetFileNameWithoutExtension(binary) != "nuvio-api")
            throw new CheckFailed("Supply a local nuvio-api executable.");
        Directory.CreateDirectory(DirectoryPath);
        var id = await DockerAsync(["run", "--detach", "--rm", "--pull", "never", "--name", "nuvio-race-" + tag,
            "--tmpfs", "/var/lib/postgresql/data", "--publish", "127.0.0.1::5432",
            "--env", "POSTGRES_PASSWORD", "--env", "POSTGRES_DB=fixture", "postgres:17-alpine"]);
        if (!Regex.IsMatch(id, "^[a-f0-9]{64}$")) throw new CheckFailed("No new database ID.");
        database = id;
        var endpoint = await DockerAsync(["port", id, "5432/tcp"]);
        if (!Regex.IsMatch(endpoint, @"^127\.0\.0\.1:[0-9]+$")) throw new CheckFailed("Expected a private database.");
        for (int i = 0; ; i++)
        {
            try
            {
                if (await SqlAsync("SELECT 1;") == "1") break;
            }
            catch (CheckFailed) when (i < 40) { }
            if (i >= 40) throw new CheckFailed("Database unavailable.");
            await Task.Delay(250);
        }

        string bind;
        using (var socket = new TcpListener(IPAddress.Loopback, 0))
        {
            socket.Start();
            bind = socket.LocalEndpoint.ToString()!;
        }
        Address = "http://" + bind;
        var start = Hidden(binary);
        start.WorkingDirectory = DirectoryPath;
        start.Environment.Clear();
        if (OperatingSystem.IsWindows()) start.Environment["SystemRoot"] = Environment.GetEnvironmentVariable("SystemRoot");
        start.Environment["BIND_ADDR"] = bind;
        start.Environment["PUBLIC_URL"] = Address;
        start.Environment["DATABASE_URL"] = $"postgres://postgres:{password}@{endpoint}/fixture";
        start.Environment["JWT_SECRET"] = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        start.Environment["STORAGE_DIR"] = Path.Combine(DirectoryPath, "storage");
        start.Environment["DISABLE_SIGNUP"] = "false";
        start.Environment["RUST_LOG"] = "warn";
        api = Process.Start(start) ?? throw new CheckFailed("Could not start API.");
        api.BeginOutputReadLine();
        api.BeginErrorReadLine();
        using var probe = new HttpClient(NewHandler()) { Timeout = TimeSpan.FromSeconds(2) };
        for (int i = 0; i < 80 && !api.HasExited; i++)
        {
            await Task.Delay(250);
            try
            {
                using var info = JsonDocument.Parse(await probe.GetStringAsync(Address + "/.well-known/nuvio"));
                if (info.RootElement.GetProperty("version").GetInt32() == 2 &&
                    info.RootElement.GetProperty("backend_url").GetString() == Address) return;
                break;
            }
            catch (HttpRequestException) { }
        }
        throw new CheckFailed("Local API v2 unavailable.");
    }

    public LocalHandler NewHandler() => new(api!, Address);

    private static ProcessStartInfo Hidden(string file) => new(file)
    {
        UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
        RedirectStandardError = true, RedirectStandardOutput = true
    };

    public Task<string> SqlAsync(string sql) => DockerAsync(["exec", "-i",
        database ?? throw new CheckFailed("Missing fixture."), "psql", "-XqAt", "-v", "ON_ERROR_STOP=1",
        "-U", "postgres", "-d", "fixture"], sql);

    private async Task<string> DockerAsync(string[] args, string? sql = null)
    {
        var start = Hidden(wsl ? "wsl.exe" : "docker");
        if (wsl)
        {
            start.ArgumentList.Add("--exec");
            start.ArgumentList.Add("docker");
            start.Environment["WSLENV"] = "POSTGRES_PASSWORD/u";
        }
        start.Environment.Remove("DOCKER_CONTEXT");
        start.Environment["POSTGRES_PASSWORD"] = password;
        start.ArgumentList.Add("--host");
        start.ArgumentList.Add(!wsl && OperatingSystem.IsWindows()
            ? "npipe:////./pipe/docker_engine" : "unix:///var/run/docker.sock");
        foreach (var argument in args) start.ArgumentList.Add(argument);
        start.RedirectStandardInput = sql != null;
        using var process = Process.Start(start) ?? throw new CheckFailed("Docker unavailable.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        process.BeginErrorReadLine();
        if (sql != null)
        {
            await process.StandardInput.WriteLineAsync(sql);
            process.StandardInput.Close();
        }
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(); throw; }
        if (process.ExitCode != 0) throw new CheckFailed($"Docker {args[0]} failed.");
        return (await output).Trim();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (api is { HasExited: false })
            {
                api.Kill();
                await api.WaitForExitAsync();
            }
            api?.Dispose();
        }
        finally
        {
            if (database != null)
            {
                await DockerAsync(["stop", "-t", "3", database]);
                Console.WriteLine("Removed disposable PostgreSQL container.");
            }
            var folder = new DirectoryInfo(DirectoryPath);
            if (folder.Exists && folder.Name == "fixture-" + tag && folder.Parent?.FullName ==
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory)) &&
                !folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
                folder.Delete(recursive: true);
        }
    }
}

internal sealed class LocalHandler(Process server, string address) : DelegatingHandler(
    new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false })
{
    public List<HttpStatusCode> SyncResponses { get; } = [];
    public int SyncWrites => SyncResponses.Count;
    public int Snapshots { get; private set; }
    public int SettingsReads { get; private set; }
    public string? ExpectedProfileId { get; set; }
    public Func<Task>? BeforeNextSyncWrite { get; set; }
    private string? settingsTag;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var uri = request.RequestUri!;
        if (server.HasExited || uri.GetLeftPart(UriPartial.Authority) != address || uri.UserInfo.Length > 0)
            throw new CheckFailed("Refused non-fixture request.");
        var write = request.Method != HttpMethod.Get && uri.AbsolutePath.StartsWith("/v1/sync/", StringComparison.Ordinal);
        var settings = uri.AbsolutePath.EndsWith("/settings/winui", StringComparison.Ordinal);
        if (write)
        {
            if (ExpectedProfileId != null && (!request.Headers.TryGetValues("X-Nuvio-Profile-Id", out var ids) ||
                !ids.SequenceEqual([ExpectedProfileId], StringComparer.OrdinalIgnoreCase)))
                throw new CheckFailed("Sync write missing the original unlocked profile ID.");
            if (settings && (!Regex.IsMatch(settingsTag ?? "", @"^""nuvio-settings-[a-f0-9]{64}""$") ||
                request.Headers.IfMatch.Count != 1 || request.Headers.IfMatch.Single().ToString() != settingsTag))
                throw new CheckFailed("Settings write did not match the last strong settings ETag.");
            if (BeforeNextSyncWrite is { } edit)
            {
                BeforeNextSyncWrite = null;
                await edit();
            }
        }
        var response = await base.SendAsync(request, ct);
        if (write) SyncResponses.Add(response.StatusCode);
        else if (settings)
        {
            SettingsReads++;
            settingsTag = response.Headers.ETag?.ToString();
        }
        else if (uri.Segments[^1] is "library" or "watch-progress" or "watched") Snapshots++;
        return response;
    }
}
