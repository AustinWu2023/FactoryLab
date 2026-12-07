using FactoryLab.Contracts.Modules;
using FactoryLab.Contracts.Simulation;
using FactoryLab.Modules.Device.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;

namespace FactoryLab.Modules.Device.Infrastructure;

internal sealed class DeviceDbContext(DbContextOptions<DeviceDbContext> options) : DbContext(options)
{
    public const string Schema = "device";

    public DbSet<DeviceEntity> Devices => Set<DeviceEntity>();
    public DbSet<DeviceConfig> DeviceConfigs => Set<DeviceConfig>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(Schema);
        b.Entity<DeviceEntity>(e =>
        {
            e.ToTable("devices");
            e.Property(x => x.Code).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => new { x.FactoryId, x.Code }).IsUnique();
            e.HasIndex(x => x.StationId);
            e.HasIndex(x => x.TemplateVersionId);
            e.HasOne(x => x.Config).WithOne().HasForeignKey<DeviceConfig>(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<DeviceConfig>(e =>
        {
            e.ToTable("device_configs");
            e.HasKey(x => x.DeviceId);
            e.Property(x => x.TopicTemplate).HasMaxLength(256);
        });
    }

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, n => n.MigrationsHistoryTable("__ef_migrations_history", Schema))
               .UseSnakeCaseNamingConvention();
}

internal sealed class DeviceDbContextDesignFactory : IDesignTimeDbContextFactory<DeviceDbContext>
{
    public DeviceDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<DeviceDbContext>();
        DeviceDbContext.Configure(builder, Environment.GetEnvironmentVariable("FACTORYLAB_DESIGN_DB")
            ?? "Host=localhost;Database=factorylab;Username=factorylab;Password=design-time-only");
        return new DeviceDbContext(builder.Options);
    }
}

internal static class PostgresErrors
{
    public static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}

internal sealed class DeviceQueries(DeviceDbContext db) : IDeviceQueries
{
    public async Task<IReadOnlyList<DeviceInfo>> GetDevicesAsync(IReadOnlyCollection<Guid>? ids, bool enabledOnly, CancellationToken ct)
    {
        var q = db.Devices.AsNoTracking().Include(d => d.Config).AsQueryable();
        if (ids is not null) q = q.Where(d => ids.Contains(d.Id));
        if (enabledOnly) q = q.Where(d => d.Enabled);
        var rows = await q.OrderBy(d => d.Code).ToListAsync(ct);
        return rows.Select(d => new DeviceInfo(d.Id, d.Code, d.Name, d.Type, d.Enabled, d.StationId, d.FactoryId, d.TemplateVersionId,
            d.Config.PublishIntervalMs, d.Config.TopicTemplate, d.Config.Qos, d.Config.CycleTimeMs, d.Config.PartsPerCycle, d.Config.TargetPartCount)).ToList();
    }

    public Task<bool> AnyOnStationAsync(Guid stationId, CancellationToken ct) => db.Devices.AnyAsync(d => d.StationId == stationId, ct);

    public Task<bool> AnyUsingTemplateVersionsAsync(IReadOnlyCollection<Guid> templateVersionIds, CancellationToken ct) =>
        db.Devices.AnyAsync(d => templateVersionIds.Contains(d.TemplateVersionId), ct);

    public async Task<IReadOnlySet<string>> GetExistingCodesAsync(IReadOnlyCollection<string> codes, CancellationToken ct) =>
        (await db.Devices.Where(d => codes.Contains(d.Code)).Select(d => d.Code).Distinct().ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
}

internal sealed class DeviceModuleDatabase(DeviceDbContext db, TimeProvider time) : IModuleDatabase
{
    public string ModuleName => "device";
    public int Order => 30;

    public Task MigrateAsync(CancellationToken ct) => db.Database.MigrateAsync(ct);

    public async Task SeedDemoDataAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        (Guid Id, Guid Station, Guid Version, string Code, string Name, DeviceType Type, int Interval, int Cycle)[] demo =
        [
            (DemoIds.CncDevice, DemoIds.Station1, DemoIds.CncTemplateV1, "CNC-001", "CNC Lathe #1", DeviceType.Cnc, 1000, 5000),
            (DemoIds.PlcDevice, DemoIds.Station2, DemoIds.PlcTemplateV1, "PLC-001", "Conveyor PLC", DeviceType.Plc, 1000, 3000),
            (DemoIds.SensorDevice, DemoIds.Station3, DemoIds.SensorTemplateV1, "SENSOR-001", "Ambient Sensor", DeviceType.Sensor, 2000, 10000),
        ];
        foreach (var d in demo)
        {
            if (await db.Devices.AnyAsync(x => x.Id == d.Id, ct)) continue;
            db.Devices.Add(new DeviceEntity
            {
                Id = d.Id, StationId = d.Station, LineId = DemoIds.Line, FactoryId = DemoIds.Factory, TemplateVersionId = d.Version,
                Code = d.Code, Name = d.Name, Type = d.Type, Enabled = true, CreatedAt = now, UpdatedAt = now,
                Config = new DeviceConfig { PublishIntervalMs = d.Interval, CycleTimeMs = d.Cycle, PartsPerCycle = 1, Qos = 1 },
            });
        }
        await db.SaveChangesAsync(ct);
    }
}
