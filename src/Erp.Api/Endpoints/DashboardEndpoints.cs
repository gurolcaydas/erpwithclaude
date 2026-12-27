using System.Security.Claims;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

/// <summary>The first page after signing in: what needs attention today, what comes next and how busy the lines are.</summary>
public static class DashboardEndpoints
{
    private const int Shown = 5, Examples = 3, WeeksAhead = 4, DaysAhead = 7;

    private sealed record Example(string Name, string NameEn);
    /// <param name="Urgent">Something is already late, not only waiting.</param>
    private sealed record Attention(string Kind, bool Urgent, int Count, IEnumerable<Example> Examples);

    public static void MapDashboard(this IEndpointRouteBuilder app)
    {
        app.MapGet("/dashboard", async (ErpDb db, PlanningService planning, MoneyService money, ClaimsPrincipal user) =>
        {
            var today = planning.Today;
            var soon = today.AddDays(DaysAhead);
            var plan = PlanEndpoints.Visible(await planning.Plan(), user);
            var shipments = await db.Shipments.Where(s => s.ArrivedOn == null && s.CancelledOn == null).OrderBy(s => s.Eta).ThenBy(s => s.Id)
                .Select(s => new { s.Id, s.Reference, Supplier = s.Line!.PurchaseOrder!.Supplier!.Name, s.Line.ItemId, Quantity = s.Quantity - s.ReceivedQuantity, s.Eta, Late = s.Eta < today }).ToListAsync();
            var jobs = await db.Jobs.Where(j => j.Status == JobStatus.Released).OrderBy(j => j.PlannedFinish).Select(j => new { j.Number, j.PlannedFinish }).ToListAsync();

            // Everyone sees late orders. The rest goes to the people who can do something about it.
            var list = new List<Attention>();
            void Add(string kind, bool urgent, IEnumerable<Example> found)
            {
                var all = found.ToList();
                if (all.Count > 0) list.Add(new(kind, urgent, all.Count, all.Distinct().Take(Examples)));
            }
            void AddNames(string kind, bool urgent, IEnumerable<string> found) => Add(kind, urgent, found.Select(x => new Example(x, x)));
            bool Any(params Permission[] permissions) => permissions.Any(user.Can);

            AddNames("orders_late", true, plan.Orders.Where(o => o.DaysLate > 0).OrderByDescending(o => o.DaysLate).Select(o => o.Number));
            if (Any(Permission.UpdateShipments, Permission.ReceiveGoods)) AddNames("shipments_late", true, shipments.Where(s => s.Late).Select(s => s.Reference));
            if (Any(Permission.CreateJobs, Permission.ReportJobs, Permission.EditCalendar)) AddNames("jobs_late", true, jobs.Where(j => j.PlannedFinish < today).Select(j => j.Number));
            if (user.Can(Permission.ManageMoney))
            {
                var late = (await money.Load()).Documents.Where(d => d.DaysLate > 0).OrderByDescending(d => d.DaysLate).ToList();
                AddNames("customers_overdue", true, late.Where(d => d.CustomerId is not null).Select(d => d.Number));
                AddNames("suppliers_overdue", true, late.Where(d => d.SupplierId is not null).Select(d => d.Number));
            }
            if (user.Can(Permission.ManageCosts)) AddNames("bills_to_book", false, await CostEndpoints.ToBook(db, new DateOnly(today.Year, today.Month, 1).AddMonths(-3)).Select(b => b.Number).ToListAsync());
            if (user.Can(Permission.ManageCrm))
            {
                AddNames("tickets_late", true, await db.Tickets.Where(t => t.Status != TicketStatus.Closed && t.DueOn < today).OrderBy(t => t.DueOn).Select(t => t.Number).ToListAsync());
                AddNames("tasks_due", false, await db.Activities.Where(a => a.Kind == ActivityKind.Task && a.DoneOn == null && a.DueOn <= today).OrderBy(a => a.DueOn).Select(a => a.Customer!.Name).ToListAsync());
            }
            if (Any(Permission.CreatePurchases, Permission.EditProducts)) AddNames("order_now", false, plan.Purchases.Where(p => p.Urgent || p.OrderDate <= today).Select(p => p.ItemCode));
            if (user.Can(Permission.EditCalendar))
            {
                var full = plan.Capacity.Where(c => c.Weeks.Any(w => w.WeekStart < today.AddDays(7 * WeeksAhead) && w.Advice != CapacityAdvice.Fits)).Select(c => c.LineId).ToList();
                Add("lines_full", false, await db.Lines.Where(l => full.Contains(l.Id)).OrderBy(l => l.Code).Select(l => new Example(l.Name, l.NameEn)).ToListAsync());
            }
            if (user.Can(Permission.InspectGoods)) AddNames("quality_waiting", false, await db.Inspections.Where(i => i.DoneOn == null).OrderBy(i => i.Id).Select(i => i.Number).ToListAsync());
            if (user.Can(Permission.ManageMaintenance)) Add("maintenance_due", false, (await MaintenanceWork.Load(db, today)).Where(w => w.Date <= soon).OrderBy(w => w.Date).Select(w => new Example(w.Name, w.NameEn)));
            if (user.Can(Permission.CreateOrders)) AddNames("quotes_expiring", false, await db.Quotes.Where(q => q.Status == QuoteStatus.Sent && q.ValidUntil >= today && q.ValidUntil <= soon).OrderBy(q => q.ValidUntil).Select(q => q.Number).ToListAsync());
            // Every despatch gets its own invoice, so a partly shipped order counts too.
            if (user.Can(Permission.CreateInvoices)) AddNames("to_invoice", false, await db.Despatches.Where(d => d.Status != EDocumentStatus.Cancelled && !db.Invoices.Any(i => i.DespatchId == d.Id && i.Status != EDocumentStatus.Cancelled)).OrderBy(d => d.Id).Select(d => d.Order!.Number).ToListAsync());

            return new
            {
                OpenOrders = plan.Orders.Count, OrdersOnTime = plan.Orders.Count(o => o.DaysLate <= 0), OpenJobs = jobs.Count, OpenShipments = shipments.Count,
                Attention = list.OrderByDescending(a => a.Urgent),
                Orders = plan.Orders.OrderBy(o => o.PromisedDate).ThenBy(o => o.OrderId).Take(Shown).Select(o => new { o.OrderId, o.Number, o.Customer, o.ItemId, o.Quantity, o.PromisedDate, o.DaysLate }),
                Shipments = shipments.Take(Shown),
                plan.Capacity,
            };
        });
    }
}
