using ClaudeUsage.ExtensionApp;
using Xunit;

namespace ClaudeUsage.Tests;

public sealed class CodexLogTests : IDisposable
{
    private readonly TempFolder _dir = new();
    private readonly OpenAiProvider _codex = new();
    private readonly DateTime _now = DateTime.UtcNow;

    public void Dispose() => _dir.Dispose();

    private static string Ts(DateTime utc) => utc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

    private static string Turn(DateTime utc, string model) =>
        $$$"""{"timestamp":"{{{Ts(utc)}}}","type":"turn_context","payload":{"model":"{{{model}}}"}}""";

    private static string Record(DateTime utc, string id, long input = 100, long cached = 0, long write = 0, long output = 10) =>
        $$$"""{"timestamp":"{{{Ts(utc)}}}","type":"token_usage_record","payload":{"response_id":"{{{id}}}","usage":{"input_tokens":{{{input}}},"cached_input_tokens":{{{cached}}},"cache_write_input_tokens":{{{write}}},"output_tokens":{{{output}}} } } }""";

    private static string Count(DateTime utc, long total, long input) =>
        $$$"""{"timestamp":"{{{Ts(utc)}}}","type":"event_msg","payload":{"type":"token_count","info":{"total_token_usage":{"total_tokens":{{{total}}}},"last_token_usage":{"input_tokens":{{{input}}},"output_tokens":0} } } }""";

    private static string Limits(DateTime utc, double pct, DateTimeOffset resets, int longMinutes = 10080) =>
        $$$"""{"timestamp":"{{{Ts(utc)}}}","type":"event_msg","payload":{"type":"token_count","rate_limits":{"primary":{"used_percent":{{{pct}}},"window_minutes":300,"resets_at":{{{resets.ToUnixTimeSeconds()}}}},"secondary":{"used_percent":40,"window_minutes":{{{longMinutes}}},"resets_in_seconds":86400} } } }""";

    private Totals Sum() => _codex.ReadLocal(_dir.Path).Aggregate(Totals.Zero, (a, b) => a + b.Totals);

    [Fact]
    public void Cached_tokens_are_taken_out_of_the_input()
    {
        _dir.Write("sessions/rollout-1.jsonl", Record(_now, "r1", input: 100, cached: 60, write: 10, output: 5));
        var t = Sum();
        Assert.Equal((30, 5, 10, 60), (t.Input, t.Output, t.CacheWrite, t.CacheRead));
    }

    [Fact]
    public void Uses_the_model_named_by_the_turn()
    {
        _dir.Write("sessions/rollout-1.jsonl", Turn(_now, "gpt-6.3-astra"), Record(_now, "r1"), Turn(_now, "gpt-6-luna"), Record(_now, "r2"));
        Assert.Equal(["gpt-6-luna", "gpt-6.3-astra"], _codex.ReadLocal(_dir.Path).Select(b => b.Model).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Copied_history_in_forked_sessions_counts_once()
    {
        _dir.Write("sessions/rollout-1.jsonl", Record(_now, "r1"));
        _dir.Write("archived_sessions/rollout-2.jsonl", Record(_now, "r1"), Record(_now, "r2"));
        Assert.Equal(200, Sum().Input);
    }

    [Fact]
    public void Old_logs_count_only_when_the_running_total_moves()
    {
        _dir.Write("sessions/rollout-1.jsonl", Count(_now, 50, 50), Count(_now, 50, 50), Count(_now, 80, 30));
        Assert.Equal(80, Sum().Input);
    }

    [Fact]
    public void Upgraded_session_does_not_count_the_same_request_twice()
    {
        _dir.Write("sessions/rollout-1.jsonl",
            Count(_now.AddMinutes(-10), 50, 50), Record(_now.AddMinutes(-5), "r1", input: 30), Count(_now.AddMinutes(-5), 80, 30));
        Assert.Equal(80, Sum().Input);
    }

    [Fact]
    public void Reads_compressed_logs()
    {
        var file = Path.Combine(_dir.Path, "sessions", "rollout-1.jsonl.zst");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using (var z = new ZstdSharp.CompressionStream(File.Create(file), leaveOpen: false))
        using (var w = new StreamWriter(z)) w.WriteLine(Record(_now, "r1", input: 42));
        Assert.Equal(42, Sum().Input);
    }

    [Fact]
    public void Skips_broken_lines_and_other_files()
    {
        _dir.Write("sessions/rollout-1.jsonl", "{\"type\":\"token_usage_record\",", Record(_now, "r1"));
        _dir.Write("sessions/notes.jsonl", Record(_now, "r2"));
        _dir.Write("plugins/rollout-3.jsonl", Record(_now, "r3"));
        Assert.Equal(100, Sum().Input);
    }

    [Fact]
    public void Newest_logged_limits_win()
    {
        var reset = DateTimeOffset.UtcNow.AddHours(2);
        _dir.Write("sessions/rollout-1.jsonl", Limits(_now.AddMinutes(-30), 20, reset), Limits(_now.AddMinutes(-5), 70, reset));
        var r = _codex.ReadLimits(_dir.Path);
        Assert.Equal(PlanState.Ok, r.State);
        Assert.Equal((70, 40, 7), (r.Limits!.SessionPct, r.Limits.WeekPct, r.Limits.WeekDays));
        Assert.Equal(reset.ToUnixTimeSeconds(), r.Limits.SessionResets!.Value.ToUnixTimeSeconds());
        Assert.NotNull(r.Limits.WeekResets);
    }

    [Fact]
    public void A_limit_that_has_reset_since_starts_again_at_zero()
    {
        _dir.Write("sessions/rollout-1.jsonl", Limits(_now.AddHours(-3), 90, DateTimeOffset.UtcNow.AddHours(-1)));
        var l = _codex.ReadLimits(_dir.Path).Limits!;
        Assert.Equal(0, l.SessionPct);
        Assert.Null(l.SessionResets);
    }

    [Fact]
    public void Longer_window_does_not_have_to_be_a_week()
    {
        _dir.Write("sessions/rollout-1.jsonl", Limits(_now, 10, DateTimeOffset.UtcNow.AddHours(1), longMinutes: 43200));
        Assert.Equal(30, _codex.ReadLimits(_dir.Path).Limits!.WeekDays);
    }

    [Fact]
    public void No_logs_means_no_limits() => Assert.Equal(PlanState.Error, _codex.ReadLimits(_dir.Path).State);

    [Theory]
    [InlineData("gpt-6.3-astra", "GPT-6.3 Astra")]
    [InlineData("gpt-5.3-codex-2026-02-01", "GPT-5.3 Codex")]
    [InlineData("o3", "o3")]
    public void Model_names_are_readable(string id, string name) => Assert.Equal(name, _codex.FriendlyModel(id));
}
