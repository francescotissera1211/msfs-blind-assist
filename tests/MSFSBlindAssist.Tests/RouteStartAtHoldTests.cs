using MSFSBlindAssist.Database;
using MSFSBlindAssist.Database.Models;
using MSFSBlindAssist.Navigation;
using MSFSBlindAssist.Services;

namespace MSFSBlindAssist.Tests;

/// <summary>
/// Calculate pressed while the aircraft stands at the hold line of the runway it is routed to. OTHH 34L on L, 2026-12-27: the route
/// started ON that line's node, so the line was behind its first segment and could not stop it. The stop came at the next place the
/// route offered: another taxiway's hold after a way round, or, on a drawn-out entry as here, 53 m from the runway's centreline.
/// </summary>
public class RouteStartAtHoldTests
{
    private static TaxiPath T(string name, double e1, double n1, double e2, double n2, string startType = "N", string endType = "N") => new()
    {
        Name = name, Type = "T", StartType = startType, EndType = endType, Width = 98,
        StartLat = RunwayFixture.Lat(n1), StartLon = RunwayFixture.Lon(e1), EndLat = RunwayFixture.Lat(n2), EndLon = RunwayFixture.Lon(e2),
    };

    /// <summary>Runway 09 from the origin east; L comes down to it from the north, its hold line at 121 m, then bends onto the runway.</summary>
    private static TaxiGraph Field() => TaxiGraph.Build(new List<TaxiPath>
    {
        T("L", 15, 400, 15, 145), T("L", 15, 145, 15, 121, endType: "HSND"), T("L", 15, 121, 17, 104, startType: "HSND"),
        T("L", 17, 104, 25, 78), T("L", 25, 78, 39, 53), T("L", 39, 53, 57, 33), T("L", 57, 33, 80, 17), T("L", 80, 17, 102, 6),
    }, new List<ParkingSpot>(),
    new List<StartPosition>
    {
        new() { RunwayName = "09", Latitude = RunwayFixture.Lat(0), Longitude = RunwayFixture.Lon(0), Heading = 90 },
        new() { RunwayName = "27", Latitude = RunwayFixture.Lat(0), Longitude = RunwayFixture.Lon(3000), Heading = 270 },
    },
    new List<Runway>
    {
        new()
        {
            RunwayID = "09", StartLat = RunwayFixture.Lat(0), StartLon = RunwayFixture.Lon(0),
            EndLat = RunwayFixture.Lat(0), EndLon = RunwayFixture.Lon(3000), Heading = 90, Width = 197, Length = 3000 / 0.3048,
        },
    });

    private static TaxiRoute Load(double north, double heading = 180, bool cleared = true)
        => LoadInto(north, heading, cleared).CurrentRoute!;

    private static TaxiGuidanceManager LoadInto(double north, double heading = 180, bool cleared = true)
    {
        var graph = Field();
        var manager = new TaxiGuidanceManager(new SpeechCapture());
        Assert.Null(manager.LoadRoute(new NoAirport(), "TEST", RunwayFixture.Lat(north), RunwayFixture.Lon(15), heading,
            graph.FindNearestNode(RunwayFixture.Lat(6), RunwayFixture.Lon(102))!.NodeId, "Runway 09",
            cleared ? new List<string> { "L" } : null,
            destinationHeading: 90, destinationThresholdLat: RunwayFixture.Lat(0), destinationThresholdLon: RunwayFixture.Lon(60),
            destinationHeadingTrue: 90, isRunwayDestination: true, prebuiltGraph: graph));
        return manager;
    }

    // The same day, live: the line lay 3 m behind, and "Sharp turn right onto taxiway L." came right before "Stop. Hold short of ...".
    [Theory]
    [InlineData(126)]
    [InlineData(121)]
    [InlineData(117)]
    [InlineData(113)]
    public void No_turn_is_called_to_a_line_already_reached(double north)
        => Assert.Null(LoadInto(north).LastRouteInitialTurnCue);

    [Fact]
    public void Short_of_the_line_and_facing_the_other_way_the_turn_is_called()
        => Assert.NotNull(LoadInto(300, heading: 0).LastRouteInitialTurnCue);

    private static double North(TaxiNode node) => Math.Round((node.Latitude - RunwayFixture.BaseLat) * RunwayFixture.M);

    [Theory]
    [InlineData(300, true)]     // on the way there
    [InlineData(135, true)]     // short of the line: the node nearest to it, and the one ahead, is the line's own
    [InlineData(125, true)]
    [InlineData(121, true)]     // on it
    [InlineData(117, true)]     // stopped a few metres past it
    [InlineData(121, false)]    // and without a clearance, where the shortest way is taken
    [InlineData(117, false)]
    public void The_route_stops_at_the_line_the_aircraft_stands_at(double north, bool cleared)
    {
        var last = Load(north, cleared: cleared).Segments[^1];
        Assert.Equal(121.0, North(last.ToNode));
        Assert.True(last.IsHoldShortPoint);
    }

    // Past the line by more than the 10 m every other hold allows, the aircraft is on its way in: nothing sends it back.
    [Fact]
    public void An_aircraft_well_past_the_line_is_not_taken_back_to_it()
        => Assert.True(North(Load(108).Segments[0].FromNode) <= 121.0);

    // Off the runway and stopped with the line behind it: the route must not open by turning towards the way it is facing first.
    [Fact]
    public void An_aircraft_facing_away_from_the_runway_starts_as_before()
        => Assert.Equal(121.0, North(Load(125, heading: 0).Segments[0].FromNode));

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
