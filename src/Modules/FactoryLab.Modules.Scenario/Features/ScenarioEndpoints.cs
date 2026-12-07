using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Modules;
using FactoryLab.Modules.Scenario.Domain;
using FactoryLab.Modules.Scenario.Infrastructure;
using FactoryLab.SharedKernel;
using FactoryLab.Simulation.Core.Validation;
using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FactoryLab.Modules.Scenario.Features;

internal static class ScenarioMapping
{
    public static ScenarioDto ToDto(this ScenarioEntity s) =>
        new(s.Id, s.Name, s.Description, s.DurationSeconds, s.Seed, s.ToStepConfigs(), s.CreatedAt, s.UpdatedAt);

    public static async Task ValidateAsync(UpsertScenarioRequest req, IDeviceQueries devices, CancellationToken ct)
    {
        var codes = req.Steps.Where(s => s is not null && !string.IsNullOrWhiteSpace(s.DeviceCode)).Select(s => s.DeviceCode).Distinct().ToList();
        var known = await devices.GetExistingCodesAsync(codes, ct);
        var errors = ScenarioValidator.Validate(req.DurationSeconds, req.Steps, known);
        if (!errors.IsValid) throw new BusinessRuleException("劇本內容無效。", errors.ToDictionary());
    }
}

internal sealed class UpsertScenarioValidator : Validator<UpsertScenarioRequest>
{
    public UpsertScenarioValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(2000);
        RuleFor(x => x.Steps).NotNull();
    }
}

internal sealed class ListScenarios(ScenarioDbContext db) : Endpoint<PageQuery, PagedResult<ScenarioDto>>
{
    public override void Configure() { Get("/api/v1/scenarios"); AllowAnonymous(); Tags("Scenarios"); }

    public override async Task HandleAsync(PageQuery req, CancellationToken ct)
    {
        var (page, size) = Paging.Normalize(req.Page, req.PageSize);
        var query = db.Scenarios.AsNoTracking().OrderBy(s => s.Name);
        var rows = await query.Skip((page - 1) * size).Take(size).Include(s => s.Steps).ToListAsync(ct);
        await Send.OkAsync(new PagedResult<ScenarioDto>(rows.Select(s => s.ToDto()).ToList(), page, size, await query.CountAsync(ct)), ct);
    }
}

internal sealed class GetScenario(ScenarioDbContext db) : EndpointWithoutRequest<ScenarioDto>
{
    public override void Configure() { Get("/api/v1/scenarios/{id:guid}"); AllowAnonymous(); Tags("Scenarios"); }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var s = await db.Scenarios.AsNoTracking().Include(x => x.Steps).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Scenario", id);
        await Send.OkAsync(s.ToDto(), ct);
    }
}

internal sealed class CreateScenario(ScenarioDbContext db, IDeviceQueries devices, TimeProvider time) : Endpoint<UpsertScenarioRequest, ScenarioDto>
{
    public override void Configure() { Post("/api/v1/scenarios"); AllowAnonymous(); Tags("Scenarios"); }

    public override async Task HandleAsync(UpsertScenarioRequest req, CancellationToken ct)
    {
        await ScenarioMapping.ValidateAsync(req, devices, ct);
        if (await db.Scenarios.AnyAsync(s => s.Name == req.Name, ct)) throw new ConflictException($"劇本名稱 '{req.Name}' 已存在。");
        var now = time.GetUtcNow();
        var entity = new ScenarioEntity
        {
            Id = Guid.NewGuid(), Name = req.Name, Description = req.Description, DurationSeconds = req.DurationSeconds, Seed = req.Seed,
            CreatedAt = now, UpdatedAt = now,
        };
        entity.ReplaceSteps(req.Steps);
        db.Scenarios.Add(entity);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PostgresErrors.IsUniqueViolation(ex)) { throw new ConflictException($"劇本名稱 '{req.Name}' 已存在。"); }
        await Send.CreatedAtAsync<GetScenario>(new { id = entity.Id }, entity.ToDto(), cancellation: ct);
    }
}

internal sealed class UpdateScenario(ScenarioDbContext db, IDeviceQueries devices, TimeProvider time) : Endpoint<UpsertScenarioRequest, ScenarioDto>
{
    public override void Configure() { Put("/api/v1/scenarios/{id:guid}"); AllowAnonymous(); Tags("Scenarios"); }

    public override async Task HandleAsync(UpsertScenarioRequest req, CancellationToken ct)
    {
        var id = Route<Guid>("id");
        await ScenarioMapping.ValidateAsync(req, devices, ct);
        var entity = await db.Scenarios.Include(s => s.Steps).FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Scenario", id);
        if (await db.Scenarios.AnyAsync(s => s.Name == req.Name && s.Id != id, ct)) throw new ConflictException($"劇本名稱 '{req.Name}' 已存在。");
        db.ScenarioSteps.RemoveRange(entity.Steps);
        entity.Name = req.Name;
        entity.Description = req.Description;
        entity.DurationSeconds = req.DurationSeconds;
        entity.Seed = req.Seed;
        entity.UpdatedAt = time.GetUtcNow();
        entity.ReplaceSteps(req.Steps);
        db.ScenarioSteps.AddRange(entity.Steps);
        await db.SaveChangesAsync(ct);
        await Send.OkAsync(entity.ToDto(), ct);
    }
}

internal sealed class DeleteScenario(ScenarioDbContext db) : EndpointWithoutRequest
{
    public override void Configure() { Delete("/api/v1/scenarios/{id:guid}"); AllowAnonymous(); Tags("Scenarios"); }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var entity = await db.Scenarios.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Scenario", id);
        // Historical runs keep an immutable copy of the steps in their config snapshot, so deleting is safe.
        db.Scenarios.Remove(entity);
        await db.SaveChangesAsync(ct);
        await Send.NoContentAsync(ct);
    }
}
