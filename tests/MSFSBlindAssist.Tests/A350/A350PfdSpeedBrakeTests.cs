using MSFSBlindAssist.Aircraft.A350.Display;

namespace MSFSBlindAssist.Tests.A350;

/// <summary>The speed brake and the ground spoilers on the PFD's wing symbol (bottom left), which has no text: the boxes are those of the
/// recordings of 2026-12-24 at OMDB (none, half and full lever) and of the flights before (armed; out on the runway).</summary>
public class A350PfdSpeedBrakeTests
{
    private static readonly DrawnShape Half = Fill(138.5f, 902.0f, 162.4f, 921.3f, "green"), Full = Fill(127.0f, 890.1f, 149.0f, 919.7f, "green"),
        AtRest = Fill(139.4f, 920.0f, 168.5f, 928.5f, "green"), Upright = Fill(128.0f, 898.0f, 131.0f, 919.0f, "green"),
        Arrow = Fill(124.0f, 884.0f, 137.0f, 898.0f, "cyan");

    private static DrawnShape Fill(float x0, float y0, float x1, float y1, string color) => new("fill", x0, y0, x1, y1, 0, A350Rgba.Of(color));

    /// <summary>The wing itself, its slat and the flap's scale: drawn whatever the spoilers do.</summary>
    private static readonly DrawnShape[] Wing =
    {
        new("stroke", 90.2f, 919.2f, 172.8f, 942.8f, 0, A350Rgba.Of("white")), Fill(91, 925, 93, 941, "white"),
        new("stroke", 78.1f, 924.2f, 92.2f, 941.8f, 0, A350Rgba.Of("white")), new("stroke", 169.2f, 926.9f, 195.2f, 942.8f, 0, A350Rgba.Of("white")),
    };

    private static A350DrawCapture Capture(params DrawnText[] texts) =>
        new("DU_A350 0", texts, Array.Empty<DrawnFrame>(), Array.Empty<DrawnElement>(), null, 0);

    private static string? Line(params DrawnShape[] drawn) =>
        A350PfdSpeedBrake.Line(Capture() with { Shapes = Wing.Concat(drawn).ToArray() });

    [Fact]
    public void Nothing_is_said_while_nothing_is_drawn_above_the_wing()
    {
        Assert.Null(Line());
        Assert.Null(A350PfdSpeedBrake.Line(Capture()));
    }

    [Fact]
    public void The_pointer_is_said_against_the_scales_two_marks()
    {
        Assert.Equal("Speed brake: half, green", Line(Half));
        Assert.Equal("Speed brake: full, green", Line(Full));
    }

    /// <summary>Between the marks, from the module's own tables (angle, hinge and length by the lever): 0.25 and 0.75 of the travel.</summary>
    [Fact]
    public void Between_the_marks_the_line_says_so()
    {
        Assert.Equal("Speed brake: less than half, green", Line(Fill(140.0f, 913.5f, 168.0f, 922.4f, "green")));
        Assert.Equal("Speed brake: more than half, green", Line(Fill(133.5f, 896.9f, 157.2f, 920.6f, "green")));
    }

    [Fact]
    public void The_arrow_is_the_ground_spoilers_armed_and_the_upright_pointer_their_extension()
    {
        Assert.Equal("Ground spoilers: armed, cyan", Line(Arrow, AtRest));
        Assert.Equal("Ground spoilers: extended, green", Line(Arrow, Upright));
        Assert.Equal("Speed brake: half, green; ground spoilers: armed, cyan", Line(Arrow, Half));
    }

    [Fact]
    public void The_pfds_lines_say_it_right_after_the_flaps()
    {
        var capture = Capture(new DrawnText("FULL", 150, 1000, 0, 0, 0, A350Rgba.Of("green"))) with { Shapes = Wing.Append(Full).ToArray() };
        var lines = A350Pfd.Read(capture).ToList();
        int flaps = lines.FindIndex(l => l.StartsWith("Flaps: ", StringComparison.Ordinal));
        Assert.True(flaps >= 0, string.Join(" / ", lines));
        Assert.Equal("Speed brake: full, green", lines[flaps + 1]);
    }
}
