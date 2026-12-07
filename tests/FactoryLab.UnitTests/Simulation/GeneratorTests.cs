using FactoryLab.Contracts.Simulation;
using FactoryLab.Simulation.Core.Generators;

namespace FactoryLab.UnitTests.Simulation;

public class GeneratorTests
{
    private static GeneratorContext Ctx(long tick = 0, double seconds = 0, MachineState state = MachineState.Running, long parts = 0, Random? rng = null) =>
        new(tick, TimeSpan.FromSeconds(seconds), state, parts, rng ?? new Random(1));

    [Fact]
    public void Random_stays_within_bounds()
    {
        var g = ValueGeneratorFactory.Create(new GeneratorSpec { Kind = GeneratorKind.Random, Min = 10, Max = 20 });
        var rng = new Random(7);
        for (var i = 0; i < 1000; i++)
        {
            var v = (double)g.Next(Ctx(rng: rng));
            Assert.InRange(v, 10, 20);
        }
    }

    [Fact]
    public void Constant_returns_value_or_text()
    {
        Assert.Equal(5d, ValueGeneratorFactory.Create(new GeneratorSpec { Kind = GeneratorKind.Constant, Value = 5 }).Next(Ctx()));
        Assert.Equal("A", ValueGeneratorFactory.Create(new GeneratorSpec { Kind = GeneratorKind.Constant, Text = "A" }).Next(Ctx()));
    }

    [Fact]
    public void Increment_wraps_at_max_and_can_pause_when_not_running()
    {
        var g = ValueGeneratorFactory.Create(new GeneratorSpec { Kind = GeneratorKind.Increment, Value = 0, Step = 1, Min = 0, Max = 2, OnlyWhenRunning = true });
        var values = Enumerable.Range(0, 5).Select(_ => (double)g.Next(Ctx())).ToList();
        Assert.Equal([0, 1, 2, 0, 1], values);
        Assert.Equal(1d, g.Next(Ctx(state: MachineState.Idle)));
    }

    [Fact]
    public void Linear_depends_on_virtual_time_only()
    {
        var g = ValueGeneratorFactory.Create(new GeneratorSpec { Kind = GeneratorKind.Linear, Value = 10, Slope = 2 });
        Assert.Equal(30d, g.Next(Ctx(seconds: 10)));
    }

    [Fact]
    public void Sine_has_expected_shape()
    {
        var g = ValueGeneratorFactory.Create(new GeneratorSpec { Kind = GeneratorKind.Sine, Offset = 50, Amplitude = 10, PeriodSeconds = 40 });
        Assert.Equal(50, (double)g.Next(Ctx(seconds: 0)), 6);
        Assert.Equal(60, (double)g.Next(Ctx(seconds: 10)), 6);
        Assert.Equal(40, (double)g.Next(Ctx(seconds: 30)), 6);
    }

    [Fact]
    public void Enum_returns_one_of_values()
    {
        var g = ValueGeneratorFactory.Create(new GeneratorSpec { Kind = GeneratorKind.Enum, Values = ["A", "B"] });
        var rng = new Random(3);
        for (var i = 0; i < 50; i++) Assert.Contains((string)g.Next(Ctx(rng: rng)), new[] { "A", "B" });
    }

    [Fact]
    public void StateDriven_uses_state_value_with_noise_and_zero_when_not_listed()
    {
        var g = ValueGeneratorFactory.Create(new GeneratorSpec
        {
            Kind = GeneratorKind.StateDriven, StateValues = new Dictionary<string, double> { ["Running"] = 1000 }, Noise = 5,
        });
        Assert.InRange((double)g.Next(Ctx(state: MachineState.Running)), 995, 1005);
        Assert.Equal(0d, g.Next(Ctx(state: MachineState.Alarm)));
    }

    [Fact]
    public void ProductionCount_reads_part_counter()
    {
        var g = ValueGeneratorFactory.Create(new GeneratorSpec { Kind = GeneratorKind.ProductionCount });
        Assert.Equal(17d, g.Next(Ctx(parts: 17)));
    }

    [Fact]
    public void FieldSampler_clamps_rounds_and_types_values()
    {
        var number = new FieldDefinition { Name = "t", DataType = FieldDataType.Number, Min = 0, Max = 100, Decimals = 1, Generator = new() { Kind = GeneratorKind.Constant, Value = 123.456 } };
        Assert.Equal(100d, FieldSampler.Format(number, 123.456));
        Assert.Equal(12.3d, FieldSampler.Format(number, 12.34));
        var integer = number with { DataType = FieldDataType.Integer };
        Assert.Equal(13L, FieldSampler.Format(integer, 12.5));
        var boolean = number with { DataType = FieldDataType.Boolean };
        Assert.Equal(true, FieldSampler.Format(boolean, 0.9));
        Assert.Equal(false, FieldSampler.Format(boolean, 0.1));
    }

    [Fact]
    public void Spike_is_applied_after_clamping()
    {
        var f = new FieldDefinition { Name = "t", Min = 0, Max = 100, Decimals = 0, Generator = new() { Kind = GeneratorKind.Constant, Value = 90 } };
        Assert.Equal(130d, FieldSampler.Format(f, 90d, spike: 40));
    }
}
