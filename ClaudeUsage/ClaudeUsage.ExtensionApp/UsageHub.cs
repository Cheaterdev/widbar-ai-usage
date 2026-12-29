namespace ClaudeUsage.ExtensionApp;

// Every copy of the widget (taskbar, board and desktop tiles) runs in this one
// process. They get their numbers here, so several copies cost no more log reading
// or limit requests than one.
internal static class UsageHub
{
    private sealed record Entry<T>(Task<T> Task, DateTime At);

    private static readonly object Gate = new();
    private static readonly object ReadGate = new();
    private static readonly Dictionary<string, Entry<PlanResult>> Plans = new();
    private static readonly Dictionary<string, Entry<List<Bucket>>> Usage = new();
    private static readonly Dictionary<string, (List<Bucket> Buckets, DateTime At)> Local = new();
    private static readonly HashSet<string> SignIns = new();

    // A sign-in started or ended: every copy should ask again. Raised on any thread.
    public static event Action? Changed;

    public static bool IsSigningIn(IUsageProvider provider)
    {
        lock (Gate) return SignIns.Contains(provider.Id);
    }

    public static async Task SignInAsync(IUsageProvider provider, string? folder)
    {
        lock (Gate) if (!SignIns.Add(provider.Id)) return;
        Changed?.Invoke();
        try { await provider.SignInAsync(folder); }
        finally
        {
            lock (Gate)
            {
                SignIns.Remove(provider.Id);
                foreach (var key in Plans.Keys.Where(k => k.StartsWith(provider.Id + "|", StringComparison.Ordinal)).ToList()) Plans.Remove(key);
            }
            Changed?.Invoke();
        }
    }

    // Real plan limits, at most maxAge old. Null while a sign-in is open.
    public static async Task<PlanResult?> PlanAsync(IUsageProvider provider, string? folder, TimeSpan maxAge)
    {
        Task<PlanResult> task;
        lock (Gate)
        {
            if (SignIns.Contains(provider.Id)) return null;
            task = Shared(Plans, $"{provider.Id}|{folder}", maxAge, last => FetchAsync(provider, folder, last));
        }
        return await task;
    }

    // A transient error keeps the last good numbers on screen.
    private static async Task<PlanResult> FetchAsync(IUsageProvider provider, string? folder, Task<PlanResult>? last)
    {
        // Finding and starting the service's program takes a while: never on the thread that draws every copy.
        var plan = await Task.Run(() => provider.FetchPlanAsync(folder));
        return plan.State == PlanState.Error && last is { IsCompletedSuccessfully: true, Result.State: PlanState.Ok } ? last.Result : plan;
    }

    // Usage buckets, at most maxAge old. See UsageReader.ReadBuckets.
    public static Task<List<Bucket>> BucketsAsync(IUsageProvider provider, string? folder, string? sync,
        IReadOnlyList<(IUsageProvider Provider, string? Root)> others, TimeSpan maxAge)
    {
        var key = string.Join('|', new[] { provider.Id, folder, sync }.Concat(others.Select(o => o.Provider.Id + "=" + o.Root)));
        lock (Gate)
            return Shared(Usage, key, maxAge, _ => Task.Run(() =>
            {
                // One at a time: two services do not compete for the disk, and shared files have one writer.
                lock (ReadGate) return UsageReader.ReadBuckets(provider, folder, sync, others, (p, root) => ReadLocal(p, root, maxAge));
            }));
    }

    private static List<Bucket> ReadLocal(IUsageProvider provider, string? root, TimeSpan maxAge)
    {
        var key = $"{provider.Id}|{root}";
        if (Local.TryGetValue(key, out var kept) && DateTime.UtcNow - kept.At < maxAge) return kept.Buckets;
        foreach (var old in Local.Where(e => Expired(e.Value.At)).Select(e => e.Key).ToList()) Local.Remove(old);
        var at = DateTime.UtcNow;
        var buckets = provider.ReadLocal(root);
        Local[key] = (buckets, at);
        return buckets;
    }

    // The running or recent task for a key, or a new one. Failed tasks are not kept.
    private static Task<T> Shared<T>(Dictionary<string, Entry<T>> entries, string key, TimeSpan maxAge, Func<Task<T>?, Task<T>> start)
    {
        var last = entries.GetValueOrDefault(key);
        if (last is not null && (!last.Task.IsCompleted || (last.Task.IsCompletedSuccessfully && DateTime.UtcNow - last.At < maxAge))) return last.Task;
        foreach (var old in entries.Where(e => e.Key != key && Expired(e.Value.At)).Select(e => e.Key).ToList()) entries.Remove(old);
        var task = start(last?.Task);
        entries[key] = new(task, DateTime.UtcNow);
        return task;
    }

    // Folders that are no longer used (typed halfway in settings, say) are forgotten.
    private static bool Expired(DateTime at) => DateTime.UtcNow - at > TimeSpan.FromHours(1);
}
