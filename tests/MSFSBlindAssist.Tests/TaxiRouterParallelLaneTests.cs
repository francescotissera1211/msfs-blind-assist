// Characterization tests for where TaxiRouter leaves the LAST cleared taxiway for a stand
// (LeaveBeforeTheParallelLane, [RTE-43]).
//
// Regression pinned: OEJN (Jeddah), flown 2026-12-24, clearance "... K5, KA" to stand B13. The online names call both
// apron lanes KA, so the KA node nearest the stand is on the inner lane. The route passed B13's own lead-in, turned onto
// B12L to reach that lane and came back along it: 230 m and an 80 and a 90 degree turn 55 m apart, for 106 m straight in.
//
// Fixture: the real node coordinates (fs2024 navdata), named as they were that night.

using MSFSBlindAssist.Database.Models;
using MSFSBlindAssist.Navigation;

namespace MSFSBlindAssist.Tests;

public class TaxiRouterParallelLaneTests
{
    private static readonly (double Lat, double Lon)
        KaWest = (21.66889190673828, 39.16699981689453), KaB14 = (21.66874122619629, 39.16755676269531),
        KaBefore = (21.668569564819336, 39.16793441772461), KaB13 = (21.66849708557129, 39.16807556152344),
        KaAfter = (21.66843605041504, 39.16817092895508), KaB12 = (21.66817283630371, 39.16853332519531),
        InnerB12 = (21.66830062866211, 39.16868591308594), InnerMid = (21.66847038269043, 39.168479919433594),
        InnerEnd = (21.668598175048828, 39.16828918457031), B13Line = (21.668663024902344, 39.168182373046875),
        StandB13 = (21.66930389404297, 39.16861343383789);

    private static TaxiPath P((double Lat, double Lon) a, (double Lat, double Lon) b, string name)
        => new TaxiPath
        {
            StartLat = a.Lat, StartLon = a.Lon, EndLat = b.Lat, EndLon = b.Lon,
            Name = name, Type = "T", StartType = "N", EndType = "N", Width = 98.0,
        };

    /// <param name="link">The name of the 21 m link between the two lanes.</param>
    /// <param name="leadIn">Whether B13's lead-in meets the outer lane.</param>
    private static (TaxiGraph Graph, TaxiRouter Router) Build(string link = "B12L", bool leadIn = true)
    {
        var paths = new List<TaxiPath>
        {
            P(KaWest, KaB14, "KA"), P(KaB14, KaBefore, "KA"), P(KaBefore, KaB13, "KA"), P(KaB13, KaAfter, "KA"), P(KaAfter, KaB12, "KA"),
            P(KaB12, InnerB12, link),
            P(InnerB12, InnerMid, "KA"), P(InnerMid, InnerEnd, "KA"), P(InnerEnd, B13Line, ""),
            P(B13Line, StandB13, "B13"),
        };
        if (leadIn) paths.Add(P(KaB13, B13Line, "B13"));
        var graph = TaxiGraph.Build(paths, new List<ParkingSpot>(), new List<StartPosition>());
        return (graph, new TaxiRouter(graph));
    }

    private static int NodeAt(TaxiGraph graph, (double Lat, double Lon) at) => graph.FindNearestNode(at.Lat, at.Lon)!.NodeId;

    private static List<int> Route(TaxiGraph graph, TaxiRouter router, (double Lat, double Lon) from, (double Lat, double Lon) to, bool runway = false)
        => router.FindConstrainedPath(NodeAt(graph, from), NodeAt(graph, to), new List<string> { "KA" }, runway)!
            .Segments.Select(s => s.ToNode.NodeId).ToList();

    [Fact]
    public void The_last_taxiway_is_left_at_the_stands_own_lead_in_not_on_its_parallel_lane()
    {
        var (graph, router) = Build();
        var route = Route(graph, router, KaWest, StandB13);
        Assert.Equal(new[] { KaB14, KaBefore, KaB13, B13Line, StandB13 }.Select(n => NodeAt(graph, n)), route);
    }

    [Fact]
    public void The_parallel_lane_is_taken_where_it_is_the_way_to_the_stand()
    {
        var (graph, router) = Build(leadIn: false);
        var route = Route(graph, router, KaWest, StandB13);
        Assert.Contains(NodeAt(graph, KaB12), route);
        Assert.Contains(NodeAt(graph, InnerMid), route);
        Assert.Equal(NodeAt(graph, StandB13), route[^1]);
    }

    // An unnamed hop is a gap in one taxiway's names: the clearance goes on past it.
    [Fact]
    public void An_unnamed_link_is_the_taxiway_itself()
    {
        var (graph, router) = Build(link: "");
        Assert.Contains(NodeAt(graph, InnerB12), Route(graph, router, KaWest, StandB13));
    }

    // Joined right at the stand's lead-in, the taxiway would have no leg left: a cleared taxiway is never dropped whole.
    [Fact]
    public void A_cleared_taxiway_is_never_dropped_whole()
    {
        var (graph, router) = Build();
        var route = Route(graph, router, KaB13, StandB13);
        Assert.Equal(NodeAt(graph, KaAfter), route[0]);
        Assert.Equal(NodeAt(graph, StandB13), route[^1]);
    }

    // A leg that ends on the taxiway itself was asked for as far as that point.
    [Fact]
    public void A_destination_on_the_taxiways_other_lane_is_driven_to()
    {
        var (graph, router) = Build();
        var route = Route(graph, router, KaWest, InnerEnd);
        Assert.Contains(NodeAt(graph, InnerB12), route);
        Assert.Equal(NodeAt(graph, InnerEnd), route[^1]);
    }
}
