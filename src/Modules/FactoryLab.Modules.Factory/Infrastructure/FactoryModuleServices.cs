using FactoryLab.Contracts.Modules;
using FactoryLab.Modules.Factory.Domain;
using Microsoft.EntityFrameworkCore;

namespace FactoryLab.Modules.Factory.Infrastructure;

internal sealed class FactoryHierarchyQueries(FactoryDbContext db) : IFactoryHierarchyQueries
{
    public async Task<StationPath?> GetStationPathAsync(Guid stationId, CancellationToken ct) =>
        (await GetStationPathsAsync([stationId], ct)).GetValueOrDefault(stationId);

    public async Task<IReadOnlyDictionary<Guid, StationPath>> GetStationPathsAsync(IReadOnlyCollection<Guid> stationIds, CancellationToken ct) =>
        await db.Stations.AsNoTracking()
            .Where(s => stationIds.Contains(s.Id))
            .Select(s => new StationPath(s.Id, s.Code, s.LineId, s.Line!.Code, s.Line.FactoryId, s.Line.Factory!.Code))
            .ToDictionaryAsync(p => p.StationId, ct);
}

internal sealed class FactoryModuleDatabase(FactoryDbContext db, TimeProvider time) : IModuleDatabase
{
    public string ModuleName => "factory";
    public int Order => 10;

    public Task MigrateAsync(CancellationToken ct) => db.Database.MigrateAsync(ct);

    public async Task SeedDemoDataAsync(CancellationToken ct)
    {
        if (await db.Factories.AnyAsync(f => f.Id == DemoIds.Factory, ct)) return;
        var now = time.GetUtcNow();
        db.Factories.Add(new FactoryEntity
        {
            Id = DemoIds.Factory, Code = "F1", Name = "Demo Factory", CreatedAt = now,
            Lines =
            [
                new ProductionLine
                {
                    Id = DemoIds.Line, Code = "L1", Name = "Machining Line 1", CreatedAt = now,
                    Stations =
                    [
                        new Station { Id = DemoIds.Station1, Code = "S1", Name = "CNC Cell", CreatedAt = now },
                        new Station { Id = DemoIds.Station2, Code = "S2", Name = "PLC Conveyor", CreatedAt = now },
                        new Station { Id = DemoIds.Station3, Code = "S3", Name = "Environment Monitor", CreatedAt = now },
                    ],
                },
            ],
        });
        await db.SaveChangesAsync(ct);
    }
}
