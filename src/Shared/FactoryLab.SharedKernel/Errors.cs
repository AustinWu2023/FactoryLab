namespace FactoryLab.SharedKernel;

/// <summary>Base type for expected business failures that map to HTTP ProblemDetails.</summary>
public abstract class FactoryLabException(string message) : Exception(message)
{
    public abstract int StatusCode { get; }
}

public sealed class NotFoundException(string resource, object id)
    : FactoryLabException($"{resource} '{id}' was not found.")
{
    public override int StatusCode => 404;
}

public sealed class ConflictException(string message) : FactoryLabException(message)
{
    public override int StatusCode => 409;
}

public sealed class BusinessRuleException(string message, IReadOnlyDictionary<string, string[]>? errors = null)
    : FactoryLabException(message)
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors ?? new Dictionary<string, string[]>();
    public override int StatusCode => 400;
}
