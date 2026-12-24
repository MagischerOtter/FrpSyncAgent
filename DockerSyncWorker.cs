using Docker.DotNet;
using Docker.DotNet.Models;

namespace FrpSyncAgent;

public sealed class DockerSyncWorker : BackgroundService
{
    private readonly AppConfig _config;
    private readonly FrpcClient _frpcClient;
    private readonly ArcaneClient _arcaneClient;
    private readonly DockerClient _dockerClient;
    private string _lastStateHash = string.Empty;

    public DockerSyncWorker(AppConfig config, FrpcClient frpcClient, ArcaneClient arcaneClient)
    {
        _config = config;
        _frpcClient = frpcClient;
        _arcaneClient = arcaneClient;
        _dockerClient = new DockerClientConfiguration(new Uri(config.DockerSocketUri)).CreateClient();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Console.WriteLine($"[FrpSyncAgent] Starte Überwachung für Label '{_config.TargetLabel}'...");

        using PeriodicTimer timer = new(TimeSpan.FromSeconds(_config.PollIntervalSeconds));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await CheckAndSyncAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Fehler] Sync fehlgeschlagen: {ex.Message}\n{ex.StackTrace}");
            }
        }
    }

    private async Task CheckAndSyncAsync(CancellationToken ct)
    {
        IList<ContainerListResponse> containers = await _dockerClient.Containers.ListContainersAsync(
            new ContainersListParameters
            {
                All = false,
                Filters = new Dictionary<string, IDictionary<string, bool>>
                {
                    ["label"] = new Dictionary<string, bool>
                    {
                        [$"{_config.TargetLabel}=true"] = true
                    }
                }
            },
            ct
        );

        List<ExposedContainer> exposed = [];

        foreach (ContainerListResponse container in containers)
        {
            string rawName = container.Names.FirstOrDefault()?.TrimStart('/') ?? container.ID[..12];
            List<PortMapping> ports = [];

            foreach (Port port in container.Ports)
            {
                string protocol = string.Equals(port.Type, "udp", StringComparison.OrdinalIgnoreCase) ? "udp" : "tcp";
                int publicPort = port.PublicPort > 0 ? port.PublicPort : port.PrivatePort;

                if (publicPort <= 0)
                {
                    continue;
                }

                // Vermeide Duplikate (z. B. IPv4 + IPv6 Bindings im Docker Output)
                if (!ports.Any(p => p.PublicPort == publicPort && p.Protocol == protocol))
                {
                    ports.Add(new PortMapping(port.PrivatePort, publicPort, protocol));
                }
            }

            if (ports.Count > 0)
            {
                // Ziel-IP/Hostname im lokalen Docker-Netzwerk (Container-Name funktioniert in gemeinsamen Bridge-Netzwerken)
                string targetHost = container.Labels.TryGetValue("frp.target_host", out string? customHost)
                    ? customHost
                    : rawName;

                exposed.Add(new ExposedContainer(container.ID, rawName, targetHost, ports));
            }
        }

        string currentStateHash = ComputeStateHash(exposed);
        if (currentStateHash == _lastStateHash)
        {
            return;
        }

        Console.WriteLine($"[Sync] Änderung erkannt ({exposed.Count} Container). Aktualisiere FRPC und VPS...");

        await _frpcClient.SyncProxiesAsync(exposed, ct);

        HashSet<string> expectedProxyNames = new(StringComparer.Ordinal);
        foreach (ExposedContainer item in exposed)
        {
            expectedProxyNames.Add($"frp-fwd-{item.Name}");
            await _arcaneClient.EnsureProxyContainerAsync(item, ct);
        }

        // Bereinigung verwaister Proxy-Container auf dem VPS
        List<string> existingManaged = await _arcaneClient.GetManagedProxyNamesAsync(ct);
        foreach (string existingName in existingManaged)
        {
            if (!expectedProxyNames.Contains(existingName))
            {
                await _arcaneClient.RemoveProxyContainerAsync(existingName, ct);
            }
        }

        _lastStateHash = currentStateHash;
        Console.WriteLine("[Sync] Erfolgreich abgeschlossen.");
    }

    private static string ComputeStateHash(List<ExposedContainer> containers)
    {
        IEnumerable<string> parts = containers
            .OrderBy(c => c.Name, StringComparer.Ordinal)
            .Select(c =>
            {
                string portStr = string.Join(",", c.Ports
                    .OrderBy(p => p.PublicPort)
                    .ThenBy(p => p.Protocol, StringComparer.Ordinal)
                    .Select(p => $"{p.ContainerPort}:{p.PublicPort}/{p.Protocol}"));
                return $"{c.Name}@{c.LocalTargetHost}[{portStr}]";
            });

        return string.Join("|", parts);
    }

    public override void Dispose()
    {
        _dockerClient.Dispose();
        base.Dispose();
    }
}