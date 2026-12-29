namespace ClaudeUsage.ExtensionApp;

// How the longer limit (usually a week) was used up so far, and where that leads.
// The account only reports today's percentage, so its history is an estimate: the
// percentage is spread over the window the way the logged cost was.
//
// X runs from 0 (the window started) to 1 (it resets).
public sealed record UsagePace(double Elapsed, double Pct, IReadOnlyList<(double X, double Pct)> Points,
    DateTimeOffset? FullAt, double? PctAtReset)
{
    // Projections from the first hours of a window swing wildly, so there is none yet.
    private const double MinElapsed = 0.05;

    public double Ahead => Pct - Elapsed * 100;

    // Null when the plan reports no such limit, or not when it resets.
    public static UsagePace? From(PlanLimits limits, IEnumerable<Bucket> buckets, DateTimeOffset now)
    {
        if (!limits.HasWeek || limits.WeekResets is not { } reset) return null;
        var window = TimeSpan.FromDays(limits.WeekDays);
        var start = reset - window;
        double X(DateTimeOffset t) => Math.Clamp((t - start) / window, 0, 1);
        var elapsed = X(now);

        var used = buckets
            .Select(b => (At: new DateTimeOffset(DateTime.SpecifyKind(b.StartUtc, DateTimeKind.Utc)), b.Totals))
            .Where(b => b.At >= start && b.At <= now)
            .GroupBy(b => b.At).OrderBy(g => g.Key)
            .Select(g => (At: g.Key, Cost: g.Sum(b => b.Totals.Cost), Tokens: (double)g.Sum(b => b.Totals.Headline(false))))
            .ToList();
        var byCost = used.Sum(u => u.Cost) > 0;
        var total = used.Sum(u => byCost ? u.Cost : u.Tokens);

        var points = new List<(double, double)> { (0, 0) };
        if (total > 0)
        {
            double sum = 0;
            foreach (var u in used)
            {
                points.Add((X(u.At), sum / total * limits.WeekPct)); // flat while idle
                sum += byCost ? u.Cost : u.Tokens;
                points.Add((Math.Min(elapsed, X(u.At.AddMinutes(15))), sum / total * limits.WeekPct));
            }
        }
        points.Add((elapsed, limits.WeekPct));

        DateTimeOffset? full = null;
        double? atReset = null;
        if (now < reset && elapsed >= MinElapsed && limits.WeekPct < 100)
        {
            atReset = limits.WeekPct / elapsed;
            if (atReset > 100) full = start + window * (100 / atReset.Value);
        }
        return new UsagePace(elapsed, limits.WeekPct, points, full, atReset);
    }
}
