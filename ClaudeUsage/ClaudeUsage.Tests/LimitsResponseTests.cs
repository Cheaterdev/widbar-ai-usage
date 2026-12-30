using System.Text.Json;
using ClaudeUsage.ExtensionApp;
using Xunit;

namespace ClaudeUsage.Tests;

// Invented answers in the shape the services send.
public sealed class LimitsResponseTests
{
    private static PlanLimits? Codex(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return CodexClient.ParseLimits(doc.RootElement);
    }

    [Fact]
    public void Claude_full_answer()
    {
        var r = PlanUsage.ParseUsage("""
            {"five_hour":{"utilization":12.5,"resets_at":"2026-12-30T10:00:00Z"},
             "seven_day":{"utilization":48,"resets_at":"2027-01-02T08:00:00+00:00"},
             "extra_usage":{"is_enabled":true,"monthly_limit":5000,"used_credits":1250,"utilization":25},
             "limits":[{"kind":"weekly_scoped","percent":33,"resets_at":"2027-01-02T08:00:00Z","scope":{"model":{"display_name":"Fable"}}},
                       {"kind":"something_else","percent":99}]}
            """);
        Assert.Equal(PlanState.Ok, r.State);
        var l = r.Limits!;
        Assert.Equal((12.5, 48d), (l.SessionPct, l.WeekPct));
        Assert.Equal(new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero), l.SessionResets);
        Assert.Equal(new ExtraUsage(true, 5000, 1250, 25), l.Extra);
        var scoped = Assert.Single(l.Scoped!);
        Assert.Equal(("Fable", 33d), (scoped.Name, scoped.Pct));
    }

    [Fact]
    public void Claude_missing_or_null_windows()
    {
        var l = PlanUsage.ParseUsage("""{"five_hour":{"utilization":5,"resets_at":null},"seven_day":null}""").Limits!;
        Assert.True(l.HasSession);
        Assert.False(l.HasWeek);
        Assert.Null(l.SessionResets);
        Assert.Null(l.Extra);
        Assert.Empty(l.Scoped!);
    }

    [Fact]
    public void Claude_unknown_shape_is_an_error() =>
        Assert.Equal(PlanState.Error, PlanUsage.ParseUsage("""{"hello":"world"}""").State);

    [Fact]
    public void Codex_full_answer()
    {
        var l = Codex("""
            {"rateLimits":{"limitId":"codex","primary":{"usedPercent":70,"windowDurationMins":300,"resetsAt":1798700000},
                           "secondary":{"usedPercent":15.5,"windowDurationMins":10080,"resetsAt":1799000000}},
             "rateLimitsByLimitId":{
               "codex":{"primary":{"usedPercent":15.5,"windowDurationMins":10080}},
               "other":{"limitName":"Astra","primary":{"usedPercent":5,"windowDurationMins":300},"secondary":{"usedPercent":60,"windowDurationMins":10080}}}}
            """)!;
        Assert.Equal((70d, 15.5, 7), (l.SessionPct, l.WeekPct, l.WeekDays));
        Assert.Equal(1798700000, l.SessionResets!.Value.ToUnixTimeSeconds());
        var scoped = Assert.Single(l.Scoped!);
        Assert.Equal(("Astra", 60d), (scoped.Name, scoped.Pct));
    }

    [Fact]
    public void Codex_plan_with_only_a_30_day_limit()
    {
        var l = Codex("""{"rateLimits":{"primary":{"usedPercent":8,"windowDurationMins":43200},"secondary":null}}""")!;
        Assert.False(l.HasSession);
        Assert.Equal((8d, 30), (l.WeekPct, l.WeekDays));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"rateLimits":null}""")]
    [InlineData("""{"rateLimits":{"primary":{"usedPercent":"70"}}}""")]
    public void Codex_answers_without_limits(string json) => Assert.Null(Codex(json));
}
