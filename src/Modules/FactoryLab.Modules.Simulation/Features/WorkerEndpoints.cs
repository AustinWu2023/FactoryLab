using FactoryLab.Modules.Simulation.Messaging;
using FastEndpoints;

namespace FactoryLab.Modules.Simulation.Features;

internal sealed class GetWorkers(WorkerStatusTracker tracker) : EndpointWithoutRequest<IReadOnlyList<WorkerStatus>>
{
    public override void Configure() { Get("/api/v1/simulation/workers"); AllowAnonymous(); Tags("Simulation Runs"); }

    public override Task HandleAsync(CancellationToken ct) => Send.OkAsync(tracker.Snapshot(), ct);
}
