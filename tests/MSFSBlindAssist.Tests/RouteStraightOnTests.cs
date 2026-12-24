using MSFSBlindAssist.Database.Models;
using MSFSBlindAssist.Navigation;
using static MSFSBlindAssist.Tests.OthhL9JunctionFixture;

namespace MSFSBlindAssist.Tests;

/// <summary>
/// [RTE-44]: a cleared route does not open by turning the aircraft round when going on ahead reaches the same cleared taxiway.
/// OTHH 2026-12-24 14:17: stopped on L9, heading 349, K 177 m ahead and 140 m behind, cleared north to L11; the gate is in the
/// south, so the router took the K junction behind.
/// </summary>
public class RouteStraightOnTests
{
    private static readonly TaxiGraph Graph = Build();

    private static int Node((double Lat, double Lon) p) => KbosHcJunctionFixture.Node(Graph, p);

    private static TaxiRoute Route(RouteAircraft? aircraft, params string[] clearance)
        => new TaxiRouter(Graph) { Aircraft = aircraft }.FindConstrainedPath(Node(Ahead), Node(KSouth), clearance.ToList())!;

    private static bool Passes(TaxiRoute route, (double Lat, double Lon) p) => route.Segments.Any(s => s.ToNode.NodeId == Node(p));

    [Fact]
    public void On_the_exit_the_route_goes_on_to_the_junction_ahead_not_back_to_the_one_behind()
    {
        string[] clearance = { "L9", "K", "L11", "J", "L10", "K" };
        var turning = Route(null, clearance);
        Assert.True(RouteStraightOn.TurnsRoundAtStart(turning, OnL9.HeadingTrue));   // as it was said live
        Assert.True(Passes(turning, JunctionBehind));

        var route = Route(OnL9, clearance);
        Assert.False(RouteStraightOn.TurnsRoundAtStart(route, OnL9.HeadingTrue));
        Assert.Null(route.ConstrainedFallbackReason);
        Assert.True(route.TotalDistanceMeters < turning.TotalDistanceMeters);
        Assert.Equal(new[] { "L9", "K", "L11", "J", "L10", "K" }, Names(route));
        // K is joined at the junction ahead: L9 all the way to it.
        Assert.Equal(Node(JunctionAhead), route.Segments.Last(s => s.TaxiwayName == "L9").ToNode.NodeId);
        Assert.Equal(Node(KSouth), route.Segments[^1].ToNode.NodeId);
    }

    [Fact]
    public void With_the_exit_left_out_of_the_clearance_the_way_to_the_first_taxiway_goes_on_ahead_too()
    {
        string[] clearance = { "K", "L11", "J", "L10", "K" };
        Assert.True(RouteStraightOn.TurnsRoundAtStart(Route(null, clearance), OnL9.HeadingTrue));

        var route = Route(OnL9, clearance);
        Assert.False(RouteStraightOn.TurnsRoundAtStart(route, OnL9.HeadingTrue));
        Assert.Equal(new[] { "L9", "K", "L11", "J", "L10", "K" }, Names(route));
    }

    [Fact]
    public void Facing_the_junction_the_router_took_nothing_changes()
    {
        string[] clearance = { "L9", "K", "L11", "J", "L10", "K" };
        var facingBack = OnL9 with { HeadingTrue = 168.88 };
        Assert.Equal(Route(null, clearance).TotalDistanceMeters, Route(facingBack, clearance).TotalDistanceMeters, 3);
    }

    [Fact]
    public void Nothing_ahead_that_meets_the_next_taxiway_leaves_the_route_as_it_was()
    {
        // South along K from between L10 and L11: L11 lies behind only, and K ahead never meets it.
        var south = new RouteAircraft(25.286510, 51.593697, 158.0);
        var router = new TaxiRouter(Graph) { Aircraft = south };
        int start = Node((25.286510, 51.593697));
        var route = router.FindConstrainedPath(start, Node((25.286940, 51.594578)), new List<string> { "K", "L11", "J" })!;
        Assert.True(RouteStraightOn.TurnsRoundAtStart(route, south.HeadingTrue));
    }

    [Fact]
    public void A_start_away_from_the_aircraft_is_not_judged_by_its_heading()
    {
        var far = OnL9 with { Latitude = OnL9.Latitude + 0.002 };
        Assert.True(RouteStraightOn.TurnsRoundAtStart(Route(far, "L9", "K", "L11", "J", "L10", "K"), OnL9.HeadingTrue));
    }

    private static string[] Names(TaxiRoute route)
    {
        var names = new List<string>();
        foreach (var s in route.Segments)
            if (s.TaxiwayName.Length > 0 && (names.Count == 0 || names[^1] != s.TaxiwayName)) names.Add(s.TaxiwayName);
        return names.ToArray();
    }
}
