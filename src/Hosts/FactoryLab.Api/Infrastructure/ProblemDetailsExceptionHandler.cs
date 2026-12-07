using FactoryLab.SharedKernel;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace FactoryLab.Api.Infrastructure;

/// <summary>Maps expected business exceptions to RFC 7807 ProblemDetails (400 / 404 / 409).</summary>
internal sealed class ProblemDetailsExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (exception is not FactoryLabException business) return false;
        context.Response.StatusCode = business.StatusCode;
        ProblemDetails details = business is BusinessRuleException { Errors.Count: > 0 } rule
            ? new ValidationProblemDetails(rule.Errors.ToDictionary(kv => kv.Key, kv => kv.Value)) { Detail = rule.Message }
            : new ProblemDetails { Detail = business.Message };
        details.Status = business.StatusCode;
        details.Title = business.StatusCode switch { 400 => "Bad Request", 404 => "Not Found", 409 => "Conflict", _ => "Error" };
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = details, Exception = exception });
    }
}
