using FactoryLab.Modules.Factory.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;

namespace FactoryLab.Modules.Factory.Infrastructure;

internal sealed class FactoryDbContext(DbContextOptions<FactoryDbContext> options) : DbContext(options)
{
    public const string Schema = "factory";

    public DbSet<FactoryEntity> Factories => Set<FactoryEntity>();
    public DbSet<ProductionLine> ProductionLines => Set<ProductionLine>();
    public DbSet<Station> Stations => Set<Station>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(Schema);
        b.Entity<FactoryEntity>(e =>
        {
            e.ToTable("factories");
            e.Property(x => x.Code).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasMany(x => x.Lines).WithOne(x => x.Factory).HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ProductionLine>(e =>
        {
            e.ToTable("production_lines");
            e.Property(x => x.Code).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasIndex(x => new { x.FactoryId, x.Code }).IsUnique();
            e.HasMany(x => x.Stations).WithOne(x => x.Line).HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Station>(e =>
        {
            e.ToTable("stations");
            e.Property(x => x.Code).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasIndex(x => new { x.LineId, x.Code }).IsUnique();
        });
    }

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, n => n.MigrationsHistoryTable("__ef_migrations_history", Schema))
               .UseSnakeCaseNamingConvention();
}

/// <summary>Design-time factory for `dotnet ef migrations add`.</summary>
internal sealed class FactoryDbContextDesignFactory : IDesignTimeDbContextFactory<FactoryDbContext>
{
    public FactoryDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<FactoryDbContext>();
        FactoryDbContext.Configure(builder, Environment.GetEnvironmentVariable("FACTORYLAB_DESIGN_DB")
            ?? "Host=localhost;Database=factorylab;Username=factorylab;Password=design-time-only");
        return new FactoryDbContext(builder.Options);
    }
}

internal static class PostgresErrors
{
    public static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
