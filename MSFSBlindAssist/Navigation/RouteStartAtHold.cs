using MSFSBlindAssist.Database.Models;

namespace MSFSBlindAssist.Navigation;

/// <summary>
/// The start of a route calculated at the hold line of the runway it goes to. The node nearest to an aircraft stopped at that line is the
/// line's own, and a route that starts there has the line behind its first segment: only a segment's END can be the destination stop
/// (<c>TaxiGuidanceManager.TruncateToHoldShort</c>), so the stop came at the next place the route offered: OTHH 34L on L, 2026-12-27, at
/// another taxiway's hold after a way round; on a drawn-out entry, 53 m from the centreline. Starting one node back makes the line
/// the end of the first segment again, where the stop is placed and called as on the way there.
/// </summary>
public static class RouteStartAtHold
{
    /// <summary>
    /// The node to start from instead of <paramref name="start"/>: the next one out from the runway, on the way the aircraft came, or
    /// <paramref name="start"/> itself unless that is a hold line of <paramref name="destDesignator"/>'s runway, or the node next in from
    /// one the aircraft stands at, with the aircraft at or short of the line (<see cref="RouteRunwayCrossings.StopPassedToleranceMetres"/>,
    /// as for every other stop), facing it, and off the pavement.
    /// </summary>
    public static TaxiNode Find(TaxiGraph graph, TaxiNode start, string? destDesignator,
        double aircraftLat, double aircraftLon, double aircraftHeadingTrue)
    {
        var centerline = string.IsNullOrWhiteSpace(destDesignator) ? null
            : graph.RunwayCenterlines.FirstOrDefault(c => c != null && RouteRunwayCrossings.CenterlineHasDesignator(c, destDesignator));
        if (centerline == null
            || RouteRunwayCrossings.RunwayWithinClearMargin(graph.RunwayCenterlines, aircraftLat, aircraftLon) != null)
            return start;

        var shape = RunwayShape.For(centerline);
        double Out(TaxiNode n) => Math.Abs(shape.Project(n.Latitude, n.Longitude).Lateral);
        bool IsLine(TaxiNode n) => n.Type is TaxiNodeType.HoldShort or TaxiNodeType.ILSHoldShort
            && RouteRunwayCrossings.HoldNodeDesignators(null, n.HoldShortName)
                .Any(d => RouteRunwayCrossings.CenterlineHasDesignator(centerline, d));

        // Without a clearance the start is the nearest node AHEAD, so from a line just under the nose it is the one beyond.
        var line = IsLine(start) ? start
            : NextOut(graph, start, Out).Where(IsLine)
                .Where(n => TaxiGraph.FastDistanceMeters(n.Latitude, n.Longitude, aircraftLat, aircraftLon)
                            <= RouteRunwayCrossings.RouteJoinMaxCrossTrackMetres)
                .MinBy(n => TaxiGraph.FastDistanceMeters(n.Latitude, n.Longitude, aircraftLat, aircraftLon));
        if (line == null) return start;

        TaxiNode? best = null;
        double bestOff = MaxOffHeadingDegrees;
        foreach (var back in NextOut(graph, line, Out))
        {
            double inward = NavigationCalculator.CalculateBearing(back.Latitude, back.Longitude, line.Latitude, line.Longitude);
            double off = Math.Abs(((inward - aircraftHeadingTrue) % 360.0 + 540.0) % 360.0 - 180.0);
            if (off > bestOff || MetresPast(line, inward, aircraftLat, aircraftLon) > RouteRunwayCrossings.StopPassedToleranceMetres)
                continue;
            best = back;
            bestOff = off;
        }
        return best ?? start;
    }

    /// <summary>The nodes joined to <paramref name="node"/> that lie further from the runway, stands left out.</summary>
    private static IEnumerable<TaxiNode> NextOut(TaxiGraph graph, TaxiNode node, Func<TaxiNode, double> distanceOut)
    {
        if (!graph.Adjacency.TryGetValue(node.NodeId, out var edges)) yield break;
        double here = distanceOut(node);
        foreach (var edge in edges)
            if (graph.Nodes.TryGetValue(edge.ToNodeId, out var n) && n.Type != TaxiNodeType.Parking && distanceOut(n) > here + 0.5)
                yield return n;
    }

    // Facing the line: beyond a right angle the aircraft is leaving the runway, or was pushed there tail first.
    private const double MaxOffHeadingDegrees = 90.0;

    /// <summary>How far past the line the aircraft is, along the way in; negative short of it.</summary>
    private static double MetresPast(TaxiNode line, double inwardBearing, double lat, double lon)
    {
        double metres = TaxiGraph.FastDistanceMeters(line.Latitude, line.Longitude, lat, lon);
        if (metres < 0.5) return 0.0;
        double bearing = NavigationCalculator.CalculateBearing(line.Latitude, line.Longitude, lat, lon);
        return metres * Math.Cos((bearing - inwardBearing) * Math.PI / 180.0);
    }
}
