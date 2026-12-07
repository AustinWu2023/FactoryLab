using FactoryLab.Contracts.Modules;
using FactoryLab.Contracts.Simulation;
using FactoryLab.Modules.Template.Domain;
using FactoryLab.Simulation.Core.Templates;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;

namespace FactoryLab.Modules.Template.Infrastructure;

internal sealed class TemplateDbContext(DbContextOptions<TemplateDbContext> options) : DbContext(options)
{
    public const string Schema = "template";

    public DbSet<TemplateEntity> Templates => Set<TemplateEntity>();
    public DbSet<TemplateVersion> TemplateVersions => Set<TemplateVersion>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(Schema);
        b.Entity<TemplateEntity>(e =>
        {
            e.ToTable("templates");
            e.Property(x => x.Code).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.DeviceType).HasConversion<string>().HasMaxLength(32);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasMany(x => x.Versions).WithOne(x => x.Template).HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<TemplateVersion>(e =>
        {
            e.ToTable("template_versions");
            e.Property(x => x.FieldsJson).HasColumnType("jsonb");
            e.Ignore(x => x.Fields);
            e.HasIndex(x => new { x.TemplateId, x.Version }).IsUnique();
        });
    }

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, n => n.MigrationsHistoryTable("__ef_migrations_history", Schema))
               .UseSnakeCaseNamingConvention();
}

internal sealed class TemplateDbContextDesignFactory : IDesignTimeDbContextFactory<TemplateDbContext>
{
    public TemplateDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<TemplateDbContext>();
        TemplateDbContext.Configure(builder, Environment.GetEnvironmentVariable("FACTORYLAB_DESIGN_DB")
            ?? "Host=localhost;Database=factorylab;Username=factorylab;Password=design-time-only");
        return new TemplateDbContext(builder.Options);
    }
}

internal static class PostgresErrors
{
    public static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}

internal sealed class TemplateQueries(TemplateDbContext db) : ITemplateQueries
{
    public async Task<IReadOnlyDictionary<Guid, TemplateVersionInfo>> GetVersionsAsync(IReadOnlyCollection<Guid> versionIds, CancellationToken ct)
    {
        var rows = await db.TemplateVersions.AsNoTracking().Include(v => v.Template)
            .Where(v => versionIds.Contains(v.Id)).ToListAsync(ct);
        return rows.ToDictionary(v => v.Id,
            v => new TemplateVersionInfo(v.Id, v.TemplateId, v.Template!.Code, v.Version, v.Template.DeviceType, v.Fields));
    }
}

internal sealed class TemplateModuleDatabase(TemplateDbContext db, TimeProvider time) : IModuleDatabase
{
    public string ModuleName => "template";
    public int Order => 20;

    public Task MigrateAsync(CancellationToken ct) => db.Database.MigrateAsync(ct);

    public async Task SeedDemoDataAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        (Guid Id, Guid VersionId, string Code, string Name, DeviceType Type)[] builtIns =
        [
            (DemoIds.CncTemplate, DemoIds.CncTemplateV1, "CNC", "CNC Machine", DeviceType.Cnc),
            (DemoIds.PlcTemplate, DemoIds.PlcTemplateV1, "PLC", "PLC Controller", DeviceType.Plc),
            (DemoIds.SensorTemplate, DemoIds.SensorTemplateV1, "SENSOR", "Environment Sensor", DeviceType.Sensor),
        ];
        foreach (var t in builtIns)
        {
            if (await db.Templates.AnyAsync(x => x.Id == t.Id, ct)) continue;
            db.Templates.Add(new TemplateEntity
            {
                Id = t.Id, Code = t.Code, Name = t.Name, DeviceType = t.Type, BuiltIn = true, CreatedAt = now,
                Description = $"Built-in {t.Type} template",
                Versions = [new TemplateVersion { Id = t.VersionId, Version = 1, FieldsJson = TemplateVersion.Serialize(BuiltInTemplates.For(t.Type)), CreatedAt = now }],
            });
        }
        await db.SaveChangesAsync(ct);
    }
}
