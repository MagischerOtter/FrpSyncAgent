using FrpSyncAgent;

AppConfig config = AppConfig.FromEnvironment();

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSingleton(config);
builder.Services.AddHttpClient<FrpcClient>();
builder.Services.AddHttpClient<ArcaneClient>();
builder.Services.AddHostedService<DockerSyncWorker>();

using IHost host = builder.Build();
await host.RunAsync();