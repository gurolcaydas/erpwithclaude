using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

/// <summary>A request that breaks a business rule. The code is translated by the web app; the detail is a name or number to show with it.</summary>
public sealed class RuleException(string code, string? about = null) : Exception(code)
{
    public string? About => about;
}

public sealed class NotFoundException : Exception;

public sealed class RuleExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception e, CancellationToken cancel)
    {
        var result = e switch
        {
            RuleException r => Results.Problem(r.Message, statusCode: 422, extensions: new Dictionary<string, object?> { ["about"] = r.About }),
            NotFoundException => Results.Problem("not_found", statusCode: 404),
            DbUpdateConcurrencyException => Results.Problem("changed_by_other", statusCode: 409),
            _ => null,
        };
        if (result is null) return false;
        await result.ExecuteAsync(http);
        return true;
    }
}
