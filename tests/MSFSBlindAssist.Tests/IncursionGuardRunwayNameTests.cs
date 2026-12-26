// The end of a runway the incursion guard names. The scenery names each painted hold line after the runway end
// nearer to it, so one runway has lines called 12R and lines called 30L. OMDB, 2026-12-26: "Stop. Hold short of
// runway 30L", then, across the very same line, "Crossing runway 12R at K7." and "Passing the runway 12R at M10B
// hold line.". The guard now says the end the route was announced with.

using System.IO;
using MSFSBlindAssist.Database.Models;
using MSFSBlindAssist.Navigation;

namespace MSFSBlindAssist.Tests;

public class IncursionGuardRunwayNameTests
{
    private static TaxiRoute RouteAcross(params string[] designators) => new()
    {
        RunwayEvents = designators
            .Select(d => new TaxiRouteRunwayEvent { Kind = RunwayEventKind.Crossing, Designator = d }).ToList(),
    };

    [Theory]
    [InlineData("runway 12R at K7", "runway 30L at K7")]
    [InlineData("runway 12R at M10B", "runway 30L at M10B")]
    [InlineData("runway 12R", "runway 30L")]
    [InlineData("M10B, Runway 12R", "M10B, Runway 30L")]
    public void A_line_of_a_runway_the_route_crosses_is_called_by_the_end_the_route_was_told_with(
        string scenery, string said)
        => Assert.Equal(said, RouteRunwayCrossings.AsTheRouteNames(RouteAcross("30L"), "Runway 30R", scenery));

    [Fact]
    public void So_is_a_line_of_the_runway_taxied_to()
        => Assert.Equal("runway 30R at M13",
            RouteRunwayCrossings.AsTheRouteNames(RouteAcross("30L"), "Runway 30R", "runway 12L at M13"));

    [Fact]
    public void An_unpadded_scenery_name_is_the_same_runway()
        => Assert.Equal("runway 22R at D5",
            RouteRunwayCrossings.AsTheRouteNames(RouteAcross("22R"), null, "runway 4L at D5"));

    [Fact]
    public void Each_runway_of_a_shared_line_is_named_on_its_own()
        => Assert.Equal("runway 27 and runway 01",
            RouteRunwayCrossings.AsTheRouteNames(RouteAcross("27"), null, "runway 09 and runway 01"));

    [Theory]
    // A name the route itself used stays, whatever else it used.
    [InlineData("runway 12R at K7", "12R", "30L")]
    // The parallel runway is another runway.
    [InlineData("runway 12L at M13", "30L")]
    // No event, and a line that names no runway.
    [InlineData("runway 12R at K7")]
    [InlineData("runway", "30L")]
    [InlineData("A5", "30L")]
    public void Any_other_line_keeps_the_scenerys_name(string scenery, params string[] crossed)
        => Assert.Equal(scenery, RouteRunwayCrossings.AsTheRouteNames(RouteAcross(crossed), "Gate F 23", scenery));

    [Fact]
    public void Without_a_route_the_scenerys_name_is_said()
        => Assert.Equal("runway 12R at K7", RouteRunwayCrossings.AsTheRouteNames(null, null, "runway 12R at K7"));

    // TaxiGuidanceManager has no harness ([VP-1]): the guard's three sentences are pinned from its source.
    [Fact]
    public void The_guard_says_that_name_in_every_sentence()
    {
        string source = File.ReadAllText(Path.Combine(RepoRoot(), "MSFSBlindAssist", "Services", "TaxiGuidanceManager.cs"));

        Assert.Contains("RouteRunwayCrossings.AsTheRouteNames(_route, ", source);
        Assert.Contains("$\"Crossing {said}.\"", source);
        Assert.Contains("$\"Passing the {said} hold line.\"", source);
        Assert.Equal(2, source.Split("$\"Warning: approaching {said}, off route.\"").Length - 1);
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "MSFSBlindAssist.sln"))) return dir.FullName;
        throw new InvalidOperationException("repository root not found");
    }
}
