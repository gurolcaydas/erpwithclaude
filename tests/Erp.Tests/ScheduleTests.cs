using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Erp.Tests;

public class ScheduleServer : ErpServer { protected override string Prefix => "schedule_"; }

/// <summary>Moving jobs on the detailed schedule.</summary>
public class ScheduleTests(ScheduleServer server) : IClassFixture<ScheduleServer>
{
    private static async Task<JsonElement> Get(HttpClient c, string path) => await c.GetFromJsonAsync<JsonElement>("/api" + path);
    private static async Task<string?> Problem(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
    private static async Task<JsonElement> Preview(HttpClient c, params object[] moves)
    {
        var answer = await c.PostAsJsonAsync("/api/schedule/preview", new { moves });
        Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
        return await answer.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>What the chart shows, without the numbers a job only gets when it is saved.</summary>
    private static List<string> Shown(JsonElement plan) => plan.GetProperty("jobs").EnumerateArray()
        .Select(j => $"{j.GetProperty("itemCode")} {j.GetProperty("quantity").GetDecimal():0.##} {j.GetProperty("start")} {j.GetProperty("finish")} {j.GetProperty("stages")}").Order(StringComparer.Ordinal).ToList();
    private static List<string> Dates(JsonElement plan) => plan.GetProperty("orders").EnumerateArray().Select(o => $"{o.GetProperty("number")} {o.GetProperty("expectedDate")}").Order(StringComparer.Ordinal).ToList();

    private static object Later(JsonElement job, int days) => new
    {
        jobId = job.GetProperty("openJobId").ValueKind == JsonValueKind.Null ? null : (int?)job.GetProperty("openJobId").GetInt32(),
        itemId = job.GetProperty("itemId").GetInt32(), quantity = job.GetProperty("quantity").GetDecimal(), madeFor = "", start = DateOnly.Parse(job.GetProperty("start").GetString()!).AddDays(days),
    };

    [Fact]
    public async Task What_is_saved_is_what_was_shown()
    {
        var production = await server.SignIn("production");
        var before = (await Get(production, "/schedule")).GetProperty("plan");
        // The bikes of an order, a month later.
        var proposed = before.GetProperty("jobs").EnumerateArray().First(j => j.GetProperty("openJobId").ValueKind == JsonValueKind.Null && j.GetProperty("itemCode").GetString()!.StartsWith("BIKE") && j.GetProperty("pegs")[0].GetProperty("orderNumber").GetString() is not null);
        var move = Later(proposed, 30);
        var preview = await Preview(production, move);
        Assert.Contains(preview.GetProperty("impact").GetProperty("orders").EnumerateArray(), o => o.GetProperty("after").GetProperty("daysLate").GetInt32() > o.GetProperty("before").GetProperty("daysLate").GetInt32());
        Assert.Equal(Dates(before), Dates((await Get(production, "/schedule")).GetProperty("plan"))); // a preview saves nothing

        Assert.Equal("schedule_changed", await Problem(await production.PostAsJsonAsync("/api/schedule", new { moves = new[] { move }, stamp = "old" })));
        var saved = await production.PostAsJsonAsync("/api/schedule", new { moves = new[] { move }, stamp = preview.GetProperty("stamp").GetString() });
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
        var after = (await Get(production, "/schedule")).GetProperty("plan");
        Assert.Equal(Shown(preview.GetProperty("plan")), Shown(after));
        Assert.Equal(Dates(preview.GetProperty("plan")), Dates(after));

        // The proposal is a real job now. Planning may move it, two moves at once keep their order.
        var planning = await server.SignIn("planning");
        var real = after.GetProperty("jobs").EnumerateArray().Where(j => j.GetProperty("openJobId").ValueKind != JsonValueKind.Null).ToList();
        var locked = (await Get(planning, "/schedule")).GetProperty("locked").EnumerateArray().Select(x => x.GetInt32()).ToList();
        var moves = real.Where(j => !locked.Contains(j.GetProperty("openJobId").GetInt32())).Select(j => Later(j, 1)).ToArray();
        Assert.NotEmpty(moves);
        preview = await Preview(planning, moves);
        Assert.Equal(HttpStatusCode.OK, (await planning.PostAsJsonAsync("/api/schedule", new { moves, stamp = preview.GetProperty("stamp").GetString() })).StatusCode);
        Assert.Equal(Shown(preview.GetProperty("plan")), Shown((await Get(planning, "/schedule")).GetProperty("plan")));
    }

    [Fact]
    public async Task Only_some_roles_move_jobs_and_only_production_creates_them()
    {
        var planning = await server.SignIn("planning");
        var schedule = await Get(planning, "/schedule");
        var jobs = schedule.GetProperty("plan").GetProperty("jobs").EnumerateArray().ToList();
        var move = Later(jobs.First(j => j.GetProperty("openJobId").ValueKind == JsonValueKind.Null), 1);
        Assert.Equal("schedule_new_jobs", await Problem(await planning.PostAsJsonAsync("/api/schedule", new { moves = new[] { move } })));
        var supply = await server.SignIn("supplychain");
        foreach (var path in (string[])["/api/schedule", "/api/schedule/preview"])
            Assert.Equal(HttpStatusCode.Forbidden, (await supply.PostAsJsonAsync(path, new { moves = new[] { move } })).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Get(supply, "/schedule")).GetProperty("plan").GetProperty("orders")[0].GetProperty("marginTry").ValueKind);

        var outside = jobs.First(j => j.GetProperty("openJobId").ValueKind != JsonValueKind.Null && schedule.GetProperty("locked").EnumerateArray().Any(x => x.GetInt32() == j.GetProperty("openJobId").GetInt32()));
        Assert.Equal("subcontract_open", await Problem(await planning.PostAsJsonAsync("/api/schedule/preview", new { moves = new[] { Later(outside, 1) } })));
        Assert.Equal("schedule_invalid", await Problem(await planning.PostAsJsonAsync("/api/schedule/preview", new { moves = new[] { new { jobId = (int?)null, itemId = 1, quantity = 1, start = ErpServer.Today.AddDays(-1) } } })));
    }

    [Fact]
    public async Task No_line_is_planned_beyond_its_hours()
    {
        var plan = (await Get(await server.SignIn("production"), "/schedule")).GetProperty("plan");
        Assert.All(plan.GetProperty("capacity").EnumerateArray().SelectMany(c => c.GetProperty("days").EnumerateArray()), d => Assert.True(d.GetProperty("plannedHours").GetDecimal() <= d.GetProperty("availableHours").GetDecimal() + 0.01m));
    }
}
