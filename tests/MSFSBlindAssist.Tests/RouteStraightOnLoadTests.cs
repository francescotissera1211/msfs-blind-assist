using MSFSBlindAssist.Database;
using MSFSBlindAssist.Database.Models;
using MSFSBlindAssist.Navigation;
using MSFSBlindAssist.Services;

namespace MSFSBlindAssist.Tests;

/// <summary>
/// [RTE-44] with [RTE-39] in <see cref="TaxiGuidanceManager.LoadRoute"/>: which leading taxiways are left out is judged on the
/// route the pilot gets. Where the way straight on makes too long a lead-in and the route that turns round is taken after all, the
/// taxiway only the way straight on drove is left out and said.
/// </summary>
public class RouteStraightOnLoadTests
{
    private const double MetresPerDegree = 111132.0;

    private static TaxiPath T(string name, double x1, double y1, double x2, double y2) => new()
    {
        Name = name, Type = "T", StartType = "N", EndType = "N", Width = 98,
        StartLat = y1 / MetresPerDegree, StartLon = x1 / MetresPerDegree, EndLat = y2 / MetresPerDegree, EndLon = x2 / MetresPerDegree,
    };

    /// <summary>
    /// The aircraft at the origin, heading north. Behind it X leads down to B, whose west end is the junction with A: cleared "A, B, C"
    /// the route goes out to it and straight back. Ahead Y goes round to A's far end (<paramref name="yNorth"/> sets how far round).
    /// </summary>
    private static TaxiGraph Field(double yNorth) => TaxiGraph.Build(new List<TaxiPath>
    {
        T("X", 0, 10, 0, -100), T("B", -80, -100, 0, -100), T("B", 0, -100, 400, -100), T("C", 400, -100, 400, -500),
        T("Y", 0, 10, 0, yNorth), T("Y", 0, yNorth, -350, yNorth), T("Y", -350, yNorth, -350, -100), T("A", -350, -100, -80, -100),
    }, new List<ParkingSpot>(), new List<StartPosition>());

    private static string Load(double yNorth)
    {
        var graph = Field(yNorth);
        var manager = new TaxiGuidanceManager(new SpeechCapture());
        string? error = manager.LoadRoute(new NoAirport(), "TEST", 0, 0, 0,
            graph.FindNearestNode(-500 / MetresPerDegree, 400 / MetresPerDegree)!.NodeId, "Stand 1", new List<string> { "A", "B", "C" }, prebuiltGraph: graph);
        Assert.Null(error);
        return manager.LastRouteSummary ?? "";
    }

    [Fact]
    public void The_route_that_turns_round_after_all_leaves_out_the_taxiway_it_only_turns_back_at()
    {
        string summary = Load(yNorth: 200);   // 840 m of Y to A, 128 m away: too long a lead-in
        Assert.Contains("Taxiway A is not on the way from here and was left out.", summary);
        Assert.DoesNotContain("turns back the way it came", summary);
    }

    [Fact]
    public void The_way_straight_on_keeps_the_taxiway_it_drives()
    {
        string summary = Load(yNorth: 60);    // 560 m of Y
        Assert.DoesNotContain("left out", summary);
        Assert.Contains("First taxi via Y to reach A.", summary);
    }

    private sealed class NoAirport : IAirportDataProvider
    {
        public bool DatabaseExists => true;
        public string DatabaseType => "Fake";
        public string DatabasePath => "";
        public Airport? GetAirport(string icao) => new() { ICAO = icao };
        public List<Runway> GetRunways(string icao) => new();
        public ILSData? GetILSForRunway(string icao, string runwayName) => null;
        public List<ParkingSpot> GetParkingSpots(string icao) => new();
        public bool AirportExists(string icao) => true;
        public int GetAirportCount() => 1;
        public int GetRunwayCount() => 0;
        public int GetParkingSpotCount() => 0;
        public HashSet<string> GetAllAirportICAOs() => new() { "TEST" };
        public List<string> GetNearbyAirportICAOs(double latitude, double longitude, double radiusNm) => new();
        public List<StartPosition> GetRunwayStarts(string icao) => new();
        public List<TaxiPath> GetTaxiPaths(string icao) => new();
    }
}
