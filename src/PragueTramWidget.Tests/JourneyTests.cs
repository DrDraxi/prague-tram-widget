using System.Text;
using PragueTramWidget;

namespace PragueTramWidget.Tests;

public sealed class JourneyTests
{
    static byte[] B(string s) => Encoding.UTF8.GetBytes(s);

    const string Trip = """
    { "stop_times": [
      { "stop_id": "A", "stop_sequence": 1, "departure_time": "16:40:00", "stop": { "properties": { "stop_name": "First" } } },
      { "stop_id": "B", "stop_sequence": 2, "departure_time": "16:42:00", "stop": { "properties": { "stop_name": "Second" } } },
      { "stop_id": "C", "stop_sequence": 3, "departure_time": "16:45:30", "stop": { "properties": { "stop_name": "Third" } } },
      { "stop_id": "D", "stop_sequence": 4, "departure_time": "16:48:00", "stop": { "properties": { "stop_name": "Mine" } } },
      { "stop_id": "E", "stop_sequence": 5, "departure_time": "16:50:00", "stop": { "properties": { "stop_name": "After" } } }
    ] }
    """;

    static Departure Dep(string stop, DateTimeOffset at) => new("17", "Modřany", "B", stop, at, 1, "17_1_1");

    [Fact]
    public void ParsesStopsInOrder()
    {
        var stops = Trips.ParseStops(B(Trip));
        Assert.Equal(new[] { "First", "Second", "Third", "Mine", "After" }, stops.Select(s => s.Name));
        Assert.Equal(16 * 3600 + 45 * 60 + 30, stops[2].Seconds);
    }

    [Fact]
    public void ParsesVehiclePosition()
    {
        var p = Trips.ParsePosition(B("""{ "properties": { "last_position": { "last_stop": { "id": "B", "sequence": 2 }, "state_position": "at_stop", "origin_timestamp": "2026-12-11T16:43:00+01:00", "tracking": true } } }"""));
        Assert.NotNull(p);
        Assert.Equal(2, p!.LastSequence);
        Assert.True(p.AtStop);
        Assert.Null(Trips.ParsePosition(B("""{ "properties": { "last_position": { "last_stop": { "sequence": 2 }, "tracking": false } } }""")));
    }

    [Fact]
    public void JourneyRunsFromTheTramToYourStopWithPredictedTimes()
    {
        var stops = Trips.ParseStops(B(Trip));
        var at = new DateTimeOffset(2026, 12, 11, 16, 49, 0, TimeSpan.FromHours(1)); // a minute late at "Mine"
        var j = Journey.Build(Dep("D", at), stops, new VehiclePosition(2, false, null))!;
        Assert.Equal(new[] { "Second", "Third", "Mine" }, j.Stops.Select(s => s.Name));
        Assert.Equal(2, j.StopsAway);
        Assert.True(j.Live);
        Assert.Equal(at.AddMinutes(-6), j.Stops[0].Time);
    }

    [Fact]
    public void JourneyWithoutPositionStartsAtTheFirstStop()
    {
        var j = Journey.Build(Dep("D", DateTimeOffset.Now), Trips.ParseStops(B(Trip)), null)!;
        Assert.False(j.Live);
        Assert.Equal(3, j.StopsAway);
    }

    [Fact]
    public void NoJourneyOnceTheTramPassedYourStop() =>
        Assert.Null(Journey.Build(Dep("D", DateTimeOffset.Now), Trips.ParseStops(B(Trip)), new VehiclePosition(5, false, null)));

    [Fact]
    public void ListsEveryConfigEntryOnce()
    {
        var dir = Directory.CreateTempSubdirectory("tram-test-").FullName;
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, """
            { "TimeWindows": [
                { "StartTime": "16:00", "EndTime": "18:10", "Days": "Mon-Fri", "StationName": "Karlovo náměstí", "LineNumber": "3", "Direction": "Sídliště Modřany", "MinMinutes": 5 },
                { "StartTime": "16:00", "EndTime": "00:00", "StationName": "Jiráskovo náměstí", "LineNumber": "17", "Direction": "Modřany", "MinMinutes": 10 },
                { "StartTime": "05:00", "EndTime": "08:00", "StationName": "Jiráskovo náměstí", "LineNumber": "17", "Direction": "Modřany", "MinMinutes": 10 }
              ],
              "DefaultConfig": { "StationName": "Jiráskovo náměstí", "LineNumber": "17", "Direction": "Libuš" } }
            """);
            var all = new TramConfig(path).All();
            Assert.Equal(new[] { "3", "17", "17" }, all.Select(t => t.Line));
            Assert.Equal("Libuš", all[2].Direction);
        }
        finally { Directory.Delete(dir, true); }
    }
}
