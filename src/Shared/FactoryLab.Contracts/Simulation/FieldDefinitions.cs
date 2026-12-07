namespace FactoryLab.Contracts.Simulation;

public enum DeviceType { Cnc, Plc, Sensor }

public enum FieldDataType { Number, Integer, Boolean, String }

public enum GeneratorKind
{
    Constant,
    Random,
    Increment,
    Linear,
    Sine,
    Enum,
    StateDriven,
    /// <summary>Reads the production counter maintained by the machine state (partCount).</summary>
    ProductionCount,
}

/// <summary>
/// Declarative generator spec. Only the properties relevant to <see cref="Kind"/> are used:
/// Constant: Value / Text · Random: Min, Max · Increment: Value(start), Step, Min/Max(wrap) ·
/// Linear: Value(start), Slope(per second), Min/Max(clamp) · Sine: Offset, Amplitude, PeriodSeconds ·
/// Enum: Values · StateDriven: StateValues, Noise · ProductionCount: none.
/// </summary>
public sealed record GeneratorSpec
{
    public GeneratorKind Kind { get; init; }
    public double? Value { get; init; }
    public string? Text { get; init; }
    public double? Min { get; init; }
    public double? Max { get; init; }
    public double? Step { get; init; }
    public double? Slope { get; init; }
    public double? Offset { get; init; }
    public double? Amplitude { get; init; }
    public double? PeriodSeconds { get; init; }
    public double? Noise { get; init; }
    public IReadOnlyList<string>? Values { get; init; }
    public IReadOnlyDictionary<string, double>? StateValues { get; init; }
    public bool OnlyWhenRunning { get; init; }
}

public sealed record FieldDefinition
{
    public required string Name { get; init; }
    public FieldDataType DataType { get; init; } = FieldDataType.Number;
    public string? Unit { get; init; }
    /// <summary>Validation bounds; generated numbers are clamped into [Min, Max].</summary>
    public double? Min { get; init; }
    public double? Max { get; init; }
    public int? Decimals { get; init; }
    public required GeneratorSpec Generator { get; init; }
}
