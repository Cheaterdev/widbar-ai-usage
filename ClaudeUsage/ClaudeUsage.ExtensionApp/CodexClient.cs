using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace ClaudeUsage.ExtensionApp;

// Live plan limits, account and sign-in for Codex, through "codex app-server"
// (JSON lines on stdin/stdout). Codex uses its own sign-in to talk to OpenAI;
// the widget never reads or handles any token.
internal static class CodexClient
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(30);

    // codex on PATH (or in the usual install folders), else the copy inside the desktop app.
    public static string? FindExe()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dirs = new List<string>
        {
            Path.Combine(home, ".local", "bin"),
            Path.Combine(home, "AppData", "Roaming", "npm"),
            Path.Combine(home, "AppData", "Local", "Microsoft", "WinGet", "Links"),
            Path.Combine(home, "scoop", "shims"),
            Path.Combine(home, ".volta", "bin"),
        };
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries));
        dirs.AddRange(PlanUsage.SavedPath());
        foreach (var name in new[] { "codex.exe", "codex.cmd" })
            foreach (var dir in dirs)
            {
                try
                {
                    var f = Path.Combine(dir.Trim().Trim('"'), name);
                    if (File.Exists(f)) return f;
                }
                catch { }
            }
        return DesktopAppExe();
    }

    // The Codex desktop app (Microsoft Store) ships its own codex.exe.
    private static string? DesktopAppExe()
    {
        try
        {
            using var packages = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
            return packages?.GetSubKeyNames()
                .Where(n => n.StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase))
                .Select(n => { using var k = packages.OpenSubKey(n); return k?.GetValue("PackageRootFolder") as string; })
                .Where(root => root is not null)
                .Select(root => Path.Combine(root!, "app", "resources", "codex.exe"))
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        }
        catch { return null; }
    }

    // Null when there is no Codex program that can be started.
    public static async Task<PlanResult?> FetchPlanAsync(string? home)
    {
        var exe = FindExe();
        if (exe is null) return null;
        try
        {
            using var cts = new CancellationTokenSource(CallTimeout);
            using var session = await Session.OpenAsync(exe, home, cts.Token);
            var account = await session.CallAsync("account/read", new { refreshToken = false }, cts.Token);
            if (!account.TryGetProperty("account", out var a) || a.ValueKind != JsonValueKind.Object)
                return new PlanResult(PlanState.NeedsSignIn);
            if (String(a, "type") != "chatgpt") return new PlanResult(PlanState.Error, Message: "API key");

            var result = await session.CallAsync("account/rateLimits/read", null, cts.Token);
            return ParseLimits(result) is { } limits
                ? new PlanResult(PlanState.Ok, limits)
                : new PlanResult(PlanState.Error, Message: "Codex");
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
        catch (Exception ex) { return new PlanResult(PlanState.Error, Message: ex.GetType().Name); }
    }

    public static async Task<AccountInfo?> ReadAccountAsync(string? home)
    {
        var exe = FindExe();
        if (exe is null) return null;
        try
        {
            using var cts = new CancellationTokenSource(CallTimeout);
            using var session = await Session.OpenAsync(exe, home, cts.Token);
            var account = await session.CallAsync("account/read", new { refreshToken = false }, cts.Token);
            if (!account.TryGetProperty("account", out var a) || a.ValueKind != JsonValueKind.Object) return null;
            var plan = String(a, "planType");
            if (plan is { Length: > 0 }) plan = char.ToUpper(plan[0]) + plan[1..];
            return new AccountInfo(String(a, "workspaceName"), String(a, "email"), plan);
        }
        catch { return null; }
    }

    // Opens Codex's browser sign-in and waits until it finishes or times out.
    public static async Task SignInAsync(string? home)
    {
        var exe = FindExe();
        if (exe is null) return;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            using var session = await Session.OpenAsync(exe, home, cts.Token);
            var login = await session.CallAsync("account/login/start", new { type = "chatgpt" }, cts.Token);
            if (String(login, "authUrl") is not { } url || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            // The process must stay alive: it receives the browser's answer.
            await session.WaitForAsync("account/login/completed", cts.Token);
        }
        catch { /* cancelled or failed: the next refresh shows the real state */ }
    }

    private static string? String(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static PlanLimits? ParseLimits(JsonElement result)
    {
        if (!result.TryGetProperty("rateLimits", out var main) || main.ValueKind != JsonValueKind.Object) return null;
        var windows = new[] { Window(main, "primary"), Window(main, "secondary") };
        var session = windows.FirstOrDefault(w => w?.Minutes == 300);
        // The longer limit is weekly on paid plans; other plans have, for example, a 30-day one.
        var week = windows.FirstOrDefault(w => w?.Minutes == 10080)
            ?? windows.Where(w => w is { Minutes: >= 1440 }).MaxBy(w => w!.Value.Minutes);
        if (session is null && week is null) return null;

        // Extra weekly limits, for example for one model.
        var scoped = new List<ScopedLimit>();
        if (result.TryGetProperty("rateLimitsByLimitId", out var byId) && byId.ValueKind == JsonValueKind.Object)
            foreach (var entry in byId.EnumerateObject())
            {
                if (entry.Value.ValueKind != JsonValueKind.Object || entry.Name == String(main, "limitId")) continue;
                foreach (var w in new[] { Window(entry.Value, "primary"), Window(entry.Value, "secondary") })
                    if (w is { Minutes: 10080 } x) scoped.Add(new ScopedLimit(String(entry.Value, "limitName") ?? entry.Name, x.Pct, x.Resets));
            }

        return new PlanLimits(session?.Pct ?? 0, session?.Resets, week?.Pct ?? 0, week?.Resets, session is not null, week is not null,
            Scoped: scoped, WeekDays: week is { } wk ? (int)Math.Round(wk.Minutes / 1440.0) : 7);
    }

    private readonly record struct Win(double Pct, DateTimeOffset? Resets, int Minutes);

    private static Win? Window(JsonElement limits, string name)
    {
        if (!limits.TryGetProperty(name, out var w) || w.ValueKind != JsonValueKind.Object) return null;
        if (!w.TryGetProperty("usedPercent", out var u) || u.ValueKind != JsonValueKind.Number || !u.TryGetDouble(out var pct)) return null;
        if (!w.TryGetProperty("windowDurationMins", out var m) || m.ValueKind != JsonValueKind.Number || !m.TryGetInt32(out var minutes)) return null;
        DateTimeOffset? resets = w.TryGetProperty("resetsAt", out var r) && r.ValueKind == JsonValueKind.Number && r.TryGetInt64(out var unix) && unix > 0
            ? DateTimeOffset.FromUnixTimeSeconds(unix) : null;
        return new Win(pct, resets, minutes);
    }

    // One running "codex app-server"; it is stopped when disposed.
    private sealed class Session : IDisposable
    {
        private readonly Process _process;
        private int _id;

        private Session(Process process) => _process = process;

        public static async Task<Session> OpenAsync(string exe, string? home, CancellationToken ct)
        {
            // .cmd shims cannot be started directly without a shell.
            var psi = exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
                ? new ProcessStartInfo("cmd.exe", $"/c \"\"{exe}\" app-server\"")
                : new ProcessStartInfo(exe, "app-server");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardInput = psi.RedirectStandardOutput = psi.RedirectStandardError = true;
            psi.StandardInputEncoding = new UTF8Encoding(false);
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.WorkingDirectory = Path.GetTempPath();
            // A data folder picked in Settings is used when it is a real Codex home.
            if (!string.IsNullOrWhiteSpace(home) && (File.Exists(Path.Combine(home, "auth.json")) || File.Exists(Path.Combine(home, "config.toml"))))
                psi.Environment["CODEX_HOME"] = home;

            var session = new Session(Process.Start(psi) ?? throw new InvalidOperationException("Codex did not start"));
            try
            {
                session._process.BeginErrorReadLine(); // drained so it can never block
                await session.CallAsync("initialize", new { clientInfo = new { name = "usage_widget", title = "Usage widget", version = "1.0" } }, ct);
                await session.SendAsync(new { method = "initialized" }, ct);
                return session;
            }
            catch { session.Dispose(); throw; }
        }

        private async Task SendAsync(object message, CancellationToken ct)
        {
            await _process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), ct);
            await _process.StandardInput.FlushAsync(ct);
        }

        private async Task<JsonElement> ReadAsync(Func<JsonElement, bool> wanted, CancellationToken ct)
        {
            while (await _process.StandardOutput.ReadLineAsync(ct) is { } line)
            {
                using var doc = JsonDocument.Parse(line);
                if (wanted(doc.RootElement)) return doc.RootElement.Clone();
            }
            throw new EndOfStreamException();
        }

        public async Task<JsonElement> CallAsync(string method, object? parameters, CancellationToken ct)
        {
            var id = ++_id;
            await SendAsync(parameters is null ? new { id, method } : new { id, method, @params = parameters }, ct);
            var reply = await ReadAsync(m => m.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.Number
                && i.GetInt32() == id && !m.TryGetProperty("method", out _), ct);
            return reply.TryGetProperty("result", out var result) ? result : throw new InvalidOperationException(method + " failed");
        }

        public Task WaitForAsync(string notification, CancellationToken ct) =>
            ReadAsync(m => m.TryGetProperty("method", out var v) && v.GetString() == notification, ct);

        public void Dispose()
        {
            try { _process.Kill(true); } catch { }
            _process.Dispose();
        }
    }
}
