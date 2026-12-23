using Erp.Core;

namespace Erp.Tests;

public class BookkeepingTests
{
    private static readonly DateOnly End = new(2027, 1, 31);
    private static readonly Dictionary<string, decimal> Rates = new() { ["TRY"] = 1, ["EUR"] = 50 };

    private static List<ClosingEntry> Close(StockWorth stock, params Posting[] ledger) => MonthClosing.Entries(ledger, End, stock, Rates);
    private static decimal Of(IEnumerable<Posting> lines, string account) => lines.Where(l => l.Account == account).Sum(l => l.Amount);

    [Fact]
    public void Cost_of_sales_is_what_the_stock_no_longer_holds()
    {
        // 1000 of materials with 300 left, 400 wages and 100 overhead: 1200 went into production. 150 is unfinished and 250 is finished but unsold, so 800 was sold.
        Posting[] ledger = [new("150", 1000), new("720", 400), new("730", 100), new("770.01", 90), new("102", -1590)];
        var all = ledger.Concat(Close(new(300, 150, 250), ledger).SelectMany(e => e.Lines)).ToList();
        Assert.Equal((300, 150, 250, 800), (Of(all, "150"), Of(all, "151"), Of(all, "152"), Of(all, "620")));
        Assert.Equal((90, 0), (Of(all, "632"), Of(all, "770.01") + Of(all, "771")));
        // A second closing on the same day finds nothing left to do.
        Assert.Empty(Close(new(300, 150, 250), [.. all]));
    }

    [Fact]
    public void Currency_is_valued_on_the_last_day_and_settled_accounts_leave_no_rest()
    {
        // 100 EUR sold at 45 and still open; another customer bought at 45 and paid at 48.
        Posting[] ledger = [new("120", 4500, "EUR", 100, 1), new("600", -4500), new("120", 4500, "EUR", 100, 2), new("600", -4500), new("102", 4800, "EUR", 100), new("120", -4800, "EUR", -100, 2)];
        var lines = Close(new(0, 0, 0), ledger).Single(e => e.Kind == "CurrencyDifference").Lines;
        Assert.Equal(500, lines.Single(l => l.CustomerId == 1).Amount);
        Assert.Equal(300, lines.Single(l => l.CustomerId == 2).Amount);
        Assert.Equal((200, -1000), (Of(lines, "102"), Of(lines, "646")));
        Assert.All(lines, l => Assert.Equal(0, l.CurrencyAmount));
    }

    [Theory]
    [InlineData(180, 200, "360", -20)] // more charged than paid: owed to the tax office
    [InlineData(200, 150, "190", 50)] // the other way round: carried to the next month
    public void Vat_is_owed_or_carried_forward(decimal paid, decimal charged, string account, decimal expected)
    {
        var lines = Close(new(0, 0, 0), new("191", paid), new("391", -charged), new("102", charged - paid)).Single(e => e.Kind == "Vat").Lines;
        Assert.Equal(expected, Of(lines, account));
        Assert.Equal((-paid, charged), (Of(lines, "191"), Of(lines, "391")));
    }

    [Fact]
    public void Money_received_ahead_is_shown_as_an_advance_for_one_day()
    {
        var entries = Close(new(0, 0, 0), new("120", -700, CustomerId: 1), new("120", 200, CustomerId: 2), new("320", 60, SupplierId: 3), new("102", 440));
        var advances = entries.Single(e => e.Kind == "Advances").Lines;
        Assert.Equal((700, -700, -60, 60), (Of(advances, "120"), Of(advances, "340"), Of(advances, "320"), Of(advances, "159")));
        var back = entries.Single(e => e.Kind == "AdvancesBack");
        Assert.Equal(End.AddDays(1), back.Date);
        Assert.Equal(-700, Of(back.Lines, "120"));
    }
}
