using MSFSBlindAssist.Aircraft;
using MSFSBlindAssist.Aircraft.A350.Display;
using MSFSBlindAssist.SimConnect;

namespace MSFSBlindAssist.Tests.A350;

// The ND's VOR and localizer bars and its bearing pointers (the stand at OMDB, 2026-12-25, against the cockpit's own ND). The draw holds only
// the box round each, so they are read from the simulator's values the aircraft draws them from.
public class A350NdBeamsTests
{
    private const string Vor = "v2_nd_gate_rose_vor_165", Ls = "v2_nd_gate_rose_ls";

    private static A350DrawCapture Nd(string fixture) => A350Fixtures.OwnOf(fixture + ".json", "ND")!;

    /// <summary>The values as MSFSBA streams them: radio 1's and 2's VOR and the LS on radio 3.</summary>
    private static Dictionary<string, double> Streamed(double error1 = 3.177, double radial1 = -11.823, double has1 = 1, double errorLs = 36.695, double hasLs = 1) => new()
    {
        ["A350_AVAR_NAV_HAS_NAV_1"] = has1, ["A350_AVAR_NAV_RADIAL_ERROR_1"] = error1, ["A350_AVAR_NAV_RADIAL_1"] = radial1,
        ["A350_AVAR_NAV_HAS_NAV_2"] = 1, ["A350_AVAR_NAV_RADIAL_ERROR_2"] = -7.5, ["A350_AVAR_NAV_RADIAL_2"] = 179.8,
        ["A350_AVAR_NAV_HAS_LOCALIZER_3"] = hasLs, ["A350_AVAR_NAV_RADIAL_ERROR_3"] = errorLs,
    };

    private static A350NdBeams Beams(Dictionary<string, double> values) => A350NdBeams.From(k => values.TryGetValue(k, out var v) ? v : null);

    // Each error as the simulator had it with that course set, and where the cockpit's bar stood.
    [Theory]
    [InlineData(3.177, "Deviation bar: 0.6 dots right, cyan")]        // course 165
    [InlineData(-1.823, "Deviation bar: 0.4 dots left, cyan")]        // course 170
    [InlineData(48.177, "Deviation bar: at full scale, right, cyan")] // course 120
    [InlineData(178.177, "Deviation bar: 0.4 dots right, cyan")]      // course 350: the bearing's other end, the same side
    [InlineData(-178.177, "Deviation bar: 0.4 dots left, cyan")]
    [InlineData(0.1, "Deviation bar: centered, cyan")]
    public void The_vor_bar_is_said_in_dots_as_seen_along_the_course(double error, string said) =>
        Assert.Equal(said, Beams(Streamed(error1: error)).BarLine("VOR1"));

    [Fact]
    public void Each_receiver_has_its_own_bar()
    {
        var beams = Beams(Streamed(errorLs: -0.42));
        Assert.Equal("Deviation bar: 1.5 dots left, cyan", beams.BarLine("VOR2"));
        Assert.Equal("Localizer bar: 0.4 dots left, magenta", beams.BarLine("ILS1"));
        Assert.Equal("Localizer bar: 0.4 dots left, magenta", beams.BarLine("ILS2"));
        Assert.Null(beams.BarLine("ADF1"));
    }

    [Fact]
    public void A_radio_that_receives_nothing_or_is_unread_has_no_bar_and_no_pointer()
    {
        var none = Beams(Streamed(has1: 0, hasLs: 0));
        Assert.Null(none.BarLine("VOR1"));
        Assert.Null(none.PointerWords("VOR1"));
        Assert.Null(none.BarLine("ILS2"));
        var unread = Beams(new());
        Assert.Null(unread.BarLine("VOR1"));
        Assert.Null(unread.PointerWords("VOR2"));
    }

    [Theory]
    [InlineData(-11.823, "pointer at 168 on the compass")]
    [InlineData(-180.0, "pointer at 360 on the compass")]
    [InlineData(179.8, "pointer at 360 on the compass")]
    [InlineData(-175.0, "pointer at 005 on the compass")]
    [InlineData(90.0, "pointer at 270 on the compass")]
    public void A_pointer_is_said_where_its_head_stands(double radial, string said) =>
        Assert.Equal(said, Beams(Streamed(radial1: radial)).PointerWords("VOR1"));

    [Fact]
    public void Rose_vor_reads_its_frequency_its_bar_and_its_needle()
    {
        var lines = A350NdPage.Read(Nd(Vor), 1, 7, beams: Beams(Streamed())).Select(l => l.Spoken).ToList();
        int receiver = lines.IndexOf("Receiver: VOR1, 115.20, course 165, MIN, cyan");
        Assert.True(receiver >= 0, string.Join("\n", lines));
        Assert.Equal("Deviation bar: 0.6 dots right, cyan", lines[receiver + 1]);
        Assert.Contains("VOR1: MIN, 13.8 NM, pointer at 168 on the compass, white", lines);
        // The status display and the hotkey read the same.
        Assert.Contains("Deviation bar: 0.6 dots right, cyan", A350NdPage.Panel(Nd(Vor), beams: Beams(Streamed())));
    }

    [Fact]
    public void Rose_ls_reads_its_localizer_bar()
    {
        var lines = A350NdPage.Read(Nd(Ls), 0, 6, beams: Beams(Streamed())).Select(l => l.Spoken).ToList();
        int receiver = lines.IndexOf("Receiver: ILS2, 110.90, course 299, IDBR, magenta");
        Assert.True(receiver >= 0, string.Join("\n", lines));
        Assert.Equal("Localizer bar: at full scale, right, magenta", lines[receiver + 1]);
    }

    // No course set ("---"): the ND draws no course pointer, so there is no bar, whatever the radio receives.
    [Fact]
    public void Without_a_course_there_is_no_bar() =>
        Assert.DoesNotContain(A350NdPage.Read(Nd("v2_nd_cpt_vor_10"), 1, 5, beams: Beams(Streamed())), l => l.Spoken.Contains("bar:", StringComparison.Ordinal));

    // The vertical display's own next point, beyond its plot and cut away: DB586 at 808,646 on every range, never in the cockpit's picture.
    [Theory]
    [InlineData(Vor, 1)]
    [InlineData(Ls, 0)]
    public void The_vertical_displays_point_beyond_its_plot_is_no_name_on_the_map(string fixture, int mode)
    {
        Assert.Contains(Nd(fixture).Texts, t => t.Text.Trim() == "DB586" && t.Clipped);
        Assert.DoesNotContain(A350NdPage.Read(Nd(fixture), mode, 6), l => l.Spoken.Contains("DB586", StringComparison.Ordinal));
        Assert.DoesNotContain(A350GroundDisplays.ReadNd(Nd(fixture)), l => l.Contains("DB586", StringComparison.Ordinal));
    }

    [Fact]
    public void The_definition_reads_them_from_its_streamed_values()
    {
        var def = new IniBuildsA350Definition();
        var values = Streamed();
        foreach (string key in values.Keys) Assert.True(def.GetVariables().ContainsKey(key), key);
        def.Cached = (_, k) => values.TryGetValue(k, out var v) ? v : null;
        def.Attach(new SimConnectManager(IntPtr.Zero));
        Assert.Null(def.NdBeams(null));
        Assert.Contains("Deviation bar: 0.6 dots right, cyan", def.ReadDisplay(A350DarkTests.Panel("Captain ND"), Nd(Vor)));
    }
}
