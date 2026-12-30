using ClaudeUsage.ExtensionApp;
using Xunit;

namespace ClaudeUsage.Tests;

public sealed class ClaudeLogTests : IDisposable
{
    private readonly TempFolder _dir = new();
    private readonly ClaudeProvider _claude = new();

    public void Dispose() => _dir.Dispose();

    private static string Line(DateTime utc, string id, string model = "claude-sonnet-5-6",
        long input = 100, long output = 20, long write = 0, long read = 0, long write1h = 0) => $$$"""
        {"timestamp":"{{{utc:yyyy-MM-ddTHH:mm:ss.fffZ}}}","requestId":"req-{{{id}}}","message":{"id":"msg-{{{id}}}","model":"{{{model}}}","usage":{"input_tokens":{{{input}}},"output_tokens":{{{output}}},"cache_creation_input_tokens":{{{write}}},"cache_read_input_tokens":{{{read}}},"cache_creation":{"ephemeral_1h_input_tokens":{{{write1h}}} } } } }
        """;

    private Totals Sum() => _claude.ReadLocal(_dir.Path).Aggregate(Totals.Zero, (a, b) => a + b.Totals);

    [Fact]
    public void Reads_all_token_kinds_from_subfolders()
    {
        _dir.Write("project/session.jsonl", Line(DateTime.UtcNow, "1", input: 1, output: 2, write: 3, read: 4));
        var t = Sum();
        Assert.Equal((1, 2, 3, 4), (t.Input, t.Output, t.CacheWrite, t.CacheRead));
    }

    [Fact]
    public void Counts_a_streamed_message_once_even_across_files()
    {
        var line = Line(DateTime.UtcNow, "same");
        _dir.Write("a.jsonl", line, line);
        _dir.Write("b.jsonl", line);
        Assert.Equal(100, Sum().Input);
    }

    [Fact]
    public void Skips_broken_synthetic_and_unrelated_lines()
    {
        var now = DateTime.UtcNow;
        _dir.Write("a.jsonl",
            "{\"message\":{\"usage\":{\"input_tokens\":", // cut off while being written
            "{\"type\":\"user\",\"message\":\"the word \\\"usage\\\" in a chat\"}",
            "",
            Line(now, "synthetic", model: "<synthetic>"),
            Line(now, "good"));
        Assert.Equal(100, Sum().Input);
    }

    [Fact]
    public void Ignores_entries_older_than_30_days()
    {
        _dir.Write("a.jsonl", Line(DateTime.UtcNow.AddDays(-31), "old"), Line(DateTime.UtcNow.AddDays(-29), "recent", input: 7));
        Assert.Equal(7, Sum().Input);
    }

    [Fact]
    public void Groups_into_15_minute_buckets_per_model()
    {
        var hour = DateTime.UtcNow.AddHours(-3);
        hour = new DateTime(hour.Year, hour.Month, hour.Day, hour.Hour, 0, 0, DateTimeKind.Utc);
        _dir.Write("a.jsonl",
            Line(hour.AddMinutes(1), "1"), Line(hour.AddMinutes(14), "2"),
            Line(hour.AddMinutes(15), "3"),
            Line(hour.AddMinutes(1), "4", model: "claude-opus-5-6"));
        var buckets = _claude.ReadLocal(_dir.Path);
        Assert.Equal(3, buckets.Count);
        var first = Assert.Single(buckets, b => b.StartUtc == hour && b.Model == "claude-sonnet-5-6");
        Assert.Equal((200, 2), (first.Totals.Input, first.Messages));
    }

    [Fact]
    public void One_hour_cache_writes_cost_more_than_five_minute_ones()
    {
        // Sonnet 5.6 built-in prices: 2.50 (5 minutes) and 4.00 (1 hour) per million.
        _dir.Write("a.jsonl", Line(DateTime.UtcNow, "1", input: 0, output: 0, write: 50_000, write1h: 20_000));
        Assert.Equal((30_000 * 2.5 + 20_000 * 4) / 1e6, Sum().Cost, 9);
    }

    [Fact]
    public void Missing_folder_gives_no_usage() => Assert.Empty(_claude.ReadLocal(Path.Combine(_dir.Path, "nope")));

    [Theory]
    [InlineData("claude-sonnet-5-5", "Sonnet 5.5")]
    [InlineData("claude-opus-4-1-20250805", "Opus 4.1")]
    [InlineData("claude-fable-5", "Fable 5")]
    public void Model_names_are_readable(string id, string name) => Assert.Equal(name, _claude.FriendlyModel(id));
}
