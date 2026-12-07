using FactoryLab.Modules.Simulation.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;

namespace FactoryLab.Modules.Simulation.Infrastructure;

internal sealed class SimulationDbContext(DbContextOptions<SimulationDbContext> options) : DbContext(options)
{
    public const string Schema = "simulation";

    public DbSet<SimulationRun> Runs => Set<SimulationRun>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(Schema);
        b.Entity<SimulationRun>(e =>
        {
            e.ToTable("simulation_runs");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.ConfigSnapshot).HasColumnType("jsonb");
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.RequestHash).HasMaxLength(64);
            e.Property(x => x.WorkerId).HasMaxLength(200);
            e.Property(x => x.Error).HasMaxLength(4000);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasIndex(x => x.ActiveSlot).IsUnique();          // at most one active run (NULLs are distinct)
            e.HasIndex(x => x.IdempotencyKey).IsUnique();
            e.HasIndex(x => x.CreatedAt);
            e.Ignore(x => x.Counters);
        });
        b.Entity<OutboxMessage>(e =>
        {
            e.ToTable("outbox_messages");
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.Property(x => x.MessageId).HasMaxLength(100);
            e.Property(x => x.Type).HasMaxLength(64);
            e.Property(x => x.Exchange).HasMaxLength(200);
            e.Property(x => x.RoutingKey).HasMaxLength(200);
            e.Property(x => x.LastError).HasMaxLength(2000);
            e.HasIndex(x => x.MessageId).IsUnique();
            e.HasIndex(x => new { x.DispatchedAt, x.NextAttemptAt });
        });
        b.Entity<InboxMessage>(e =>
        {
            e.ToTable("inbox_messages");
            e.HasKey(x => new { x.MessageId, x.Consumer });
            e.Property(x => x.MessageId).HasMaxLength(100);
            e.Property(x => x.Consumer).HasMaxLength(100);
            e.Property(x => x.Type).HasMaxLength(64);
        });
    }

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, n => n.MigrationsHistoryTable("__ef_migrations_history", Schema))
               .UseSnakeCaseNamingConvention();
}

internal sealed class SimulationDbContextDesignFactory : IDesignTimeDbContextFactory<SimulationDbContext>
{
    public SimulationDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<SimulationDbContext>();
        SimulationDbContext.Configure(builder, Environment.GetEnvironmentVariable("FACTORYLAB_DESIGN_DB")
            ?? "Host=localhost;Database=factorylab;Username=factorylab;Password=design-time-only");
        return new SimulationDbContext(builder.Options);
    }
}

internal static class PostgresErrors
{
    public static bool IsUniqueViolation(DbUpdateException ex, string? constraintContains = null) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
        && (constraintContains is null || (pg.ConstraintName?.Contains(constraintContains, StringComparison.Ordinal) ?? false));
}
