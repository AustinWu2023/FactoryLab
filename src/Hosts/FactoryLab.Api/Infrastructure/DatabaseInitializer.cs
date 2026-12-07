using FactoryLab.Contracts.Modules;
using Npgsql;

namespace FactoryLab.Api.Infrastructure;

/// <summary>
/// Single initialization flow: applies every module's migrations (and optional demo seed) while holding a PostgreSQL
/// advisory lock, so several API instances can never migrate concurrently.
/// </summary>
internal static class DatabaseInitializer
{
    private const long AdvisoryLockKey = 0x46_4C_41_42_4D_49_47; // "FLABMIG"

    public static async Task InitializeAsync(IServiceProvider services, string connectionString, bool seedDemoData, ILogger logger, CancellationToken ct)
    {
        await using var lockConnection = await OpenWithRetryAsync(connectionString, logger, ct);
        await using (var cmd = new NpgsqlCommand("SELECT pg_advisory_lock(@key)", lockConnection))
        {
            cmd.Parameters.AddWithValue("key", AdvisoryLockKey);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        try
        {
            using var scope = services.CreateScope();
            var modules = scope.ServiceProvider.GetServices<IModuleDatabase>().OrderBy(m => m.Order).ToList();
            foreach (var module in modules)
            {
                logger.LogInformation("Applying migrations for module {Module}", module.ModuleName);
                await module.MigrateAsync(ct);
            }
            if (seedDemoData)
            {
                foreach (var module in modules) await module.SeedDemoDataAsync(ct);
                logger.LogInformation("Demo seed data ensured");
            }
        }
        finally
        {
            await using var unlock = new NpgsqlCommand("SELECT pg_advisory_unlock(@key)", lockConnection);
            unlock.Parameters.AddWithValue("key", AdvisoryLockKey);
            await unlock.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }

    private static async Task<NpgsqlConnection> OpenWithRetryAsync(string connectionString, ILogger logger, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var connection = new NpgsqlConnection(connectionString);
            try
            {
                await connection.OpenAsync(ct);
                return connection;
            }
            catch (Exception ex) when (attempt < 30 && ex is NpgsqlException or System.Net.Sockets.SocketException or TimeoutException)
            {
                await connection.DisposeAsync();
                logger.LogWarning("PostgreSQL not reachable yet ({Message}); retry {Attempt}/30", ex.Message, attempt);
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }
    }
}
