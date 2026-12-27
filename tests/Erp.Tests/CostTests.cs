using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using Erp.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Tests;

public class CostServer : ErpServer { protected override string Prefix => "costs_"; }

public class CostTests(CostServer server) : IClassFixture<CostServer>
{
    private static readonly DateOnly Today = ErpServer.Today, ThisMonth = new(2027, 1, 1), LastMonth = new(2026, 12, 1);

    private static async Task<JsonElement> Get(HttpClient c, string path) => await c.GetFromJsonAsync<JsonElement>("/api" + path);
    private static async Task Ok(Task<HttpResponseMessage> r) { var x = await r; Assert.True(x.IsSuccessStatusCode, await x.Content.ReadAsStringAsync()); }
    private static async Task<string?> Problem(Task<HttpResponseMessage> r) => (await (await r).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
    private static int Id(JsonElement e) => e.GetProperty("id").GetInt32();
    private static decimal N(JsonElement e, string name) => e.GetProperty(name).GetDecimal();
    private static IEnumerable<JsonElement> List(JsonElement e, string name) => e.GetProperty(name).EnumerateArray();
    private static async Task<int> Department(HttpClient c, string code) => Id(List(await Get(c, "/meta"), "departments").Single(d => d.GetProperty("code").GetString() == code));
    private static async Task<int> Item(HttpClient c, string code) => Id((await Get(c, "/items")).EnumerateArray().Single(i => i.GetProperty("code").GetString() == code));
    private static async Task<int> NewJob(HttpClient c, int item, decimal quantity, string madeFor = "")
    {
        var r = await c.PostAsJsonAsync("/api/jobs", new { itemId = item, quantity, start = Today, madeFor });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return Id(await r.Content.ReadFromJsonAsync<JsonElement>());
    }

    [Fact]
    public async Task Departments_have_a_type_and_only_production_makes_products()
    {
        var admin = await server.SignIn("admin");
        object Named(string code, string type) => new { code, name = code, nameEn = "", type };
        await Ok(admin.PostAsJsonAsync("/api/departments", Named("LAB", "Support")));
        var lab = await Department(admin, "LAB");
        Assert.Equal("department_production", await Problem(admin.PostAsJsonAsync("/api/work-centers", new { code = "WC-LAB", name = "Lab", nameEn = "", departmentId = lab })));
        await Ok(admin.PutAsJsonAsync($"/api/departments/{lab}", Named("LAB", "Production")));
        await Ok(admin.PostAsJsonAsync("/api/work-centers", new { code = "WC-LAB", name = "Lab", nameEn = "", departmentId = lab }));
        Assert.Equal("department_type", await Problem(admin.PutAsJsonAsync($"/api/departments/{lab}", Named("LAB", "Support"))));
        Assert.Equal("in_use", await Problem(admin.DeleteAsync($"/api/departments/{lab}")));
        Assert.Equal("in_use", await Problem(admin.DeleteAsync($"/api/departments/{await Department(admin, "WARE")}"))); // someone works there
        await Ok(admin.DeleteAsync($"/api/departments/{await Department(admin, "HR")}"));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("sales")).DeleteAsync($"/api/departments/{await Department(admin, "FIN")}")).StatusCode);
    }

    [Fact]
    public async Task A_bill_is_divided_between_departments_even_after_it_was_paid()
    {
        var (admin, finance) = (await server.SignIn("admin"), await server.SignIn("finance"));
        var (frames, office) = (await Department(admin, "FRAME"), await Department(admin, "MGMT"));
        var supplier = Id(List(await Get(admin, "/meta"), "suppliers").Single(s => s.GetProperty("code").GetString() == "ENERJI"));
        object Bill(string number, decimal net) => new { number, supplierId = supplier, date = new DateOnly(2026, 12, 20), dueDate = Today, currency = "USD", net, vat = 0, note = "" };
        var bill = Id(await (await finance.PostAsJsonAsync("/api/money/bills", Bill("USD-1", 100))).Content.ReadFromJsonAsync<JsonElement>());
        async Task<(decimal Frames, decimal Office)> Booked()
        {
            var list = List(await Get(finance, "/costs?months=3"), "departments").Where(d => d.GetProperty("month").GetString() == "2026-12-01").ToList();
            return (N(list.Single(d => d.GetProperty("departmentId").GetInt32() == frames), "booked"), N(list.Single(d => d.GetProperty("departmentId").GetInt32() == office), "booked"));
        }
        async Task<bool> Waiting() => List(await Get(finance, "/costs?months=3"), "toBook").Any(b => Id(b) == bill);
        Task<HttpResponseMessage> Book(decimal a, decimal b) => finance.PutAsJsonAsync($"/api/costs/bills/{bill}", new { notExpense = false, lines = new[] { new { departmentId = frames, kind = "Services", amount = a }, new { departmentId = office, kind = "Services", amount = b } } });
        var before = await Booked();
        Assert.True(await Waiting());
        Assert.Equal("cost_sum", await Problem(Book(70, 20)));
        await Ok(Book(75, 25));
        Assert.False(await Waiting());
        Assert.Equal((before.Frames + 3375, before.Office + 1125), await Booked()); // USD at 45
        // A corrected bill keeps its shares.
        await Ok(finance.PutAsJsonAsync($"/api/money/bills/{bill}", Bill("USD-1", 200)));
        Assert.Equal((before.Frames + 6750, before.Office + 2250), await Booked());

        await Ok(finance.PostAsJsonAsync("/api/money/payments", new { incoming = false, supplierId = supplier, date = Today, amount = 200, currency = "USD", method = "Transfer", reference = "", note = "", uses = new[] { new { kind = "Bill", id = bill, amount = 200, taken = 200 } } }));
        await Ok(Book(100, 100));
        Assert.Equal((before.Frames + 4500, before.Office + 4500), await Booked());
        await Ok(finance.PutAsJsonAsync($"/api/costs/bills/{bill}", new { notExpense = true, lines = Array.Empty<object>() }));
        Assert.Equal(before, await Booked());
        Assert.False(await Waiting());

        Assert.DoesNotContain(List(await Get(finance, "/costs?months=3"), "expenses"), e => e.GetProperty("kind").GetString() == "Services" && N(e, "amount") is 75 or 100 or 150); // nothing is left behind

        // Parts on an order are in the product cost already, and an entry for a customer is no cost at all.
        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ErpDb>();
        foreach (var direct in new[] { await db.Bills.FirstAsync(b => b.PurchaseOrderId != null), await db.Bills.FirstAsync(b => b.CustomerId != null) })
            Assert.Equal("bill_direct", await Problem(finance.PutAsJsonAsync($"/api/costs/bills/{direct.Id}", new { notExpense = true, lines = Array.Empty<object>() })));
        foreach (var role in new[] { "sales", "planning", "production" }) Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn(role)).GetAsync("/api/costs?months=3")).StatusCode);
    }

    [Fact]
    public async Task Support_costs_reach_production_and_wages_come_by_themselves()
    {
        var (admin, finance) = (await server.SignIn("admin"), await server.SignIn("finance"));
        var (quality, wheels, packing) = (await Department(admin, "QUAL"), await Department(admin, "WHEEL"), await Department(admin, "PACK"));
        await Ok(admin.PostAsJsonAsync("/api/employees", new { code = "Q-1", name = "Örnek Kontrolör", departmentId = quality, active = true }));
        var person = List(await Get(admin, "/meta"), "employees").Single(e => e.GetProperty("code").GetString() == "Q-1");
        await Ok(finance.PostAsJsonAsync($"/api/employees/{Id(person)}/pay", new { monthlyCostTry = 60000, workedHoursPerMonth = 180, validFrom = new DateOnly(2026, 12, 1) }));
        await Ok(finance.PostAsJsonAsync("/api/costs/expenses", new { date = new DateOnly(2026, 12, 31), note = "Kalibrasyon", lines = new[] { new { departmentId = quality, kind = "Services", amount = 4000 } } }));
        async Task<(decimal Wheels, decimal Packing, decimal Left)> Shared()
        {
            var c = await Get(finance, "/costs?months=2");
            decimal To(int d) => N(List(c, "production").Single(p => p.GetProperty("departmentId").GetInt32() == d && p.GetProperty("month").GetString() == "2026-12-01"), "shared");
            return (To(wheels), To(packing), List(c, "notShared").Where(n => n.GetProperty("departmentId").GetInt32() == quality && n.GetProperty("month").GetString() == "2026-12-01").Sum(n => N(n, "amountTry")));
        }
        var before = await Shared();
        Assert.Equal(64000, before.Left);
        Task<HttpResponseMessage> Share(DateOnly from, decimal a, decimal b) => finance.PutAsJsonAsync($"/api/costs/shares/{quality}", new { validFrom = from, shares = new[] { new { toDepartmentId = wheels, pct = a }, new { toDepartmentId = packing, pct = b } } });
        Assert.Equal("shares_sum", await Problem(Share(LastMonth, 60, 30)));
        Assert.Equal("shares_invalid", await Problem(Share(LastMonth.AddDays(3), 75, 25)));
        await Ok(Share(LastMonth, 75, 25));
        Assert.Equal((before.Wheels + 48000, before.Packing + 16000, 0), await Shared());
        await Ok(Share(ThisMonth, 10, 90)); // from January, so December stays
        Assert.Equal((before.Wheels + 48000, before.Packing + 16000, 0), await Shared());
        Assert.Equal("in_use", await Problem(admin.DeleteAsync($"/api/departments/{packing}")));
    }

    [Fact]
    public async Task Hours_on_a_job_lower_the_idle_wages_but_overtime_does_not()
    {
        var (admin, production) = (await server.SignIn("admin"), await server.SignIn("production"));
        var frames = await Department(admin, "FRAME");
        async Task<decimal> Idle() => N(List(await Get(admin, "/costs?months=1"), "production").Single(p => p.GetProperty("departmentId").GetInt32() == frames && p.GetProperty("month").GetString() == "2026-12-01"), "idleWages");
        var meta = await Get(admin, "/meta");
        var worker = Id(List(meta, "employees").Single(e => e.GetProperty("code").GetString() == "E-03")); // 88,000 for 180 hours
        var center = Id(List(meta, "workCenters").Single(w => w.GetProperty("code").GetString() == "WC-WELD"));
        var job = await NewJob(production, await Item(admin, "WHEEL-R"), 2);
        Task Work(decimal hours, bool overtime) => Ok(production.PostAsJsonAsync($"/api/jobs/{job}/times", new { employeeId = worker, workCenterId = center, date = new DateOnly(2026, 12, 21), hours, overtime }));
        var before = await Idle();
        await Work(2, true);
        Assert.Equal(before, await Idle());
        await Work(9, false);
        Assert.Equal(before - 88000m * 9 / 180, await Idle(), 2);
        Assert.Equal(before - 4400, await Idle(), 2);
    }

    [Fact]
    public async Task An_approved_rate_changes_product_cost_from_its_day()
    {
        var (admin, finance) = (await server.SignIn("admin"), await server.SignIn("finance"));
        var (paint, frame) = (await Department(admin, "PAINT"), await Item(admin, "FRAME-P"));
        // One painted frame in a lot of ten: see what an hour more of overhead does.
        async Task<decimal> Overhead() => N((await Get(admin, $"/items/{frame}/bom?quantity=10")).GetProperty("tree").GetProperty("cost"), "overhead");
        var before = await Overhead();
        var steps = List(await Get(admin, $"/items/{frame}/card"), "steps").ToList();
        var centers = List(await Get(admin, "/meta"), "workCenters").Where(w => w.GetProperty("departmentId").GetInt32() == paint).Select(Id).ToHashSet();
        var tree = (await Get(admin, $"/items/{frame}/bom?quantity=10")).GetProperty("tree");
        var hours = steps.Where(s => s.GetProperty("workCenterId").ValueKind == JsonValueKind.Number && centers.Contains(s.GetProperty("workCenterId").GetInt32())).Sum(s => N(s, "setupHours") + N(s, "runHoursPerUnit") * N(tree, "quantity"));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("production")).PostAsJsonAsync("/api/costs/rates", new { departmentId = paint, perHourTry = 1, validFrom = Today })).StatusCode);
        await Ok(finance.PostAsJsonAsync("/api/costs/rates", new { departmentId = paint, perHourTry = 250, validFrom = Today }));
        Assert.Equal(before + hours * (250 - 150), await Overhead());
        Assert.Equal("price_later_exists", await Problem(finance.PostAsJsonAsync("/api/costs/rates", new { departmentId = paint, perHourTry = 300, validFrom = Today.AddDays(-1) })));
        Assert.Equal("rate_invalid", await Problem(finance.PostAsJsonAsync("/api/costs/rates", new { departmentId = await Department(admin, "WARE"), perHourTry = 300, validFrom = Today })));
        await Ok(finance.PostAsJsonAsync("/api/costs/rates", new { departmentId = paint, perHourTry = 150, validFrom = Today }));
        Assert.Equal(before, await Overhead());
    }

    [Fact]
    public async Task A_job_keeps_its_planned_cost_and_explains_the_difference()
    {
        var (admin, production) = (await server.SignIn("admin"), await server.SignIn("production"));
        var (wheel, tyre, saddle) = (await Item(admin, "WHEEL-R"), await Item(admin, "TYRE-28"), await Item(admin, "SADDLE"));
        async Task<decimal> Stock(int id) => N((await Get(admin, "/items")).EnumerateArray().Single(i => Id(i) == id), "onHand");
        var job = await NewJob(production, wheel, 4);
        async Task<JsonElement> Cost() => await Get(admin, $"/jobs/{job}/cost");
        var planned = (await Cost()).GetProperty("estimated").GetRawText();
        Assert.Equal("2027-01-04", (await Cost()).GetProperty("plannedCostOn").GetString());
        Task<HttpResponseMessage> Use(params (int Item, decimal Quantity)[] parts) => production.PutAsJsonAsync($"/api/jobs/{job}/parts", new { note = "Yırtık çıktı", parts = parts.Select(p => new { itemId = p.Item, quantity = p.Quantity }) });
        Assert.Equal("job_not_started", await Problem(Use((tyre, 5))));

        var meta = await Get(admin, "/meta");
        var center = List(meta, "workCenters").Single(w => w.GetProperty("code").GetString() == "WC-WHEEL");
        var worker = Id(List(meta, "employees").Single(e => e.GetProperty("code").GetString() == "E-01"));
        await Ok(production.PostAsJsonAsync($"/api/jobs/{job}/times", new { employeeId = worker, workCenterId = Id(center), date = Today, hours = 5, overtime = false }));
        await Ok(production.PostAsJsonAsync($"/api/jobs/{job}/complete", new { quantity = 3 }));
        var (tyres, saddles) = (await Stock(tyre), await Stock(saddle));
        var material = N((await Cost()).GetProperty("actual"), "material");

        await Ok(Use((tyre, 6), (saddle, 1)));
        Assert.Equal((tyres - 2, saddles - 1), (await Stock(tyre), await Stock(saddle)));
        var more = N((await Cost()).GetProperty("actual"), "material");
        Assert.True(more > material);
        await Ok(Use((tyre, 3)));
        Assert.Equal(tyres + 1, await Stock(tyre));
        Assert.True(N((await Cost()).GetProperty("actual"), "material") < more);
        Assert.Equal("parts_used_invalid", await Problem(Use((tyre, 1.5m))));
        Assert.Equal("parts_short", await Problem(Use((tyre, 100000))));
        Assert.Equal([3m, 1m], (await Get(production, $"/jobs/{job}/parts")).EnumerateArray().Where(p => p.GetProperty("itemId").GetInt32() == tyre || p.GetProperty("itemId").GetInt32() == saddle).Select(p => N(p, "used")));

        var cost = await Cost();
        Assert.Equal(planned, cost.GetProperty("estimated").GetRawText());
        Assert.Equal(3, N(cost, "good"));
        var reasons = cost.GetProperty("reasons");
        Assert.Equal(N(cost.GetProperty("estimated"), "total") / 4, N(reasons, "scrap"));
        Assert.Equal(N(cost.GetProperty("actual"), "total") - N(cost.GetProperty("estimated"), "total") * 3 / 4, N(reasons, "total"));
        Assert.Equal(5 * 115, N(cost.GetProperty("actual"), "overhead")); // hourly rate of the wheel division
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("warehouse")).PutAsJsonAsync($"/api/jobs/{job}/parts", new { note = "x", parts = Array.Empty<object>() })).StatusCode);
    }

    [Fact]
    public async Task A_new_quantity_makes_a_new_planned_cost_and_another_day_does_not()
    {
        var (admin, production) = (await server.SignIn("admin"), await server.SignIn("production"));
        var wheel = await Item(admin, "WHEEL-F");
        var job = await NewJob(production, wheel, 4);
        async Task<decimal> Planned() => N((await Get(admin, $"/jobs/{job}/cost")).GetProperty("estimated"), "hours");
        var four = await Planned();
        await Ok(production.PutAsJsonAsync($"/api/jobs/{job}", new { quantity = 4, start = Today.AddDays(7), madeFor = "" }));
        Assert.Equal(four, await Planned());
        await Ok(production.PutAsJsonAsync($"/api/jobs/{job}", new { quantity = 8, start = Today.AddDays(7), madeFor = "" }));
        Assert.True(await Planned() > four);
        using var scope = server.Services.CreateScope();
        Assert.Single(await scope.ServiceProvider.GetRequiredService<ErpDb>().Set<JobPlanLine>().Where(l => l.JobId == job && l.WorkCenterId != null).ToListAsync()); // the old plan is gone
        await Ok(production.PostAsJsonAsync($"/api/jobs/{job}/cancel", new { }));
    }

    [Fact]
    public async Task Profit_adds_up_and_matches_the_sales_report()
    {
        var sales = await server.SignIn("sales");
        var profit = await Get(sales, "/costs/profit?months=6");
        var total = profit.GetProperty("total");
        foreach (var by in new[] { "products", "customers", "orders" })
            foreach (var field in new[] { "salesTry", "productTry", "managementTry", "profitTry" })
                Assert.Equal(N(total, field), List(profit, by).Sum(r => N(r, field)), 2);
        Assert.Equal(N(total, "salesTry") - N(total, "productTry") - N(total, "deliveryTry") - N(total, "managementTry"), N(total, "profitTry"), 2);
        Assert.Equal(N(total, "profitTry") - N(profit, "notChargedTry") - N(profit, "idleWagesTry"), N(profit, "netTry"), 2);
        Assert.Equal(List(await Get(sales, "/reports?months=6"), "months").Sum(m => N(m, "salesTry")), N(total, "salesTry"), 2);
        Assert.All(List(profit, "orders"), o => Assert.Equal("Jobs", o.GetProperty("basis").GetString()));

        using var book = new XLWorkbook(new MemoryStream(await sales.GetByteArrayAsync("/api/costs/profit.xlsx?months=6&lang=en")));
        Assert.Equal(["Products", "Customers", "Orders"], book.Worksheets.Select(w => w.Name));
        Assert.Equal((double)Math.Round(N(profit, "netTry"), 2), book.Worksheet("Products").LastRowUsed()!.Cell(7).GetDouble(), 2);
        Assert.Equal(List(profit, "orders").Count() + 1, book.Worksheet("Orders").LastRowUsed()!.RowNumber());
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("warehouse")).GetAsync("/api/costs/profit?months=6")).StatusCode);
    }
}
