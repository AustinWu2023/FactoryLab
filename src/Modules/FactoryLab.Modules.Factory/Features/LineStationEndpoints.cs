using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Modules;
using FactoryLab.Modules.Factory.Domain;
using FactoryLab.Modules.Factory.Infrastructure;
using FactoryLab.SharedKernel;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace FactoryLab.Modules.Factory.Features;

internal sealed class ListLines(FactoryDbContext db) : EndpointWithoutRequest<IReadOnlyList<ProductionLineDto>>
{
    public override void Configure() { Get("/api/v1/factories/{factoryId:guid}/lines"); AllowAnonymous(); Tags("Production Lines"); }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var factoryId = Route<Guid>("factoryId");
        if (!await db.Factories.AnyAsync(f => f.Id == factoryId, ct)) throw new NotFoundException("Factory", factoryId);
        var lines = await db.ProductionLines.AsNoTracking().Where(l => l.FactoryId == factoryId).OrderBy(l => l.Code)
            .Select(l => new ProductionLineDto(l.Id, l.FactoryId, l.Code, l.Name)).ToListAsync(ct);
        await Send.OkAsync(lines, ct);
    }
}

internal sealed class CreateLine(FactoryDbContext db, TimeProvider time) : Endpoint<CreateLineRequest, ProductionLineDto>
{
    public override void Configure() { Post("/api/v1/factories/{factoryId:guid}/lines"); AllowAnonymous(); Tags("Production Lines"); }

    public override async Task HandleAsync(CreateLineRequest req, CancellationToken ct)
    {
        var factoryId = Route<Guid>("factoryId");
        if (!await db.Factories.AnyAsync(f => f.Id == factoryId, ct)) throw new NotFoundException("Factory", factoryId);
        if (await db.ProductionLines.AnyAsync(l => l.FactoryId == factoryId && l.Code == req.Code, ct))
            throw new ConflictException($"產線代碼 '{req.Code}' 已存在於此工廠。");
        var line = new ProductionLine { Id = Guid.NewGuid(), FactoryId = factoryId, Code = req.Code, Name = req.Name, CreatedAt = time.GetUtcNow() };
        db.ProductionLines.Add(line);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PostgresErrors.IsUniqueViolation(ex)) { throw new ConflictException($"產線代碼 '{req.Code}' 已存在於此工廠。"); }
        await Send.ResponseAsync(line.ToDto(), 201, ct);
    }
}

internal sealed class UpdateLine(FactoryDbContext db) : Endpoint<RenameRequest, ProductionLineDto>
{
    public override void Configure() { Put("/api/v1/lines/{id:guid}"); AllowAnonymous(); Tags("Production Lines"); }

    public override async Task HandleAsync(RenameRequest req, CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var line = await db.ProductionLines.FirstOrDefaultAsync(l => l.Id == id, ct) ?? throw new NotFoundException("ProductionLine", id);
        line.Name = req.Name;
        await db.SaveChangesAsync(ct);
        await Send.OkAsync(line.ToDto(), ct);
    }
}

internal sealed class DeleteLine(FactoryDbContext db) : EndpointWithoutRequest
{
    public override void Configure() { Delete("/api/v1/lines/{id:guid}"); AllowAnonymous(); Tags("Production Lines"); }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var line = await db.ProductionLines.FirstOrDefaultAsync(l => l.Id == id, ct) ?? throw new NotFoundException("ProductionLine", id);
        if (await db.Stations.AnyAsync(s => s.LineId == id, ct)) throw new ConflictException("產線下仍有工作站，請先刪除工作站。");
        db.ProductionLines.Remove(line);
        await db.SaveChangesAsync(ct);
        await Send.NoContentAsync(ct);
    }
}

internal sealed class ListStations(FactoryDbContext db) : EndpointWithoutRequest<IReadOnlyList<StationDto>>
{
    public override void Configure() { Get("/api/v1/lines/{lineId:guid}/stations"); AllowAnonymous(); Tags("Stations"); }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var lineId = Route<Guid>("lineId");
        if (!await db.ProductionLines.AnyAsync(l => l.Id == lineId, ct)) throw new NotFoundException("ProductionLine", lineId);
        var stations = await db.Stations.AsNoTracking().Where(s => s.LineId == lineId).OrderBy(s => s.Code)
            .Select(s => new StationDto(s.Id, s.LineId, s.Code, s.Name)).ToListAsync(ct);
        await Send.OkAsync(stations, ct);
    }
}

internal sealed class CreateStation(FactoryDbContext db, TimeProvider time) : Endpoint<CreateStationRequest, StationDto>
{
    public override void Configure() { Post("/api/v1/lines/{lineId:guid}/stations"); AllowAnonymous(); Tags("Stations"); }

    public override async Task HandleAsync(CreateStationRequest req, CancellationToken ct)
    {
        var lineId = Route<Guid>("lineId");
        if (!await db.ProductionLines.AnyAsync(l => l.Id == lineId, ct)) throw new NotFoundException("ProductionLine", lineId);
        if (await db.Stations.AnyAsync(s => s.LineId == lineId && s.Code == req.Code, ct))
            throw new ConflictException($"工作站代碼 '{req.Code}' 已存在於此產線。");
        var station = new Station { Id = Guid.NewGuid(), LineId = lineId, Code = req.Code, Name = req.Name, CreatedAt = time.GetUtcNow() };
        db.Stations.Add(station);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PostgresErrors.IsUniqueViolation(ex)) { throw new ConflictException($"工作站代碼 '{req.Code}' 已存在於此產線。"); }
        await Send.ResponseAsync(station.ToDto(), 201, ct);
    }
}

internal sealed class UpdateStation(FactoryDbContext db) : Endpoint<RenameRequest, StationDto>
{
    public override void Configure() { Put("/api/v1/stations/{id:guid}"); AllowAnonymous(); Tags("Stations"); }

    public override async Task HandleAsync(RenameRequest req, CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var station = await db.Stations.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Station", id);
        station.Name = req.Name;
        await db.SaveChangesAsync(ct);
        await Send.OkAsync(station.ToDto(), ct);
    }
}

internal sealed class DeleteStation(FactoryDbContext db, IDeviceQueries devices) : EndpointWithoutRequest
{
    public override void Configure() { Delete("/api/v1/stations/{id:guid}"); AllowAnonymous(); Tags("Stations"); }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var station = await db.Stations.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Station", id);
        if (await devices.AnyOnStationAsync(id, ct)) throw new ConflictException("工作站仍被設備引用，請先移除或移動設備。");
        db.Stations.Remove(station);
        await db.SaveChangesAsync(ct);
        await Send.NoContentAsync(ct);
    }
}
