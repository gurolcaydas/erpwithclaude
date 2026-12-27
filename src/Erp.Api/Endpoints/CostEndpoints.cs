using System.Security.Claims;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record CostLineInput(int DepartmentId, ExpenseKind Kind, decimal Amount);
/// <param name="NotExpense">Its cost is counted elsewhere, so no department carries it.</param>
public record BillCosts(List<CostLineInput> Lines, bool NotExpense);
/// <param name="Lines">In TRY, without VAT.</param>
public record ExpenseInput(DateOnly Date, string Note, List<CostLineInput> Lines);
public record ExpenseChange(DateOnly Date, string Note, int DepartmentId, ExpenseKind Kind, decimal Amount);
public record ShareInput(int ToDepartmentId, decimal Pct);
/// <param name="Shares">Together 100. Empty stops the sharing.</param>
public record SharesInput(DateOnly ValidFrom, List<ShareInput> Shares);
public record OverheadRateInput(int DepartmentId, decimal PerHourTry, DateOnly ValidFrom);

/// <summary>Costs by department, how they reach the products, and what is left of the sales.</summary>
public static class CostEndpoints
{
    public static void MapCosts(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/costs").Requires(Permission.ManageCosts);

        // The months asked for are whole ones; the month that is still running comes on top.
        g.MapGet("", async (int months, ErpDb db, CostService costs, PlanningService planning) =>
        {
            if (months is < 1 or > 24) throw new RuleException("quantity_invalid");
            var today = planning.Today;
            var running = CostService.Month(today);
            var data = await planning.Load();
            var picture = await costs.Load(running.AddMonths(-months), today, data);
            var centers = await db.WorkCenters.Select(w => new { w.Id, w.DepartmentId }).ToListAsync();
            var full = data.WorkCenters.ToDictionary(w => w.Id, w => w.Lines.Sum(l =>
            {
                var calendar = new WorkCalendar(data.Holidays, data.WorkingSaturdays, l.Exceptions);
                return Enumerable.Range(0, running.DayNumber - picture.From.DayNumber).Sum(d => calendar.Hours(picture.From.AddDays(d), l.HoursPerDay));
            }));
            var bills = await ToBook(db, picture.From).AsNoTracking().Include(b => b.Supplier).OrderByDescending(b => b.Date).ThenByDescending(b => b.Id).ToListAsync();
            var last = (await db.Bills.AsNoTracking().Include(b => b.Costs).Where(b => b.SupplierId != null && b.Costs.Count > 0 && b.CancelledOn == null).ToListAsync()).GroupBy(b => b.SupplierId).ToDictionary(x => x.Key!.Value, x => x.MaxBy(b => (b.Date, b.Id))!.Costs);
            return new
            {
                picture.From, picture.To, picture.Departments, picture.NotShared, picture.ManagementTry, picture.Problems,
                Production = picture.Production.Select(p => new { p.DepartmentId, p.Month, p.Amounts.Own, p.Amounts.Shared, p.Amounts.Spent, p.Amounts.Hours, p.Amounts.Machine, p.Amounts.Overhead, p.Amounts.NotCharged, p.PaidHours, p.IdleWages }),
                Suggested = picture.Production.Where(p => p.Month < running).GroupBy(p => p.DepartmentId).Select(x =>
                {
                    var sum = new OverheadBalance(x.Sum(p => p.Amounts.Own), x.Sum(p => p.Amounts.Shared), x.Sum(p => p.Amounts.Hours), x.Sum(p => p.Amounts.Machine), x.Sum(p => p.Amounts.Overhead));
                    var possible = centers.Where(c => c.DepartmentId == x.Key).Sum(c => full.GetValueOrDefault(c.Id));
                    return new { DepartmentId = x.Key, PerHourTry = sum.SuggestedRate, WhenFull = sum.RateWhenFull(possible), sum.Hours, FullHours = possible };
                }),
                Rates = await db.OverheadRates.Where(r => r.ValidTo == null || r.ValidTo > r.ValidFrom).OrderByDescending(r => r.ValidFrom).ThenByDescending(r => r.Id).ToListAsync(),
                Shares = await db.CostShares.Where(s => s.ValidTo == null || s.ValidTo > s.ValidFrom).OrderByDescending(s => s.ValidFrom).ThenBy(s => s.Id).ToListAsync(),
                CompanyPct = data.OverheadPct,
                ToBook = bills.Select(b => new
                {
                    b.Id, b.Number, Party = b.Supplier!.Name, b.Date, b.Net, b.Currency, b.Note,
                    // Divided like the last bill of the same supplier.
                    Suggested = last.GetValueOrDefault(b.SupplierId!.Value) is { } like ? like.Zip(Overheads.Split(b.Net, like.Select(c => c.Amount).ToList()), (c, amount) => new CostLineInput(c.DepartmentId, c.Kind, amount)) : [],
                }),
                Booked = await db.Bills.Where(b => b.CancelledOn == null && b.Date >= picture.From && (b.NotExpense || b.Costs.Count > 0)).OrderByDescending(b => b.Date).ThenByDescending(b => b.Id)
                    .Select(b => new { b.Id, b.Number, Party = b.Supplier!.Name, b.Date, b.Net, b.Currency, b.Note, b.NotExpense, Lines = b.Costs.OrderBy(c => c.Id).Select(c => new CostLineInput(c.DepartmentId, c.Kind, c.Amount)).ToList() }).ToListAsync(),
                Expenses = await db.CostEntries.Where(c => c.BillId == null && c.Date >= picture.From).OrderByDescending(c => c.Date).ThenByDescending(c => c.Id).Select(c => new { c.Id, c.Date, c.DepartmentId, c.Kind, c.Amount, c.Note, c.CreatedBy }).ToListAsync(),
            };
        });

        // Also for a bill that is paid already, because it changes nothing about what we owe.
        g.MapPut("/bills/{id:int}", async (int id, BillCosts r, ErpDb db, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockMoney();
            var bill = await db.Bills.Include(b => b.Costs).SingleOrDefaultAsync(b => b.Id == id && b.CancelledOn == null) ?? throw new NotFoundException();
            if (!Bookable(bill)) throw new RuleException("bill_direct");
            if (r.NotExpense && r.Lines.Count > 0) throw new RuleException("cost_lines");
            if (r.Lines.Count > 0)
            {
                await Check(r.Lines, db);
                if (r.Lines.Sum(l => l.Amount) != bill.Net) throw new RuleException("cost_sum");
            }
            bill.NotExpense = r.NotExpense;
            // Only taking them off the bill would leave them behind as expenses without a bill.
            db.RemoveRange(bill.Costs);
            db.AddRange(r.Lines.Select(l => new CostEntry { DepartmentId = l.DepartmentId, Kind = l.Kind, Amount = l.Amount, Date = bill.Date, BillId = id, CreatedBy = user.DisplayName() }));
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        });

        g.MapPost("/expenses", async (ExpenseInput r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            await Check(r.Lines, db);
            if (r.Date > planning.Today || string.IsNullOrWhiteSpace(r.Note)) throw new RuleException("expense_invalid");
            db.AddRange(r.Lines.Select(l => new CostEntry { DepartmentId = l.DepartmentId, Kind = l.Kind, Amount = l.Amount, Date = r.Date, Note = r.Note.Trim(), CreatedBy = user.DisplayName() }));
            await db.SaveChangesAsync();
        });
        g.MapPut("/expenses/{id:int}", async (int id, ExpenseChange r, ErpDb db, PlanningService planning) =>
        {
            var c = await Expense(id, db);
            await Check([new(r.DepartmentId, r.Kind, r.Amount)], db);
            if (r.Date > planning.Today || string.IsNullOrWhiteSpace(r.Note)) throw new RuleException("expense_invalid");
            (c.Date, c.Note, c.DepartmentId, c.Kind, c.Amount) = (r.Date, r.Note.Trim(), r.DepartmentId, r.Kind, r.Amount);
            await db.SaveChangesAsync();
        });
        g.MapDelete("/expenses/{id:int}", async (int id, ErpDb db) =>
        {
            db.Remove(await Expense(id, db));
            await db.SaveChangesAsync();
        });

        g.MapPut("/shares/{departmentId:int}", async (int departmentId, SharesInput r, ErpDb db) =>
        {
            if ((await db.Departments.FindAsync(departmentId))?.Type != DepartmentType.Support) throw new RuleException("shares_invalid");
            var to = r.Shares.Select(s => s.ToDepartmentId).ToList();
            if (r.ValidFrom.Day != 1 || to.Distinct().Count() != to.Count || await db.Departments.CountAsync(d => to.Contains(d.Id) && d.Type == DepartmentType.Production) != to.Count) throw new RuleException("shares_invalid");
            if (r.Shares.Any(s => s.Pct <= 0 || decimal.Round(s.Pct, 2) != s.Pct) || r.Shares.Count > 0 && r.Shares.Sum(s => s.Pct) != 100) throw new RuleException("shares_sum");
            RecordEndpoints.Replace(await db.CostShares.Where(s => s.FromDepartmentId == departmentId).ToListAsync(), r.ValidFrom, s => s.ValidFrom, s => s.ValidTo, (s, end) => s.ValidTo = end);
            db.AddRange(r.Shares.Select(s => new CostShareRow { FromDepartmentId = departmentId, ToDepartmentId = s.ToDepartmentId, Pct = s.Pct, ValidFrom = r.ValidFrom }));
            await db.SaveChangesAsync();
        });

        // The ERP suggests a rate, but only a person puts it into the product costs.
        g.MapPost("/rates", async (OverheadRateInput r, ErpDb db, ClaimsPrincipal user) =>
        {
            if ((await db.Departments.FindAsync(r.DepartmentId))?.Type != DepartmentType.Production || r.PerHourTry is < 0 or > 1_000_000) throw new RuleException("rate_invalid");
            RecordEndpoints.Replace(await db.OverheadRates.Where(x => x.DepartmentId == r.DepartmentId).ToListAsync(), r.ValidFrom, x => x.ValidFrom, x => x.ValidTo, (x, end) => x.ValidTo = end);
            db.Add(new OverheadRateRow { DepartmentId = r.DepartmentId, PerHourTry = r.PerHourTry, ValidFrom = r.ValidFrom, ApprovedBy = user.DisplayName() });
            await db.SaveChangesAsync();
        });

        app.MapGet("/costs/profit", async (int months, ProfitService profit) => await profit.Load(months)).Requires(Permission.ViewCosts);
        app.MapGet("/costs/profit.xlsx", async (int months, string? lang, ProfitService profit) =>
        {
            var report = await profit.Load(months);
            var english = lang == "en";
            return Results.File(ProfitService.Excel(report, english), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{(english ? "profit" : "karlilik")}-{report.From:yyyy-MM}-{report.To:yyyy-MM}.xlsx");
        }).Requires(Permission.ViewCosts);
    }

    /// <summary>Bills for parts on an order and for subcontractors reach the products by themselves. An entry for a customer is money they owe us.</summary>
    public static bool Bookable(Bill b) => b.SupplierId is not null && b.PurchaseOrderId is null && b.SubcontractId is null;

    /// <summary>Bills that no department carries yet.</summary>
    public static IQueryable<Bill> ToBook(ErpDb db, DateOnly from) => db.Bills.Where(b => b.CancelledOn == null && b.SupplierId != null && b.PurchaseOrderId == null && b.SubcontractId == null && !b.NotExpense && b.Net > 0 && b.Date >= from && b.Costs.Count == 0);

    private static async Task Check(List<CostLineInput> lines, ErpDb db)
    {
        var ids = lines.Select(l => l.DepartmentId).Distinct().ToList();
        if (lines.Count is 0 or > 100 || lines.Any(l => l.Amount <= 0 || decimal.Round(l.Amount, 2) != l.Amount || !Enum.IsDefined(l.Kind)) || await db.Departments.CountAsync(d => ids.Contains(d.Id)) != ids.Count) throw new RuleException("cost_lines");
    }

    private static async Task<CostEntry> Expense(int id, ErpDb db) => await db.CostEntries.SingleOrDefaultAsync(c => c.Id == id && c.BillId == null) ?? throw new NotFoundException();
}
