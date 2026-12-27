using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

/// <summary>One job put on another day or line.</summary>
/// <param name="JobId">Null for a job the plan proposes. It becomes a real job when the schedule is saved.</param>
/// <param name="ItemId">Only for a proposed job, like the quantity and what it is made for.</param>
/// <param name="Start">The first day it may start. It starts later when parts or the line are not ready.</param>
public record ScheduleMove(int? JobId, int ItemId, decimal Quantity, string? MadeFor, DateOnly Start, Dictionary<int, int>? Lines);
/// <param name="Stamp">From the preview. If the plan changed since, nothing is saved.</param>
public record ScheduleChange(List<ScheduleMove> Moves, string? Stamp = null);

/// <summary>The detailed schedule: every line does one job after another within its hours, and people move the jobs.</summary>
public static class ScheduleEndpoints
{
    private const int MostMoves = 200;

    public static void MapSchedule(this IEndpointRouteBuilder app)
    {
        app.MapGet("/schedule", async (ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
            new { Plan = Board(Run(await planning.Load(), planning.Today), user), Locked = await Outside(db) });

        app.MapPost("/schedule/preview", async (ScheduleChange r, ErpDb db, PlanningService planning, BomService boms, ClaimsPrincipal user) =>
        {
            var data = await planning.Load();
            var after = Run((await Move(r.Moves, data, db, planning, boms, user)).Data, planning.Today);
            return new { Plan = Board(after, user), Impact = PlanEndpoints.Impact(PlanEndpoints.Visible(Run(data, planning.Today), user), PlanEndpoints.Visible(after, user)), Stamp = Stamp(after) };
        }).Requires(Permission.ScheduleJobs);

        app.MapPost("/schedule", async (ScheduleChange r, ErpDb db, PlanningService planning, BomService boms, ClaimsPrincipal user) =>
        {
            if (r.Moves.Any(m => m.JobId is null) && !user.Can(Permission.CreateJobs)) throw new RuleException("schedule_new_jobs");
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockSchedule();
            var data = await planning.Load();
            var (moved, created) = await Move(r.Moves, data, db, planning, boms, user);
            var plan = Run(moved, planning.Today);
            // People save what they saw. If an order, a delivery or somebody else's move changed it, they look again first.
            if (Stamp(plan) != r.Stamp) throw new RuleException("schedule_changed");
            var ids = r.Moves.Select(m => m.JobId).OfType<int>().ToList();
            var jobs = await db.Jobs.Include(j => j.Steps).Where(j => ids.Contains(j.Id)).ToDictionaryAsync(j => j.Id);
            foreach (var (id, job) in created)
            {
                job.Number = $"WO-{await db.NextNumber("job_no")}";
                db.Add(job);
                jobs[id] = job;
            }
            foreach (var open in moved.Jobs.Where(j => jobs.ContainsKey(j.Id)))
            {
                var (job, planned) = (jobs[open.Id], plan.Jobs.Single(j => j.OpenJobId == open.Id));
                (job.PlannedStart, job.PlannedFinish, job.Rank) = (open.PlannedStart, planned.Finish, open.Rank);
                JobEndpoints.PutOnLines(job, planned, data);
            }
            foreach (var job in created.Values) JobCostService.SavePlan(job, await boms.Of(job), data, planning.Today);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }).Requires(Permission.ScheduleJobs);
    }

    private static Plan Run(PlanningData data, DateOnly today) => Planner.Run(data, today, oneByOne: true);

    private static object Board(Plan plan, ClaimsPrincipal user) => new { plan.Date, PlanEndpoints.Visible(plan, user).Orders, plan.Jobs, plan.Capacity };

    /// <summary>Jobs with pieces at a subcontractor. They come back on the agreed day, so they cannot be moved.</summary>
    private static Task<List<int>> Outside(ErpDb db) => db.Subcontracts.Where(s => s.ClosedOn == null && s.CancelledOn == null).Select(s => s.JobStep!.JobId).Distinct().ToListAsync();

    /// <summary>The planning data as if the jobs had been moved. New jobs get the ids -1, -2 and so on, by their place in the list.</summary>
    private static async Task<(PlanningData Data, Dictionary<int, Job> Created)> Move(List<ScheduleMove> moves, PlanningData data, ErpDb db, PlanningService planning, BomService boms, ClaimsPrincipal user)
    {
        if (moves.Count is 0 or > MostMoves || moves.Any(m => m.Start < planning.Today) || moves.Where(m => m.JobId is not null).GroupBy(m => m.JobId).Any(g => g.Count() > 1)) throw new RuleException("schedule_invalid");
        var outside = await Outside(db);
        var jobs = data.Jobs.ToDictionary(j => j.Id);
        var created = new Dictionary<int, Job>();
        var rank = Math.Min(0, data.Jobs.Select(j => j.Rank).DefaultIfEmpty(0).Min());
        foreach (var (move, index) in moves.Select((m, i) => (m, i)))
        {
            JobEndpoints.CheckLines(data, move.Lines);
            OpenJob open;
            if (move.JobId is { } id)
            {
                if (!jobs.TryGetValue(id, out open!)) throw new RuleException("job_completed");
                if (outside.Contains(id)) throw new RuleException("subcontract_open", open.Reference);
                var lines = new Dictionary<int, int>(open.Lines ?? new Dictionary<int, int>());
                foreach (var (center, line) in move.Lines ?? []) lines[center] = line;
                open = open with { PlannedStart = move.Start, Lines = lines };
            }
            else
            {
                var item = data.Items.SingleOrDefault(i => i.Id == move.ItemId);
                if (item?.Type != ItemType.Make || move.Quantity <= 0 || item.WholeUnits && move.Quantity % 1 != 0) throw new RuleException("job_invalid");
                var job = await JobEndpoints.Draft(item.Id, null, move.Start, $"NEW-{index + 1}", db, boms, user);
                (job.Quantity, job.MadeFor) = (move.Quantity, move.MadeFor?.Trim() ?? "");
                open = JobEndpoints.Open(job, -(index + 1), move.Quantity, move.Start, job.MadeFor, move.Lines, await boms.Of(job));
                created[open.Id] = job;
            }
            // The job moved last goes in front of the others on its day.
            jobs[open.Id] = open with { Rank = --rank };
        }
        return (data with { Jobs = jobs.Values.ToList() }, created);
    }

    /// <summary>The same for two plans with the same dates, lines and quantities.</summary>
    private static string Stamp(Plan plan) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
    {
        plan.Date, Orders = plan.Orders.Select(o => new { o.OrderId, o.Quantity, o.ExpectedDate, o.PromisedDate }),
        Jobs = plan.Jobs.Select(j => new { j.ItemId, j.Quantity, j.Start, j.Finish, j.Stages }).Select(j => JsonSerializer.Serialize(j)).Order(StringComparer.Ordinal),
    })))[..16];
}
