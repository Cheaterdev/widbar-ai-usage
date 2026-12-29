using System.Text.Json.Serialization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using WidBar.SDK;

namespace ClaudeUsage.ExtensionApp;

// What one tile picks for itself, kept in that tile's own folder.
public sealed class TileOptions
{
    // Empty: the service chosen in the widget's settings.
    public string Service { get; set; } = "";
}

[JsonSerializable(typeof(TileOptions))]
internal sealed partial class TileJson : JsonSerializerContext;

// Tiles for WidBar's desktop and widget board. The ids are listed in BoardElements.json;
// a tile without an id is WidBar's default one, which shows the flyout.
public sealed partial class MainPlugin
{
    private const string LimitsTile = "limits", ServicesTile = "services", PaceTile = "pace";

    // Tiles can sit right on the wallpaper, so small text is stronger than in the flyout.
    private const double NoteOpacity = 0.8;

    private sealed record ServiceUsage(UsageSnapshot Snapshot, PlanResult? Plan, List<Bucket> Buckets);

    private readonly Dictionary<string, ServiceUsage> _services = new();
    private TileOptions _tileOptions = new();
    private Grid? _tileRoot;

    // The service of a tile that shows only one.
    private IUsageProvider TileProvider => _tileOptions.Service.Length > 0 ? Providers.Get(_tileOptions.Service) : Provider;

    // Same heights as in BoardElements.json.
    public override int TileHeight => Context?.BoardElement switch
    {
        LimitsTile => 200,
        ServicesTile => 250,
        PaceTile => 220,
        _ => 0, // the flyout's height
    };

    private void LoadTileOptions()
    {
        if (Context?.BoardElement is not null) _tileOptions = WidgetTileFile.Load(Context.DataDirectory, TileJson.Default.TileOptions);
    }

    public override UIElement? CreateTileContent()
    {
        if (Context?.BoardElement is not (LimitsTile or ServicesTile or PaceTile)) return null; // the flyout's content
        _dispatcher ??= Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        _tileRoot = new Grid();
        _tileRoot.SizeChanged += (_, e) => { if (e.NewSize.Height != e.PreviousSize.Height) RenderTile(); };
        RenderTile();
        _ = RefreshAsync(); // the board draws its tiles before it shows them
        return _tileRoot;
    }

    // A desktop tile can stay on screen all day, so it needs a timer of its own. It ticks every
    // minute to keep the countdowns right; UsageHub reads new numbers only when they are due.
    public void OnTileShown()
    {
        if (_timer is null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            _timer.Tick += (_, _) => _ = RefreshAsync();
        }
        _timer.Start();
        _ = RefreshAsync();
    }

    public void OnTileHidden() => _timer?.Stop();

    // The tile's own choices, in the panel its gear opens.
    public UIElement? CreateTileSettingsContent()
    {
        if (Context?.BoardElement is not (LimitsTile or PaceTile)) return null;
        var choices = new WidgetTileChoices();
        var services = new List<(string, string)> { ("", L("Same as the widget")) };
        services.AddRange(Providers.All.Select(p => (p.Id, $"{p.Name} ({p.ToolName})")));
        choices.AddPick(L("Service"), services, _tileOptions.Service, id =>
        {
            _tileOptions.Service = id;
            WidgetTileFile.Save(Context.DataDirectory, _tileOptions, TileJson.Default.TileOptions);
            _generation++;
            RenderTile();
            _ = RefreshAsync();
        });
        return choices.Root;
    }

    public bool OnTileSettingsRequested() => false; // the widget's usual settings window

    private Task ReadTileAsync(int generation) =>
        Task.WhenAll((Context?.BoardElement == ServicesTile ? Providers.All : [TileProvider]).Select(async provider =>
        {
            try
            {
                var data = await LoadAsync(provider);
                if (generation != _generation) return;
                _services[provider.Id] = new(UsageReader.Aggregate(data.Buckets, data.WeekStart),
                    data.Plan ?? _services.GetValueOrDefault(provider.Id)?.Plan, data.Buckets);
            }
            catch { /* keep showing the last numbers */ }
            // Each service appears as soon as it is read.
            _dispatcher?.TryEnqueue(() => { Loc.Refresh(); RenderTile(); });
        }));

    // The user can make a tile much shorter than it starts. A layout that needs more
    // room than there is gives way to a compact one, so that no text is cut off.
    private bool IsShort(double needed) =>
        (_tileRoot is { ActualHeight: > 0 } root ? root.ActualHeight : TileHeight) < needed;

    private const double LinkHeight = 26;

    private void RenderTile()
    {
        if (_tileRoot is null) return;
        var small = IsShort(170);
        _tileRoot.Padding = new Thickness(16, small ? 10 : 14, 16, small ? 10 : 14);
        _tileRoot.Children.Clear();
        _tileRoot.Children.Add(Context?.BoardElement switch
        {
            ServicesTile => ServicesContent(),
            PaceTile => PaceContent(TileProvider),
            _ => LimitsContent(TileProvider),
        });
    }

    // ---- Limits: the rings ----

    private FrameworkElement LimitsContent(IUsageProvider provider)
    {
        var plan = _services.GetValueOrDefault(provider.Id)?.Plan;
        var link = SignInLink(provider, plan);
        var compact = IsShort(150 + (link is null ? 0 : LinkHeight)); // no notes, and the link instead of the title
        var rows = new Grid { RowSpacing = compact ? 4 : 8 };
        AddRow(rows, compact && link is not null ? link : Title(provider, plan));
        if (_services.GetValueOrDefault(provider.Id) is not { } u || Percents(_settings, provider, u.Snapshot, u.Plan) is not { } v)
        {
            AddRow(rows, Note(L("Reading usage…")), true);
            return rows;
        }

        // The texts keep their size; the rings take the height that is left, up to their full size.
        var rings = new Grid { ColumnSpacing = 8, RowSpacing = compact ? 3 : 6, VerticalAlignment = VerticalAlignment.Center };
        rings.RowDefinitions.Add(new RowDefinition());
        rings.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (!compact) rings.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void Ring(string label, double pct, string note, Windows.UI.Color color)
        {
            var column = rings.ColumnDefinitions.Count;
            rings.ColumnDefinitions.Add(new ColumnDefinition());
            void Put(FrameworkElement part, int row)
            {
                Grid.SetColumn(part, column);
                Grid.SetRow(part, row);
                rings.Children.Add(part);
            }
            Put(new Viewbox { Child = Dial(pct, color), StretchDirection = StretchDirection.DownOnly, MaxHeight = 76 }, 0);
            Put(RingLabel(label, pct, color), 1);
            if (!compact) Put(RingNote(note, NoteOpacity), 2);
        }
        string Budget(Totals t, double limitM) => $"{UsageReader.Compact(t.Headline(_settings.IncludeCacheReads))} / {limitM:0.##}M";

        var limits = u.Plan?.Limits;
        if (limits is null)
        {
            Ring(L("5 hours"), v.Session, Budget(u.Snapshot.Last5Hours, _settings.SessionLimitM), ArcRing.Coral);
            Ring(L("7 days"), v.Week, Budget(u.Snapshot.Last7Days, _settings.WeekLimitM), ArcRing.Blue);
        }
        else
        {
            if (limits.HasSession) Ring(L("5-hour limit"), v.Session, limits.SessionResets is { } sr ? L("{0} left", Left(sr)) : "", ArcRing.Coral);
            if (limits.HasWeek) Ring(WeekLabel(limits), v.Week, limits.WeekResets is { } wr ? L("Resets {0}", When(wr)) : "", ArcRing.Blue);
        }
        Ring(L("Today"), v.Day, TodayShare(u.Snapshot, u.Plan, out var weekPart, out _) is null
            ? Budget(u.Snapshot.Today, _settings.DayLimitM)
            : limits!.WeekDays == 7 ? L("{0}% of weekly limit", $"{weekPart:0.#}")
            : L("{0}% of {1}-day limit", $"{weekPart:0.#}", limits.WeekDays), ArcRing.Teal);

        AddRow(rows, rings, true);
        if (!compact && link is not null) AddRow(rows, link);
        return rows;
    }

    // ---- Claude and Codex together: bars ----

    private FrameworkElement ServicesContent()
    {
        var links = Providers.All.ToDictionary(p => p.Id, p => SignInLink(p, _services.GetValueOrDefault(p.Id)?.Plan));
        // Compact: both limits of a service side by side, and the link instead of the title.
        var compact = IsShort(222 + links.Values.Count(l => l is not null) * LinkHeight);
        var rows = new Grid { RowSpacing = compact ? 8 : 14, VerticalAlignment = VerticalAlignment.Center };
        foreach (var provider in Providers.All)
        {
            var link = links[provider.Id];
            var block = new StackPanel { Spacing = compact ? 3 : 6 };
            block.Children.Add(compact && link is not null ? link : Title(provider, _services.GetValueOrDefault(provider.Id)?.Plan));
            AddRow(rows, block);
            if (_services.GetValueOrDefault(provider.Id) is not { } u || Percents(_settings, provider, u.Snapshot, u.Plan) is not { } v)
            {
                block.Children.Add(Note(L("Reading usage…")));
                continue;
            }
            var limits = u.Plan?.Limits;
            var pair = new Grid { ColumnSpacing = 16 };
            void Limit(string label, string shortLabel, double pct, DateTimeOffset? resets, Windows.UI.Color color)
            {
                var bar = LimitBar(compact ? shortLabel : label, pct, resets, color, compact);
                if (!compact) { block.Children.Add(bar); return; }
                pair.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(bar, pair.ColumnDefinitions.Count - 1);
                pair.Children.Add(bar);
            }
            if (limits is null or { HasSession: true })
                Limit(limits is null ? L("5 hours") : L("5-hour limit"), L("5h"), v.Session, limits?.SessionResets, ArcRing.Coral);
            if (limits is null or { HasWeek: true })
                Limit(limits is null ? L("7 days") : WeekLabel(limits), WeekName(limits) ?? L("Week"), v.Week, limits?.WeekResets, ArcRing.Blue);
            if (compact) block.Children.Add(pair);
            else if (link is not null) block.Children.Add(link);
        }
        return rows;
    }

    private static StackPanel LimitBar(string label, double pct, DateTimeOffset? resets, Windows.UI.Color color, bool compact)
    {
        var line = new Grid();
        line.Children.Add(Note(label));
        line.Children.Add(new TextBlock
        {
            Text = $"{pct:0}%" + (resets is { } r ? " · " + (compact ? Left(r) : L("{0} left", Left(r))) : ""),
            FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right,
        });
        var bar = new StackPanel { Spacing = 4 };
        bar.Children.Add(line);
        bar.Children.Add(new ProgressBar
        {
            Minimum = 0, Maximum = 100, Value = Math.Clamp(pct, 0, 100), Height = 6,
            Foreground = new SolidColorBrush(ArcRing.Warn(color, pct)),
        });
        return bar;
    }

    // ---- Pace: the week so far and where it leads ----

    private FrameworkElement PaceContent(IUsageProvider provider)
    {
        var compact = IsShort(165); // one line for the service and its percentage
        var rows = new Grid { RowSpacing = compact ? 4 : 8 };
        if (!compact) AddRow(rows, Title(provider, null)); // no estimates here, so no such note in the title
        if (_services.GetValueOrDefault(provider.Id) is not { } u)
        {
            AddRow(rows, Note(L("Reading usage…")), true);
            return rows;
        }
        var limits = u.Plan?.Limits;
        if (limits is null || UsagePace.From(limits, u.Buckets, DateTimeOffset.Now) is not { } pace)
        {
            AddRow(rows, Note(L("The pace needs your real weekly limit, which {0} has not reported.", provider.Name)), true);
            if (SignInLink(provider, u.Plan) is { } link) AddRow(rows, link);
            return rows;
        }

        var color = ArcRing.Warn(ArcRing.Blue, pace.Pct);
        var head = new Grid { Margin = new Thickness(0, 0, compact ? 32 : 0, 0) }; // clear of the gear
        head.Children.Add(new TextBlock { Text = $"{(compact ? provider.Name : WeekLabel(limits))} · {pace.Pct:0}%", FontSize = 13, FontWeight = FontWeights.SemiBold });
        var (text, textColor) = Math.Abs(pace.Ahead) < 5 ? (L("On pace"), ArcRing.Teal)
            : pace.Ahead > 0 ? (L("{0}% ahead", $"{pace.Ahead:0}"), ArcRing.Amber)
            : (L("{0}% behind", $"{-pace.Ahead:0}"), ArcRing.Blue);
        head.Children.Add(new TextBlock
        {
            Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(textColor),
        });
        AddRow(rows, head);

        var chart = new Canvas();
        chart.SizeChanged += (_, e) => DrawPace(chart, pace, color, e.NewSize.Width, e.NewSize.Height);
        AddRow(rows, chart, true);

        var foot = new Grid { ColumnSpacing = 8 };
        foot.ColumnDefinitions.Add(new ColumnDefinition());
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foot.Children.Add(Note(pace.Pct >= 100 ? L("Limit reached")
            : pace.FullAt is { } full ? L("Full {0} at this pace", When(full))
            : pace.PctAtReset is { } end ? L("About {0}% at the reset", $"{end:0}") : ""));
        var reset = Note(L("Resets {0}", When(limits.WeekResets!.Value)));
        Grid.SetColumn(reset, 1);
        foot.Children.Add(reset);
        AddRow(rows, foot);
        return rows;
    }

    private static void DrawPace(Canvas chart, UsagePace pace, Windows.UI.Color color, double width, double height)
    {
        chart.Children.Clear();
        const double pad = 5; // room for the dot and round line ends
        if (width <= 2 * pad || height <= 2 * pad) return;
        double X(double x) => pad + x * (width - 2 * pad);
        double Y(double pct) => height - pad - Math.Clamp(pct, 0, 100) / 100 * (height - 2 * pad);
        void Line(double x1, double y1, double x2, double y2, Windows.UI.Color stroke, double thickness, bool dashed)
        {
            var line = new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = new SolidColorBrush(stroke), StrokeThickness = thickness };
            if (dashed) line.StrokeDashArray = [3, 3];
            chart.Children.Add(line);
        }

        var gray = Windows.UI.Color.FromArgb(0xB0, 0x90, 0x90, 0x90);
        Line(X(0), Y(100), X(1), Y(100), gray, 1, false);  // the limit
        Line(X(0), Y(0), X(1), Y(100), gray, 1, true);     // an even pace
        // Straight on from now to the reset, or to where the limit runs out.
        if (pace.PctAtReset is { } end)
        {
            var x = end > 100 ? pace.Elapsed * 100 / pace.Pct : 1;
            Line(X(pace.Elapsed), Y(pace.Pct), X(x), Y(end), end > 100 ? ArcRing.Amber : color, 2, true);
        }
        var used = new Polyline
        {
            Stroke = new SolidColorBrush(color), StrokeThickness = 3, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        };
        foreach (var (x, pct) in pace.Points) used.Points.Add(new(X(x), Y(pct)));
        chart.Children.Add(used);
        var dot = new Ellipse { Width = 9, Height = 9, Fill = new SolidColorBrush(color) };
        Canvas.SetLeft(dot, X(pace.Elapsed) - 4.5);
        Canvas.SetTop(dot, Y(pace.Pct) - 4.5);
        chart.Children.Add(dot);
    }

    // ---- Shared parts ----

    private static void AddRow(Grid rows, FrameworkElement row, bool fill = false)
    {
        rows.RowDefinitions.Add(new RowDefinition { Height = fill ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        Grid.SetRow(row, rows.RowDefinitions.Count - 1);
        rows.Children.Add(row);
    }

    // The service's name. WidBar draws its gear in the top right corner, so nothing goes there.
    private static TextBlock Title(IUsageProvider provider, PlanResult? plan) => new()
    {
        Text = plan is { Limits: null } ? $"{provider.Name} · {L("Estimates")}" : provider.Name,
        FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 32, 0), TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static TextBlock Note(string text) =>
        new() { Text = text, FontSize = 12, Opacity = NoteOpacity, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    private static string WeekLabel(PlanLimits limits) => limits.WeekDays == 7 ? L("Weekly limit") : L("{0}-day limit", limits.WeekDays);

    // Signs in, or leads to the missing program. Null when neither would help.
    private HyperlinkButton? SignInLink(IUsageProvider provider, PlanResult? plan)
    {
        if (plan?.State != PlanState.NeedsSignIn) return null;
        var missing = provider.ToolPath() is null;
        var waiting = UsageHub.IsSigningIn(provider);
        var link = new HyperlinkButton
        {
            Content = missing ? L("Get {0}", provider.ToolName) : waiting ? L("Waiting for sign-in…") : L("Sign in to {0}", provider.Name),
            FontSize = 12, Padding = new Thickness(0), IsEnabled = !waiting,
        };
        link.Click += async (_, _) =>
        {
            if (missing) OpenUrl(provider.InstallUrl);
            else await SignInFlowAsync(provider);
        };
        return link;
    }
}
