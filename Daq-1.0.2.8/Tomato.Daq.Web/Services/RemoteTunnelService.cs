using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace Tomato.Daq.Web.Services;

public enum RemoteTunnelState
{
    Off,
    Connecting,
    Online,
    Error
}

public sealed class RemoteTunnelSnapshot
{
    public bool Enabled { get; init; }
    public RemoteTunnelState State { get; init; }
    public string ServerAddr { get; init; } = "";
    public int ServerPort { get; init; } = RemoteTunnelService.DefaultServerPort;
    public string Token { get; init; } = "";
    public int PortRangeStart { get; init; } = RemoteTunnelService.DefaultRangeStart;
    public int PortRangeEnd { get; init; } = RemoteTunnelService.DefaultRangeEnd;
    public int RemotePort { get; init; }
    public string ProxyName { get; init; } = "";
    public string PublicUrl { get; init; } = "";
    public string LocalAddress { get; init; } = "";
    public string FrpcPath { get; init; } = "";
    public string Message { get; init; } = "";
}

public sealed class RemoteTunnelSettings
{
    public string ServerAddr { get; set; } = "";
    public int ServerPort { get; set; } = RemoteTunnelService.DefaultServerPort;
    public string Token { get; set; } = "";
    public int PortRangeStart { get; set; } = RemoteTunnelService.DefaultRangeStart;
    public int PortRangeEnd { get; set; } = RemoteTunnelService.DefaultRangeEnd;
    /// <summary>大于 0 时固定使用该端口；0 表示按本机身份在端口段内自动分配并记住。</summary>
    public int RemotePort { get; set; }
    public string FrpcPath { get; set; } = "";
}

/// <summary>
/// 把本机 Web 通过 frpc 登记到公网 frps。每台程序占用端口段中的一个端口，服务器按端口区分来源。
/// frps 不需要为每台程序单独改配置，只要一次性放行控制端口和整个端口段。
/// </summary>
public sealed class RemoteTunnelService : IHostedService, IDisposable
{
    public const int DefaultServerPort = 7000;
    public const int DefaultRangeStart = 16080;
    public const int DefaultRangeEnd = 16179;
    const int AdminPort = 17400;
    const string AdminUser = "daq";

    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    readonly IServer _server;
    readonly IHostApplicationLifetime _lifetime;
    readonly ILogger<RemoteTunnelService> _logger;
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly SemaphoreSlim _run = new(1, 1);
    readonly object _sync = new();
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(2) };
    readonly string _configPath = WebPaths.RemoteTunnelConfigPath;

    Process? _process;
    CancellationTokenSource? _poll;
    StoredConfig _config = new();
    RemoteTunnelState _state = RemoteTunnelState.Off;
    string _message = "";
    int _localPort = 5198;

    public RemoteTunnelService(IServer server, IHostApplicationLifetime lifetime, ILogger<RemoteTunnelService> logger)
    {
        _server = server;
        _lifetime = lifetime;
        _logger = logger;
    }

    public event Action? Changed;

    public RemoteTunnelSnapshot Snapshot => BuildSnapshot();

    public Task StartAsync(CancellationToken cancellationToken)
    {
        LoadOrImport();
        if (_config.Enabled)
            _lifetime.ApplicationStarted.Register(() => _ = EnableCoreAsync());
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await StopProcessAsync();
    }

    public async Task<(bool Ok, string Message)> EnableAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (string.IsNullOrWhiteSpace(_config.ServerAddr) || string.IsNullOrWhiteSpace(_config.Token))
                return (false, "请填写公网服务器和口令");
            _config.Enabled = true;
            Save();
        }
        finally
        {
            _gate.Release();
        }
        return await EnableCoreAsync();
    }

    public async Task DisableAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _config.Enabled = false;
            Save();
        }
        finally
        {
            _gate.Release();
        }
        await _run.WaitAsync();
        try
        {
            await StopProcessAsync();
        }
        finally
        {
            _run.Release();
        }
        SetState(RemoteTunnelState.Off, "远程连接已关闭");
    }

    public async Task<(bool Ok, string Message)> SaveAsync(RemoteTunnelSettings input)
    {
        if (input.ServerPort is < 1 or > 65535 || input.PortRangeStart is < 1 or > 65535 || input.PortRangeEnd is < 1 or > 65535)
            return (false, "端口范围不正确");
        if (input.PortRangeStart > input.PortRangeEnd)
            return (false, "端口范围不正确");
        if (input.RemotePort is < 0 or > 65535)
            return (false, "端口范围不正确");

        var restart = false;
        await _gate.WaitAsync();
        try
        {
            var portChanged = input.RemotePort != _config.RemotePort
                || input.PortRangeStart != _config.PortRangeStart
                || input.PortRangeEnd != _config.PortRangeEnd;
            _config.ServerAddr = input.ServerAddr.Trim();
            _config.ServerPort = input.ServerPort;
            _config.Token = input.Token.Trim();
            _config.PortRangeStart = input.PortRangeStart;
            _config.PortRangeEnd = input.PortRangeEnd;
            _config.FrpcPath = input.FrpcPath.Trim();
            if (input.RemotePort > 0)
                _config.RemotePort = input.RemotePort;
            else if (portChanged)
                _config.RemotePort = 0;
            EnsureIdentity(assignPort: false);
            Save();
            restart = _config.Enabled;
        }
        finally
        {
            _gate.Release();
        }
        Publish();
        if (!restart) return (true, "远程设置已保存");
        var started = await EnableCoreAsync();
        return started.Ok ? (true, "远程设置已保存") : started;
    }

    async Task<(bool Ok, string Message)> EnableCoreAsync()
    {
        await _run.WaitAsync();
        try
        {
            return await StartProcessAsync();
        }
        finally
        {
            _run.Release();
        }
    }

    async Task<(bool Ok, string Message)> StartProcessAsync()
    {
        await StopProcessAsync();
        string frpc;
        string toml;
        await _gate.WaitAsync();
        try
        {
            if (string.IsNullOrWhiteSpace(_config.ServerAddr) || string.IsNullOrWhiteSpace(_config.Token))
            {
                SetState(RemoteTunnelState.Error, "请填写公网服务器和口令");
                return (false, "请填写公网服务器和口令");
            }
            frpc = ResolveFrpcPath();
            if (frpc.Length == 0)
            {
                SetState(RemoteTunnelState.Error, "未找到 frpc.exe，请在远程设置里填写路径");
                return (false, "未找到 frpc.exe，请在远程设置里填写路径");
            }
            _localPort = DetectLocalPort();
            EnsureIdentity(assignPort: true);
            if (string.IsNullOrEmpty(_config.AdminPassword))
                _config.AdminPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
            Save();
            toml = WriteFrpcToml(frpc);
            SetState(RemoteTunnelState.Connecting, "连接中");
        }
        finally
        {
            _gate.Release();
        }

        var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = frpc,
                Arguments = $"-c \"{toml}\"",
                WorkingDirectory = Path.GetDirectoryName(frpc) ?? AppContext.BaseDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            },
            EnableRaisingEvents = true
        };
        process.OutputDataReceived += (_, e) => OnProcessLine(e.Data);
        process.ErrorDataReceived += (_, e) => OnProcessLine(e.Data);
        process.Exited += (_, _) => OnProcessExit();
        try
        {
            if (!process.Start())
            {
                SetState(RemoteTunnelState.Error, "frpc 启动失败");
                return (false, "frpc 启动失败");
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "启动 frpc 失败");
            SetState(RemoteTunnelState.Error, ex.Message);
            return (false, ex.Message);
        }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _process = process;

        _poll?.Cancel();
        _poll = new CancellationTokenSource();
        _ = PollAsync(_poll.Token);
        return (true, "远程连接已开启");
    }

    async Task StopProcessAsync()
    {
        _poll?.Cancel();
        var process = _process;
        _process = null;
        if (process is null) return;
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "结束 frpc 时出现异常");
        }
        finally
        {
            process.Dispose();
        }
        await Task.CompletedTask;
    }

    void OnProcessLine(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        _logger.LogInformation("frpc: {Line}", line);
        if (line.Contains("start proxy success", StringComparison.OrdinalIgnoreCase))
        {
            SetState(RemoteTunnelState.Online, "已连接");
            return;
        }
        if (line.Contains("error", StringComparison.OrdinalIgnoreCase) || line.Contains("failed", StringComparison.OrdinalIgnoreCase))
            SetState(RemoteTunnelState.Error, line.Trim());
    }

    void OnProcessExit()
    {
        if (_process is null) return;
        SetState(RemoteTunnelState.Error, "frpc 已退出");
    }

    async Task PollAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(2000, token);
                await RefreshFromAdminAsync();
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "读取 frpc 状态失败");
            }
        }
    }

    async Task RefreshFromAdminAsync()
    {
        string password;
        string proxy;
        lock (_sync)
        {
            password = _config.AdminPassword;
            proxy = _config.ProxyName;
        }
        if (password.Length == 0) return;
        var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{AdminPort}/api/status");
        var raw = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{AdminUser}:{password}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", raw);
        using var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode) return;
        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("tcp", out var list)) return;
        foreach (var item in list.EnumerateArray())
        {
            var name = item.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : "";
            if (!string.Equals(name, proxy, StringComparison.Ordinal)) continue;
            var status = item.TryGetProperty("status", out var statusEl) ? statusEl.GetString() : "";
            var remote = item.TryGetProperty("remote_addr", out var remoteEl) ? remoteEl.GetString() ?? "" : "";
            var err = item.TryGetProperty("err", out var errEl) ? errEl.GetString() ?? "" : "";
            if (string.Equals(status, "running", StringComparison.OrdinalIgnoreCase))
            {
                var port = ParsePort(remote);
                if (port > 0)
                {
                    lock (_sync) _config.RemotePort = port;
                }
                SetState(RemoteTunnelState.Online, "已连接");
            }
            else if (err.Length > 0)
            {
                SetState(RemoteTunnelState.Error, err);
            }
            return;
        }
    }

    void LoadOrImport()
    {
        var existed = File.Exists(_configPath);
        if (existed)
        {
            try
            {
                var loaded = JsonSerializer.Deserialize<StoredConfig>(File.ReadAllText(_configPath));
                if (loaded is not null) _config = loaded;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "读取远程连接配置失败，将重新生成");
            }
        }
        else
        {
            TryImportExistingFrpc();
        }
        EnsureIdentity(assignPort: false);
        if (!existed) Save();
    }

    void TryImportExistingFrpc()
    {
        var frpc = ResolveFrpcPath();
        if (frpc.Length == 0) return;
        _config.FrpcPath = frpc;
        var toml = Path.Combine(Path.GetDirectoryName(frpc)!, "frpc.toml");
        if (!File.Exists(toml)) return;
        var map = ParseToml(File.ReadAllText(toml));
        if (map.TryGetValue("serverAddr", out var addr)) _config.ServerAddr = addr;
        if (map.TryGetValue("serverPort", out var port) && int.TryParse(port, out var serverPort)) _config.ServerPort = serverPort;
        if (map.TryGetValue("auth.token", out var token)) _config.Token = token;
        if (map.TryGetValue("remotePort", out var remote) && int.TryParse(remote, out var remotePort)) _config.RemotePort = remotePort;
        if (map.TryGetValue("localPort", out var local) && int.TryParse(local, out var localPort)) _config.LocalPort = localPort;
    }

    void EnsureIdentity(bool assignPort)
    {
        if (string.IsNullOrWhiteSpace(_config.DeviceId))
            _config.DeviceId = ReadMachineGuid() ?? Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(_config.ProxyName))
        {
            var compact = _config.DeviceId.Replace("-", "");
            _config.ProxyName = "daq-" + compact[..Math.Min(8, compact.Length)];
        }
        if (assignPort && _config.RemotePort <= 0)
            _config.RemotePort = PickPort(_config.DeviceId, _config.PortRangeStart, _config.PortRangeEnd);
        if (_config.ServerPort <= 0) _config.ServerPort = DefaultServerPort;
        if (_config.PortRangeStart <= 0) _config.PortRangeStart = DefaultRangeStart;
        if (_config.PortRangeEnd <= 0) _config.PortRangeEnd = DefaultRangeEnd;
    }

    string ResolveFrpcPath()
    {
        if (!string.IsNullOrWhiteSpace(_config.FrpcPath) && File.Exists(_config.FrpcPath))
            return _config.FrpcPath;
        foreach (var candidate in FrpcCandidates())
        {
            if (File.Exists(candidate)) return candidate;
        }
        return "";
    }

    static IEnumerable<string> FrpcCandidates()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "tools", "frpc.exe");
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        yield return Path.Combine(desktop, "frp_0.71.0_windows_amd64", "frpc.exe");
        yield return @"C:\frp\frpc.exe";
    }

    int DetectLocalPort()
    {
        var addresses = _server.Features.Get<IServerAddressesFeature>()?.Addresses;
        if (addresses is not null)
        {
            foreach (var address in addresses)
            {
                if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Port > 0)
                    return uri.Port;
            }
        }
        return _config.LocalPort > 0 ? _config.LocalPort : 5198;
    }

    string WriteFrpcToml(string frpc)
    {
        var dir = Path.GetDirectoryName(_configPath)!;
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "frpc.generated.toml");
        var body = new StringBuilder();
        body.AppendLine($"serverAddr = {Quote(_config.ServerAddr)}");
        body.AppendLine($"serverPort = {_config.ServerPort}");
        body.AppendLine("auth.method = \"token\"");
        body.AppendLine($"auth.token = {Quote(_config.Token)}");
        body.AppendLine("loginFailExit = false");
        body.AppendLine("webServer.addr = \"127.0.0.1\"");
        body.AppendLine($"webServer.port = {AdminPort}");
        body.AppendLine($"webServer.user = {Quote(AdminUser)}");
        body.AppendLine($"webServer.password = {Quote(_config.AdminPassword)}");
        body.AppendLine();
        body.AppendLine("[[proxies]]");
        body.AppendLine($"name = {Quote(_config.ProxyName)}");
        body.AppendLine("type = \"tcp\"");
        body.AppendLine("localIP = \"127.0.0.1\"");
        body.AppendLine($"localPort = {_localPort}");
        body.AppendLine($"remotePort = {_config.RemotePort}");
        File.WriteAllText(path, body.ToString());
        _config.FrpcPath = frpc;
        _config.LocalPort = _localPort;
        Save();
        return path;
    }

    string BuildPublicUrl()
    {
        if (string.IsNullOrWhiteSpace(_config.ServerAddr) || _config.RemotePort <= 0) return "";
        return $"http://{_config.ServerAddr}:{_config.RemotePort}";
    }

    void SetState(RemoteTunnelState state, string message)
    {
        lock (_sync)
        {
            _state = state;
            _message = message;
        }
        Publish();
    }

    void Save()
    {
        var dir = Path.GetDirectoryName(_configPath)!;
        Directory.CreateDirectory(dir);
        var tmp = _configPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_config, JsonOptions));
        File.Move(tmp, _configPath, overwrite: true);
    }

    RemoteTunnelSnapshot BuildSnapshot()
    {
        lock (_sync)
        {
            return new RemoteTunnelSnapshot
            {
                Enabled = _config.Enabled,
                State = _state,
                ServerAddr = _config.ServerAddr,
                ServerPort = _config.ServerPort,
                Token = _config.Token,
                PortRangeStart = _config.PortRangeStart,
                PortRangeEnd = _config.PortRangeEnd,
                RemotePort = _config.RemotePort,
                ProxyName = _config.ProxyName,
                PublicUrl = BuildPublicUrl(),
                LocalAddress = $"127.0.0.1:{(_localPort > 0 ? _localPort : _config.LocalPort)}",
                FrpcPath = _config.FrpcPath,
                Message = _message
            };
        }
    }

    void Publish() => Changed?.Invoke();

    public void Dispose()
    {
        _poll?.Cancel();
        _http.Dispose();
        _gate.Dispose();
        _run.Dispose();
        try
        {
            if (_process is { HasExited: false })
                _process.Kill(entireProcessTree: true);
        }
        catch { /* 进程已退出 */ }
        _process?.Dispose();
    }

    static int PickPort(string deviceId, int start, int end)
    {
        var span = end - start + 1;
        if (span <= 1) return start;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(deviceId));
        var n = BitConverter.ToUInt32(hash, 0);
        return start + (int)(n % (uint)span);
    }

    static int ParsePort(string remoteAddr)
    {
        var index = remoteAddr.LastIndexOf(':');
        return index >= 0 && int.TryParse(remoteAddr[(index + 1)..], out var port) ? port : 0;
    }

    static string? ReadMachineGuid()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            return key?.GetValue("MachineGuid") as string;
        }
        catch
        {
            return null;
        }
    }

    static Dictionary<string, string> ParseToml(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith('[')) continue;
            var index = line.IndexOf('=');
            if (index <= 0) continue;
            var key = line[..index].Trim();
            var value = line[(index + 1)..].Trim().Trim('"');
            map[key] = value;
        }
        return map;
    }

    static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    sealed class StoredConfig
    {
        public bool Enabled { get; set; }
        public string ServerAddr { get; set; } = "";
        public int ServerPort { get; set; } = DefaultServerPort;
        public string Token { get; set; } = "";
        public int PortRangeStart { get; set; } = DefaultRangeStart;
        public int PortRangeEnd { get; set; } = DefaultRangeEnd;
        public int RemotePort { get; set; }
        public string DeviceId { get; set; } = "";
        public string ProxyName { get; set; } = "";
        public string FrpcPath { get; set; } = "";
        public string AdminPassword { get; set; } = "";
        public int LocalPort { get; set; } = 5198;
    }
}
