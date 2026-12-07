using FactoryLab.Contracts.Modules;
using FactoryLab.Contracts.Simulation;
using FactoryLab.Modules.Scenario.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;

namespace FactoryLab.Modules.Scenario.Infrastructure;

internal sealed class ScenarioDbContext(DbContextOptions<ScenarioDbContext> options) : DbContext(options)
{
    public const string Schema = "scenario";

    public DbSet<ScenarioEntity> Scenarios => Set<ScenarioEntity>();
    public DbSet<ScenarioStep> ScenarioSteps => Set<ScenarioStep>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(Schema);
        b.Entity<ScenarioEntity>(e =>
        {
            e.ToTable("scenarios");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.HasIndex(x => x.Name).IsUnique();
            e.HasMany(x => x.Steps).WithOne().HasForeignKey(x => x.ScenarioId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ScenarioStep>(e =>
        {
            e.ToTable("scenario_steps");
            e.Property(x => x.DeviceCode).HasMaxLength(64);
            e.Property(x => x.Field).HasMaxLength(64);
            e.Property(x => x.Action).HasConversion<string>().HasMaxLength(32);
            e.HasIndex(x => new { x.ScenarioId, x.Order }).IsUnique();
            e.HasIndex(x => x.DeviceCode);
        });
    }

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, n => n.MigrationsHistoryTable("__ef_migrations_history", Schema))
               .UseSnakeCaseNamingConvention();
}

internal sealed class ScenarioDbContextDesignFactory : IDesignTimeDbContextFactory<ScenarioDbContext>
{
    public ScenarioDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<ScenarioDbContext>();
        ScenarioDbContext.Configure(builder, Environment.GetEnvironmentVariable("FACTORYLAB_DESIGN_DB")
            ?? "Host=localhost;Database=factorylab;Username=factorylab;Password=design-time-only");
        return new ScenarioDbContext(builder.Options);
    }
}

internal static class PostgresErrors
{
    public static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}

internal sealed class ScenarioQueries(ScenarioDbContext db) : IScenarioQueries
{
    public async Task<ScenarioInfo?> GetAsync(Guid scenarioId, CancellationToken ct)
    {
        var s = await db.Scenarios.AsNoTracking().Include(x => x.Steps).FirstOrDefaultAsync(x => x.Id == scenarioId, ct);
        return s is null ? null : new ScenarioInfo(s.Id, s.Name, s.DurationSeconds, s.Seed, s.ToStepConfigs());
    }

    public Task<bool> ReferencesDeviceCodeAsync(string deviceCode, CancellationToken ct) =>
        db.ScenarioSteps.AnyAsync(s => s.DeviceCode == deviceCode, ct);
}

internal sealed class ScenarioModuleDatabase(ScenarioDbContext db, TimeProvider time) : IModuleDatabase
{
    public string ModuleName => "scenario";
    public int Order => 40;

    public Task MigrateAsync(CancellationToken ct) => db.Database.MigrateAsync(ct);

    public async Task SeedDemoDataAsync(CancellationToken ct)
    {
        if (await db.Scenarios.AnyAsync(s => s.Id == DemoIds.Scenario, ct)) return;
        var now = time.GetUtcNow();
        var scenario = new ScenarioEntity
        {
            Id = DemoIds.Scenario, Name = "CNC failure demo", Seed = 42, DurationSeconds = 60, CreatedAt = now, UpdatedAt = now,
            Description = "計數歸零、斷線 5 秒、重複訊息、感測器尖峰與故障/復歸的示範劇本。",
        };
        scenario.ReplaceSteps(
        [
            new() { AtSeconds = 10, DeviceCode = "CNC-001", Action = ScenarioAction.CounterReset },
            new() { AtSeconds = 15, DeviceCode = "SENSOR-001", Action = ScenarioAction.SensorSpike, Field = "temperature", Magnitude = 40, DurationSeconds = 4 },
            new() { AtSeconds = 20, DeviceCode = "CNC-001", Action = ScenarioAction.Disconnect, DurationSeconds = 5 },
            new() { AtSeconds = 30, DeviceCode = "PLC-001", Action = ScenarioAction.Fault },
            new() { AtSeconds = 35, DeviceCode = "PLC-001", Action = ScenarioAction.Reset },
            new() { AtSeconds = 40, DeviceCode = "CNC-001", Action = ScenarioAction.DuplicateMessage },
            new() { AtSeconds = 45, DeviceCode = "PLC-001", Action = ScenarioAction.DropMessages, Count = 2 },
            new() { AtSeconds = 50, DeviceCode = "CNC-001", Action = ScenarioAction.OutOfOrder, Count = 3 },
        ]);
        db.Scenarios.Add(scenario);
        await db.SaveChangesAsync(ct);
    }
}
