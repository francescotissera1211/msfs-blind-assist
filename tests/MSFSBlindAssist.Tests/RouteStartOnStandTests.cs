using MSFSBlindAssist.Database.Models;
using MSFSBlindAssist.Navigation;

namespace MSFSBlindAssist.Tests;

/// <summary>
/// A plain route (no taxiways named) from a stand starts at that stand. Found at OTHH C8 on 2026-12-26: the aircraft stood 4 m from
/// the stand's own point, the search for a start AHEAD skips every point within 5 m, and the next one within 90 degrees of the nose
/// was C6, the stand next door, 68 m to the right. The route to A1 began on C6's lead-in, and the route to C6 could not be built at
/// all. Metres on the equator, north then east, as in <see cref="OrphanParkingIslandBridgeTests"/>; the places are C8's and C6's.
/// </summary>
public class RouteStartOnStandTests
{
    private const double M = 1.0 / 111132.0;
    private const double NoseIn = 68;

    private static TaxiPath Path(string type, string end, double n1, double e1, double n2, double e2, string name = "") => new()
    {
        Name = name, Type = type, Width = 60, StartType = "N", EndType = end,
        StartLat = n1 * M, StartLon = e1 * M, EndLat = n2 * M, EndLon = e2 * M,
    };

    private static readonly TaxiGraph Graph = TaxiGraph.Build(new List<TaxiPath>
    {
        Path("P", "P", -12, -40, 4, 0), Path("PT", "N", -33, -92, -12, -40),       // C8
        Path("P", "P", -80, -14, -63, 27), Path("PT", "N", -100, -65, -80, -14),   // C6
        Path("PT", "N", -33, -92, -56, -83, "W1"), Path("PT", "N", -56, -83, -100, -65, "W1"),
    }, new List<ParkingSpot>(), new List<StartPosition>(), null);

    private static (int North, int East) StartFrom(double north, double east, double heading)
    {
        var node = Graph.FindNearestNodeInDirection(north * M, east * M, heading, excludeBridgeOnlyStandStubs: true)!;
        return ((int)Math.Round(node.Latitude / M), (int)Math.Round(node.Longitude / M));
    }

    /// <summary>Along the stand's own line: on its point, as it stood at C8, and 8, 15 and 25 m either side of it (another
    /// aircraft's stop is further in or out than the point).</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(-8)]
    [InlineData(-25)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(15)]
    [InlineData(25)]
    public void Parked_nose_in_the_route_starts_at_the_stand_itself(double furtherIn)
    {
        double a = NoseIn * Math.PI / 180;
        Assert.Equal((4, 0), StartFrom(4 + furtherIn * Math.Cos(a), furtherIn * Math.Sin(a), NoseIn));
    }

    [Fact]
    public void Parked_nose_out_on_the_point_it_starts_at_the_stand_too()
        => Assert.Equal((4, 0), StartFrom(4, 0, NoseIn + 180));

    /// <summary>Out of the stand, on the way past it, ahead still counts: here the stand's point is the nearest one, 14 m to the left
    /// and a little behind, and its lead-in lies across the nose, not behind the tail.</summary>
    [Fact]
    public void Passing_a_stand_it_starts_ahead_as_before()
        => Assert.Equal((-63, 27), StartFrom(-5, 11, NoseIn + 90));
}
