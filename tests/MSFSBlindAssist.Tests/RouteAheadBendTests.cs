// One bend is one turn notice (RouteAhead.BendAt). OTHH, 2026-12-26: taxiway WL turns 160 degrees
// left in eight corners of about 21 degrees, 20 m apart, and each corner had its own notice: "In 40
// metres, left." six times in 33 seconds, and never that the bend is a long one.

using MSFSBlindAssist.Database.Models;
using MSFSBlindAssist.Navigation;

namespace MSFSBlindAssist.Tests;

public class RouteAheadBendTests
{
    private const double SharpDeg = 60.0;   // TaxiGuidanceManager.SHARP_TURN_ANGLE_DEG

    // A route from its pieces' names, lengths and bearings, with real node positions.
    private static List<TaxiRouteSegment> Route(params (string Taxiway, double Metres, double Bearing)[] pieces)
    {
        var route = new List<TaxiRouteSegment>();
        double lat = 25.27, lon = 51.60;
        int id = 1;
        var from = new TaxiNode { NodeId = id++, Latitude = lat, Longitude = lon };
        double? before = null;
        foreach (var (taxiway, metres, bearing) in pieces)
        {
            double rad = bearing * Math.PI / 180.0;
            lat += metres * Math.Cos(rad) / 111132.0;
            lon += metres * Math.Sin(rad) / (111132.0 * Math.Cos(lat * Math.PI / 180.0));
            var to = new TaxiNode { NodeId = id++, Latitude = lat, Longitude = lon };
            double turn = before is double b ? ((bearing - b + 540.0) % 360.0) - 180.0 : 0.0;
            route.Add(new TaxiRouteSegment
            {
                FromNode = from, ToNode = to, TaxiwayName = taxiway, DistanceMeters = metres, BearingDegrees = bearing,
                TurnAngleDegrees = turn, TurnDirection = Math.Abs(turn) < 20.0 ? "straight" : turn > 0 ? "right" : "left",
            });
            from = to;
            before = bearing;
        }
        return route;
    }

    private static List<TaxiRouteSegment> OthhWl() => Route(
        ("W1", 60, 338), ("WL", 23, 328), ("WL", 19, 302), ("WL", 19, 280), ("WL", 18, 259), ("WL", 21, 236),
        ("WL", 18, 215), ("WL", 19, 190), ("WL", 23, 169), ("W2", 47, 157), ("W2", 10, 166), ("W2", 25, 183));

    [Fact]
    public void The_corners_of_one_bend_are_one_bend_to_its_last_corner()
    {
        var bend = RouteAhead.BendAt(OthhWl(), 1, SharpDeg);

        Assert.Equal(7, bend.LastIndex);                  // the corner onto the last piece of WL
        Assert.Equal(-159.0, bend.TotalDegrees, 1.0);     // 328 round to 169
    }

    [Fact]
    public void A_bend_begins_and_ends_with_its_slighter_corners()
    {
        // OTHH W2 after WL: 17, 26, 24 and 16 degrees to the right.
        var route = Route(("W2", 47, 166), ("W2", 25, 183), ("W2", 19, 209), ("W2", 20, 233), ("W2", 38, 249));

        var bend = RouteAhead.BendAt(route, 1, SharpDeg);

        Assert.Equal(3, bend.LastIndex);
        Assert.Equal(66.0, bend.TotalDegrees, 1.0);
    }

    [Fact]
    public void A_corner_the_other_way_is_a_turn_of_its_own()
    {
        var route = Route(("A", 60, 0), ("A", 20, 330), ("A", 20, 300), ("A", 20, 330), ("A", 60, 0));

        Assert.Equal(1, RouteAhead.BendAt(route, 0, SharpDeg).LastIndex);
    }

    [Fact]
    public void A_corner_farther_on_than_the_bend_gap_is_a_turn_of_its_own()
    {
        var route = Route(("A", 60, 0), ("A", RouteAhead.BendGapMetres + 5.0, 330), ("A", 60, 300));

        var bend = RouteAhead.BendAt(route, 0, SharpDeg);

        Assert.Equal(0, bend.LastIndex);
        Assert.Equal(-30.0, bend.TotalDegrees, 1.0);
    }

    [Fact]
    public void A_sharp_corner_keeps_its_own_notice()
    {
        var sharpSecond = Route(("A", 60, 0), ("A", 20, 330), ("A", 60, 250));
        var sharpFirst = Route(("A", 60, 0), ("A", 20, 280), ("A", 60, 250));

        Assert.Equal(0, RouteAhead.BendAt(sharpSecond, 0, SharpDeg).LastIndex);
        Assert.Equal(0, RouteAhead.BendAt(sharpFirst, 0, SharpDeg).LastIndex);
    }

    [Fact]
    public void A_kink_that_begins_a_turn_the_other_way_is_no_part_of_the_bend()
    {
        // KSEA, spot 5 to A 4: a small left kink 4 m before a sharp right. There the route turns right.
        var route = Route(("A", 60, 0), ("A", 30, 330), ("A", 4, 310), ("A", 60, 40));

        Assert.Equal(0, RouteAhead.BendAt(route, 0, SharpDeg).LastIndex);
    }

    [Fact]
    public void A_bend_ends_at_a_hold_short_and_at_a_change_of_taxiway()
    {
        var held = Route(("A", 60, 0), ("A", 20, 330), ("A", 20, 300), ("A", 60, 270));
        held[1].IsHoldShortPoint = true;
        var changing = Route(("A", 60, 0), ("A", 20, 330), ("B", 20, 300), ("B", 60, 270));

        Assert.Equal(0, RouteAhead.BendAt(held, 0, SharpDeg).LastIndex);
        Assert.Equal(0, RouteAhead.BendAt(changing, 0, SharpDeg).LastIndex);
    }

    [Fact]
    public void The_corners_of_a_bend_already_said_stay_silent()
    {
        // The manager needs a loaded route to run, so its use of the helper is pinned from its source.
        string source = File.ReadAllText(Path.Combine(RepoRoot(),
            "MSFSBlindAssist", "Services", "TaxiGuidanceManager.Announcements.cs"));

        Assert.Contains("RouteAhead.BendAt(_route.Segments, junction.Index, SHARP_TURN_ANGLE_DEG)", source);
        Assert.Contains("if (IsInSaidBend(junction.Index)) return;", source);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MSFSBlindAssist.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
