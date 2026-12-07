using FactoryLab.Contracts.Simulation;

namespace FactoryLab.Modules.Scenario.Domain;

internal sealed class ScenarioEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public int DurationSeconds { get; set; }
    public int Seed { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public List<ScenarioStep> Steps { get; set; } = [];

    public IReadOnlyList<ScenarioStepConfig> ToStepConfigs() => Steps.OrderBy(s => s.Order).Select(s => new ScenarioStepConfig
    {
        AtSeconds = s.AtSeconds, DeviceCode = s.DeviceCode, Action = s.Action, DurationSeconds = s.DurationSeconds,
        Count = s.Count, Field = s.Field, Magnitude = s.Magnitude,
    }).ToList();

    public void ReplaceSteps(IEnumerable<ScenarioStepConfig> steps) =>
        Steps = steps.Select((s, i) => new ScenarioStep
        {
            Id = Guid.NewGuid(), ScenarioId = Id, Order = i, AtSeconds = s.AtSeconds, DeviceCode = s.DeviceCode, Action = s.Action,
            DurationSeconds = s.DurationSeconds, Count = s.Count, Field = s.Field, Magnitude = s.Magnitude,
        }).ToList();
}

internal sealed class ScenarioStep
{
    public Guid Id { get; set; }
    public Guid ScenarioId { get; set; }
    /// <summary>Declaration order; ties at the same second execute in this order.</summary>
    public int Order { get; set; }
    public int AtSeconds { get; set; }
    public string DeviceCode { get; set; } = "";
    public ScenarioAction Action { get; set; }
    public int? DurationSeconds { get; set; }
    public int? Count { get; set; }
    public string? Field { get; set; }
    public double? Magnitude { get; set; }
}
