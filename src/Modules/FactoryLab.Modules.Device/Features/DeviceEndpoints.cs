using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Modules;
using FactoryLab.Contracts.Simulation;
using FactoryLab.Modules.Device.Domain;
using FactoryLab.Modules.Device.Infrastructure;
using FactoryLab.SharedKernel;
using FactoryLab.Simulation.Core.Validation;
using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FactoryLab.Modules.Device.Features;

public sealed record ListDevicesQuery
{
    public int? Page { get; init; }
    public int? PageSize { get; init; }
    public Guid? StationId { get; init; }
    public Guid? FactoryId { get; init; }
}

internal static class DeviceMapping
{
    public static DeviceDto ToDto(this DeviceEntity d) => new(d.Id, d.StationId, d.FactoryId, d.TemplateVersionId, d.Code, d.Name, d.Type, d.Enabled,
        d.Config.PublishIntervalMs, d.Config.TopicTemplate, d.Config.Qos, d.Config.CycleTimeMs, d.Config.PartsPerCycle, d.Config.TargetPartCount,
        d.CreatedAt, d.UpdatedAt);
}

internal sealed class UpsertDeviceValidator : Validator<UpsertDeviceRequest>
{
    public UpsertDeviceValidator()
    {
        RuleFor(x => x.StationId).NotEmpty();
        RuleFor(x => x.TemplateVersionId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Type).IsInEnum();
        // QoS 2 is rejected explicitly: RabbitMQ MQTT does not support it.
        RuleFor(x => x.Qos).Must(q => q != 2).WithMessage("RabbitMQ MQTT 不支援 QoS 2，請使用 0 或 1。")
            .Must(q => SimulationLimits.SupportedQos.Contains(q)).WithMessage("qos 只允許 0 或 1。");
    }
}

/// <summary>Validation and cross-module reference checks shared by create and update.</summary>
internal sealed class DeviceWriter(DeviceDbContext db, IFactoryHierarchyQueries factories, ITemplateQueries templates, TimeProvider time)
{
    public async Task ApplyAsync(DeviceEntity device, UpsertDeviceRequest req, CancellationToken ct)
    {
        var topic = string.IsNullOrWhiteSpace(req.TopicTemplate) ? DeviceSimulationConfig.DefaultTopicTemplate : req.TopicTemplate.Trim();
        var errors = DeviceSettingsValidator.Validate(req.Code, req.PublishIntervalMs, topic, req.Qos, req.CycleTimeMs, req.PartsPerCycle, req.TargetPartCount);
        if (!errors.IsValid) throw new BusinessRuleException("設備設定無效。", errors.ToDictionary());

        var station = await factories.GetStationPathAsync(req.StationId, ct)
            ?? throw new BusinessRuleException("工作站不存在。", new Dictionary<string, string[]> { ["stationId"] = [$"找不到工作站 '{req.StationId}'。"] });
        var versions = await templates.GetVersionsAsync([req.TemplateVersionId], ct);
        if (!versions.TryGetValue(req.TemplateVersionId, out var version))
            throw new BusinessRuleException("模板版本不存在。", new Dictionary<string, string[]> { ["templateVersionId"] = [$"找不到模板版本 '{req.TemplateVersionId}'。"] });
        if (version.DeviceType != req.Type)
            throw new BusinessRuleException("設備類型與模板不符。", new Dictionary<string, string[]> { ["type"] = [$"模板 '{version.TemplateCode}' 適用 {version.DeviceType}。"] });

        if (await db.Devices.AnyAsync(d => d.FactoryId == station.FactoryId && d.Code == req.Code && d.Id != device.Id, ct))
            throw new ConflictException($"設備代碼 '{req.Code}' 已存在於此工廠。");

        var now = time.GetUtcNow();
        device.StationId = station.StationId;
        device.LineId = station.LineId;
        device.FactoryId = station.FactoryId;
        device.TemplateVersionId = version.Id;
        device.Code = req.Code;
        device.Name = req.Name;
        device.Type = req.Type;
        device.Enabled = req.Enabled;
        device.UpdatedAt = now;
        if (device.CreatedAt == default) device.CreatedAt = now;
        device.Config.PublishIntervalMs = req.PublishIntervalMs;
        device.Config.TopicTemplate = topic;
        device.Config.Qos = req.Qos;
        device.Config.CycleTimeMs = req.CycleTimeMs;
        device.Config.PartsPerCycle = req.PartsPerCycle;
        device.Config.TargetPartCount = req.TargetPartCount;
    }

    public async Task SaveAsync(string code, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PostgresErrors.IsUniqueViolation(ex)) { throw new ConflictException($"設備代碼 '{code}' 已存在於此工廠。"); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("設備已被其他人修改，請重新載入。"); }
    }
}

internal sealed class ListDevices(DeviceDbContext db) : Endpoint<ListDevicesQuery, PagedResult<DeviceDto>>
{
    public override void Configure() { Get("/api/v1/devices"); AllowAnonymous(); Tags("Devices"); }

    public override async Task HandleAsync(ListDevicesQuery req, CancellationToken ct)
    {
        var (page, size) = Paging.Normalize(req.Page, req.PageSize);
        var q = db.Devices.AsNoTracking().Include(d => d.Config).AsQueryable();
        if (req.StationId is { } s) q = q.Where(d => d.StationId == s);
        if (req.FactoryId is { } f) q = q.Where(d => d.FactoryId == f);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderBy(d => d.Code).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        await Send.OkAsync(new PagedResult<DeviceDto>(rows.Select(d => d.ToDto()).ToList(), page, size, total), ct);
    }
}

internal sealed class GetDevice(DeviceDbContext db) : EndpointWithoutRequest<DeviceDto>
{
    public override void Configure() { Get("/api/v1/devices/{id:guid}"); AllowAnonymous(); Tags("Devices"); }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var d = await db.Devices.AsNoTracking().Include(x => x.Config).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Device", id);
        await Send.OkAsync(d.ToDto(), ct);
    }
}

internal sealed class CreateDevice(DeviceDbContext db, IFactoryHierarchyQueries factories, ITemplateQueries templates, TimeProvider time)
    : Endpoint<UpsertDeviceRequest, DeviceDto>
{
    public override void Configure() { Post("/api/v1/devices"); AllowAnonymous(); Tags("Devices"); }

    public override async Task HandleAsync(UpsertDeviceRequest req, CancellationToken ct)
    {
        if (await db.Devices.CountAsync(ct) >= SimulationLimits.MaxDevices)
            throw new ConflictException($"已達設備上限 {SimulationLimits.MaxDevices} 台（MVP 預設限制）。");
        var device = new DeviceEntity { Id = Guid.NewGuid() };
        var writer = new DeviceWriter(db, factories, templates, time);
        await writer.ApplyAsync(device, req, ct);
        device.Config.DeviceId = device.Id;
        db.Devices.Add(device);
        await writer.SaveAsync(req.Code, ct);
        await Send.CreatedAtAsync<GetDevice>(new { id = device.Id }, device.ToDto(), cancellation: ct);
    }
}

internal sealed class UpdateDevice(DeviceDbContext db, IFactoryHierarchyQueries factories, ITemplateQueries templates, IScenarioQueries scenarios, TimeProvider time)
    : Endpoint<UpsertDeviceRequest, DeviceDto>
{
    public override void Configure() { Put("/api/v1/devices/{id:guid}"); AllowAnonymous(); Tags("Devices"); }

    public override async Task HandleAsync(UpsertDeviceRequest req, CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var device = await db.Devices.Include(d => d.Config).FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw new NotFoundException("Device", id);
        if (device.Code != req.Code && await scenarios.ReferencesDeviceCodeAsync(device.Code, ct))
            throw new ConflictException($"設備代碼 '{device.Code}' 被劇本引用，不可變更代碼。");
        var writer = new DeviceWriter(db, factories, templates, time);
        await writer.ApplyAsync(device, req, ct);
        await writer.SaveAsync(req.Code, ct);
        await Send.OkAsync(device.ToDto(), ct);
    }
}

internal sealed class DeleteDevice(DeviceDbContext db, ISimulationRunQueries runs, IScenarioQueries scenarios) : EndpointWithoutRequest
{
    public override void Configure() { Delete("/api/v1/devices/{id:guid}"); AllowAnonymous(); Tags("Devices"); }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var device = await db.Devices.FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw new NotFoundException("Device", id);
        if (await runs.IsDeviceInActiveRunAsync(id, ct)) throw new ConflictException("設備正在執行中的模擬裡，請先停止模擬。");
        if (await scenarios.ReferencesDeviceCodeAsync(device.Code, ct))
            throw new ConflictException($"設備 '{device.Code}' 被劇本引用；請先修改劇本，或改為停用（enabled=false）。");
        db.Devices.Remove(device);
        await db.SaveChangesAsync(ct);
        await Send.NoContentAsync(ct);
    }
}
