using System.Text.RegularExpressions;
using MSFSBlindAssist.Navigation;

namespace MSFSBlindAssist.Tests;

/// <summary>
/// An earlier exit taken because the aircraft slowed down sooner than planned stays on the planned exit's side of the runway
/// (OMDB 30L, 2026-12-26: K8 on the left was planned, M11 on the right, 128 ft before it, was taken instead, and the way to the
/// stand then led back across the runway just landed on).
/// </summary>
public class RolloutEarlierExitSideTests
{
    private static LandingExit Exit(string name, string side) => new() { TaxiwayName = name, ExitSide = side };

    [Theory]
    [InlineData("Right", "Left", false)]
    [InlineData("Left", "Right", false)]
    [InlineData("Left", "Left", true)]
    [InlineData("left", "Left", true)]
    [InlineData("", "Left", true)]
    [InlineData("Right", "", true)]
    public void An_earlier_exit_is_offered_only_on_the_planned_side_or_where_a_side_is_unknown(
        string earlier, string planned, bool offered)
        => Assert.Equal(offered, RolloutExitGate.IsOnThePlannedSide(Exit("M11", earlier), Exit("K8", planned)));

    // The wiring, from the source text: the scan sits in the rollout frame, which no unit test builds.
    [Fact]
    public void The_undershoot_scan_asks_for_the_side()
    {
        string source = Source("Services", "TaxiGuidanceManager.Rollout.cs");
        Assert.Matches(new Regex(
            @"ROLLOUT_UNDERSHOOT_ENTRY_GS_KTS && cooldownOk\)[\s\S]{0,3000}?IsOnThePlannedSide\(e, _rolloutExit\)\)\s*continue;[\s\S]{0,3000}?UNDERSHOOT: retargeting"),
            source);
    }

    private static string Source(params string[] path)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "MSFSBlindAssist.sln")))
                return File.ReadAllText(Path.Combine([dir.FullName, "MSFSBlindAssist", .. path]));
        throw new InvalidOperationException($"MSFSBlindAssist.sln was not found above {AppContext.BaseDirectory}");
    }
}
