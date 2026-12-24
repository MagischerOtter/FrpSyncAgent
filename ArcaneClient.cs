using System.Text;
using System.Text.Json;

namespace FrpSyncAgent;

public sealed class ArcaneClient
{
    private readonly HttpClient _httpClient;
    private readonly AppConfig _config;

    public ArcaneClient(HttpClient httpClient, AppConfig config)
    {
        _httpClient = httpClient;
        _config = config;
        _httpClient.BaseAddress = new Uri(config.ArcaneBaseUrl);

        if (!string.IsNullOrWhiteSpace(config.ArcaneApiKey))
        {
            _httpClient.DefaultRequestHeaders.Add("X-API-Key", config.ArcaneApiKey);
        }
    }

    public async Task EnsureProxyContainerAsync(ExposedContainer container, CancellationToken ct)
    {
        string proxyContainerName = $"frp-fwd-{container.Name}";
        string socatScript = BuildSocatScript(container.Ports);

        var exposedPorts = new Dictionary<string, object>();
        var portBindings = new Dictionary<string, object[]>();

        foreach (PortMapping p in container.Ports)
        {
            string protocol = string.IsNullOrWhiteSpace(p.Protocol) ? "tcp" : p.Protocol.ToLowerInvariant();
            string containerPortKey = $"{p.PublicPort}/{protocol}"; // ggf. p.ContainerPort, falls abweichend

            exposedPorts[containerPortKey] = new { };
            portBindings[containerPortKey] =
            [
                new
            {
                hostIp = "", // oder "0.0.0.0"
                hostPort = p.PublicPort.ToString()
            }
            ];
        }

        object payload = new
        {
            name = proxyContainerName,
            image = "alpine/socat:latest",
            restartPolicy = "unless-stopped",
            networks = new[] { _config.VpsDockerNetwork },
            entrypoint = new[] { "/bin/sh", "-c" },
            command = new[] { socatScript },
            exposedPorts,
            hostConfig = new
            {
                publishAllPorts = false,
                portBindings
            },
            labels = new Dictionary<string, string>
            {
                ["managed-by"] = "frp-sync-agent",
                ["source-container"] = container.Name
            }
        };

        string endpoint = $"/api/agents/{_config.ArcaneEnvironmentId}/containers";
        using HttpResponseMessage response = await _httpClient.PostAsJsonAsync(endpoint, payload, ct);

        if (!response.IsSuccessStatusCode)
        {
            string body = await response.Content.ReadAsStringAsync(ct);
            Console.WriteLine($"[Arcane] Fehler bei {proxyContainerName}: {response.StatusCode} - {body}");
        }
        else
        {
            Console.WriteLine($"[Arcane] Proxy-Container '{proxyContainerName}' auf VPS synchronisiert.");
        }
    }

    public async Task<List<string>> GetManagedProxyNamesAsync(CancellationToken ct)
    {
        List<string> managedNames = [];
        string endpoint = $"/api/agents/{_config.ArcaneEnvironmentId}/containers";

        using HttpResponseMessage response = await _httpClient.GetAsync(endpoint, ct);
        if (!response.IsSuccessStatusCode)
        {
            Console.WriteLine($"[Arcane] Konnte Container-Liste nicht abrufen: {response.StatusCode}");
            return managedNames;
        }

        using Stream stream = await response.Content.ReadAsStreamAsync(ct);
        using JsonDocument doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        // Prüft gängige JSON-Strukturen (direktes Array oder { "data": [...] })
        JsonElement root = doc.RootElement;
        JsonElement items = root.ValueKind == JsonValueKind.Array
            ? root
            : root.TryGetProperty("data", out JsonElement dataProp) && dataProp.ValueKind == JsonValueKind.Array
                ? dataProp
                : default;

        if (items.ValueKind != JsonValueKind.Array)
        {
            return managedNames;
        }

        foreach (JsonElement item in items.EnumerateArray())
        {
            if (item.TryGetProperty("labels", out JsonElement labels) &&
                labels.ValueKind == JsonValueKind.Object &&
                labels.TryGetProperty("managed-by", out JsonElement managedBy) &&
                string.Equals(managedBy.GetString(), "frp-sync-agent", StringComparison.Ordinal))
            {
                if (item.TryGetProperty("name", out JsonElement nameProp))
                {
                    string? name = nameProp.GetString()?.TrimStart('/');
                    if (!string.IsNullOrEmpty(name))
                    {
                        managedNames.Add(name);
                    }
                }
            }
        }

        return managedNames;
    }

    public async Task RemoveProxyContainerAsync(string proxyContainerName, CancellationToken ct)
    {
        string endpoint = $"/api/agents/{_config.ArcaneEnvironmentId}/containers/{Uri.EscapeDataString(proxyContainerName)}?force=true";
        using HttpResponseMessage response = await _httpClient.DeleteAsync(endpoint, ct);

        if (!response.IsSuccessStatusCode)
        {
            string body = await response.Content.ReadAsStringAsync(ct);
            Console.WriteLine($"[Arcane] Fehler beim Löschen von '{proxyContainerName}': {response.StatusCode} - {body}");
        }
        else
        {
            Console.WriteLine($"[Arcane] Verwaisten Proxy-Container '{proxyContainerName}' auf VPS gelöscht.");
        }
    }

    private string BuildSocatScript(List<PortMapping> ports)
    {
        StringBuilder sb = new();

        foreach (PortMapping p in ports)
        {
            if (p.Protocol.Equals("udp", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append($"socat UDP4-LISTEN:{p.PublicPort},fork,reuseaddr UDP4:{_config.FrpsContainerName}:{p.PublicPort} & ");
            }
            else
            {
                sb.Append($"socat TCP4-LISTEN:{p.PublicPort},fork,reuseaddr TCP4:{_config.FrpsContainerName}:{p.PublicPort} & ");
            }
        }

        sb.Append("wait");
        return sb.ToString();
    }
}