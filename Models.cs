namespace FrpSyncAgent;

public sealed record AppConfig(
    string DockerSocketUri,
    string TargetLabel,
    string FrpcAdminUrl,
    string FrpcAdminUser,
    string FrpcAdminPassword,
    string FrpcServerAddr,
    int FrpcServerPort,
    string FrpcAuthToken,
    string FrpcConfigPath,
    string ArcaneBaseUrl,
    string ArcaneApiKey,
    string ArcaneEnvironmentId,
    string FrpsContainerName,
    string VpsDockerNetwork,
    int PollIntervalSeconds
)
{
    public static AppConfig FromEnvironment()
    {
        return new AppConfig(
            DockerSocketUri: Environment.GetEnvironmentVariable("DOCKER_SOCKET") ?? "unix:///var/run/docker.sock",
            TargetLabel: Environment.GetEnvironmentVariable("TARGET_LABEL") ?? "frp.expose",
            FrpcAdminUrl: Environment.GetEnvironmentVariable("FRPC_ADMIN_URL") ?? "http://frpc:7400",
            FrpcAdminUser: Environment.GetEnvironmentVariable("FRPC_ADMIN_USER") ?? "admin",
            FrpcAdminPassword: Environment.GetEnvironmentVariable("FRPC_ADMIN_PASSWORD") ?? "admin",
            FrpcServerAddr: Environment.GetEnvironmentVariable("FRPC_SERVER_ADDR") ?? "vps.example.com",
            FrpcServerPort: int.Parse(Environment.GetEnvironmentVariable("FRPC_SERVER_PORT") ?? "7000"),
            FrpcAuthToken: Environment.GetEnvironmentVariable("FRPC_AUTH_TOKEN") ?? "",
            FrpcConfigPath: Environment.GetEnvironmentVariable("FRPC_CONFIG_PATH") ?? "/etc/frp/frpc.toml",
            ArcaneBaseUrl: Environment.GetEnvironmentVariable("ARCANE_BASE_URL") ?? "https://arcane.vps.example.com",
            ArcaneApiKey: Environment.GetEnvironmentVariable("ARCANE_API_KEY") ?? "",
            ArcaneEnvironmentId: Environment.GetEnvironmentVariable("ARCANE_ENV_ID") ?? "local",
            FrpsContainerName: Environment.GetEnvironmentVariable("FRPS_CONTAINER_NAME") ?? "frps",
            VpsDockerNetwork: Environment.GetEnvironmentVariable("VPS_DOCKER_NETWORK") ?? "frp_net",
            PollIntervalSeconds: int.Parse(Environment.GetEnvironmentVariable("POLL_INTERVAL_SECONDS") ?? "15")
        );
    }
}

public sealed record PortMapping(int ContainerPort, int PublicPort, string Protocol);

public sealed record ExposedContainer(
    string ContainerId,
    string Name,
    string LocalTargetHost,
    List<PortMapping> Ports
);