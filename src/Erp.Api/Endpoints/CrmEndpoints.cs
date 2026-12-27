using System.Security.Claims;
using Erp.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record ContactInput(int CustomerId, string Name, string Title, string Email, string Phone, string Note, bool Active);
/// <param name="FollowUpText">What to do next. With it a task is made as well.</param>
public record ActivityInput(int CustomerId, ActivityKind Kind, int? ContactId, DateOnly Date, string Text, string FollowUpText, DateOnly? FollowUpOn, int? FollowUpBy);
public record TaskInput(int CustomerId, string Text, DateOnly DueOn, int? AssigneeId);
/// <param name="LotNumber">Serial or batch number of the goods. Without an order, the order it was shipped with is found.</param>
public record TicketInput(int CustomerId, int? ContactId, TicketKind Kind, TicketPriority Priority, string Subject, string Description, int? AssigneeId, DateOnly? DueOn, int? OrderId, string LotNumber, int? ReturnId);
public record TicketStatusChange(TicketStatus Status, string Resolution);
public record CommentInput(string Text);

/// <summary>The customer side: who we talk to, what was said, what comes next, and tickets.</summary>
public static class CrmEndpoints
{
    public static void MapCrm(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/crm").Requires(Permission.ManageCrm);

        g.MapGet("", async (ErpDb db, PlanningService planning) =>
        {
            var today = planning.Today;
            var able = Permissions.ByRole.Where(r => r.Value.Contains(Permission.ManageCrm)).Select(r => r.Key).ToList();
            var tickets = await Tickets(db, db.Tickets);
            var closed = tickets.Where(t => t.ClosedOn > today.AddYears(-1)).ToList();
            return new
            {
                People = await db.Users.Where(u => u.Active && able.Contains(u.Role)).OrderBy(u => u.Name).Select(u => new { u.Id, u.Name }).ToListAsync(),
                Tickets = tickets,
                Tasks = await Activities(db.Activities.Where(a => a.Kind == ActivityKind.Task && a.DoneOn == null)).ToListAsync(),
                Customers = await db.Customers.OrderBy(c => c.Name).Select(c => new
                {
                    c.Id, c.Code, c.Name, c.City, c.Country, c.Active,
                    Contact = db.Contacts.Where(x => x.CustomerId == c.Id && x.Active).OrderBy(x => x.Id).Select(x => x.Name).FirstOrDefault(),
                    LastContact = db.Activities.Where(a => a.CustomerId == c.Id && a.Kind != ActivityKind.Task).Max(a => (DateOnly?)a.Date),
                    OpenOrders = db.Orders.Count(o => o.CustomerId == c.Id && o.DeliveredOn == null && o.CancelledOn == null),
                }).ToListAsync(),
                Year = new { Closed = closed.Count, Days = closed.Count == 0 ? (double?)null : closed.Average(t => t.ClosedOn!.Value.DayNumber - t.CreatedOn.DayNumber), Complaints = tickets.Count(t => t.Kind == TicketKind.Complaint && t.CreatedOn > today.AddYears(-1)) },
            };
        });

        // Everything we know about one customer.
        g.MapGet("/customers/{id:int}", async (int id, ErpDb db, ClaimsPrincipal user, MoneyService money) =>
        {
            var customer = await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id) ?? throw new NotFoundException();
            var prices = user.Can(Permission.ViewCosts);
            object? owed = null;
            if (user.Can(Permission.ManageMoney))
                owed = (await money.Load()).Documents.Where(d => d.CustomerId == id && d.Open > 0).GroupBy(d => d.Currency).Select(x => new { Currency = x.Key, Open = x.Sum(d => d.Open), Late = x.Where(d => d.DaysLate > 0).Sum(d => d.Open) }).ToList();
            return new
            {
                Customer = customer, Owed = owed,
                Contacts = await db.Contacts.Where(c => c.CustomerId == id).OrderByDescending(c => c.Active).ThenBy(c => c.Id).ToListAsync(),
                Activities = await Activities(db.Activities.Where(a => a.CustomerId == id)).ToListAsync(),
                Tickets = await Tickets(db, db.Tickets.Where(t => t.CustomerId == id)),
                Orders = await db.Orders.Where(o => o.CustomerId == id).OrderByDescending(o => o.Id).Select(o => new
                {
                    o.Id, o.Number, o.ItemId, o.Quantity, o.OrderDate, o.PromisedDate, o.DeliveredQuantity, o.DeliveredOn, o.CancelledOn, o.Currency, Value = prices ? o.Quantity * o.UnitPrice : (decimal?)null,
                }).ToListAsync(),
                Quotes = await db.Quotes.Where(q => q.CustomerId == id).OrderByDescending(q => q.Id).Select(q => new
                {
                    q.Id, q.Number, q.Status, q.Date, q.ValidUntil, q.Currency, Value = prices ? q.Lines.Sum(l => l.Quantity * l.UnitPrice) : (decimal?)null,
                }).ToListAsync(),
                Returns = await db.Returns.Where(r => r.Order!.CustomerId == id).OrderByDescending(r => r.Id).Select(r => new { r.Id, r.Number, r.OrderId, Order = r.Order!.Number, r.Order.ItemId, r.Quantity, r.Reason, r.Date }).ToListAsync(),
            };
        });

        g.MapPost("/contacts", async (ContactInput r, ErpDb db) =>
        {
            if (!await db.Customers.AnyAsync(c => c.Id == r.CustomerId)) throw new NotFoundException();
            var contact = new Contact { CustomerId = r.CustomerId, Name = "" };
            Fill(contact, r);
            db.Add(contact);
            await db.SaveChangesAsync();
            return new { contact.Id };
        });
        g.MapPut("/contacts/{id:int}", async (int id, ContactInput r, ErpDb db) =>
        {
            Fill(await db.Contacts.FindAsync(id) ?? throw new NotFoundException(), r);
            await db.SaveChangesAsync();
        });
        // A person can ask to be removed, so this really deletes. What was said with them stays, without the name.
        g.MapDelete("/contacts/{id:int}", async (int id, ErpDb db) =>
        {
            var contact = await db.Contacts.FindAsync(id) ?? throw new NotFoundException();
            foreach (var a in await db.Activities.Where(a => a.ContactId == id).ToListAsync()) a.ContactId = null;
            foreach (var t in await db.Tickets.Where(t => t.ContactId == id).ToListAsync()) t.ContactId = null;
            db.Remove(contact);
            await db.SaveChangesAsync();
        });

        g.MapPost("/activities", async (ActivityInput r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            if (!await db.Customers.AnyAsync(c => c.Id == r.CustomerId)) throw new NotFoundException();
            if (r.Kind == ActivityKind.Task || string.IsNullOrWhiteSpace(r.Text) || r.Date > planning.Today) throw new RuleException("activity_invalid");
            await CheckContact(db, r.CustomerId, r.ContactId);
            db.Add(new Activity { CustomerId = r.CustomerId, ContactId = r.ContactId, Kind = r.Kind, Date = r.Date, Text = r.Text.Trim(), CreatedBy = user.DisplayName() });
            if (!string.IsNullOrWhiteSpace(r.FollowUpText)) db.Add(await NewTask(new(r.CustomerId, r.FollowUpText, r.FollowUpOn ?? throw new RuleException("activity_invalid"), r.FollowUpBy), db, planning, user));
            await db.SaveChangesAsync();
        });
        g.MapPost("/tasks", async (TaskInput r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            if (!await db.Customers.AnyAsync(c => c.Id == r.CustomerId)) throw new NotFoundException();
            db.Add(await NewTask(r, db, planning, user));
            await db.SaveChangesAsync();
        });
        g.MapPut("/tasks/{id:int}", async (int id, TaskInput r, ErpDb db, PlanningService planning) =>
        {
            var task = await OpenTask(id, db);
            if (string.IsNullOrWhiteSpace(r.Text)) throw new RuleException("activity_invalid");
            await CheckAssignee(db, r.AssigneeId);
            (task.Text, task.DueOn, task.AssigneeId) = (r.Text.Trim(), r.DueOn, r.AssigneeId);
            await db.SaveChangesAsync();
        });
        g.MapPost("/tasks/{id:int}/done", async (int id, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            var task = await OpenTask(id, db);
            (task.DoneOn, task.DoneBy) = (planning.Today, user.DisplayName());
            await db.SaveChangesAsync();
        });

        g.MapPost("/tickets", async (TicketInput r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            if (!await db.Customers.AnyAsync(c => c.Id == r.CustomerId)) throw new NotFoundException();
            var ticket = new Ticket { Number = "", CustomerId = r.CustomerId, Subject = "", CreatedOn = planning.Today, CreatedBy = user.DisplayName() };
            await Fill(ticket, r, db);
            ticket.Number = $"TK-{await db.NextNumber("ticket_no")}";
            db.Add(ticket);
            await db.SaveChangesAsync();
            return new { ticket.Id, ticket.Number };
        });
        g.MapPut("/tickets/{id:int}", async (int id, TicketInput r, ErpDb db) =>
        {
            var ticket = await db.Tickets.FindAsync(id) ?? throw new NotFoundException();
            if (ticket.Status == TicketStatus.Closed) throw new RuleException("ticket_closed");
            await Fill(ticket, r, db);
            await db.SaveChangesAsync();
        });
        // A closed ticket can be opened again when the customer comes back with the same problem.
        g.MapPost("/tickets/{id:int}/status", async (int id, TicketStatusChange r, ErpDb db, PlanningService planning) =>
        {
            var ticket = await db.Tickets.FindAsync(id) ?? throw new NotFoundException();
            if (r.Status == TicketStatus.Closed && string.IsNullOrWhiteSpace(r.Resolution)) throw new RuleException("ticket_resolution");
            ticket.Status = r.Status;
            ticket.ClosedOn = r.Status == TicketStatus.Closed ? planning.Today : null;
            if (r.Status == TicketStatus.Closed) ticket.Resolution = r.Resolution.Trim();
            await db.SaveChangesAsync();
        });
        g.MapPost("/tickets/{id:int}/comments", async (int id, CommentInput r, ErpDb db, ClaimsPrincipal user) =>
        {
            if (!await db.Tickets.AnyAsync(t => t.Id == id)) throw new NotFoundException();
            if (string.IsNullOrWhiteSpace(r.Text)) throw new RuleException("activity_invalid");
            db.Add(new TicketComment { TicketId = id, Text = r.Text.Trim(), At = DateTime.UtcNow, CreatedBy = user.DisplayName() });
            await db.SaveChangesAsync();
        });
    }

    private static IQueryable<object> Activities(IQueryable<Activity> list) => list.OrderByDescending(a => a.DueOn ?? a.Date).ThenByDescending(a => a.Id).Select(a => new
    {
        a.Id, a.CustomerId, Customer = a.Customer!.Name, a.Kind, a.ContactId, Contact = a.Contact == null ? null : a.Contact.Name, a.Date, a.Text, a.CreatedBy, a.DueOn, a.AssigneeId, Assignee = a.Assignee == null ? null : a.Assignee.Name, a.DoneOn, a.DoneBy,
    });

    private sealed record TicketView(int Id, string Number, int CustomerId, string Customer, int? ContactId, string? Contact, TicketKind Kind, TicketPriority Priority, TicketStatus Status, string Subject, string Description,
        int? AssigneeId, string? Assignee, DateOnly? DueOn, int? OrderId, string? Order, int? ItemId, int? LotId, string? LotNumber, int? ReturnId, string? Return, DateOnly CreatedOn, string CreatedBy, DateOnly? ClosedOn, string Resolution, List<CommentView> Comments);
    private sealed record CommentView(int Id, string Text, string CreatedBy, DateTime At);

    private static Task<List<TicketView>> Tickets(ErpDb db, IQueryable<Ticket> list) => list.AsNoTracking().OrderByDescending(t => t.Id).Select(t => new TicketView(
        t.Id, t.Number, t.CustomerId, t.Customer!.Name, t.ContactId, t.Contact == null ? null : t.Contact.Name, t.Kind, t.Priority, t.Status, t.Subject, t.Description, t.AssigneeId, t.Assignee == null ? null : t.Assignee.Name, t.DueOn,
        t.OrderId, t.Order == null ? null : t.Order.Number, t.Order == null ? null : t.Order.ItemId, t.LotId, t.Lot == null ? null : t.Lot.Number, t.ReturnId, db.Returns.Where(r => r.Id == t.ReturnId).Select(r => r.Number).FirstOrDefault(),
        t.CreatedOn, t.CreatedBy, t.ClosedOn, t.Resolution, t.Comments.OrderBy(c => c.Id).Select(c => new CommentView(c.Id, c.Text, c.CreatedBy, c.At)).ToList())).AsSplitQuery().ToListAsync();

    private static void Fill(Contact c, ContactInput r)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) throw new RuleException("contact_invalid");
        (c.Name, c.Title, c.Email, c.Phone, c.Note, c.Active) = (r.Name.Trim(), r.Title.Trim(), r.Email.Trim(), r.Phone.Trim(), r.Note.Trim(), r.Active);
    }

    private static async Task Fill(Ticket t, TicketInput r, ErpDb db)
    {
        if (string.IsNullOrWhiteSpace(r.Subject)) throw new RuleException("ticket_invalid");
        await CheckContact(db, t.CustomerId, r.ContactId);
        await CheckAssignee(db, r.AssigneeId);
        var orderId = r.OrderId;
        int? lotId = null;
        if (r.LotNumber.Trim().ToUpper() is { Length: > 0 } number)
        {
            // Only goods that went to this customer, so a mistyped number does not end up in the wrong history.
            var lot = await db.Lots.SingleOrDefaultAsync(l => l.Number.ToUpper() == number) ?? throw new RuleException("lot_unknown", number);
            var orders = await db.StockMovements.Where(m => m.LotId == lot.Id && (m.Reason == "delivery" || m.Reason == "delivery_cancelled"))
                .Join(db.Orders.Where(o => o.CustomerId == t.CustomerId), m => m.Reference, o => o.Number, (m, o) => new { o.Id, m.Quantity }).GroupBy(x => x.Id).Where(x => x.Sum(y => y.Quantity) < 0).Select(x => x.Key).ToListAsync();
            if (orders.Count == 0 || orderId is not null && !orders.Contains(orderId.Value)) throw new RuleException("ticket_lot", number);
            (lotId, orderId) = (lot.Id, orderId ?? orders.Max());
        }
        if (r.ReturnId is not null) orderId ??= await db.Returns.Where(x => x.Id == r.ReturnId).Select(x => (int?)x.OrderId).SingleOrDefaultAsync();
        if (orderId is not null && !await db.Orders.AnyAsync(o => o.Id == orderId && o.CustomerId == t.CustomerId) || r.ReturnId is not null && !await db.Returns.AnyAsync(x => x.Id == r.ReturnId && x.OrderId == orderId)) throw new RuleException("ticket_invalid");
        (t.ContactId, t.Kind, t.Priority, t.Subject, t.Description, t.AssigneeId, t.DueOn) = (r.ContactId, r.Kind, r.Priority, r.Subject.Trim(), r.Description.Trim(), r.AssigneeId, r.DueOn);
        (t.OrderId, t.LotId, t.ReturnId) = (orderId, lotId, r.ReturnId);
    }

    private static async Task<Activity> NewTask(TaskInput r, ErpDb db, PlanningService planning, ClaimsPrincipal user)
    {
        if (string.IsNullOrWhiteSpace(r.Text)) throw new RuleException("activity_invalid");
        await CheckAssignee(db, r.AssigneeId);
        return new() { CustomerId = r.CustomerId, Kind = ActivityKind.Task, Date = planning.Today, Text = r.Text.Trim(), DueOn = r.DueOn, AssigneeId = r.AssigneeId, CreatedBy = user.DisplayName() };
    }

    private static async Task<Activity> OpenTask(int id, ErpDb db)
    {
        var task = await db.Activities.FindAsync(id);
        if (task is not { Kind: ActivityKind.Task }) throw new NotFoundException();
        return task.DoneOn is null ? task : throw new RuleException("task_done");
    }

    private static async Task CheckContact(ErpDb db, int customerId, int? contactId)
    {
        if (contactId is not null && !await db.Contacts.AnyAsync(c => c.Id == contactId && c.CustomerId == customerId)) throw new RuleException("contact_invalid");
    }

    private static async Task CheckAssignee(ErpDb db, int? userId)
    {
        if (userId is not null && (await db.Users.FindAsync(userId) is not { Active: true } u || !Permissions.ByRole[u.Role].Contains(Permission.ManageCrm))) throw new RuleException("assignee_invalid");
    }
}
