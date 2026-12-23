using System.Text.Json;
using Erp.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public static class LogEndpoints
{
    private const int Page = 100;

    public static void MapLogs(this IEndpointRouteBuilder app)
    {
        var logs = app.MapGroup("/logs").Requires(Permission.ViewLog);

        // Newest first. Pass the last id as "before" for the next page.
        logs.MapGet("/changes", async (string? entity, string? by, string? text, long? before, ErpDb db) =>
        {
            var q = db.Changes.AsNoTracking();
            if (!string.IsNullOrEmpty(entity)) q = q.Where(c => c.Entity == entity);
            if (!string.IsNullOrEmpty(by)) q = q.Where(c => c.By == by);
            if (!string.IsNullOrWhiteSpace(text)) q = q.Where(c => c.Label.ToLower().Contains(text.Trim().ToLower()));
            if (before is not null) q = q.Where(c => c.Id < before);
            var list = await q.OrderByDescending(c => c.Id).Take(Page).ToListAsync();
            return new
            {
                Entries = list.Select(c => new { c.Id, c.At, c.By, c.Action, c.Entity, c.Label, Fields = JsonSerializer.Deserialize<List<FieldChange>>(c.Fields) }), More = list.Count == Page,
                Entities = await db.Changes.Select(c => c.Entity).Distinct().Order().ToListAsync(), People = await db.Changes.Select(c => c.By).Distinct().Order().ToListAsync(),
            };
        });

        logs.MapGet("/sign-ins", async (long? before, ErpDb db) =>
        {
            var list = await db.SignIns.Where(s => before == null || s.Id < before).OrderByDescending(s => s.Id).Take(Page).ToListAsync();
            return new { Entries = list, More = list.Count == Page };
        });
    }
}
