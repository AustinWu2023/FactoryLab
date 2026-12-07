using FactoryLab.Contracts.Modules;
using FactoryLab.Modules.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FactoryLab.Modules.Monitoring.Infrastructure;

internal sealed class MonitoringDbContext(DbContextOptions<MonitoringDbContext> options) : DbContext(options)
{
    public const string Schema = "monitoring";

    public DbSet<DeviceSnapshot> DeviceSnapshots => Set<DeviceSnapshot>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(Schema);
        b.Entity<DeviceSnapshot>(e =>
        {
            e.ToTable("device_snapshots");
            e.HasKey(x => x.DeviceKey);
            e.Property(x => x.DeviceKey).HasMaxLength(200);
            e.Property(x => x.FactoryCode).HasMaxLength(64);
            e.Property(x => x.LineCode).HasMaxLength(64);
            e.Property(x => x.DeviceCode).HasMaxLength(64);
            e.Property(x => x.RunId).HasMaxLength(64);
            e.Property(x => x.Status).HasMaxLength(32);
            e.Property(x => x.Connection).HasMaxLength(32);
            e.Property(x => x.LastMessageKind).HasMaxLength(32);
            e.Property(x => x.Data).HasColumnType("jsonb");
            e.HasIndex(x => x.RunId);
        });
    }

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, n => n.MigrationsHistoryTable("__ef_migrations_history", Schema))
               .UseSnakeCaseNamingConvention();
}

internal sealed class MonitoringDbContextDesignFactory : IDesignTimeDbContextFactory<MonitoringDbContext>
{
    public MonitoringDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<MonitoringDbContext>();
        MonitoringDbContext.Configure(builder, Environment.GetEnvironmentVariable("FACTORYLAB_DESIGN_DB")
            ?? "Host=localhost;Database=factorylab;Username=factorylab;Password=design-time-only");
        return new MonitoringDbContext(builder.Options);
    }
}

internal sealed class MonitoringModuleDatabase(MonitoringDbContext db) : IModuleDatabase
{
    public string ModuleName => "monitoring";
    public int Order => 60;
    public Task MigrateAsync(CancellationToken ct) => db.Database.MigrateAsync(ct);
    public Task SeedDemoDataAsync(CancellationToken ct) => Task.CompletedTask;
}
