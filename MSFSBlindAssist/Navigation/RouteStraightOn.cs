using MSFSBlindAssist.Database.Models;

namespace MSFSBlindAssist.Navigation;

/// <summary>Where the aircraft stands and which way it points, for a route that starts at it.</summary>
public readonly record struct RouteAircraft(double Latitude, double Longitude, double HeadingTrue);

/// <summary>
/// The way straight on for a cleared route that would open by turning the aircraft round ([RTE-44]).
/// The router scores where the first cleared taxiway meets the next by the way there and on to the
/// DESTINATION, knowing neither which way the aircraft points nor where the clearance goes from there.
/// OTHH, 2026-12-24: rolling north along L9 after landing, cleared "L9, K, L11 ..." to a gate in the
/// south; L9 meets K 177 m ahead and 140 m behind, the one behind is nearer the gate, and the route
/// opened with a turn-round on the taxiway although L11 lies north. A taxiway is no place to turn an
/// airliner round, so the same clearance is tried from each junction the aircraft reaches going on.
/// </summary>
public static class RouteStraightOn
{
    /// <summary>A leg pointing more than this off the nose is a turn-round (as the landing-exit retry reads it).</summary>
    public const double BehindDegrees = 120.0;
    /// <summary>A shorter leg gives no direction.</summary>
    public const double MinLegMetres = 3.0;
    /// <summary>The way on is also refused for a turn-round this soon after the taxiway is joined.</summary>
    public const double AfterJoinMetres = 100.0;
    /// <summary>How much longer than the route with the turn-round the way straight on may be.</summary>
    public const double MaxExtraMetres = 1000.0;
    /// <summary>The route starts at the aircraft: a start further off is reached some other way.</summary>
    public const double StartReachMetres = 100.0;
    /// <summary>Hop over an edge of another name between two nodes of the taxiway, as the router's own legs take.</summary>
    private const double MaxHopMetres = 50.0;
    /// <summary>Junctions tried, nearest first.</summary>
    private const int MaxJunctions = 6;

    /// <summary>
    /// The route for the same clearance that goes straight on, or null where <paramref name="turning"/>
    /// does not open by turning round or nothing ahead reaches the cleared taxiway as well.
    /// On the first cleared taxiway the aircraft goes on along it to a junction with the next one; off it,
    /// by any way to it. <paramref name="clearedFrom"/> builds the rest of the clearance from there.
    /// </summary>
    public static TaxiRoute? Find(TaxiGraph graph, TaxiRoute turning, int destinationNodeId,
        IReadOnlyList<string> clearance, RouteAircraft aircraft, IReadOnlySet<int> blocked,
        Func<int, List<string>, TaxiRoute?> clearedFrom, Func<TaxiRoute, TaxiRoute, TaxiRoute?> join,
        Func<IReadOnlyList<int>, TaxiRoute> build)
    {
        if (clearance.Count == 0 || turning.ConstrainedFallbackReason != null) return null;
        if (!TurnsRoundAtStart(turning, aircraft.HeadingTrue)) return null;
        var start = turning.Segments[0].FromNode;
        if (TaxiGraph.FastDistanceMeters(aircraft.Latitude, aircraft.Longitude, start.Latitude, start.Longitude) > StartReachMetres)
            return null;

        var onFirst = new HashSet<int>(graph.GetNodesOnTaxiway(clearance[0]));
        bool along = onFirst.Contains(start.NodeId);
        // On the only cleared taxiway there is no junction to reach: the way on is the router's.
        if (along && clearance.Count < 2) return null;
        var goals = along ? new HashSet<int>(graph.GetNodesOnTaxiway(clearance[1]).Where(onFirst.Contains)) : onFirst;
        var rest = clearance.Skip(along ? 1 : 0).ToList();

        TaxiRoute? best = null;
        foreach (var leg in LegsAhead(graph, start.NodeId, goals, along ? clearance[0] : null, onFirst, aircraft.HeadingTrue, blocked))
        {
            if (leg[^1] == destinationNodeId) continue;
            var onward = clearedFrom(leg[^1], rest);
            if (onward is not { Segments.Count: > 0 } || onward.ConstrainedFallbackReason != null) continue;
            // Never back over the ground just taxied: that is the same turn-round, made later.
            var driven = new HashSet<int>(leg.Take(leg.Count - 1));
            if (onward.Segments.Any(s => driven.Contains(s.ToNode.NodeId))) continue;
            var first = build(leg);
            var route = join(first, onward);
            if (route == null || route.TotalDistanceMeters > turning.TotalDistanceMeters + MaxExtraMetres) continue;
            if (best != null && route.TotalDistanceMeters >= best.TotalDistanceMeters) continue;
            if (TurnsRoundAtStart(route, aircraft.HeadingTrue)
                || TurnsRoundWithin(route, first.TotalDistanceMeters + AfterJoinMetres)) continue;
            if (MeetsMoreRunways(graph, route, turning)) continue;
            best = route;
        }
        return best;
    }

    /// <summary>True when the route's first real leg points back past the aircraft.</summary>
    public static bool TurnsRoundAtStart(TaxiRoute route, double headingTrue)
    {
        var leg = route.Segments.FirstOrDefault(s => s.DistanceMeters >= MinLegMetres);
        return leg != null && OffNose(leg.BearingDegrees, headingTrue) > BehindDegrees;
    }

    /// <summary>True when the route turns round between two real legs within its first metres.</summary>
    public static bool TurnsRoundWithin(TaxiRoute route, double metres)
    {
        double run = 0;
        double? before = null;
        foreach (var s in route.Segments)
        {
            if (run > metres) return false;
            run += s.DistanceMeters;
            if (s.DistanceMeters < MinLegMetres) continue;
            if (before is { } b && OffNose(s.BearingDegrees, b) > BehindDegrees) return true;
            before = s.BearingDegrees;
        }
        return false;
    }

    private static double OffNose(double bearing, double heading)
        => Math.Abs(TaxiGraph.NormalizeAngle(bearing - heading));

    /// <summary>True when the way on enters or crosses any runway more often than the turning route does.</summary>
    private static bool MeetsMoreRunways(TaxiGraph graph, TaxiRoute route, TaxiRoute turning)
    {
        var runways = graph.RunwayCenterlines.Where(r => r != null).ToList();
        var before = Met(turning);
        return Met(route).Any(p => p.Value > before.GetValueOrDefault(p.Key));

        Dictionary<string, int> Met(TaxiRoute r)
            => RunwayRouteClassifier.ClassifyAll(RunwayRouteClassifier.NodesFrom(r.Segments, 0), runways)
                .GroupBy(p => $"{p.Runway.Name1}/{p.Runway.Name2}")
                .ToDictionary(g => g.Key, g => g.Count());
    }

    /// <summary>
    /// The shortest way from the start to each of the nearest goals that leaves ahead: no first edge
    /// behind the aircraft, and never through a goal already reached.
    /// </summary>
    private static List<List<int>> LegsAhead(TaxiGraph graph, int start, HashSet<int> goals, string? taxiway,
        HashSet<int> onTaxiway, double headingTrue, IReadOnlySet<int> blocked)
    {
        var legs = new List<List<int>>();
        var cost = new Dictionary<int, double> { [start] = 0 };
        var from = new Dictionary<int, int>();
        var done = new HashSet<int>();
        var open = new PriorityQueue<int, double>();
        open.Enqueue(start, 0);
        while (open.Count > 0 && legs.Count < MaxJunctions)
        {
            int at = open.Dequeue();
            if (!done.Add(at)) continue;
            if (at != start && goals.Contains(at))
            {
                var leg = new List<int> { at };
                while (from.TryGetValue(leg[^1], out int before)) leg.Add(before);
                leg.Reverse();
                legs.Add(leg);
                if (taxiway == null) continue;   // on to the next cleared taxiway elsewhere, not along it from here
            }
            if (!graph.Adjacency.TryGetValue(at, out var edges)) continue;
            foreach (var edge in edges)
            {
                if (done.Contains(edge.ToNodeId) || blocked.Contains(edge.ToNodeId)) continue;
                if (at == start && OffNose(edge.BearingDegrees, headingTrue) > BehindDegrees) continue;
                if (taxiway != null && !edge.TaxiwayName.Equals(taxiway, StringComparison.OrdinalIgnoreCase)
                    && !(edge.DistanceMeters <= MaxHopMetres && onTaxiway.Contains(edge.ToNodeId))) continue;
                double c = cost[at] + edge.DistanceMeters;
                if (c >= cost.GetValueOrDefault(edge.ToNodeId, double.MaxValue)) continue;
                cost[edge.ToNodeId] = c;
                from[edge.ToNodeId] = at;
                open.Enqueue(edge.ToNodeId, c);
            }
        }
        return legs;
    }
}
