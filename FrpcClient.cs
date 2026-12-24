using System.Net.Http.Headers;
using System.Text;

namespace FrpSyncAgent;

public sealed class FrpcClient
{
    private readonly HttpClient _httpClient;
    private readonly AppConfig _config;

    public FrpcClient(HttpClient httpClient, AppConfig config)
    {
        _httpClient = httpClient;
        _config = config;

        byte[] authBytes = Encoding.ASCII.GetBytes($"{config.FrpcAdminUser}:{config.FrpcAdminPassword}");
        _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(authBytes));
        _httpClient.BaseAddress = new Uri(config.FrpcAdminUrl);
    }

    public async Task SyncProxiesAsync(List<ExposedContainer> containers, CancellationToken ct)
    {
        string tomlConfig = BuildTomlConfig(containers);

        // 1. Optional lokal ins gemountete Volume schreiben (Fallback / Persistenz)
        if (!string.IsNullOrWhiteSpace(_config.FrpcConfigPath))
        {
            string? dir = Path.GetDirectoryName(_config.FrpcConfigPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            await File.WriteAllTextAsync(_config.FrpcConfigPath, tomlConfig, ct);
        }

        // 2. Konfiguration über FRPC Admin-API pushen (PUT /api/config)
        using StringContent content = new(tomlConfig, Encoding.UTF8, "text/plain");
        using HttpResponseMessage putResponse = await _httpClient.PutAsync("/api/config", content, ct);
        putResponse.EnsureSuccessStatusCode();

        // 3. Hot-Reload auslösen (GET /api/reload)
        using HttpResponseMessage reloadResponse = await _httpClient.GetAsync("/api/reload", ct);
        reloadResponse.EnsureSuccessStatusCode();
    }

    private string BuildTomlConfig(List<ExposedContainer> containers)
    {
        StringBuilder sb = new();

        sb.AppendLine($"serverAddr = \"{_config.FrpcServerAddr}\"");
        sb.AppendLine($"serverPort = {_config.FrpcServerPort}");

        if (!string.IsNullOrWhiteSpace(_config.FrpcAuthToken))
        {
            sb.AppendLine("auth.method = \"token\"");
            sb.AppendLine($"auth.token = \"{_config.FrpcAuthToken}\"");
        }

        sb.AppendLine();
        sb.AppendLine("webServer.addr = \"0.0.0.0\"");
        sb.AppendLine("webServer.port = 7400");
        sb.AppendLine($"webServer.user = \"{_config.FrpcAdminUser}\"");
        sb.AppendLine($"webServer.password = \"{_config.FrpcAdminPassword}\"");
        sb.AppendLine();

        foreach (ExposedContainer container in containers)
        {
            foreach (PortMapping port in container.Ports)
            {
                string safeName = SanitizeName($"{container.Name}-{port.PublicPort}-{port.Protocol}");
                sb.AppendLine("[[proxies]]");
                sb.AppendLine($"name = \"{safeName}\"");
                sb.AppendLine($"type = \"{port.Protocol}\"");
                sb.AppendLine($"localIP = \"{container.LocalTargetHost}\"");
                sb.AppendLine($"localPort = {port.ContainerPort}");
                sb.AppendLine($"remotePort = {port.PublicPort}");
                sb.AppendLine();
            }
        }

        return sb.ToString();
    }

    private static string SanitizeName(string input)
    {
        ReadOnlySpan<char> span = input.AsSpan();
        Span<char> buffer = stackalloc char[span.Length];
        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            buffer[i] = char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '-';
        }
        return new string(buffer);
    }
}