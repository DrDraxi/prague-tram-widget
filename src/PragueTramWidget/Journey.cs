using System.Text.Json;
using TaskbarWidget;

namespace PragueTramWidget;

/// <summary>One stop of a trip (GTFS stop_times), with its scheduled time as seconds since the service day's midnight.</summary>
public sealed record TripStop(string StopId, string Name, int Sequence, int Seconds);

/// <summary>Where a tracked vehicle is: the sequence number of the last stop it reached.</summary>
public sealed record VehiclePosition(int LastSequence, bool AtStop, DateTimeOffset? Updated);

public sealed record JourneyStop(string Name, DateTimeOffset Time);

/// <summary>
/// The tram's way to your stop. <see cref="Stops"/> runs from where the tram is (its last stop, or the trip's
/// first stop when it isn't on its way yet) to your stop, inclusive, with predicted times.
/// </summary>
public sealed record Journey(string TripId, bool Live, bool AtStop, IReadOnlyList<JourneyStop> Stops, DateTimeOffset? PositionAt)
{
    public int StopsAway => Stops.Count - 1;

    /// <summary>
    /// Builds the journey for <paramref name="dep"/>, or null when your stop isn't on the trip or the tram has
    /// already passed it. Times are shifted from the schedule by the departure's own prediction, so they include
    /// the current delay.
    /// </summary>
    public static Journey? Build(Departure dep, IReadOnlyList<TripStop> stops, VehiclePosition? pos)
    {
        if (dep.TripId == null || dep.StopId == null || stops.Count == 0) return null;
        var mine = stops.FirstOrDefault(s => s.StopId == dep.StopId);
        if (mine == null) return null;

        int from = pos?.LastSequence ?? stops[0].Sequence;
        if (from > mine.Sequence) return null;
        var list = stops.Where(s => s.Sequence >= from && s.Sequence <= mine.Sequence)
            .OrderBy(s => s.Sequence)
            .Select(s => new JourneyStop(s.Name, dep.Time.AddSeconds(s.Seconds - mine.Seconds)))
            .ToList();
        if (list.Count == 0) return null;
        return new Journey(dep.TripId, pos != null, pos?.AtStop ?? false, list, pos?.Updated);
    }
}

/// <summary>Golemio trip (stop list) and vehicle-position lookups for the route line in the hover card.</summary>
public static class Trips
{
    const string Api = "https://api.golemio.cz/v2/";
    static readonly Dictionary<string, List<TripStop>> StopsCache = new();
    static readonly object Gate = new();

    /// <summary>Blocking — call from a background thread. Null when the trip can't be looked up.</summary>
    public static Journey? Fetch(string? apiKey, Departure dep)
    {
        if (string.IsNullOrEmpty(apiKey) || dep.TripId is not { Length: > 0 } tripId) return null;
        var headers = new Dictionary<string, string> { ["x-access-token"] = apiKey };

        List<TripStop>? stops;
        lock (Gate) StopsCache.TryGetValue(tripId, out stops);
        if (stops == null)
        {
            var res = Get(Api + "gtfs/trips/" + Uri.EscapeDataString(tripId) + "?includeStopTimes=true&includeStops=true", headers);
            if (res == null) return null;
            try { stops = ParseStops(res); } catch { return null; }
            if (stops.Count == 0) return null;
            lock (Gate)
            {
                if (StopsCache.Count > 40) StopsCache.Clear(); // a trip id is only reused on another day
                StopsCache[tripId] = stops;
            }
        }

        VehiclePosition? pos = null;
        var vp = Get(Api + "vehiclepositions/" + Uri.EscapeDataString(tripId), headers);
        if (vp != null) { try { pos = ParsePosition(vp); } catch { } }
        return Journey.Build(dep, stops, pos);
    }

    static byte[]? Get(string url, Dictionary<string, string> headers)
    {
        try
        {
            var r = Http.Get(url, headers);
            return r.IsSuccess ? r.Body : null; // 404: not tracked yet
        }
        catch { return null; }
    }

    internal static List<TripStop> ParseStops(byte[] json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<TripStop>();
        if (!doc.RootElement.TryGetProperty("stop_times", out var times) || times.ValueKind != JsonValueKind.Array) return list;
        foreach (var t in times.EnumerateArray())
        {
            string? id = Str(t, "stop_id");
            int? seq = t.TryGetProperty("stop_sequence", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : null;
            int? secs = Seconds(Str(t, "departure_time") ?? Str(t, "arrival_time"));
            string? name = t.TryGetProperty("stop", out var st) && st.ValueKind == JsonValueKind.Object
                && st.TryGetProperty("properties", out var p) && p.ValueKind == JsonValueKind.Object ? Str(p, "stop_name") : null;
            if (id == null || seq == null || secs == null) continue;
            list.Add(new TripStop(id, name ?? id, seq.Value, secs.Value));
        }
        return list.OrderBy(x => x.Sequence).ToList();
    }

    internal static VehiclePosition? ParsePosition(byte[] json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("properties", out var props) || props.ValueKind != JsonValueKind.Object) return null;
        if (!props.TryGetProperty("last_position", out var lp) || lp.ValueKind != JsonValueKind.Object) return null;
        if (lp.TryGetProperty("tracking", out var tr) && tr.ValueKind == JsonValueKind.False) return null;
        if (!lp.TryGetProperty("last_stop", out var ls) || ls.ValueKind != JsonValueKind.Object
            || !ls.TryGetProperty("sequence", out var seq) || seq.ValueKind != JsonValueKind.Number) return null;
        bool atStop = Str(lp, "state_position") == "at_stop";
        DateTimeOffset? at = lp.TryGetProperty("origin_timestamp", out var ts) && ts.ValueKind == JsonValueKind.String
            && ts.TryGetDateTimeOffset(out var v) ? v : null;
        return new VehiclePosition(seq.GetInt32(), atStop, at);
    }

    /// <summary>"16:29:00" (or past midnight, "25:10:00") → seconds since the service day's midnight.</summary>
    internal static int? Seconds(string? hms)
    {
        if (hms == null) return null;
        var p = hms.Split(':');
        if (p.Length < 2 || !int.TryParse(p[0], out int h) || !int.TryParse(p[1], out int m)) return null;
        int s = p.Length > 2 && int.TryParse(p[2], out int x) ? x : 0;
        return h * 3600 + m * 60 + s;
    }

    static string? Str(JsonElement e, string prop) =>
        e.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
}
