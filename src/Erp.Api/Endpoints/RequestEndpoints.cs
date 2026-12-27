using System.Security.Claims;
using System.Text.Json;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record RequestInput(DateOnly? NeededBy, string Reason, List<PurchaseRequestLine> Lines);
public record OfferLineInput(int ItemId, decimal Quantity, decimal UnitPrice);
public record OfferInput(int SupplierId, int RouteId, string Currency, int LeadTimeDays, DateOnly? ValidUntil, string Note, List<OfferLineInput> Lines);
public record PriceListOffer(int SupplierId, int RouteId);
public record ChosenOffer(int OfferId, string Note = "");
public record DecisionNote(string Note = "");

/// <summary>From "we need this" to a purchase order: ask several suppliers, compare what they quote, choose one, and have it approved when it costs a lot.</summary>
public static class RequestEndpoints
{
    public static void MapPurchaseRequests(this IEndpointRouteBuilder app)
    {
        app.MapGet("/purchase-requests", async (ErpDb db, PlanningService planning, PurchaseService purchases, ClaimsPrincipal user) =>
        {
            var prices = user.Can(Permission.ViewPurchasePrices) || await purchases.Limit(user) is not { } own || own > 0;
            var requests = await db.PurchaseRequests.AsNoTracking().Include(r => r.PurchaseOrder).Include(r => r.Lines).Include(r => r.Offers).ThenInclude(o => o.Supplier).Include(r => r.Offers).ThenInclude(o => o.Lines).Include(r => r.Decisions)
                .AsSplitQuery().OrderByDescending(r => r.Id).Take(300).ToListAsync();
            var data = await planning.Load();
            var limit = await purchases.Limit(user);
            var routes = await db.Set<SupplierRoute>().ToDictionaryAsync(r => r.Id);
            var rows = new List<object>();
            foreach (var r in requests)
            {
                var offers = new List<object>();
                foreach (var o in r.Offers.OrderBy(o => o.Id))
                {
                    OfferCost? cost = null;
                    if (prices) try { cost = await purchases.Cost(o, data); } catch (RuleException) { } // a missing exchange rate must not hide the whole list
                    var route = routes[o.RouteId];
                    offers.Add(new
                    {
                        o.Id, o.SupplierId, SupplierName = o.Supplier!.Name, o.RouteId, route.Mode, route.Terms, o.Currency, o.LeadTimeDays, o.ValidUntil, Expired = o.ValidUntil < planning.Today, o.Note, Cost = cost,
                        Total = prices ? Math.Round(o.Lines.Sum(l => l.Quantity / data.Items.Single(i => i.Id == l.ItemId).PurchaseToStock * l.UnitPrice), 2) : (decimal?)null,
                        Lines = o.Lines.OrderBy(l => l.Id).Select(l => new { l.ItemId, l.Quantity, UnitPrice = prices ? l.UnitPrice : (decimal?)null }),
                    });
                }
                var amount = r.Decisions.Where(d => d.Kind == DecisionKind.Submitted).OrderBy(d => d.Id).LastOrDefault()?.AmountTry;
                rows.Add(new
                {
                    r.Id, r.Number, r.Status, r.CreatedOn, r.NeededBy, r.Reason, r.CreatedBy, r.OfferId, r.PurchaseOrderId, PurchaseOrder = r.PurchaseOrder?.Number, Offers = offers,
                    Lines = r.Lines.OrderBy(l => l.Id).Select(l => new { l.ItemId, l.Quantity, For = Pegs(l) }),
                    CanDecide = r.Status == RequestStatus.Waiting && (limit is null || amount <= limit),
                    Decisions = r.Decisions.OrderBy(d => d.Id).Select(d => new { d.Kind, d.At, d.By, AmountTry = prices ? d.AmountTry : (decimal?)null, d.Note }),
                });
            }
            return new { Requests = rows, Limit = limit, ApprovalFromTry = await db.Settings.Select(s => s.ApprovalFromTry).SingleAsync() };
        });

        app.MapPost("/purchase-requests", async (RequestInput r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            var request = new PurchaseRequest { Number = $"PR-{await db.NextNumber("request_no")}", CreatedOn = planning.Today, CreatedBy = user.DisplayName() };
            await Fill(request, r, db);
            db.Add(request);
            await db.SaveChangesAsync();
            return new { request.Id, request.Number };
        }).RequiresOneOf(Permission.RequestPurchases, Permission.CreatePurchases);

        // Quotes answer to exactly these lines, so the lines are fixed once the first quote is in.
        app.MapPut("/purchase-requests/{id:int}", async (int id, RequestInput r, ErpDb db) =>
        {
            var request = await Load(db, id, RequestStatus.Open);
            if (request.Offers.Count > 0) throw new RuleException("request_has_offers");
            await Fill(request, r, db);
            await db.SaveChangesAsync();
        }).RequiresOneOf(Permission.RequestPurchases, Permission.CreatePurchases);

        app.MapPost("/purchase-requests/{id:int}/offers", async (int id, OfferInput r, ErpDb db, PurchaseService purchases) =>
        {
            var request = await Load(db, id, RequestStatus.Open);
            var offer = new SupplierOffer { Currency = "" };
            await FillOffer(offer, r, request, purchases);
            request.Offers.Add(offer);
            await db.SaveChangesAsync();
            return new { offer.Id };
        }).Requires(Permission.CreatePurchases);

        app.MapPost("/purchase-requests/{id:int}/offers/from-prices", async (int id, PriceListOffer r, ErpDb db, PurchaseService purchases) =>
        {
            var request = await Load(db, id, RequestStatus.Open);
            if (request.Offers.Any(o => o.RouteId == r.RouteId)) throw new RuleException("offer_duplicate");
            var offer = await purchases.FromPriceList(request, r.SupplierId, r.RouteId);
            request.Offers.Add(offer);
            await db.SaveChangesAsync();
            return new { offer.Id };
        }).Requires(Permission.CreatePurchases);

        app.MapPut("/purchase-requests/{id:int}/offers/{offerId:int}", async (int id, int offerId, OfferInput r, ErpDb db, PurchaseService purchases) =>
        {
            var request = await Load(db, id, RequestStatus.Open);
            await FillOffer(request.Offers.SingleOrDefault(o => o.Id == offerId) ?? throw new NotFoundException(), r, request, purchases);
            await db.SaveChangesAsync();
        }).Requires(Permission.CreatePurchases);

        app.MapDelete("/purchase-requests/{id:int}/offers/{offerId:int}", async (int id, int offerId, ErpDb db) =>
        {
            var request = await Load(db, id, RequestStatus.Open);
            db.Remove(request.Offers.SingleOrDefault(o => o.Id == offerId) ?? throw new NotFoundException());
            await db.SaveChangesAsync();
        }).Requires(Permission.CreatePurchases);

        // Whoever may approve the amount does so by choosing. Otherwise it waits for somebody who may.
        app.MapPost("/purchase-requests/{id:int}/submit", async (int id, ChosenOffer r, ErpDb db, PlanningService planning, PurchaseService purchases, ClaimsPrincipal user) =>
        {
            var request = await Load(db, id, RequestStatus.Open);
            var offer = request.Offers.SingleOrDefault(o => o.Id == r.OfferId) ?? throw new NotFoundException();
            if (offer.ValidUntil < planning.Today) throw new RuleException("offer_expired");
            var amount = Math.Round((await purchases.Cost(offer, await planning.Load())).GoodsTry, 2);
            request.OfferId = offer.Id;
            Decide(request, DecisionKind.Submitted, amount, r.Note, planning, user);
            var approved = await purchases.NeedsNobodyElse(user, amount);
            if (approved) Decide(request, DecisionKind.Approved, amount, "", planning, user);
            request.Status = approved ? RequestStatus.Approved : RequestStatus.Waiting;
            await db.SaveChangesAsync();
            return new { request.Status };
        }).Requires(Permission.CreatePurchases);

        app.MapPost("/purchase-requests/{id:int}/approve", (int id, DecisionNote r, ErpDb db, PlanningService planning, PurchaseService purchases, ClaimsPrincipal user) => Answer(id, true, r, db, planning, purchases, user));
        app.MapPost("/purchase-requests/{id:int}/reject", (int id, DecisionNote r, ErpDb db, PlanningService planning, PurchaseService purchases, ClaimsPrincipal user) => Answer(id, false, r, db, planning, purchases, user));

        // Back to collecting quotes, for example when the supplier changed the price. It then has to be approved again.
        app.MapPost("/purchase-requests/{id:int}/reopen", async (int id, ErpDb db) =>
        {
            var request = await Load(db, id, RequestStatus.Waiting, RequestStatus.Approved);
            (request.Status, request.OfferId) = (RequestStatus.Open, null);
            await db.SaveChangesAsync();
        }).Requires(Permission.CreatePurchases);

        app.MapPost("/purchase-requests/{id:int}/order", async (int id, ErpDb db, PlanningService planning, PurchaseService purchases, ClaimsPrincipal user) =>
        {
            var request = await Load(db, id, RequestStatus.Approved);
            var offer = request.Offers.Single(o => o.Id == request.OfferId);
            if (offer.ValidUntil < planning.Today) throw new RuleException("offer_expired");
            var order = await purchases.Order(offer.SupplierId, offer.RouteId, request.Lines.OrderBy(l => l.Id).Select(l => new PurchaseRequestLine(l.ItemId, l.Quantity, Pegs(l))).ToList(), offer, user);
            (request.Status, request.PurchaseOrder) = (RequestStatus.Ordered, order);
            await db.SaveChangesAsync();
            return new { order.Id, order.Number };
        }).Requires(Permission.CreatePurchases);

        app.MapPost("/purchase-requests/{id:int}/cancel", async (int id, ErpDb db) =>
        {
            var request = await Load(db, id, RequestStatus.Open, RequestStatus.Waiting, RequestStatus.Approved);
            request.Status = RequestStatus.Cancelled;
            await db.SaveChangesAsync();
        }).RequiresOneOf(Permission.RequestPurchases, Permission.CreatePurchases);

        // The letter that asks a supplier for a quote.
        app.MapGet("/purchase-requests/{id:int}/document.{format}", async (int id, string format, int supplierId, string? lang, DocumentBuilder documents) =>
            SupplyEndpoints.File(await documents.QuoteRequest(id, supplierId, lang), format)).Requires(Permission.CreatePurchases);
    }

    private static async Task Answer(int id, bool yes, DecisionNote r, ErpDb db, PlanningService planning, PurchaseService purchases, ClaimsPrincipal user)
    {
        var request = await Load(db, id, RequestStatus.Waiting);
        // The amount that was submitted is the one that is approved, so a moving exchange rate does not take the decision away from anybody.
        var amount = request.Decisions.Where(d => d.Kind == DecisionKind.Submitted).OrderBy(d => d.Id).Last().AmountTry;
        if (await purchases.Limit(user) is { } limit && limit < amount) throw new RuleException("approval_limit");
        if (!yes && string.IsNullOrWhiteSpace(r.Note)) throw new RuleException("reason_missing");
        Decide(request, yes ? DecisionKind.Approved : DecisionKind.Rejected, amount, r.Note, planning, user);
        if (yes) request.Status = RequestStatus.Approved;
        else (request.Status, request.OfferId) = (RequestStatus.Open, null);
        await db.SaveChangesAsync();
    }

    private static void Decide(PurchaseRequest request, DecisionKind kind, decimal amount, string note, PlanningService planning, ClaimsPrincipal user) =>
        request.Decisions.Add(new PurchaseDecision { Kind = kind, At = planning.Now, By = user.DisplayName(), AmountTry = amount, Note = note.Trim() });

    private static List<Peg> Pegs(PurchaseRequestItem l) => JsonSerializer.Deserialize<List<Peg>>(l.For) ?? [];

    private static async Task<PurchaseRequest> Load(ErpDb db, int id, params RequestStatus[] allowed)
    {
        var request = await db.PurchaseRequests.Include(r => r.Lines).Include(r => r.Offers).ThenInclude(o => o.Lines).Include(r => r.Decisions).AsSplitQuery().SingleOrDefaultAsync(r => r.Id == id) ?? throw new NotFoundException();
        return allowed.Contains(request.Status) ? request : throw new RuleException("request_state");
    }

    private static async Task Fill(PurchaseRequest request, RequestInput r, ErpDb db)
    {
        var ids = r.Lines.Select(l => l.ItemId).Distinct().ToList();
        var items = await db.Items.Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        if (ids.Count == 0 || ids.Count != r.Lines.Count || items.Count != ids.Count || r.Lines.Any(l => l.Quantity <= 0 || items[l.ItemId].Type != ItemType.Buy || items[l.ItemId].WholeUnits && l.Quantity % 1 != 0)) throw new RuleException("purchase_invalid");
        (request.NeededBy, request.Reason) = (r.NeededBy, r.Reason.Trim());
        request.Lines.Clear();
        request.Lines.AddRange(r.Lines.Select(l => new PurchaseRequestItem { ItemId = l.ItemId, Quantity = l.Quantity, For = JsonSerializer.Serialize(l.For) }));
    }

    private static async Task FillOffer(SupplierOffer offer, OfferInput r, PurchaseRequest request, PurchaseService purchases)
    {
        await purchases.Route(r.SupplierId, r.RouteId);
        var currency = r.Currency.Trim().ToUpperInvariant();
        if (currency.Length != 3 || r.LeadTimeDays is < 0 or > 1000 || r.Lines.Count != request.Lines.Count
            || request.Lines.Any(l => r.Lines.SingleOrDefault(x => x.ItemId == l.ItemId) is not { } x || x.Quantity < l.Quantity || x.UnitPrice <= 0)) throw new RuleException("offer_invalid");
        if (request.Offers.Any(o => o != offer && o.RouteId == r.RouteId)) throw new RuleException("offer_duplicate");
        (offer.SupplierId, offer.RouteId, offer.Currency, offer.LeadTimeDays, offer.ValidUntil, offer.Note) = (r.SupplierId, r.RouteId, currency, r.LeadTimeDays, r.ValidUntil, r.Note.Trim());
        offer.Lines.Clear();
        offer.Lines.AddRange(r.Lines.Select(l => new SupplierOfferLine { ItemId = l.ItemId, Quantity = l.Quantity, UnitPrice = l.UnitPrice }));
    }
}
