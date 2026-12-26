// The way on from a runway hold to the pavement is found by the pure EntryStubOnward (EntryStubOnwardTests);
// TaxiGuidanceManager has no test harness, so this pins from the source that the manager asks it with the hold, the
// takeoff heading and the route's entry, keeps the result only when its own reach test agrees, and that both
// reach verdicts take the stub into account ([STR-19]).

using System;
using System.IO;
using System.Text.RegularExpressions;
using MSFSBlindAssist.Navigation;

namespace MSFSBlindAssist.Tests;

public class EntryStubWiringTests
{
    private static readonly string Routing =
        File.ReadAllText(Path.Combine(RepoRoot(), "MSFSBlindAssist", "Services", "TaxiGuidanceManager.Routing.cs"));

    [Fact]
    public void A_tail_that_does_not_reach_the_runway_is_continued_and_judged_again()
    {
        Assert.Matches(@"if \(!reachesRunway && destDesignator != null && _graph != null\s+" +
            @"&& Navigation\.EntryStubOnward\.Find\(_graph, route, truncateAt, destDesignator, _lineupHeadingTrue, entryNode\) is \{ \} onward\)\s+" +
            @"\{\s+stub\.AddRange\(onward\);\s+alsoOn = RunwaysOnEntryStub\(stub, destDesignator, out reachesRunway\);", Routing);
        Assert.Contains("route.RunwayEntryStub = reachesRunway ? stub : null;", Routing);
        // Before the tail is cut off the route: the way on starts at the route's own end.
        Assert.True(Routing.IndexOf("EntryStubOnward.Find(", StringComparison.Ordinal)
            < Routing.IndexOf("route.Segments.RemoveRange(truncateAt + 1", StringComparison.Ordinal));
    }

    // A route whose stub leads onto the runway was still said not to reach it, and the lineup that followed the stub
    // could be broken off with "This route does not reach Runway X".
    [Fact]
    public void Both_reach_verdicts_take_the_stub_into_account()
    {
        Assert.Equal(2, Regex.Matches(Routing, @"RunwayReachGate\.Evaluate\(").Count);
        Assert.Matches(@"WithEntryStub\(RunwayReachGate\.Evaluate\([^;]+RUNWAY_REACH_MAX_WALK_M\), EntryStubMeetsRunwayNearEntry\(route, destinationName, destinationNodeId\)\);", Routing);
        Assert.Matches(@"WithEntryStub\(RunwayReachGate\.Evaluate\([^;]+RUNWAY_REACH_MAX_WALK_M\), EntryStubMeetsRunwayNearEntry\(newRoute, _destinationName, _destinationNodeId\)\);", Routing);
        Assert.Contains("MeetsRunwayNearEntry(_graph, route.RunwayEntryStub, designator, _lineupHeadingTrue, entry);", Routing);
    }

    [Theory]
    [InlineData(RunwayReachVerdict.EndsAsideOfRunway)]
    [InlineData(RunwayReachVerdict.StopsShortOfRunway)]
    [InlineData(RunwayReachVerdict.Reaches)]
    public void A_route_with_an_entry_stub_reaches_its_runway(RunwayReachVerdict verdict)
    {
        var judged = new RunwayReachResult(verdict, 450.0, double.PositiveInfinity);
        var with = RunwayReachGate.WithEntryStub(judged, true);
        Assert.Equal(RunwayReachVerdict.Reaches, with.Verdict);
        Assert.Null(RunwayReachGate.DescribeFailure(with, "Runway 34R", m => $"{m} m"));
        Assert.False(RunwayReachGate.EndsFarFromRunway(with, 450.0));
        Assert.Equal(judged, RunwayReachGate.WithEntryStub(judged, false));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MSFSBlindAssist.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("MSFSBlindAssist.sln not found above the test folder");
    }
}
