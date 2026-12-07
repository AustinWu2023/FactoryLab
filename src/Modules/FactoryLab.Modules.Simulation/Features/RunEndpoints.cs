using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FactoryLab.Contracts;
using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Messaging;
using FactoryLab.Contracts.Simulation;
using FactoryLab.Modules.Simulation.Domain;
using FactoryLab.Modules.Simulation.Infrastructure;
using FactoryLab.Modules.Simulation.Messaging;
using FactoryLab.SharedKernel;
using FastEndpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FactoryLab.Modules.Simulation.Features;

internal sealed class StartSimulationRun(
    SimulationDbContext db, SnapshotBuilder snapshots, OutboxSignal signal, TimeProvider time, IOptions<SimulationOptions> options)
    : Endpoint<StartSimulationRunRequest, StartSimulationRunResponse>
{
    public const string IdempotencyHeader = "Idempotency-Key";

    public override void Configure()
    {
        Post("/api/v1/simulation-runs");
        AllowAnonymous();
        Tags("Simulation Runs");
        Description(d => d.Produces<StartSimulationRunResponse>(202).ProducesProblemDetails(400).ProducesProblemDetails(409));
        Summary(s => s.Summary = "啟動模擬（非同步，回傳 202）。可帶 Idempotency-Key header：相同 key + 相同內容回傳原 runId，內容不同回 409。");
    }

    public override async Task HandleAsync(StartSimulationRunRequest req, CancellationToken ct)
    {
        var key = HttpContext.Request.Headers[IdempotencyHeader].FirstOrDefault()?.Trim();
        if (key is { Length: > 100 }) throw new BusinessRuleException("Idempotency-Key 最長 100 字元。");
        if (string.IsNullOrEmpty(key)) key = null;
        var hash = Hash(req);

        if (key is not null && await FindByKeyAsync(key, hash, ct) is { } existing)
        {
            await Send.AcceptedAtAsync<GetSimulationRun>(new { id = existing.Id }, new StartSimulationRunResponse(existing.Id, existing.Status), cancellation: ct);
            return;
        }

        if (await db.Runs.AnyAsync(r => r.ActiveSlot != null, ct))
            throw new ConflictException($"已有執行中的模擬（MVP 最多 {SimulationLimits.MaxActiveRuns} 個 active run），請先停止。");

        var runId = Guid.NewGuid();
        var snapshot = await snapshots.BuildAsync(runId, req, ct);
        var now = time.GetUtcNow();
        var run = new SimulationRun
        {
            Id = runId,
            ScenarioId = snapshot.ScenarioId,
            Seed = snapshot.Seed,
            DurationSeconds = snapshot.DurationSeconds,
            DeviceCount = snapshot.Devices.Count,
            DeviceIds = snapshot.Devices.Select(d => d.DeviceId).ToList(),
            ConfigSnapshot = JsonSerializer.Serialize(snapshot, FactoryLabJson.Options),
            IdempotencyKey = key,
            RequestHash = hash,
            CreatedAt = now,
        };
        db.Runs.Add(run);
        var command = new StartSimulationCommand(runId, snapshot, now.AddSeconds(options.Value.PendingTimeoutSeconds));
        OutboxWriter.Add(db, AmqpTopology.CommandsExchange, AmqpTopology.StartRoutingKey,
            MessageEnvelope.Create(MessageTypes.StartSimulation, runId, command, now), now);

        try
        {
            await db.SaveChangesAsync(ct); // run + outbox in one transaction
        }
        catch (DbUpdateException ex) when (PostgresErrors.IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            if (key is not null && await FindByKeyAsync(key, hash, ct) is { } raced)
            {
                await Send.AcceptedAtAsync<GetSimulationRun>(new { id = raced.Id }, new StartSimulationRunResponse(raced.Id, raced.Status), cancellation: ct);
                return;
            }
            throw new ConflictException("已有執行中的模擬，請先停止。");
        }

        signal.Notify();
        await Send.AcceptedAtAsync<GetSimulationRun>(new { id = runId }, new StartSimulationRunResponse(runId, run.Status), cancellation: ct);
    }

    private async Task<SimulationRun?> FindByKeyAsync(string key, string hash, CancellationToken ct)
    {
        var existing = await db.Runs.AsNoTracking().FirstOrDefaultAsync(r => r.IdempotencyKey == key, ct);
        if (existing is null) return null;
        if (existing.RequestHash != hash) throw new ConflictException("相同的 Idempotency-Key 已用於內容不同的請求。");
        return existing;
    }

    internal static string Hash(StartSimulationRunRequest req)
    {
        var canonical = JsonSerializer.Serialize(new
        {
            req.ScenarioId,
            DeviceIds = (req.DeviceIds ?? []).Distinct().OrderBy(x => x).ToList(),
            req.DurationSeconds,
            req.Seed,
        }, FactoryLabJson.Options);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}

internal sealed class ListSimulationRuns(SimulationDbContext db) : Endpoint<PageQuery, PagedResult<SimulationRunDto>>
{
    public override void Configure() { Get("/api/v1/simulation-runs"); AllowAnonymous(); Tags("Simulation Runs"); }

    public override async Task HandleAsync(PageQuery req, CancellationToken ct)
    {
        var (page, size) = Paging.Normalize(req.Page, req.PageSize);
        var query = db.Runs.AsNoTracking().OrderByDescending(r => r.CreatedAt);
        var rows = await query.Skip((page - 1) * size).Take(size).ToListAsync(ct);
        await Send.OkAsync(new PagedResult<SimulationRunDto>(rows.Select(r => r.ToDto()).ToList(), page, size, await query.CountAsync(ct)), ct);
    }
}

internal sealed class GetSimulationRun(SimulationDbContext db) : EndpointWithoutRequest<SimulationRunDetailDto>
{
    public override void Configure() { Get("/api/v1/simulation-runs/{id:guid}"); AllowAnonymous(); Tags("Simulation Runs"); }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var run = await db.Runs.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("SimulationRun", id);
        var config = JsonSerializer.Deserialize<SimulationConfigSnapshot>(run.ConfigSnapshot, FactoryLabJson.Options)!;
        await Send.OkAsync(new SimulationRunDetailDto(run.ToDto(), config), ct);
    }
}

internal sealed class StopSimulationRun(SimulationDbContext db, OutboxSignal signal, TimeProvider time) : EndpointWithoutRequest<SimulationRunDto>
{
    public override void Configure()
    {
        Post("/api/v1/simulation-runs/{id:guid}/stop");
        AllowAnonymous();
        Tags("Simulation Runs");
        Summary(s => s.Summary = "非同步停止（202）。重複呼叫是冪等的；已結束的 run 回 409。");
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var run = await db.Runs.FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("SimulationRun", id);
        if (RunStateMachine.IsTerminal(run.Status)) throw new ConflictException($"模擬已結束（{run.Status}）。");

        var now = time.GetUtcNow();
        if (run.RequestStop(now))
        {
            OutboxWriter.Add(db, AmqpTopology.CommandsExchange, AmqpTopology.StopRoutingKey,
                MessageEnvelope.Create(MessageTypes.StopSimulation, id, new StopSimulationCommand(id, "User requested stop"), now), now);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { throw new ConflictException("模擬狀態剛被更新，請重試。"); }
            signal.Notify();
        }
        await Send.ResponseAsync(run.ToDto(), 202, ct);
    }
}
