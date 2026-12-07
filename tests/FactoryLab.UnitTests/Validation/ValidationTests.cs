using FactoryLab.Contracts.Simulation;
using FactoryLab.Simulation.Core.Templates;
using FactoryLab.Simulation.Core.Validation;

namespace FactoryLab.UnitTests.Validation;

public class ValidationTests
{
    [Fact]
    public void Qos2_is_rejected_with_explicit_message()
    {
        var e = DeviceSettingsValidator.Validate("CNC-001", 1000, null, 2, 1000, 1, null);
        Assert.False(e.IsValid);
        Assert.Contains("QoS 2", e.ToDictionary()["qos"][0]);
        Assert.True(DeviceSettingsValidator.Validate("CNC-001", 1000, null, 1, 1000, 1, null).IsValid);
        Assert.True(DeviceSettingsValidator.Validate("CNC-001", 1000, null, 0, 1000, 1, null).IsValid);
    }

    [Theory]
    [InlineData("CNC/001")]
    [InlineData("CNC.001")]
    [InlineData("CNC+")]
    [InlineData("CNC#")]
    [InlineData("")]
    public void Device_codes_with_topic_ambiguous_characters_are_rejected(string code) =>
        Assert.False(DeviceSettingsValidator.Validate(code, 1000, null, 1, 1000, 1, null).IsValid);

    [Theory]
    [InlineData(50)]
    [InlineData(150)]
    public void Publish_interval_must_respect_minimum_and_tick(int interval) =>
        Assert.False(DeviceSettingsValidator.Validate("D1", interval, null, 1, 1000, 1, null).IsValid);

    [Theory]
    [InlineData("factory/{factoryId}/{lineId}/{deviceId}", true)]
    [InlineData("plant-a/{deviceId}", true)]
    [InlineData("factory/{factoryId}/{lineId}", false)]
    [InlineData("factory/+/{deviceId}", false)]
    [InlineData("factory/#/{deviceId}", false)]
    [InlineData("factory/a.b/{deviceId}", false)]
    [InlineData("factory//{deviceId}", false)]
    [InlineData("factory/x{deviceId}", false)]
    public void Topic_template_validation(string template, bool valid) =>
        Assert.Equal(valid, TopicTemplate.Validate(template) is null);

    [Fact]
    public void Built_in_templates_are_valid()
    {
        Assert.True(FieldDefinitionValidator.Validate(BuiltInTemplates.Cnc).IsValid);
        Assert.True(FieldDefinitionValidator.Validate(BuiltInTemplates.Plc).IsValid);
        Assert.True(FieldDefinitionValidator.Validate(BuiltInTemplates.Sensor).IsValid);
    }

    [Fact]
    public void Field_definitions_reject_duplicates_and_bad_generator_parameters()
    {
        var fields = new List<FieldDefinition>
        {
            new() { Name = "a", Generator = new() { Kind = GeneratorKind.Random, Min = 5, Max = 1 } },
            new() { Name = "a", Generator = new() { Kind = GeneratorKind.Constant, Value = 1 } },
            new() { Name = "1bad", Generator = new() { Kind = GeneratorKind.Sine, PeriodSeconds = 0 } },
            new() { Name = "e", DataType = FieldDataType.Number, Generator = new() { Kind = GeneratorKind.Enum, Values = ["x"] } },
            new() { Name = "s", Generator = new() { Kind = GeneratorKind.StateDriven, StateValues = new Dictionary<string, double> { ["Flying"] = 1 } } },
        };
        var errors = FieldDefinitionValidator.Validate(fields).ToDictionary();
        Assert.Contains("fields[1].name", errors.Keys);
        Assert.Contains("fields[0].generator", errors.Keys);
        Assert.Contains("fields[2].name", errors.Keys);
        Assert.Contains("fields[2].generator", errors.Keys);
        Assert.Contains("fields[3].generator", errors.Keys);
        Assert.Contains("fields[4].generator", errors.Keys);
    }

    private static ScenarioStepConfig S(int at, ScenarioAction a, string device = "CNC-001", int? duration = null, int? count = null) =>
        new() { AtSeconds = at, DeviceCode = device, Action = a, DurationSeconds = duration, Count = count };

    [Fact]
    public void Scenario_validation_checks_time_range_device_and_parameters()
    {
        var known = new HashSet<string> { "CNC-001" };
        Assert.True(ScenarioValidator.Validate(60, [S(10, ScenarioAction.CounterReset), S(20, ScenarioAction.Disconnect, duration: 5)], known).IsValid);
        Assert.False(ScenarioValidator.Validate(60, [S(60, ScenarioAction.CounterReset)], known).IsValid);
        Assert.False(ScenarioValidator.Validate(60, [S(58, ScenarioAction.Disconnect, duration: 5)], known).IsValid);
        Assert.False(ScenarioValidator.Validate(60, [S(1, ScenarioAction.Disconnect)], known).IsValid);
        Assert.False(ScenarioValidator.Validate(60, [S(1, ScenarioAction.CounterReset, device: "NOPE")], known).IsValid);
        Assert.False(ScenarioValidator.Validate(60, [S(1, ScenarioAction.OutOfOrder, count: 50)], known).IsValid);
        Assert.False(ScenarioValidator.Validate(0, [], known).IsValid);
        Assert.False(ScenarioValidator.Validate(SimulationLimits.MaxDurationSeconds + 1, [], known).IsValid);
    }

    [Fact]
    public void Scenario_mutual_exclusion_rules()
    {
        Assert.False(ScenarioValidator.Validate(60, [S(10, ScenarioAction.Disconnect, duration: 10), S(15, ScenarioAction.Disconnect, duration: 2)]).IsValid);
        Assert.False(ScenarioValidator.Validate(60, [S(10, ScenarioAction.DropMessages), S(10, ScenarioAction.DuplicateMessage)]).IsValid);
        Assert.False(ScenarioValidator.Validate(60, [S(10, ScenarioAction.Disconnect, duration: 10), S(12, ScenarioAction.OutOfOrder)]).IsValid);
        Assert.True(ScenarioValidator.Validate(60, [S(10, ScenarioAction.DropMessages), S(10, ScenarioAction.DuplicateMessage, device: "OTHER")]).IsValid);
    }

    [Fact]
    public void Snapshot_validation_rejects_duplicate_device_codes_and_too_many_devices()
    {
        var dup = TestData.Snapshot(devices: [TestData.Device("A"), TestData.Device("A")]);
        Assert.False(SnapshotValidator.Validate(dup).IsValid);
        var many = TestData.Snapshot(devices: Enumerable.Range(0, 3).Select(i => TestData.Device($"D{i}")).ToArray());
        Assert.False(SnapshotValidator.Validate(many, maxDevices: 2).IsValid);
        Assert.True(SnapshotValidator.Validate(many).IsValid);
    }
}
