using FactoryLab.Contracts.Api;
using FactoryLab.Modules.Factory.Domain;
using FactoryLab.Modules.Factory.Infrastructure;
using FactoryLab.SharedKernel;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace FactoryLab.Modules.Factory.Features;

internal static class FactoryMapping
{
    public static FactoryDto ToDto(this FactoryEntity f) => new(f.Id, f.Code, f.Name, f.CreatedAt);
    public static ProductionLineDto ToDto(this ProductionLine l) => new(l.Id, l.FactoryId, l.Code, l.Name);
    public static StationDto ToDto(this Station s) => new(s.Id, s.LineId, s.Code, s.Name);
}

internal sealed class ListFactories(FactoryDbContext db) : Endpoint<PageQuery, PagedResult<FactoryDto>>
{
    public override void Configure() { Get("/api/v1/factories"); AllowAnonymous(); Tags("Factories"); }

    public override async Task HandleAsync(PageQuery req, CancellationToken ct)
    {
        var (page, size) = Paging.Normalize(req.Page, req.PageSize);
        var query = db.Factories.AsNoTracking().OrderBy(f => f.Code);
        var items = await query.Skip((page - 1) * size).Take(size).Select(f => new FactoryDto(f.Id, f.Code, f.Name, f.CreatedAt)).ToListAsync(ct);
        await Send.OkAsync(new PagedResult<FactoryDto>(items, page, size, await query.CountAsync(ct)), ct);
    }
}

internal sealed class CreateFactory(FactoryDbContext db, TimeProvider time) : Endpoint<CreateFactoryRequest, FactoryDto>
{
    public override void Configure() { Post("/api/v1/factories"); AllowAnonymous(); Tags("Factories"); }

    public override async Task HandleAsync(CreateFactoryRequest req, CancellationToken ct)
    {
        if (await db.Factories.AnyAsync(f => f.Code == req.Code, ct)) throw new ConflictException($"工廠代碼 '{req.Code}' 已存在。");
        var entity = new FactoryEntity { Id = Guid.NewGuid(), Code = req.Code, Name = req.Name, CreatedAt = time.GetUtcNow() };
        db.Factories.Add(entity);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PostgresErrors.IsUniqueViolation(ex)) { throw new ConflictException($"工廠代碼 '{req.Code}' 已存在。"); }
        await Send.CreatedAtAsync<GetFactory>(new { id = entity.Id }, entity.ToDto(), cancellation: ct);
    }
}

internal sealed class GetFactory(FactoryDbContext db) : EndpointWithoutRequest<FactoryDetailDto>
{
    public override void Configure() { Get("/api/v1/factories/{id:guid}"); AllowAnonymous(); Tags("Factories"); }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var f = await db.Factories.AsNoTracking().Include(x => x.Lines).ThenInclude(l => l.Stations)
            .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Factory", id);
        await Send.OkAsync(new FactoryDetailDto(f.Id, f.Code, f.Name, f.CreatedAt,
            f.Lines.OrderBy(l => l.Code).Select(l => new ProductionLineDetailDto(l.Id, l.FactoryId, l.Code, l.Name,
                l.Stations.OrderBy(s => s.Code).Select(s => s.ToDto()).ToList())).ToList()), ct);
    }
}

internal sealed class UpdateFactory(FactoryDbContext db) : Endpoint<RenameRequest, FactoryDto>
{
    public override void Configure() { Put("/api/v1/factories/{id:guid}"); AllowAnonymous(); Tags("Factories"); }

    public override async Task HandleAsync(RenameRequest req, CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var f = await db.Factories.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Factory", id);
        f.Name = req.Name;
        await db.SaveChangesAsync(ct);
        await Send.OkAsync(f.ToDto(), ct);
    }
}

internal sealed class DeleteFactory(FactoryDbContext db) : EndpointWithoutRequest
{
    public override void Configure() { Delete("/api/v1/factories/{id:guid}"); AllowAnonymous(); Tags("Factories"); }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var f = await db.Factories.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Factory", id);
        if (await db.ProductionLines.AnyAsync(l => l.FactoryId == id, ct)) throw new ConflictException("工廠下仍有產線，請先刪除產線。");
        db.Factories.Remove(f);
        await db.SaveChangesAsync(ct);
        await Send.NoContentAsync(ct);
    }
}
