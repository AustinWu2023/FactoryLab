using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Modules;
using FactoryLab.Modules.Template.Domain;
using FactoryLab.Modules.Template.Infrastructure;
using FactoryLab.SharedKernel;
using FactoryLab.Simulation.Core.Validation;
using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FactoryLab.Modules.Template.Features;

internal static class TemplateMapping
{
    public static TemplateDto ToDto(this TemplateEntity t)
    {
        var latest = t.Versions.OrderByDescending(v => v.Version).First();
        return new(t.Id, t.Code, t.Name, t.DeviceType, t.Description, t.BuiltIn, latest.Version, latest.Id, t.CreatedAt);
    }

    public static TemplateVersionDto ToDto(this TemplateVersion v) => new(v.Id, v.TemplateId, v.Version, v.Fields, v.CreatedAt);

    public static void EnsureValidFields(IReadOnlyList<Contracts.Simulation.FieldDefinition> fields)
    {
        var errors = FieldDefinitionValidator.Validate(fields);
        if (!errors.IsValid) throw new BusinessRuleException("模板欄位定義無效。", errors.ToDictionary());
    }
}

internal sealed class CreateTemplateValidator : Validator<CreateTemplateRequest>
{
    public CreateTemplateValidator()
    {
        RuleFor(x => x.Code).Must(TopicSafeCode.IsValid).WithMessage("code " + TopicSafeCode.Rule);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(2000);
        RuleFor(x => x.DeviceType).IsInEnum();
        RuleFor(x => x.Fields).NotEmpty();
    }
}

internal sealed class ListTemplates(TemplateDbContext db) : Endpoint<PageQuery, PagedResult<TemplateDto>>
{
    public override void Configure() { Get("/api/v1/templates"); AllowAnonymous(); Tags("Templates"); }

    public override async Task HandleAsync(PageQuery req, CancellationToken ct)
    {
        var (page, size) = Paging.Normalize(req.Page, req.PageSize);
        var query = db.Templates.AsNoTracking().OrderBy(t => t.Code);
        var rows = await query.Skip((page - 1) * size).Take(size).Include(t => t.Versions).ToListAsync(ct);
        await Send.OkAsync(new PagedResult<TemplateDto>(rows.Select(t => t.ToDto()).ToList(), page, size, await query.CountAsync(ct)), ct);
    }
}

internal sealed class GetTemplate(TemplateDbContext db) : EndpointWithoutRequest<TemplateDetailDto>
{
    public override void Configure() { Get("/api/v1/templates/{id:guid}"); AllowAnonymous(); Tags("Templates"); }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var t = await db.Templates.AsNoTracking().Include(x => x.Versions).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Template", id);
        await Send.OkAsync(new TemplateDetailDto(t.ToDto(), t.Versions.OrderByDescending(v => v.Version).Select(v => v.ToDto()).ToList()), ct);
    }
}

internal sealed class CreateTemplate(TemplateDbContext db, TimeProvider time) : Endpoint<CreateTemplateRequest, TemplateDetailDto>
{
    public override void Configure() { Post("/api/v1/templates"); AllowAnonymous(); Tags("Templates"); }

    public override async Task HandleAsync(CreateTemplateRequest req, CancellationToken ct)
    {
        TemplateMapping.EnsureValidFields(req.Fields);
        if (await db.Templates.AnyAsync(t => t.Code == req.Code, ct)) throw new ConflictException($"模板代碼 '{req.Code}' 已存在。");
        var now = time.GetUtcNow();
        var entity = new TemplateEntity
        {
            Id = Guid.NewGuid(), Code = req.Code, Name = req.Name, DeviceType = req.DeviceType, Description = req.Description, CreatedAt = now,
            Versions = [new TemplateVersion { Id = Guid.NewGuid(), Version = 1, FieldsJson = TemplateVersion.Serialize(req.Fields), CreatedAt = now }],
        };
        db.Templates.Add(entity);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PostgresErrors.IsUniqueViolation(ex)) { throw new ConflictException($"模板代碼 '{req.Code}' 已存在。"); }
        await Send.CreatedAtAsync<GetTemplate>(new { id = entity.Id },
            new TemplateDetailDto(entity.ToDto(), entity.Versions.Select(v => v.ToDto()).ToList()), cancellation: ct);
    }
}

internal sealed class CreateTemplateVersion(TemplateDbContext db, TimeProvider time) : Endpoint<CreateTemplateVersionRequest, TemplateVersionDto>
{
    public override void Configure() { Post("/api/v1/templates/{id:guid}/versions"); AllowAnonymous(); Tags("Templates"); }

    public override async Task HandleAsync(CreateTemplateVersionRequest req, CancellationToken ct)
    {
        var id = Route<Guid>("id");
        TemplateMapping.EnsureValidFields(req.Fields);
        if (!await db.Templates.AnyAsync(t => t.Id == id, ct)) throw new NotFoundException("Template", id);
        var next = await db.TemplateVersions.Where(v => v.TemplateId == id).MaxAsync(v => v.Version, ct) + 1;
        var version = new TemplateVersion { Id = Guid.NewGuid(), TemplateId = id, Version = next, FieldsJson = TemplateVersion.Serialize(req.Fields), CreatedAt = time.GetUtcNow() };
        db.TemplateVersions.Add(version);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PostgresErrors.IsUniqueViolation(ex)) { throw new ConflictException("模板版本同時被建立，請重試。"); }
        await Send.ResponseAsync(version.ToDto(), 201, ct);
    }
}

internal sealed class DeleteTemplate(TemplateDbContext db, IDeviceQueries devices) : EndpointWithoutRequest
{
    public override void Configure() { Delete("/api/v1/templates/{id:guid}"); AllowAnonymous(); Tags("Templates"); }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var t = await db.Templates.Include(x => x.Versions).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Template", id);
        if (t.BuiltIn) throw new ConflictException("內建模板不可刪除。");
        if (await devices.AnyUsingTemplateVersionsAsync(t.Versions.Select(v => v.Id).ToList(), ct))
            throw new ConflictException("模板仍被設備引用，請先變更設備的模板版本。");
        db.Templates.Remove(t);
        await db.SaveChangesAsync(ct);
        await Send.NoContentAsync(ct);
    }
}
