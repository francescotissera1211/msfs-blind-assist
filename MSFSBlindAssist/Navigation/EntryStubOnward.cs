using MSFSBlindAssist.Database.Models;

namespace MSFSBlindAssist.Navigation;

/// <summary>
/// The way on from the end of a runway-destination route to the runway's pavement, for the entry
/// stub (<see cref="TaxiRoute.RunwayEntryStub"/>) of a route whose cut-off tail does not reach it.
///
/// <para>The stub is what <c>TaxiGuidanceManager.TruncateToHoldShort</c> cuts off behind the hold,
/// up to the route's destination node: the node nearest the runway's lineup point, which need not
/// be ON the runway. OTHH 34R via A (2026-12-26) ends at a node of A 7 m beside the pavement, 88 m
/// past the hold; that tail "never reached" the runway, was dropped, and after Continue the lineup
/// tone cut 50 degrees left across the grass inside A's curve. Where the destination node is the
/// hold itself there is no tail at all. The taxiway goes on to the runway in the graph, and this
/// finds it. The caller keeps the result only when its own reach test agrees ([STR-19]).</para>
/// </summary>
public static class EntryStubOnward
{
    /// <summary>
    /// The longest stub, from the hold line on: the measured distance a hold line still leads onto
    /// its runway within. KVPS 12's node 900 m to the side stays out of reach.
    /// </summary>
    public const double MaxStubMeters = RunwayReachGate.MaxWalkMeters;

    /// <summary>A turn sharper than this at one node goes back the way it came; no runway entry does.</summary>
    private const double MaxTurnDeg = 120.0;

    private const double SampleMeters = 5.0;

    /// <summary>
    /// The nodes after the route's last one, up to the first that brings the way onto the
    /// destination runway's pavement; null when there is no such way.
    ///
    /// <para>The shortest way that stays on the entry's taxiway (the route's last named one, or
    /// unnamed pavement), never over a node the route already used, never turning back, never onto a
    /// stand lead-in, never past a hold line that names only other runways, and never over another
    /// runway and off it again: one is touched only where it runs into the destination's own
    /// pavement (intersecting runways at a threshold), which the caller then names at the hold.</para>
    /// </summary>
    /// <param name="route">The whole route, before anything is cut off it.</param>
    /// <param name="alreadyMeters">How much of <see cref="MaxStubMeters"/> the cut-off tail uses.</param>
    public static IReadOnlyList<TaxiNode>? Find(
        TaxiGraph graph, TaxiRoute route, string destDesignator, double alreadyMeters)
    {
        if (route.Segments.Count == 0) return null;
        var last = route.Segments[^1];
        if (last.FromNode == null || last.ToNode == null) return null;

        string taxiway = route.Segments.LastOrDefault(s => !string.IsNullOrEmpty(s.TaxiwayName))?.TaxiwayName ?? "";
        var used = new HashSet<int>();
        foreach (var s in route.Segments)
        {
            if (s.FromNode != null) used.Add(s.FromNode.NodeId);
            if (s.ToNode != null) used.Add(s.ToNode.NodeId);
        }

        var destination = new List<RunwayShape>();
        var others = new List<RunwayShape>();
        foreach (var line in graph.RunwayCenterlines)
        {
            if (line == null) continue;
            (RouteRunwayCrossings.CenterlineHasDesignator(line, destDesignator) ? destination : others).Add(RunwayShape.For(line));
        }
        if (destination.Count == 0) return null;

        // Dijkstra over (node, the node it was entered from), as a turn depends on both.
        var start = new Step(last.ToNode, last.FromNode, null, false, 0.0);
        var queue = new PriorityQueue<Step, double>();
        queue.Enqueue(start, 0.0);
        var settled = new HashSet<(int Node, int From, bool OnOther)>();
        while (queue.TryDequeue(out var step, out _))
        {
            if (step.Reached) return NodesOf(step);
            if (!settled.Add((step.Node.NodeId, step.From.NodeId, step.OnOtherRunway))) continue;
            if (!graph.Adjacency.TryGetValue(step.Node.NodeId, out var edges)) continue;
            double inBearing = Bearing(step.From, step.Node);
            foreach (var edge in edges)
            {
                int nextId = edge.FromNodeId == step.Node.NodeId ? edge.ToNodeId : edge.FromNodeId;
                if (used.Contains(nextId) || !graph.Nodes.TryGetValue(nextId, out var next)) continue;
                if (next.Type == TaxiNodeType.Parking || TaxiGraph.IsStandBridge(edge) || TaxiGraph.IsParkingLeadIn(edge)) continue;
                if (!string.IsNullOrEmpty(edge.TaxiwayName)
                    && !string.Equals(edge.TaxiwayName, taxiway, StringComparison.OrdinalIgnoreCase)) continue;
                double meters = step.Meters + edge.DistanceMeters;
                if (alreadyMeters + meters > MaxStubMeters) continue;
                if (Math.Abs(TaxiGraph.NormalizeAngle(Bearing(step.Node, next) - inBearing)) > MaxTurnDeg) continue;

                bool onOther = step.OnOtherRunway;
                bool? reached = ReachesPavement(step.Node, next, destination, others, ref onOther);
                if (reached == null) continue;
                if (reached == false && GuardsOnlyOtherRunways(next, destDesignator)) continue;
                queue.Enqueue(new Step(next, step.Node, step, onOther, meters) { Reached = reached.Value }, meters);
            }
        }
        return null;
    }

    private sealed record Step(TaxiNode Node, TaxiNode From, Step? Previous, bool OnOtherRunway, double Meters)
    {
        public bool Reached { get; init; }
    }

    private static List<TaxiNode> NodesOf(Step end)
    {
        var nodes = new List<TaxiNode>();
        for (var s = end; s.Previous != null; s = s.Previous) nodes.Add(s.Node);
        nodes.Reverse();
        return nodes;
    }

    /// <summary>
    /// Whether the edge comes onto the destination runway's pavement; null when it leaves another
    /// runway's pavement first (that runway would be crossed after the one stop).
    /// </summary>
    private static bool? ReachesPavement(
        TaxiNode a, TaxiNode b, List<RunwayShape> destination, List<RunwayShape> others, ref bool onOther)
    {
        double length = TaxiGraph.FastDistanceMeters(a.Latitude, a.Longitude, b.Latitude, b.Longitude);
        int steps = Math.Max(1, (int)Math.Ceiling(length / SampleMeters));
        for (int k = 1; k <= steps; k++)
        {
            double t = (double)k / steps;
            double lat = a.Latitude + (b.Latitude - a.Latitude) * t;
            double lon = a.Longitude + (b.Longitude - a.Longitude) * t;
            if (destination.Any(s => s.Contains(lat, lon, 0.0))) return true;
            bool on = others.Any(s => s.Contains(lat, lon, 0.0));
            if (onOther && !on) return null;
            onOther = on;
        }
        return false;
    }

    private static bool GuardsOnlyOtherRunways(TaxiNode node, string destDesignator)
    {
        if (node.Type != TaxiNodeType.HoldShort && node.Type != TaxiNodeType.ILSHoldShort) return false;
        var named = RouteRunwayCrossings.HoldNodeDesignators(null, node.HoldShortName);
        string own = RouteRunwayCrossings.NormalizeDesignator(destDesignator);
        string reciprocal = RouteRunwayCrossings.NormalizeDesignator(RouteRunwayCrossings.Reciprocal(own));
        return named.Count > 0 && !named.Any(d => d == own || d == reciprocal);
    }

    private static double Bearing(TaxiNode a, TaxiNode b)
        => NavigationCalculator.CalculateBearing(a.Latitude, a.Longitude, b.Latitude, b.Longitude);
}
