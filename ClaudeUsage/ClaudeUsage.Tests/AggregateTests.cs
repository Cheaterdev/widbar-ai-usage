using ClaudeUsage.ExtensionApp;
using Xunit;

namespace ClaudeUsage.Tests;

public sealed class AggregateTests
{
    private static Bucket B(double hoursAgo, long tokens, string model = "m", string source = "PC", double cost = 0) =>
        new(DateTime.UtcNow.AddHours(-hoursAgo), model, new Totals(tokens, 0, 0, 0, cost), 1, source);

    [Fact]
    public void Splits_usage_into_periods()
    {
        var s = UsageReader.Aggregate([B(0, 1), B(6, 10), B(24 * 3, 100), B(24 * 20, 1000), B(24 * 31, 10000)], null);
        Assert.Equal(1, s.Last5Hours.Input);
        Assert.Equal(111, s.Last7Days.Input);
        Assert.Equal(1111, s.Last30Days.Input);
        Assert.Equal(4, s.Messages30);
        Assert.Equal(7, s.Daily7.Count);
        Assert.Equal(111, s.Daily7.Sum(d => d.Totals.Input));
        Assert.Equal(s.Today, s.Daily7[^1].Totals);
        Assert.Null(s.WeekWindow);
    }

    [Fact]
    public void Weekly_window_starts_at_the_given_time()
    {
        var s = UsageReader.Aggregate([B(1, 1), B(30, 10), B(60, 100)], DateTime.Now.AddHours(-48));
        Assert.Equal(11, s.WeekWindow!.Input);
    }

    [Fact]
    public void One_computer_can_be_picked_and_all_stay_listed()
    {
        Bucket[] all = [B(1, 1, source: "PC"), B(1, 10, source: "NAS")];
        Assert.Equal(11, UsageReader.Aggregate(all, null).Last30Days.Input);
        var one = UsageReader.Aggregate(all, null, "NAS");
        Assert.Equal(10, one.Last30Days.Input);
        Assert.Equal(["NAS", "PC"], one.Sources!);
    }

    [Fact]
    public void Models_are_sorted_by_use()
    {
        var s = UsageReader.Aggregate([B(1, 1, "small"), B(1, 50, "big"), B(2, 1, "small")], null);
        Assert.Equal(["big", "small"], s.ByModel30.Select(m => m.Model));
        Assert.Equal(2, s.ByModel30[1].Totals.Input);
    }

    [Fact]
    public void Cache_reads_are_counted_only_on_request()
    {
        var t = new Totals(1, 2, 3, 4);
        Assert.Equal(6, t.Headline(false));
        Assert.Equal(10, t.Headline(true));
    }
}
