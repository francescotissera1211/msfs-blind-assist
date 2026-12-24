using System.Reflection;
using MSFSBlindAssist.Database;
using MSFSBlindAssist.Database.Models;
using MSFSBlindAssist.Navigation;
using MSFSBlindAssist.Services;
using MSFSBlindAssist.Settings;

namespace MSFSBlindAssist.Tests;

/// <summary>
/// "Slow for sharp turn." through <see cref="TaxiGuidanceManager.UpdatePosition"/>: once for a junction, and once more for a pilot who
/// has slowed right down or stopped and speeds up again before it.
/// </summary>
public class SharpTurnAdviceRearmTests
{
    private const double MetresPerDegree = 111132.0;
    private const string Advice = "Slow for sharp turn.";

    private static TaxiPath T(string name, double x1, double y1, double x2, double y2) => new()
    {
        Name = name, Type = "T", StartType = "N", EndType = "N", Width = 98,
        StartLat = y1 / MetresPerDegree, StartLon = x1 / MetresPerDegree, EndLat = y2 / MetresPerDegree, EndLon = x2 / MetresPerDegree,
    };

    /// <summary>
    /// A 400 m east, then B square to the right. How often the advice is said at <paramref name="knots"/> 45 m before the turn, then
    /// after <paramref name="slowest"/> knots, more than the 8 s cooldown later, at the same speed again 38 m before it.
    /// </summary>
    private static int Said(double knots, double slowest)
    {
        var graph = TaxiGraph.Build(new List<TaxiPath> { T("A", 0, 0, 400, 0), T("B", 400, 0, 400, -400) },
            new List<ParkingSpot>(), new List<StartPosition>());
        var speech = new SpeechCapture();
        var manager = new TaxiGuidanceManager(speech);
        Assert.Null(manager.LoadRoute(new NoAirport(), "TEST", 0, 0, 90,
            graph.FindNearestNode(-400 / MetresPerDegree, 400 / MetresPerDegree)!.NodeId, "Stand 1", new List<string> { "A", "B" },
            prebuiltGraph: graph));
        manager.StartGuidance(new UserSettings(), announceStart: false);

        void Frame(double x, double kts) => manager.UpdatePosition(0, x / MetresPerDegree, 90, 0, kts);
        Frame(355, knots);
        Assert.Single(speech.All, line => line.Contains(Advice, StringComparison.Ordinal));
        Frame(360, slowest);
        typeof(TaxiGuidanceManager).GetField("_lastSpeedWarningTime", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(manager, DateTime.UtcNow.AddSeconds(-9));
        Frame(362, knots);
        return speech.All.Count(line => line.Contains(Advice, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(10.0, 0.0)]
    [InlineData(10.0, 4.0)]
    [InlineData(12.0, 0.0)]
    public void A_pilot_who_slowed_right_down_and_speeds_up_again_hears_it_again(double knots, double slowest)
        => Assert.Equal(2, Said(knots, slowest));

    [Theory]
    [InlineData(10.0, 9.0)]
    [InlineData(12.0, 6.0)]
    public void A_pilot_still_taxiing_hears_it_once(double knots, double slowest)
        => Assert.Equal(1, Said(knots, slowest));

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
