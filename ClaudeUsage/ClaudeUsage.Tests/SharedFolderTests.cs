using ClaudeUsage.ExtensionApp;
using Xunit;

namespace ClaudeUsage.Tests;

public sealed class SharedFolderTests : IDisposable
{
    private readonly TempFolder _dir = new();
    private readonly IUsageProvider _claude = Providers.Get("claude"), _codex = Providers.Get("openai");
    private readonly DateTime _cutoff = DateTime.UtcNow.AddDays(-31);

    public void Dispose() => _dir.Dispose();

    private static string File1(string machine, string extra = "", int version = 1, double daysAgo = 1) =>
        $$"""{"version":{{version}},"machine":"{{machine}}","buckets":[{"t":"{{DateTime.UtcNow.AddDays(-daysAgo):yyyy-MM-ddTHH:mm:ssZ}}","m":"claude-sonnet-5-6","i":1000,"o":0,"cw":0,"cr":0{{extra}}}]}""";

    private static List<Bucket> Local(long tokens) => [new(DateTime.UtcNow, "m", new Totals(tokens, 0, 0, 0), 1, "this")];

    [Fact]
    public void Adds_other_computers_but_never_its_own_file()
    {
        _dir.Write("usage-nas.json", File1("NAS"));
        List<Bucket> Read() => UsageReader.ReadBuckets(_claude, null, _dir.Path, readLocal: (_, _) => Local(5));
        Assert.Equal(1005, Read().Sum(b => b.Totals.Input));
        Assert.Equal(1005, Read().Sum(b => b.Totals.Input)); // the own file exists now
        Assert.True(File.Exists(Path.Combine(_dir.Path, $"usage-{SyncStore.MachineId}.json")));
    }

    [Fact]
    public void Another_computer_can_read_what_was_written()
    {
        SyncStore.Write(_claude, _dir.Path, [new(DateTime.UtcNow, "m", new Totals(1, 2, 3, 4, 0.5), 6)]);
        File.Move(Path.Combine(_dir.Path, $"usage-{SyncStore.MachineId}.json"), Path.Combine(_dir.Path, "usage-other.json"));
        var b = Assert.Single(SyncStore.ReadOthers(_claude, _dir.Path, _cutoff));
        Assert.Equal(new Totals(1, 2, 3, 4, 0.5), b.Totals);
        Assert.Equal((6, Environment.MachineName), (b.Messages, b.Source));
    }

    [Fact]
    public void Services_do_not_mix()
    {
        _dir.Write("usage-nas.json", File1("NAS"));
        Assert.Single(SyncStore.ReadOthers(_claude, _dir.Path, _cutoff));
        Assert.Empty(SyncStore.ReadOthers(_codex, _dir.Path, _cutoff));
    }

    [Fact]
    public void Missing_cost_is_worked_out_and_a_given_one_is_kept()
    {
        _dir.Write("usage-a.json", File1("A"));
        Assert.Equal(1000 * 2 / 1e6, SyncStore.ReadOthers(_claude, _dir.Path, _cutoff)[0].Totals.Cost, 12);
        _dir.Write("usage-a.json", File1("A", ",\"c\":0.75"));
        Assert.Equal(0.75, SyncStore.ReadOthers(_claude, _dir.Path, _cutoff)[0].Totals.Cost, 12);
    }

    [Fact]
    public void Ignores_broken_newer_and_old_files()
    {
        _dir.Write("usage-broken.json", "{\"version\":1,\"buckets\":[");
        _dir.Write("usage-newer.json", File1("X", version: 2));
        _dir.Write("usage-old.json", File1("Y", daysAgo: 40));
        _dir.Write("usage-good.json", File1("Z"));
        Assert.Equal("Z", Assert.Single(SyncStore.ReadOthers(_claude, _dir.Path, _cutoff)).Source);
    }

    [Fact]
    public void Unknown_service_falls_back_to_claude()
    {
        Assert.Equal("claude", Providers.Get(null).Id);
        Assert.Equal("claude", Providers.Get("gone").Id);
        Assert.Equal("openai", Providers.Get("OpenAI").Id);
    }
}
