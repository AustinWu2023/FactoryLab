using FactoryLab.Simulation.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSimulationWorker(builder.Configuration);
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(15));
await builder.Build().RunAsync();
