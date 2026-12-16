using System.Globalization;
using FinanceOs.Domain.Banking;

namespace FinanceOs.Application.Banking;

/// <summary>
/// Pure read-model builder: turns raw bank movements into the Card view (monthly in and out, categories,
/// recurring payments, charges, balance over time) plus plain-language insights. No I/O, so every rule here
/// is unit-testable with hand-made transactions.
/// </summary>
public static class CashflowAnalyzer
{
    private const int MaxBalancePoints = 240;
    private const decimal RecurringTolerance = 0.12m;
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    public static CashflowDto Analyze(IReadOnlyList<BankTransaction> rows, IReadOnlyList<Account> accounts, Guid? accountId,
        DateOnly? from, DateOnly? to, string currency)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(accounts);
        var names = accounts.ToDictionary(a => a.Id, a => a.Name);
        var sym = currency == "USD" ? "$" : "₦";
        var ordered = rows.OrderBy(r => r.PostedOn).ThenBy(r => r.Id).ToList();
        var external = ordered.Where(r => r.Category != SpendCategory.Self).ToList();

        var totalIn = external.Where(r => r.Amount > 0).Sum(r => r.Amount);
        var totalOut = -external.Where(r => r.Amount < 0).Sum(r => r.Amount);
        var invested = Out(external, SpendCategory.Investing);
        var fees = Out(external, SpendCategory.Fees);
        var moved = -ordered.Where(r => r.Category == SpendCategory.Self && r.Amount < 0).Sum(r => r.Amount);
        var spending = totalOut - invested;

        var dataFrom = ordered.Count > 0 ? ordered[0].PostedOn : (DateOnly?)null;
        var dataTo = ordered.Count > 0 ? ordered[^1].PostedOn : (DateOnly?)null;
        var monthKeys = MonthsBetween(dataFrom, dataTo);
        var series = BalanceSeries(ordered);
        var months = monthKeys.Select(m => Month(m, ordered, external, series)).ToList();
        var monthCount = Math.Max(1, months.Count(m => m.HasData));
        var savingsRate = totalIn > 0 ? decimal.Round((totalIn - spending) / totalIn * 100, 1) : 0;

        var totals = new CashflowTotalsDto(
            totalIn, totalOut, totalIn - totalOut, spending, invested, fees, moved, savingsRate,
            decimal.Round(spending / monthCount, 2), ordered.Count, monthCount);

        var categories = Categories(external, totalIn, totalOut, months.Where(m => m.HasData).Select(m => m.Month).ToList());
        var recurring = Recurring(ordered, dataTo);
        var payees = Top(external.Where(r => r.Amount < 0 && r.Category != SpendCategory.Fees), 8);
        var payers = Top(external.Where(r => r.Amount > 0), 6);
        var feeDto = Fees(external);
        var largest = external.Where(r => r.Amount < 0).OrderBy(r => r.Amount).Take(6)
            .Select(r => Wire.ToDto(r, names.GetValueOrDefault(r.AccountId, ""))).ToList();
        var weekday = Weekday(external);
        var balance = Downsample(series);

        var insights = Insights(totals, months, categories, recurring, feeDto, weekday, external, series, sym);
        return new CashflowDto(currency, accountId, from, to, dataFrom, dataTo, totals, months, categories, recurring, payees, payers,
            feeDto, largest, balance, weekday, insights);
    }

    // ------------------------------------------------------------------ building blocks

    private static decimal Out(IEnumerable<BankTransaction> rows, SpendCategory c) =>
        -rows.Where(r => r.Amount < 0 && r.Category == c).Sum(r => r.Amount);

    private static bool IsSpending(BankTransaction r) =>
        r.Amount < 0 && r.Category is not SpendCategory.Self and not SpendCategory.Investing;

    private static string MonthKey(DateOnly d) => d.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>Every calendar month from first to last, including empty ones, so charts show gaps honestly.</summary>
    private static List<string> MonthsBetween(DateOnly? from, DateOnly? to)
    {
        var list = new List<string>();
        if (from is not { } f || to is not { } t) return list;
        for (var m = new DateOnly(f.Year, f.Month, 1); m <= t; m = m.AddMonths(1)) list.Add(MonthKey(m));
        return list;
    }

    private static MonthFlowDto Month(string key, List<BankTransaction> all, List<BankTransaction> external, List<BalancePointDto> series)
    {
        var hasData = all.Any(r => MonthKey(r.PostedOn) == key);
        var rows = external.Where(r => MonthKey(r.PostedOn) == key).ToList();
        var inflow = rows.Where(r => r.Amount > 0).Sum(r => r.Amount);
        var outflow = -rows.Where(r => r.Amount < 0).Sum(r => r.Amount);
        var spend = -rows.Where(IsSpending).Sum(r => r.Amount);
        var start = DateOnly.ParseExact(key + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var end = start.AddMonths(1).AddDays(-1);
        var closing = series.LastOrDefault(p => p.On <= end);
        return new MonthFlowDto(key, inflow, outflow, spend, inflow - outflow, closing?.Value, hasData);
    }

    /// <summary>
    /// End-of-day balance summed across accounts. Each account starts from the balance before its first row
    /// (balance minus amount) and carries its last balance forward. Accounts without running balances are left out.
    /// </summary>
    private static List<BalancePointDto> BalanceSeries(List<BankTransaction> ordered)
    {
        var perAccount = ordered.Where(r => r.Balance.HasValue).GroupBy(r => r.AccountId)
            .ToDictionary(g => g.Key, g => g.ToList());
        if (perAccount.Count == 0) return [];

        var days = perAccount.Values.SelectMany(l => l.Select(r => r.PostedOn)).Distinct().Order().ToList();
        var cursor = perAccount.ToDictionary(kv => kv.Key, _ => -1);
        var points = new List<BalancePointDto>(days.Count);
        foreach (var day in days)
        {
            decimal total = 0;
            foreach (var (id, list) in perAccount)
            {
                var i = cursor[id];
                while (i + 1 < list.Count && list[i + 1].PostedOn <= day) i++;
                cursor[id] = i;
                total += i >= 0 ? list[i].Balance!.Value : list[0].Balance!.Value - list[0].Amount;
            }

            points.Add(new BalancePointDto(day, total));
        }

        return points;
    }

    private static List<BalancePointDto> Downsample(List<BalancePointDto> points)
    {
        if (points.Count <= MaxBalancePoints) return points;
        var step = (double)points.Count / MaxBalancePoints;
        var result = new List<BalancePointDto>(MaxBalancePoints);
        for (var b = 1; b <= MaxBalancePoints; b++) result.Add(points[Math.Min(points.Count - 1, (int)Math.Ceiling(b * step) - 1)]);
        return result;
    }

    private static List<CategoryFlowDto> Categories(List<BankTransaction> external, decimal totalIn, decimal totalOut, List<string> months)
    {
        var last = months.Count > 0 ? months[^1] : null;
        var prior = last is null ? [] : months.Where(m => string.CompareOrdinal(m, last) < 0 && string.CompareOrdinal(m, ShiftMonth(last, -6)) >= 0).TakeLast(3).ToList();
        return external
            .GroupBy(r => (r.Category, Credit: r.Amount > 0))
            .Select(g =>
            {
                var amount = Math.Abs(g.Sum(r => r.Amount));
                var whole = g.Key.Credit ? totalIn : totalOut;
                var lastMonth = Math.Abs(g.Where(r => MonthKey(r.PostedOn) == last).Sum(r => r.Amount));
                var priorAvg = prior.Count == 0 ? 0 : Math.Abs(g.Where(r => prior.Contains(MonthKey(r.PostedOn))).Sum(r => r.Amount)) / prior.Count;
                return new CategoryFlowDto(Wire.Key(g.Key.Category), g.Key.Credit ? "in" : "out", amount, g.Count(),
                    whole == 0 ? 0 : decimal.Round(amount / whole * 100, 1), lastMonth, decimal.Round(priorAvg, 2));
            })
            .OrderBy(c => c.Direction == "in" ? 1 : 0)
            .ThenByDescending(c => c.Amount)
            .ToList();
    }

    /// <summary>
    /// A payment is recurring when the same counterparty is paid a similar amount (within 12% of the typical
    /// amount) at least three times, on a steady weekly, fortnightly, monthly or quarterly rhythm.
    /// </summary>
    private static List<RecurringDto> Recurring(List<BankTransaction> ordered, DateOnly? dataTo)
    {
        var result = new List<RecurringDto>();
        if (dataTo is not { } end) return result;

        var groups = ordered
            .Where(r => r.Amount < 0 && r.Category != SpendCategory.Fees)
            .GroupBy(r => Categoriser.Key(r.Counterparty))
            .Where(g => g.Key.Length >= 3 && !Unnamed.Contains(g.Key) && g.Count() >= 3);

        foreach (var g in groups)
        {
            var amounts = g.Select(r => -r.Amount).Order().ToList();
            var typical = amounts[amounts.Count / 2];
            var members = g.Where(r => Math.Abs(-r.Amount - typical) <= typical * RecurringTolerance).OrderBy(r => r.PostedOn).ToList();
            if (members.Count < 3) continue;

            var gaps = members.Zip(members.Skip(1), (a, b) => b.PostedOn.DayNumber - a.PostedOn.DayNumber).Where(d => d > 0).Order().ToList();
            if (gaps.Count < 2) continue;
            var gap = gaps[gaps.Count / 2];
            var (cadence, perMonth) = gap switch
            {
                >= 5 and <= 9 => ("weekly", 52m / 12),
                >= 12 and <= 17 => ("fortnightly", 26m / 12),
                >= 26 and <= 35 => ("monthly", 1m),
                >= 85 and <= 100 => ("quarterly", 1m / 3),
                _ => (string.Empty, 0m),
            };
            if (cadence.Length == 0) continue;
            var steady = gaps.Count(d => Math.Abs(d - gap) <= gap * 0.4) >= Math.Ceiling(gaps.Count * 0.6);
            if (!steady) continue;

            var avg = decimal.Round(members.Average(r => -r.Amount), 2);
            var lastOn = members[^1].PostedOn;
            var name = g.GroupBy(r => r.Counterparty).OrderByDescending(x => x.Count()).First().Key;
            var category = g.GroupBy(r => r.Category).OrderByDescending(x => x.Count()).First().Key;
            result.Add(new RecurringDto(name, Wire.Key(category), avg, cadence, decimal.Round(avg * perMonth, 2), members.Count, lastOn,
                lastOn.AddDays(gap), end.DayNumber - lastOn.DayNumber <= gap * 2 + 3));
        }

        return result.OrderByDescending(r => r.Active).ThenByDescending(r => r.MonthlyCost).Take(12).ToList();
    }

    // Labels the reader uses when a terminal printed no merchant: real money, but not a nameable payee.
    private static readonly HashSet<string> Unnamed = new(StringComparer.Ordinal) { "CARD PAYMENT", "ONLINE PAYMENT" };

    private static List<CounterpartyDto> Top(IEnumerable<BankTransaction> rows, int take) =>
        rows.GroupBy(r => Categoriser.Key(r.Counterparty))
            .Where(g => g.Key.Length > 0 && !Unnamed.Contains(g.Key))
            .Select(g => new CounterpartyDto(
                g.GroupBy(r => r.Counterparty).OrderByDescending(x => x.Count()).First().Key,
                Wire.Key(g.GroupBy(r => r.Category).OrderByDescending(x => x.Count()).First().Key),
                Math.Abs(g.Sum(r => r.Amount)),
                g.Count()))
            .OrderByDescending(c => c.Amount)
            .Take(take)
            .ToList();

    private static FeesDto Fees(List<BankTransaction> external)
    {
        var rows = external.Where(r => r.Amount < 0 && r.Category == SpendCategory.Fees).ToList();
        var breakdown = rows.GroupBy(r => FeeLabel(r.Narration))
            .Select(g => new FeeLineDto(g.Key, -g.Sum(r => r.Amount), g.Count()))
            .OrderByDescending(f => f.Amount)
            .ToList();
        return new FeesDto(-rows.Sum(r => r.Amount), rows.Count, breakdown);
    }

    private static string FeeLabel(string narration)
    {
        var n = narration.ToUpperInvariant();
        if (n.Contains("STAMP DUTY", StringComparison.Ordinal)) return "Stamp duty";
        if (n.Contains("SMS", StringComparison.Ordinal)) return "SMS alerts";
        if (n.Contains("MAINT", StringComparison.Ordinal)) return "Account maintenance";
        if (n.Contains("LEVY", StringComparison.Ordinal) || n.Contains("EMTL", StringComparison.Ordinal)) return "Transfer levy";
        if (n.Contains("VAT", StringComparison.Ordinal)) return "VAT";
        if (n.Contains("CARD", StringComparison.Ordinal)) return "Card fees";
        return "Other charges";
    }

    /// <summary>Spending by weekday, Monday first.</summary>
    private static decimal[] Weekday(List<BankTransaction> external)
    {
        var days = new decimal[7];
        foreach (var r in external.Where(IsSpending)) days[((int)r.PostedOn.DayOfWeek + 6) % 7] -= r.Amount;
        return days;
    }

    // ------------------------------------------------------------------ insights

    private static List<InsightDto> Insights(CashflowTotalsDto totals, List<MonthFlowDto> months, List<CategoryFlowDto> categories,
        List<RecurringDto> recurring, FeesDto fees, decimal[] weekday, List<BankTransaction> external, List<BalancePointDto> series, string sym)
    {
        var list = new List<InsightDto>();
        if (totals.Transactions == 0)
        {
            list.Add(new InsightDto("info", "No transactions yet", "Import a bank statement to see where your money goes."));
            return list;
        }

        string M(decimal v) => sym + Math.Round(v, 0).ToString("N0", En);
        var data = months.Where(m => m.HasData).ToList(); // months with no statement are not "₦0 months"
        var lastKey = data.Count > 0 ? data[^1].Month : null;
        // Compare only with the six months before the latest one: a statement from a year ago is not "usual".
        var recentPrior = lastKey is null ? [] : data.Where(m => string.CompareOrdinal(m.Month, lastKey) < 0
            && string.CompareOrdinal(m.Month, ShiftMonth(lastKey, -6)) >= 0).TakeLast(3).ToList();

        // 1. This month against the recent norm
        if (recentPrior.Count >= 1)
        {
            var last = data[^1];
            var prior = recentPrior;
            var avg = prior.Average(m => m.Spending);
            if (avg > 0)
            {
                var change = (last.Spending - avg) / avg * 100;
                var label = MonthLabel(last.Month);
                var tone = change > 15 ? "warn" : change < -10 ? "good" : "info";
                var body = Math.Abs(change) < 3
                    ? $"Spending in {label} was {M(last.Spending)}, in line with your recent average of {M(avg)}."
                    : $"Spending in {label} was {M(last.Spending)}, {Math.Abs(change):0}% {(change > 0 ? "above" : "below")} your average of {M(avg)} across the {prior.Count} month{(prior.Count == 1 ? "" : "s")} of statements before it.";
                list.Add(new InsightDto(tone, change > 15 ? "Spending is up" : change < -10 ? "Spending is down" : "Spending is steady", body));
            }
        }

        // 2. The category that moved most
        var mover = categories
            .Where(c => recentPrior.Count > 0 && c.Direction == "out" && c.Key is not "self" and not "investing" and not "fees" && c.PriorAvg > 0 && c.LastMonth >= 5_000)
            .Select(c => (c, change: (c.LastMonth - c.PriorAvg) / c.PriorAvg * 100))
            .Where(x => x.change >= 25)
            .OrderByDescending(x => x.c.LastMonth - x.c.PriorAvg)
            .FirstOrDefault();
        if (mover.c is { } cat)
        {
            var size = mover.change >= 300 ? $"about {cat.LastMonth / cat.PriorAvg:0} times your usual" : $"up {mover.change:0}% on your usual";
            var key = cat.Key;
            var top = external.Where(r => r.Amount < 0 && Wire.Key(r.Category) == key && MonthKey(r.PostedOn) == lastKey).MinBy(r => r.Amount);
            var why = top is null ? "" : $" The biggest was {M(-top.Amount)} to {top.Counterparty}.";
            list.Add(new InsightDto("warn", $"{Label(cat.Key)} jumped",
                $"{Label(cat.Key)} came to {M(cat.LastMonth)} in {MonthLabel(lastKey!)}, {size} {M(cat.PriorAvg)} a month.{why}"));
        }

        // 3. Keep rate
        if (totals.In > 0)
        {
            // An ordinary keep rate is already the headline figure; only call it out when it is worth praising.
            if (totals.SavingsRatePct >= 20)
            {
                list.Add(new InsightDto("good", "What you kept",
                    $"You kept {totals.SavingsRatePct:0}% of the {M(totals.In)} that came in, after {M(totals.Spending)} of spending" +
                    (totals.Invested > 0 ? $" and {M(totals.Invested)} sent to investments." : ".")));
            }
            else if (totals.SavingsRatePct < 0)
            {
                list.Add(new InsightDto("warn", "Spending outran income",
                    $"You spent {M(totals.Spending - totals.In)} more than came in over this period."));
            }
        }

        // 4. Runway
        if (series.Count > 0 && totals.AvgMonthlySpending > 0)
        {
            var balance = series[^1].Value;
            var window = recentPrior.Append(data[^1]).ToList();
            var recent = window.Count >= 2 ? window.Average(m => m.Spending) : totals.AvgMonthlySpending;
            if (recent > 0 && balance > 0)
            {
                var runway = balance / recent;
                list.Add(new InsightDto(runway >= 6 ? "good" : runway < 2 ? "warn" : "info", "Runway",
                    $"Your balance of {M(balance)} covers about {runway:0.0} months at your recent pace of {M(recent)} a month."));
            }
        }

        // 5. Recurring commitments
        var active = recurring.Where(r => r.Active).ToList();
        if (active.Count > 0)
        {
            var top = active[0];
            list.Add(new InsightDto("info", "Regular payments",
                $"{active.Count} regular payment{(active.Count == 1 ? "" : "s")} add up to about {M(active.Sum(r => r.MonthlyCost))} a month. " +
                $"The largest is {top.Counterparty}, {M(top.Amount)} {top.Cadence}."));
        }

        // 6. Bank charges
        if (fees.Count > 0)
        {
            var parts = string.Join(", ", fees.Breakdown.Take(3).Select(f => $"{LowerFirst(f.Label)} {M(f.Amount)}"));
            var share = totals.Out > 0 ? fees.Total / totals.Out * 100 : 0;
            list.Add(new InsightDto(share > 1 ? "warn" : "info", "Bank charges",
                $"Charges took {M(fees.Total)} across {fees.Count} deductions ({parts})."));
        }

        // 7. Busiest day
        var spendTotal = weekday.Sum();
        if (spendTotal > 0)
        {
            var maxIdx = Array.IndexOf(weekday, weekday.Max());
            var share = weekday[maxIdx] / spendTotal * 100;
            if (share >= 25)
            {
                var dayName = ((DayOfWeek)((maxIdx + 1) % 7)).ToString();
                list.Add(new InsightDto("info", "Busiest day", $"{share:0}% of your spending happens on {dayName}s."));
            }
        }

        // 8. Largest single payment
        var biggest = external.Where(r => r.Amount < 0 && r.Category != SpendCategory.Investing).MinBy(r => r.Amount);
        if (biggest is not null)
        {
            list.Add(new InsightDto("info", "Biggest payment",
                $"{M(-biggest.Amount)} to {(biggest.Counterparty.Length > 0 ? biggest.Counterparty : "an unnamed payee")} on {biggest.PostedOn.ToString("d MMM yyyy", En)}."));
        }

        return list.OrderBy(i => i.Tone switch { "warn" => 0, "good" => 1, _ => 2 }).Take(6).ToList();
    }

    /// <summary>"Stamp duty" → "stamp duty" mid-sentence, but "SMS alerts" keeps its acronym.</summary>
    private static string LowerFirst(string s) =>
        s.Length > 1 && char.IsUpper(s[0]) && !char.IsUpper(s[1]) ? char.ToLowerInvariant(s[0]) + s[1..] : s;

    private static string ShiftMonth(string key, int months) =>
        DateOnly.ParseExact(key + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture).AddMonths(months).ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private static string MonthLabel(string key) =>
        DateOnly.ParseExact(key + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("MMMM yyyy", En);

    public static string Label(string key) => key switch
    {
        "food" => "Food",
        "transport" => "Transport",
        "airtime" => "Airtime and data",
        "bills" => "Bills and subscriptions",
        "shopping" => "Shopping",
        "school" => "School",
        "giving" => "Giving",
        "investing" => "Investing",
        "fees" => "Bank charges",
        "cash" => "Cash withdrawals",
        "transfer" => "Transfers",
        "self" => "Between your accounts",
        "income" => "Income",
        "dividends" => "Dividends and interest",
        "refund" => "Refunds",
        _ => "Other",
    };
}
