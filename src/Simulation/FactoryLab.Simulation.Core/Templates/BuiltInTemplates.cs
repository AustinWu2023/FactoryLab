using FactoryLab.Contracts.Simulation;

namespace FactoryLab.Simulation.Core.Templates;

/// <summary>Built-in CNC / PLC / Sensor templates. They are ordinary data (seeded as template version 1), not hard-coded behaviour.</summary>
public static class BuiltInTemplates
{
    private static Dictionary<string, double> Running(double value) => new() { [nameof(MachineState.Running)] = value };

    public static IReadOnlyList<FieldDefinition> Cnc { get; } =
    [
        new() { Name = "spindleSpeed", DataType = FieldDataType.Integer, Unit = "rpm", Min = 0, Max = 12000,
            Generator = new() { Kind = GeneratorKind.StateDriven, StateValues = Running(3500), Noise = 50 } },
        new() { Name = "feedRate", DataType = FieldDataType.Number, Unit = "mm/min", Min = 0, Max = 5000, Decimals = 1,
            Generator = new() { Kind = GeneratorKind.StateDriven, StateValues = Running(1200), Noise = 30 } },
        new() { Name = "partCount", DataType = FieldDataType.Integer, Unit = "pcs", Min = 0,
            Generator = new() { Kind = GeneratorKind.ProductionCount } },
        new() { Name = "temperature", DataType = FieldDataType.Number, Unit = "°C", Min = 15, Max = 120, Decimals = 1,
            Generator = new() { Kind = GeneratorKind.Sine, Offset = 42, Amplitude = 3, PeriodSeconds = 120, Noise = 0.2 } },
    ];

    public static IReadOnlyList<FieldDefinition> Plc { get; } =
    [
        new() { Name = "motorRunning", DataType = FieldDataType.Boolean,
            Generator = new() { Kind = GeneratorKind.StateDriven, StateValues = Running(1) } },
        new() { Name = "registerValue", DataType = FieldDataType.Integer, Min = 0, Max = 65535,
            Generator = new() { Kind = GeneratorKind.Increment, Value = 0, Step = 1, Min = 0, Max = 65535, OnlyWhenRunning = true } },
        new() { Name = "input", DataType = FieldDataType.Boolean,
            Generator = new() { Kind = GeneratorKind.Random, Min = 0, Max = 1 } },
        new() { Name = "output", DataType = FieldDataType.Boolean,
            Generator = new() { Kind = GeneratorKind.StateDriven, StateValues = Running(1) } },
    ];

    public static IReadOnlyList<FieldDefinition> Sensor { get; } =
    [
        new() { Name = "temperature", DataType = FieldDataType.Number, Unit = "°C", Min = -40, Max = 125, Decimals = 2,
            Generator = new() { Kind = GeneratorKind.Sine, Offset = 25, Amplitude = 2, PeriodSeconds = 300, Noise = 0.1 } },
        new() { Name = "pressure", DataType = FieldDataType.Number, Unit = "bar", Min = 0, Max = 10, Decimals = 3,
            Generator = new() { Kind = GeneratorKind.Random, Min = 0.98, Max = 1.05 } },
        new() { Name = "vibration", DataType = FieldDataType.Number, Unit = "mm/s", Min = 0, Max = 50, Decimals = 2,
            Generator = new() { Kind = GeneratorKind.Random, Min = 0.1, Max = 0.8 } },
    ];

    public static IReadOnlyList<FieldDefinition> For(DeviceType type) => type switch
    {
        DeviceType.Cnc => Cnc,
        DeviceType.Plc => Plc,
        DeviceType.Sensor => Sensor,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };
}
