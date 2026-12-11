using TaskbarWidget;

namespace PragueTramWidget;

/// <summary>
/// Taskbar layout:  [ 17 ]  4 min +2
///                          ●━━●━━◉━○
/// Line badge, live countdown (recomputed every few seconds from the departure time, not just on
/// fetch), delay, and a mini route track whose vehicle dot approaches your stop.
/// Hovering opens a card: the tram's way to your stop, stop by stop, and the other trams in config.json.
/// </summary>
public sealed class TramApp
{
    const string AppName = "PragueTramWidget";
    static readonly Color BadgeYellow = Color.Hex("#FFD233");
    static readonly Color BadgeText = Color.Hex("#1A1A1A");
    static readonly TextStyle BadgeStyle = new(12, 700);
    static readonly TextStyle TimeStyle = new(13, 600);
    static readonly TextStyle DelayStyle = new(11, 600);

    readonly TramConfig _config = new();
    Widget _widget = null!;
    TramState _state = null!;
    string? _lastError;   // last fetch error while still showing older (valid) data
    List<TramState> _others = new();   // the config's other entries, for the hover card
    long _othersAt;                     // when they were last fetched (Environment.TickCount64)
    int _fetching;
    int _refreshTimer, _refreshSeconds;

    public void Start()
    {
        AppKit.SetStartWithWindows("TramTracker", false); // the name before v4
        AppKit.SetStartWithWindows(AppName, _config.StartWithWindows);
        _state = TramState.Loading(_config.Active(DateTime.Now));

        _widget = new Widget("Tram", Build, new WidgetOptions
        {
            Menu = BuildMenu,
            DrawIcon = DrawBubbleIcon, // shown while the widget is dragged off the taskbar (e.g. to another monitor)
        });
        _widget.Show();

        _refreshSeconds = _config.RefreshSeconds;
        _refreshTimer = _widget.SetInterval(TimeSpan.FromSeconds(_refreshSeconds), Refresh);
        _widget.SetInterval(TimeSpan.FromSeconds(5), Tick);
        _widget.Resumed += Refresh;
        Refresh();
    }

    // ── Data ────────────────────────────────────────────────────────────

    void Refresh()
    {
        if (Interlocked.Exchange(ref _fetching, 1) == 1) return;

        _config.Reload(); // hot-reload: edits to config.json apply on the next fetch
        if (_config.RefreshSeconds != _refreshSeconds)
        {
            _widget.ClearTimer(_refreshTimer);
            _refreshSeconds = _config.RefreshSeconds;
            _refreshTimer = _widget.SetInterval(TimeSpan.FromSeconds(_refreshSeconds), Refresh);
        }

        var tracking = _config.Active(DateTime.Now);
        var key = _config.ApiKey;
        int limit = _config.DepartureLimit;
        var configError = _config.LoadError;

        // The other entries change slowly and only show on hover: fetch them about once a minute.
        var others = configError == null ? _config.All().Where(t => t != tracking).Take(4).ToList() : new List<Tracking>();
        bool sameOthers = others.SequenceEqual(_others.Select(o => o.Tracking));
        bool fetchOthers = others.Count > 0 && (!sameOthers || Environment.TickCount64 - _othersAt > 55_000);

        ThreadPool.QueueUserWorkItem(_ =>
        {
            var result = configError != null
                ? new TramState(tracking, Array.Empty<Departure>(), null, configError)
                : Golemio.Fetch(key, tracking, limit);
            if (result.Error == null && result.Remaining(DateTimeOffset.Now).FirstOrDefault() is { } first)
                result = result with { Journey = Trips.Fetch(key, first) };

            List<TramState>? otherStates = null;
            if (fetchOthers)
            {
                otherStates = new List<TramState>();
                foreach (var t in others)
                {
                    Thread.Sleep(150); // stay well under the API rate limit
                    otherStates.Add(Golemio.Fetch(key, t, limit));
                }
            }

            _widget.Post(() =>
            {
                _fetching = 0;
                bool transientFailure = result.Error != null && result.Updated == null;
                bool haveGoodData = _state.Error == null && _state.Tracking == result.Tracking
                    && _state.Remaining(DateTimeOffset.Now).Any();
                if (transientFailure && haveGoodData)
                {
                    _lastError = result.Error; // keep counting down on the data we have
                }
                else
                {
                    _state = result;
                    _lastError = null;
                }

                if (otherStates != null)
                {
                    // A failed fetch keeps that entry's previous data, like the main one.
                    _others = otherStates.Select(n =>
                        n.Error != null && n.Updated == null && _others.FirstOrDefault(o => o.Tracking == n.Tracking) is { Error: null } old
                            ? old : n).ToList();
                    _othersAt = Environment.TickCount64;
                }
                else if (!sameOthers) _others = new List<TramState>();
                _widget.Invalidate();
            });
        });
    }

    void Tick()
    {
        // The tracked tram left and we have nothing queued behind it: fetch now instead of waiting.
        if (_state.Upcoming.Count > 0 && !_state.Remaining(DateTimeOffset.Now).Any()) Refresh();
        _widget.Invalidate();
    }

    // ── Taskbar ─────────────────────────────────────────────────────────

    void Build(Ui ui)
    {
        var theme = ui.Theme;
        var now = DateTimeOffset.Now;
        var remaining = _state.Remaining(now).ToList();
        var dep = remaining.FirstOrDefault();
        bool hasData = dep != null;
        var text = _config.TextColor switch { "white" => Color.White, "black" => Color.Black, _ => theme.Text };

        double minutes = hasData ? Math.Max(0, (dep!.Time - now).TotalMinutes) : 0;
        string timeText = hasData
            ? (minutes < 1 ? "now" : $"{(int)minutes} min")
            : _state.Updated == null && _state.Error == null ? "···" : "—";
        Color status = !hasData ? theme.TextTertiary : DelayColor(dep!.DelayMinutes, theme);
        // With a minimum (walking time), the track counts down to "leave now": the dot reaches your stop
        // when the tram is exactly MinMinutes away.
        float progress = hasData ? Progress(minutes - _state.Tracking.MinMinutes) : 0;

        // Line badge
        string line = dep?.Line ?? _state.Tracking.Line ?? "–";
        var (bw, bh) = ui.MeasureText(line, BadgeStyle);
        float badgeW = MathF.Max(22, MathF.Ceiling(bw) + 10), badgeH = 20;
        var badge = ui.Custom(badgeW, badgeH, (g, _) =>
        {
            g.FillRoundRect(0, 0, badgeW, badgeH, 5, hasData ? BadgeYellow : theme.TextTertiary.WithOpacity(0.55f));
            g.Text(line, (badgeW - bw) / 2, (badgeH - bh) / 2, BadgeStyle, hasData ? BadgeText : text);
        });

        // Countdown + delay, with the route track underneath
        string? delayText = hasData && dep!.DelayMinutes > 0 ? $"+{dep.DelayMinutes}" : null;
        var (tw, th) = ui.MeasureText(timeText, TimeStyle);
        var (dw, dh) = delayText != null ? ui.MeasureText(delayText, DelayStyle) : (0f, 0f);
        // Minimum width fits "10 min +1", so the widget (and its neighbours) don't shift every minute.
        float colW = MathF.Ceiling(MathF.Max(58, tw + (delayText != null ? dw + 4 : 0)));
        float trackY = MathF.Round(th + 2);
        var countdown = ui.Custom(colW, trackY + 8, (g, _) =>
        {
            g.Text(timeText, 0, 0, TimeStyle, hasData ? text : theme.TextSecondary);
            if (delayText != null) g.Text(delayText, tw + 4, (th - dh) * 0.78f, DelayStyle, status);
            DrawTrack(g, trackY, colW, progress, status, theme, hasData);
        });

        if (hasData)
        {
            // Both elements open the same card, so it doesn't matter which half the pointer is over.
            var (w, h) = CardSize(ui, now);
            badge.Flyout(w, h, DrawCard);
            countdown.Flyout(w, h, DrawCard);
        }
        else
        {
            var (title, body) = Tooltip();
            ui.Tooltip(title, body);
        }
        ui.OnClick(Refresh);
    }

    static Color DelayColor(int? delay, Theme t) => delay is null or <= 1 ? t.Success : delay <= 3 ? t.Caution : t.Critical;

    /// <summary>0 = far away (≥ 6 min), 0.5 = 3 min, 1 = at your stop. Continuous, so the dot glides.</summary>
    static float Progress(double m) => (float)(m <= 1 ? 1 : m <= 3 ? 1 - (m - 1) * 0.25 : m <= 6 ? 0.5 - (m - 3) / 6 : 0);

    /// <summary>The drag bubble shows the line badge.</summary>
    void DrawBubbleIcon(Graphics g, float size)
    {
        string line = _state.Remaining(DateTimeOffset.Now).FirstOrDefault()?.Line ?? _state.Tracking.Line ?? "T";
        var style = new TextStyle(line.Length > 2 ? 10 : 13, 700);
        var (w, h) = g.MeasureText(line, style);
        g.FillRoundRect(0, 4, size, size - 8, 6, BadgeYellow);
        g.Text(line, (size - w) / 2, (size - h) / 2, style, BadgeText);
    }

    static void DrawTrack(Graphics g, float y, float w, float pos, Color status, Theme t, bool active)
    {
        float cy = y + 4, x0 = 3.5f, x1 = w - 4;
        var rail = t.TextTertiary.WithOpacity(0.75f);
        g.Line(x0, cy, x1, cy, rail, 2);

        float vx = x0 + (x1 - x0) * pos;
        if (active && vx > x0) g.Line(x0, cy, vx, cy, status, 2);

        // Intermediate stops
        for (int i = 0; i < 2; i++)
        {
            float sx = x0 + (x1 - x0) * i * 0.5f;
            bool passed = active && pos >= i * 0.5f + 0.01f;
            g.FillCircle(sx, cy, 2.1f, passed ? status : Color.Lerp(rail, t.Text, 0.25f));
        }

        // Your stop: a ring that fills in when the tram arrives
        g.StrokeCircle(x1, cy, 2.9f, active ? t.Text : rail, 1.4f);
        if (active && pos >= 0.999f) g.FillCircle(x1, cy, 2.2f, status);

        // The vehicle, with a soft glow
        if (active)
        {
            g.FillCircle(vx, cy, 5.6f, status.WithOpacity(0.22f));
            g.FillCircle(vx, cy, 3.4f, status);
        }
    }

    /// <summary>Text tooltip for when there's no departure to show (loading, errors, nothing running).</summary>
    (string Title, string Body) Tooltip()
    {
        var t = _state.Tracking;
        var lines = new List<string>
        {
            $"Stop: {t.Station}" + (t.Line != null ? $" · line {t.Line}" : "") + (t.Direction != null ? $" → {t.Direction}" : ""),
            _state.Error ?? (_state.Updated == null ? "Loading departures…" : "No upcoming departures"),
        };
        if (_lastError != null) lines.Add($"Last update failed: {_lastError}");
        if (_state.Updated is { } u) lines.Add($"Updated {u:HH:mm:ss}");
        lines.Add("Click to refresh · right-click for options");
        return ("Prague Tram", string.Join("\n", lines));
    }

    // ── Hover card ──────────────────────────────────────────────────────
    //
    //  [17] Sídliště Modřany            13 min │ ALSO IN YOUR CONFIG
    //       Jiráskovo náměstí · B   16:55 · +1 │ ┌──────────────────┐
    //  ┌ Leave in 3 min · 10 min walk ───────┐ │ │ [3] Modřany  8 min│
    //  ◉ Strossmayerovo náměstí          16:42 │ │ Karlovo nám. · 5… │
    //  ○ Čechův most                     16:44 │ └──────────────────┘
    //  ┆ 3 more stops                          │
    //  ○ Národní divadlo                 16:53 │
    //  ◎ Jiráskovo náměstí · you         16:55 │
    //  Then 17:03 17:11 17:19     Updated …    │

    const float MainW = 292, SideW = 200, ColGap = 14, SideCardH = 76, SideCardGap = 8;
    static readonly TextStyle HeadStyle = new(15, 600);
    static readonly TextStyle SubStyle = new(12);
    static readonly TextStyle BigStyle = new(26, 700);
    static readonly TextStyle UnitStyle = new(12);
    static readonly TextStyle LeaveStyle = new(13, 600);
    static readonly TextStyle StopStyle = new(13);
    static readonly TextStyle StopBold = new(13, 700);
    static readonly TextStyle SmallStyle = new(12);
    static readonly TextStyle TinyStyle = new(11);
    static readonly TextStyle TinyBold = new(11, 600);
    static readonly TextStyle CardBadge = new(11, 700);
    static readonly TextStyle CardHead = new(12, 600);
    static readonly TextStyle CardBig = new(15, 700);
    static readonly TextStyle CapsStyle = new(10, 700);

    enum RowKind { Tram, Stop, More, Mine }
    readonly record struct Row(RowKind Kind, string Name, DateTimeOffset Time, float Height, int Count = 0);

    /// <summary>The route rows from the tram to your stop; long stretches collapse into "N more stops".</summary>
    static List<Row> RouteRows(Journey? j)
    {
        var rows = new List<Row>();
        if (j == null || j.Stops.Count < 1) return rows;
        var s = j.Stops;
        if (s.Count == 1) { rows.Add(new Row(RowKind.Mine, s[0].Name, s[0].Time, 20)); return rows; }

        rows.Add(new Row(RowKind.Tram, s[0].Name, s[0].Time, 42));
        var mid = s.Skip(1).Take(s.Count - 2).ToList();
        if (mid.Count <= 3)
            foreach (var m in mid) rows.Add(new Row(RowKind.Stop, m.Name, m.Time, 26));
        else
        {
            rows.Add(new Row(RowKind.Stop, mid[0].Name, mid[0].Time, 26));
            rows.Add(new Row(RowKind.More, "", default, 24, mid.Count - 2));
            rows.Add(new Row(RowKind.Stop, mid[^1].Name, mid[^1].Time, 26));
        }
        rows.Add(new Row(RowKind.Mine, s[^1].Name, s[^1].Time, 20));
        return rows;
    }

    Journey? CurrentJourney(Departure dep) => _state.Journey is { } j && j.TripId == dep.TripId ? j : null;

    float MainHeight(Departure dep)
    {
        float h = 42 + 12;                                   // header
        if (_state.Tracking.MinMinutes > 0) h += 30 + 12;    // leave bar
        var rows = RouteRows(CurrentJourney(dep));
        if (rows.Count > 0) h += rows.Sum(r => r.Height) + 12;
        h += 1 + 10 + 20;                                    // divider + "Then …"
        if (_lastError != null) h += 18;
        return h;
    }

    float SideHeight() => _others.Count == 0 ? 0 : 30 + _others.Count * (SideCardH + SideCardGap);

    (float W, float H) CardSize(Ui ui, DateTimeOffset now)
    {
        var dep = _state.Remaining(now).FirstOrDefault();
        if (dep == null) return (MainW, 60);
        float w = _others.Count > 0 ? MainW + ColGap + SideW : MainW;
        return (w, MathF.Ceiling(MathF.Max(MainHeight(dep), SideHeight())));
    }

    void DrawCard(Graphics g)
    {
        var t = g.Theme;
        var now = DateTimeOffset.Now;
        var remaining = _state.Remaining(now).ToList();
        if (remaining.Count == 0) return;
        var dep = remaining[0];
        var tracking = _state.Tracking;
        double minutes = Math.Max(0, (dep.Time - now).TotalMinutes);

        // Header: badge, headsign and stop; minutes and time on the right
        float y = 0;
        var (bw, bh) = g.MeasureText(dep.Line, new TextStyle(14, 700));
        float badgeW = MathF.Max(28, bw + 16);
        g.FillRoundRect(0, 2, badgeW, 24, 6, BadgeYellow);
        g.Text(dep.Line, (badgeW - bw) / 2, 2 + (24 - bh) / 2, new TextStyle(14, 700), BadgeText);

        string big = minutes < 1 ? "now" : ((int)minutes).ToString();
        var (nw, _) = g.MeasureText(big, BigStyle);
        var (uw, _) = minutes < 1 ? (0f, 0f) : g.MeasureText(" min", UnitStyle);
        g.Text(big, MainW - nw - uw, -6, BigStyle, t.Text);
        if (uw > 0) g.Text(" min", MainW - uw, 7, UnitStyle, t.TextSecondary);
        string when = dep.Time.ToLocalTime().ToString("HH:mm") + " · " + dep.DelayMinutes switch
        {
            null => "scheduled",
            <= 0 => "on time",
            var d => $"+{d} min",
        };
        var (ww, _) = g.MeasureText(when, SmallStyle);
        g.Text(when, MainW - ww, 24, SmallStyle, dep.DelayMinutes is null ? t.TextTertiary : DelayColor(dep.DelayMinutes, t));

        float tx = badgeW + 10, textW = MainW - tx - MathF.Max(nw + uw, ww) - 10;
        g.Text(Fit(g, dep.Headsign, HeadStyle, textW), tx, 0, HeadStyle, t.Text);
        string where = tracking.Station + (dep.Platform != null ? $" · {dep.Platform}" : "");
        g.Text(Fit(g, where, SubStyle, textW), tx, 22, SubStyle, t.TextSecondary);
        y = 42 + 12;

        // Leave bar (only with a walking time set)
        if (tracking.MinMinutes > 0)
        {
            int leave = (int)Math.Floor(minutes - tracking.MinMinutes);
            var c = leave >= 1 ? t.Success : t.Caution;
            g.FillRoundRect(0, y, MainW, 30, 6, c.WithOpacity(0.16f));
            string lead = leave >= 1 ? $"Leave in {leave} min" : "Leave now";
            var (lw, lh) = g.MeasureText(lead, LeaveStyle);
            g.Text(lead, 10, y + (30 - lh) / 2, LeaveStyle, c);
            g.Text($" · {tracking.MinMinutes} min walk", 10 + lw, y + (30 - lh) / 2 + 0.5f, new TextStyle(13), t.TextSecondary);
            y += 30 + 12;
        }

        // Route line
        var journey = CurrentJourney(dep);
        var rows = RouteRows(journey);
        if (rows.Count > 0)
        {
            DrawRoute(g, y, rows, journey!, t);
            y += rows.Sum(r => r.Height) + 12;
        }

        // Following departures
        g.FillRect(0, y, MainW, 1, t.TextTertiary.WithOpacity(0.25f));
        y += 10;
        var (thw, thh) = g.MeasureText("Then", SmallStyle);
        float cx = 0;
        if (remaining.Count > 1)
        {
            g.Text("Then", 0, y + (20 - thh) / 2, SmallStyle, t.TextSecondary);
            cx = thw + 6;
            foreach (var d in remaining.Skip(1).Take(3))
            {
                string s = d.Time.ToLocalTime().ToString("HH:mm");
                var (sw, sh) = g.MeasureText(s, SmallStyle);
                g.FillRoundRect(cx, y, sw + 12, 20, 4, t.TextTertiary.WithOpacity(0.16f));
                g.Text(s, cx + 6, y + (20 - sh) / 2, SmallStyle, t.Text);
                cx += sw + 12 + 5;
            }
        }
        else g.Text("No later trams found", 0, y + (20 - thh) / 2, SmallStyle, t.TextTertiary);
        if (_state.Updated is { } u)
        {
            string upd = $"Updated {u:HH:mm:ss}";
            var (pw, ph) = g.MeasureText(upd, TinyStyle);
            if (cx + pw + 8 <= MainW) g.Text(upd, MainW - pw, y + (20 - ph) / 2, TinyStyle, t.TextTertiary);
        }
        y += 20;
        if (_lastError != null)
            g.Text(Fit(g, $"Last update failed: {_lastError}", TinyStyle, MainW), 0, y + 4, TinyStyle, t.Caution);

        if (_others.Count > 0) DrawOthers(g, MainW + ColGap, now, t);
    }

    static void DrawRoute(Graphics g, float y0, List<Row> rows, Journey j, Theme t)
    {
        const float railX = 9, textX = 28;
        var rail = t.TextTertiary.WithOpacity(0.55f);
        var live = BadgeYellow;

        // Rail first, so the dots sit on top of it
        float y = y0;
        var centers = new List<float>();
        foreach (var r in rows) { centers.Add(y + 9); y += r.Height; }
        for (int i = 0; i + 1 < rows.Count; i++)
        {
            float a = centers[i], b = centers[i + 1];
            if (rows[i + 1].Kind == RowKind.More || rows[i].Kind == RowKind.More)
                for (float d = a; d < b; d += 6) g.Line(railX, d, railX, MathF.Min(d + 3, b), rail, 2);
            else g.Line(railX, a, railX, b, i == 0 && rows[0].Kind == RowKind.Tram && j.Live ? live.WithOpacity(0.6f) : rail, 2);
        }

        y = y0;
        int away = j.StopsAway;
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            float c = centers[i];
            string time = r.Time.ToLocalTime().ToString("HH:mm");
            float timeW = g.MeasureText(time, SmallStyle).Width;
            float nameW = MainW - textX - timeW - 10;
            switch (r.Kind)
            {
                case RowKind.Tram:
                    if (j.Live)
                    {
                        g.FillCircle(railX, c, 9, live.WithOpacity(0.25f));
                        g.FillCircle(railX, c, 5, live);
                    }
                    else g.StrokeCircle(railX, c, 4, t.TextTertiary, 2);
                    g.Text(Fit(g, r.Name, new TextStyle(13, 600), nameW), textX, y, new TextStyle(13, 600), t.Text);
                    string stops = away == 1 ? "1 stop away" : $"{away} stops away";
                    string state = !j.Live ? $"Not on its way yet · {stops}" : j.AtStop ? $"Tram is here · {stops}" : $"Tram just left · {stops}";
                    g.Text(Fit(g, state, SmallStyle, MainW - textX), textX, y + 19, SmallStyle, j.Live ? live : t.TextSecondary);
                    g.Text(time, MainW - timeW, y + 1, SmallStyle, t.TextSecondary);
                    break;
                case RowKind.Stop:
                    g.FillCircle(railX, c, 4, t.TooltipBackground);
                    g.StrokeCircle(railX, c, 3.5f, t.TextTertiary, 2);
                    g.Text(Fit(g, r.Name, StopStyle, nameW), textX, y, StopStyle, t.TextSecondary);
                    g.Text(time, MainW - timeW, y + 1, SmallStyle, t.TextSecondary);
                    break;
                case RowKind.More:
                    g.Text(r.Count == 1 ? "1 more stop" : $"{r.Count} more stops", textX, y + 1, SmallStyle, t.TextTertiary);
                    break;
                case RowKind.Mine:
                    g.FillCircle(railX, c, 6.5f, t.TooltipBackground);
                    g.StrokeCircle(railX, c, 5.5f, t.Text, 2.5f);
                    var (mw, _) = g.MeasureText(Fit(g, r.Name, StopBold, nameW - 40), StopBold);
                    g.Text(Fit(g, r.Name, StopBold, nameW - 40), textX, y, StopBold, t.Text);
                    g.Text(" · you", textX + mw, y, StopStyle, t.TextSecondary);
                    g.Text(time, MainW - timeW, y + 1, new TextStyle(12, 600), t.Text);
                    break;
            }
            y += r.Height;
        }
    }

    void DrawOthers(Graphics g, float x, DateTimeOffset now, Theme t)
    {
        g.Text("ALSO IN YOUR CONFIG", x + 2, 2, CapsStyle, t.TextTertiary);
        float y = 26;
        float iw = SideW - 20;
        foreach (var o in _others)
        {
            float cx = x + 10;
            g.FillRoundRect(x, y, SideW, SideCardH, 7, t.TextTertiary.WithOpacity(0.10f));
            var rem = o.Remaining(now).ToList();
            var d = rem.FirstOrDefault();
            var tr = o.Tracking;

            // Badge, headsign, minutes
            string line = d?.Line ?? tr.Line ?? "–";
            var (bw, bh) = g.MeasureText(line, CardBadge);
            float badgeW = MathF.Max(20, bw + 10);
            g.FillRoundRect(cx, y + 9, badgeW, 18, 4, d != null ? BadgeYellow : t.TextTertiary.WithOpacity(0.5f));
            g.Text(line, cx + (badgeW - bw) / 2, y + 9 + (18 - bh) / 2, CardBadge, d != null ? BadgeText : t.Text);

            double m = d != null ? Math.Max(0, (d.Time - now).TotalMinutes) : 0;
            string big = d == null ? "–" : m < 1 ? "now" : ((int)m).ToString();
            var (nw, nh) = g.MeasureText(big, CardBig);
            var (uw, _) = d != null && m >= 1 ? g.MeasureText(" min", TinyStyle) : (0f, 0f);
            g.Text(big, cx + iw - nw - uw, y + 7, CardBig, t.Text);
            if (uw > 0) g.Text(" min", cx + iw - uw, y + 12, TinyStyle, t.TextSecondary);

            string head = d?.Headsign ?? tr.Direction ?? tr.Station;
            float headX = cx + badgeW + 7;
            g.Text(Fit(g, head, CardHead, iw - badgeW - 7 - nw - uw - 6), headX, y + 9, CardHead, t.Text);

            // Stop and walk
            string sub = tr.Station + (tr.MinMinutes > 0 ? $" · {tr.MinMinutes} min walk" : "");
            g.Text(Fit(g, sub, TinyStyle, iw), cx, y + 31, TinyStyle, t.TextSecondary);

            // Leave / next, or why there's nothing
            if (d != null)
            {
                int leave = (int)Math.Floor(m - tr.MinMinutes);
                string lead = tr.MinMinutes <= 0 ? $"At {d.Time.ToLocalTime():HH:mm}" : leave >= 1 ? $"Leave in {leave} min" : "Leave now";
                var lc = tr.MinMinutes <= 0 ? t.TextSecondary : leave <= 0 ? t.Caution : leave <= 5 ? t.Success : t.TextSecondary;
                g.Text(lead, cx, y + 48, TinyBold, lc);
                var then = rem.Skip(1).Take(2).Select(x => Math.Max(0, (int)(x.Time - now).TotalMinutes).ToString()).ToList();
                if (then.Count > 0)
                {
                    string s = "then " + string.Join(", ", then);
                    var (sw, _) = g.MeasureText(s, TinyStyle);
                    if (g.MeasureText(lead, TinyBold).Width + sw + 8 <= iw) g.Text(s, cx + iw - sw, y + 48, TinyStyle, t.TextTertiary);
                }

                // Mini track: the dot reaches the ring when it's time to leave
                float p = Progress(m - tr.MinMinutes);
                float ty = y + 67, x0 = cx + 2, x1 = cx + iw - 3;
                g.Line(x0, ty, x1, ty, t.TextTertiary.WithOpacity(0.45f), 2);
                g.StrokeCircle(x1, ty, 2.6f, t.Text, 1.2f);
                g.FillCircle(x0 + (x1 - x0) * p, ty, 3.2f, DelayColor(d.DelayMinutes, t));
            }
            else
            {
                string why = o.Error ?? (o.Updated == null ? "Loading…" : "No trams soon");
                g.Text(Fit(g, why.Split('\n')[0], TinyStyle, iw), cx, y + 48, TinyStyle, t.TextTertiary);
            }
            y += SideCardH + SideCardGap;
        }
    }

    /// <summary>Shortens <paramref name="s"/> with "…" until it fits <paramref name="width"/>.</summary>
    static string Fit(Graphics g, string s, TextStyle style, float width)
    {
        if (width <= 0) return "";
        if (g.MeasureText(s, style).Width <= width) return s;
        int lo = 0, hi = s.Length;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (g.MeasureText(s[..mid].TrimEnd() + "…", style).Width <= width) lo = mid; else hi = mid - 1;
        }
        return lo == 0 ? "…" : s[..lo].TrimEnd() + "…";
    }

    void BuildMenu(MenuBuilder m)
    {
        m.Item("Refresh now", Refresh)
         .Item("Edit settings…", () => AppKit.Open(_config.FilePath))
         .Separator()
         .Check("Start with Windows", _config.StartWithWindows, () =>
         {
             bool enabled = !_config.StartWithWindows;
             _config.SetStartWithWindows(enabled);
             AppKit.SetStartWithWindows(AppName, enabled);
         });
    }
}
