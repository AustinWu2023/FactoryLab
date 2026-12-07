namespace FactoryLab.Simulation.Core.Validation;

/// <summary>Collects validation errors keyed by property path (maps to ProblemDetails "errors").</summary>
public sealed class ValidationErrors
{
    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.Ordinal);

    public bool IsValid => _errors.Count == 0;

    public void Add(string key, string message)
    {
        if (!_errors.TryGetValue(key, out var list)) _errors[key] = list = [];
        list.Add(message);
    }

    public void Merge(ValidationErrors other, string prefix = "")
    {
        foreach (var (k, v) in other._errors)
            foreach (var m in v) Add(prefix + k, m);
    }

    public IReadOnlyDictionary<string, string[]> ToDictionary() => _errors.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());

    public override string ToString() => string.Join("; ", _errors.Select(kv => $"{kv.Key}: {string.Join(", ", kv.Value)}"));
}
