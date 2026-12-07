using FactoryLab.Contracts.Simulation;

namespace FactoryLab.Simulation.Core.Generators;

/// <summary>Generates a typed, clamped and rounded value for one template field.</summary>
public sealed class FieldSampler
{
    private readonly IValueGenerator _generator;

    public FieldSampler(FieldDefinition field)
    {
        Field = field;
        _generator = ValueGeneratorFactory.Create(field.Generator);
    }

    public FieldDefinition Field { get; }

    public object? Sample(in GeneratorContext context, double spike = 0)
    {
        var raw = _generator.Next(context);
        return Format(Field, raw, spike);
    }

    public static object? Format(FieldDefinition field, object raw, double spike = 0)
    {
        switch (field.DataType)
        {
            case FieldDataType.String:
                return raw is string s ? s : Convert.ToString(raw, System.Globalization.CultureInfo.InvariantCulture);
            case FieldDataType.Boolean:
                return raw switch { bool b => b, double d => d > 0.5, string str => bool.TryParse(str, out var p) && p, _ => false };
        }

        var number = raw switch { double d => d, bool b => b ? 1 : 0, string str => double.TryParse(str, System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : 0, _ => 0 };
        if (field.Min is { } min && number < min) number = min;
        if (field.Max is { } max && number > max) number = max;
        // A sensor spike is an anomaly: it is intentionally applied after clamping.
        number += spike;

        return field.DataType == FieldDataType.Integer
            ? (object)(long)Math.Round(number, MidpointRounding.AwayFromZero)
            : Math.Round(number, Math.Clamp(field.Decimals ?? 3, 0, 10), MidpointRounding.AwayFromZero);
    }
}
