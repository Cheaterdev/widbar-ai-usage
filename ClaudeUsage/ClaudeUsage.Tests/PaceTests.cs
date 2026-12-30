using ClaudeUsage.ExtensionApp;
using Xunit;

namespace ClaudeUsage.Tests;

public sealed class PaceTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static PlanLimits Week(double pct, int days = 7) => new(0, null, pct, Start.AddDays(days), WeekDays: days);

    private static Bucket B(double day, double cost, long tokens = 1) =>
        new(Start.AddDays(day).UtcDateTime, "m", new Totals(tokens, 0, 0, 0, cost), 1);

    [Fact]
    public void Using_too_fast_shows_when_it_runs_out()
    {
        var p = UsagePace.From(Week(75), [], Start.AddDays(3.5))!;
        Assert.Equal(0.5, p.Elapsed, 9);
        Assert.Equal(25, p.Ahead, 9);
        Assert.Equal(150, p.PctAtReset!.Value, 9);
        Assert.Equal(7 / 1.5, (p.FullAt!.Value - Start).TotalDays, 6);
    }

    [Fact]
    public void Using_slowly_never_runs_out()
    {
        var p = UsagePace.From(Week(20), [], Start.AddDays(3.5))!;
        Assert.Equal(40, p.PctAtReset!.Value, 9);
        Assert.Null(p.FullAt);
    }

    [Fact]
    public void No_projection_in_the_first_hours_or_when_full()
    {
        Assert.Null(UsagePace.From(Week(10), [], Start.AddHours(8))!.PctAtReset);
        Assert.NotNull(UsagePace.From(Week(10), [], Start.AddHours(9))!.PctAtReset);
        Assert.Null(UsagePace.From(Week(100), [], Start.AddDays(3))!.PctAtReset);
    }

    [Fact]
    public void History_follows_the_logged_cost()
    {
        var p = UsagePace.From(Week(40), [B(2, 3), B(1, 1), B(-1, 100)], Start.AddDays(3.5))!; // the last one is from the week before
        Assert.Equal((0, 0), p.Points[0]);
        Assert.Equal((0.5, 40), p.Points[^1]);
        Assert.Contains(p.Points, x => Math.Abs(x.X - 2 / 7d) < 1e-9 && Math.Abs(x.Pct - 10) < 1e-9);
        Assert.Equal(p.Points.OrderBy(x => x.X).ThenBy(x => x.Pct), p.Points);
    }

    [Fact]
    public void Falls_back_to_tokens_without_prices()
    {
        var p = UsagePace.From(Week(40), [B(1, 0, 100), B(2, 0, 300)], Start.AddDays(3.5))!;
        Assert.Contains(p.Points, x => Math.Abs(x.X - 2 / 7d) < 1e-9 && Math.Abs(x.Pct - 10) < 1e-9);
    }

    [Fact]
    public void Works_for_a_30_day_limit() =>
        Assert.Equal(0.5, UsagePace.From(Week(10, 30), [], Start.AddDays(15))!.Elapsed, 9);

    [Fact]
    public void Nothing_without_a_limit_or_reset_time()
    {
        Assert.Null(UsagePace.From(new PlanLimits(1, null, 0, null, HasWeek: false), [], Start));
        Assert.Null(UsagePace.From(new PlanLimits(1, null, 5, null), [], Start));
    }
}
