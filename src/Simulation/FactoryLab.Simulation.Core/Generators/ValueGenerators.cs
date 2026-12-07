using FactoryLab.Contracts.Simulation;

namespace FactoryLab.Simulation.Core.Generators;

/// <summary>Inputs available to a generator for one sample. Values must depend only on these (never wall clock).</summary>
public readonly record struct GeneratorContext(long Tick, TimeSpan VirtualElapsed, MachineState State, long PartCount, Random Random);

public interface IValueGenerator
{
    /// <summary>Returns a double, bool or string sample.</summary>
    object Next(in GeneratorContext context);
}

public static class ValueGeneratorFactory
{
    public static IValueGenerator Create(GeneratorSpec spec) => spec.Kind switch
    {
        GeneratorKind.Constant => new ConstantGenerator(spec),
        GeneratorKind.Random => new RandomGenerator(spec),
        GeneratorKind.Increment => new IncrementGenerator(spec),
        GeneratorKind.Linear => new LinearGenerator(spec),
        GeneratorKind.Sine => new SineGenerator(spec),
        GeneratorKind.Enum => new EnumGenerator(spec),
        GeneratorKind.StateDriven => new StateDrivenGenerator(spec),
        GeneratorKind.ProductionCount => new ProductionCountGenerator(),
        _ => throw new ArgumentOutOfRangeException(nameof(spec), spec.Kind, "Unknown generator kind."),
    };
}

internal sealed class ConstantGenerator(GeneratorSpec spec) : IValueGenerator
{
    private readonly object _value = spec.Text is not null ? spec.Text : spec.Value ?? 0d;
    public object Next(in GeneratorContext context) => _value;
}

internal sealed class RandomGenerator(GeneratorSpec spec) : IValueGenerator
{
    private readonly double _min = spec.Min ?? 0;
    private readonly double _max = spec.Max ?? 1;
    public object Next(in GeneratorContext context) => _min + context.Random.NextDouble() * (_max - _min);
}

internal sealed class IncrementGenerator(GeneratorSpec spec) : IValueGenerator
{
    private readonly double _step = spec.Step ?? 1;
    private readonly double _wrapTo = spec.Min ?? spec.Value ?? 0;
    private double _current = spec.Value ?? 0;
    private bool _first = true;

    public object Next(in GeneratorContext context)
    {
        if (_first) { _first = false; return _current; }
        if (spec.OnlyWhenRunning && context.State != MachineState.Running) return _current;
        _current += _step;
        if (spec.Max is { } max && _current > max) _current = _wrapTo;
        return _current;
    }
}

internal sealed class LinearGenerator(GeneratorSpec spec) : IValueGenerator
{
    public object Next(in GeneratorContext context) =>
        (spec.Value ?? 0) + (spec.Slope ?? 0) * context.VirtualElapsed.TotalSeconds;
}

internal sealed class SineGenerator(GeneratorSpec spec) : IValueGenerator
{
    public object Next(in GeneratorContext context)
    {
        var period = spec.PeriodSeconds is > 0 ? spec.PeriodSeconds.Value : 60;
        var noise = spec.Noise is > 0 ? (context.Random.NextDouble() * 2 - 1) * spec.Noise.Value : 0;
        return (spec.Offset ?? 0) + (spec.Amplitude ?? 1) * Math.Sin(2 * Math.PI * context.VirtualElapsed.TotalSeconds / period) + noise;
    }
}

internal sealed class EnumGenerator(GeneratorSpec spec) : IValueGenerator
{
    private readonly IReadOnlyList<string> _values = spec.Values is { Count: > 0 } v ? v : [""];
    public object Next(in GeneratorContext context) => _values[context.Random.Next(_values.Count)];
}

internal sealed class StateDrivenGenerator(GeneratorSpec spec) : IValueGenerator
{
    public object Next(in GeneratorContext context)
    {
        var map = spec.StateValues;
        double baseValue = 0;
        if (map is not null && (map.TryGetValue(context.State.ToString(), out var v) || map.TryGetValue("default", out v)))
            baseValue = v;
        // Always draw from the RNG so the random sequence does not depend on the current state.
        var jitter = (context.Random.NextDouble() * 2 - 1) * (spec.Noise ?? 0);
        return baseValue == 0 ? 0d : baseValue + jitter;
    }
}

internal sealed class ProductionCountGenerator : IValueGenerator
{
    public object Next(in GeneratorContext context) => (double)context.PartCount;
}
