namespace Erp.Core;

/// <summary>One line of a journal entry.</summary>
/// <param name="Amount">In TRY. Debit (borç) is positive, credit (alacak) negative.</param>
/// <param name="CurrencyAmount">The same in the original currency. Zero for TRY.</param>
public sealed record Posting(string Account, decimal Amount, string Currency = "TRY", decimal CurrencyAmount = 0, int? CustomerId = null, int? SupplierId = null)
{
    /// <summary>The three digits of the uniform chart of accounts, without our own sub-account.</summary>
    public string Main => Account[..3];
}

/// <summary>What the goods in the house are worth, in TRY.</summary>
/// <param name="Unfinished">Made parts that go into other products, and jobs that are not finished.</param>
public sealed record StockWorth(decimal Materials, decimal Unfinished, decimal Finished);

public sealed record ClosingEntry(string Kind, DateOnly Date, IReadOnlyList<Posting> Lines);

/// <summary>
/// The entries at the end of a month under the uniform chart of accounts (7/A). Stock is counted from the records, so what the ledger has above that was used or sold.
/// </summary>
public static class MonthClosing
{
    /// <summary>Cost account, its reflection account, and where the cost ends up.</summary>
    private static readonly (string Cost, string Reflection, string Target)[] IntoProduction = [("710", "711", "151"), ("720", "721", "151"), ("730", "731", "151")];
    private static readonly (string Cost, string Reflection, string Target)[] IntoResult = [("740", "741", "622"), ("750", "751", "630"), ("760", "761", "631"), ("770", "771", "632"), ("780", "781", "660")];

    /// <param name="ledger">Every line up to <paramref name="end"/>, not only those of the month.</param>
    /// <param name="rates">TRY for one unit, on the last day.</param>
    public static List<ClosingEntry> Entries(IEnumerable<Posting> ledger, DateOnly end, StockWorth stock, IReadOnlyDictionary<string, decimal> rates)
    {
        var lines = ledger.ToList();
        var result = new List<ClosingEntry>();
        void Add(string kind, IEnumerable<Posting> entry, DateOnly? date = null)
        {
            var merged = entry.GroupBy(l => (l.Account, l.Currency, l.CustomerId, l.SupplierId)).Select(g => g.First() with { Amount = g.Sum(l => l.Amount), CurrencyAmount = g.Sum(l => l.CurrencyAmount) }).Where(l => l.Amount != 0 || l.CurrencyAmount != 0).ToList();
            if (merged.Count == 0) return;
            result.Add(new(kind, date ?? end, merged));
            lines.AddRange(merged);
        }
        decimal Balance(string main) => lines.Where(l => l.Main == main).Sum(l => l.Amount);
        static Posting[] Move(string from, string to, decimal amount) => [new(to, amount), new(from, -amount)];

        Add("Materials", Move("150", "710", Balance("150") - stock.Materials));
        Add("ProductionCost", IntoProduction.SelectMany(a => Move(a.Reflection, a.Target, Balance(a.Cost) + Balance(a.Reflection))).ToList());
        Add("FinishedGoods", Move("151", "152", Balance("151") - stock.Unfinished));
        Add("CostOfSales", Move("152", "620", Balance("152") - stock.Finished));
        Add("Expenses", IntoResult.SelectMany(a => Move(a.Reflection, a.Target, Balance(a.Cost) + Balance(a.Reflection))).ToList());

        // Money, claims and debts in another currency are worth something else today. What was already settled at another rate is caught here too.
        Add("CurrencyDifference", lines.Where(l => l.Currency != "TRY").GroupBy(l => (l.Account, l.Currency, l.CustomerId, l.SupplierId)).ToList().SelectMany(g =>
        {
            var difference = Math.Round(g.Sum(l => l.CurrencyAmount) * rates[g.Key.Currency], 2) - g.Sum(l => l.Amount);
            return new Posting[] { new(g.Key.Account, difference, g.Key.Currency, 0, g.Key.CustomerId, g.Key.SupplierId), new(difference > 0 ? "646" : "656", -difference) };
        }).ToList());

        // KDV charged less KDV paid: the rest is owed to the tax office or carried to the next month.
        var vat = lines.Where(l => l.Main is "190" or "191" or "391").ToList();
        var rest = vat.Sum(l => l.Amount);
        Add("Vat", vat.Select(l => new Posting(l.Account, -l.Amount)).Append(new(rest > 0 ? "190" : "360", rest)).ToList());

        // A customer we owe is no negative claim but an advance. Turned back the next day, so that the customer keeps one account.
        var advances = lines.Where(l => l.Main is "120" or "320").GroupBy(l => (l.Account, l.Currency, l.CustomerId, l.SupplierId)).Select(g => new Posting(g.Key.Account, g.Sum(l => l.Amount), g.Key.Currency, g.Sum(l => l.CurrencyAmount), g.Key.CustomerId, g.Key.SupplierId))
            .Where(l => l.Main == "120" ? l.Amount < 0 : l.Amount > 0).SelectMany(l => new[] { Negate(l), l with { Account = l.Main == "120" ? "340" : "159" } }).ToList();
        Add("Advances", advances);
        Add("AdvancesBack", advances.Select(Negate).ToList(), end.AddDays(1));
        return result;
    }

    public static Posting Negate(Posting l) => l with { Amount = -l.Amount, CurrencyAmount = -l.CurrencyAmount };
}
