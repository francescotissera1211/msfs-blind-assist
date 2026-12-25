using MSFSBlindAssist.Aircraft;
using MSFSBlindAssist.SimConnect;

namespace MSFSBlindAssist.Tests;

/// <summary>[SIM-23]: another aircraft loaded in the running sim is taken (its wing span judges the stands, its type
/// docking's door), a repeated answer is not.</summary>
public class AircraftIdentityTests
{
    private const string A350 = "A350-900 (Default Cabin)";

    [Theory]
    [InlineData(A350, "A350-900", 212.4, false)]              // the same answer again
    [InlineData(" " + A350 + " ", "A350-900", 212.43, false)] // as read, before trimming; a rounding
    [InlineData("XCub Asobo", "ATCCOM.AC_MODEL_CC19.0.text", 34.3, true)]
    [InlineData("A350-900 (ULR)", "A350-900", 212.4, true)]
    [InlineData(A350, "A350-900", 209, true)]
    [InlineData(A350, "A35K", 212.4, true)]
    [InlineData("", "A35K", 0, false)]                        // mid-load: no title, no aircraft
    [InlineData(null, "", 0, false)]
    public void Another_aircraft_is_told_by_title_model_or_span(string? title, string model, double span, bool another) =>
        Assert.Equal(another, SimConnectManager.IsAnotherAircraft(A350, "A350-900", 212.4, title, model, span));

    /// <summary>Kept over the end of the connection, the A350's title made the next simulator's start "a flight in the A350", and
    /// Blind Assist said that its displays cannot be read (2026-12-25).</summary>
    [Fact]
    public void The_end_of_the_connection_forgets_the_aircraft()
    {
        var sim = new SimConnectManager(IntPtr.Zero);
        sim.TakeIdentityForTest(A350, "A359", 212.4);
        Assert.Equal((A350, "A359", 212.4), (sim.CurrentAircraftTitle, sim.CurrentAircraftIcaoType, sim.AircraftWingSpan));

        sim.ForgetIdentity();

        Assert.Equal(("", "", 0d), (sim.CurrentAircraftTitle, sim.CurrentAircraftIcaoType, sim.AircraftWingSpan));
        Assert.False(IniBuildsA350Definition.InA350Flight(true, sim.CurrentAircraftTitle, sim.CurrentAircraftIcaoType));
    }

    [Theory]
    [InlineData(true, A350, "A359", true)]
    [InlineData(true, A350, "", true)]                        // the type is read a moment after the title
    [InlineData(true, "Qatar Airways A7-ALA", "A359", true)]  // a livery's title need not name the type
    [InlineData(true, "Qatar Airways A7-ANA", "A35K", true)]
    [InlineData(true, "XCub Asobo", "CC19", false)]
    [InlineData(true, "Airbus A330-300", "A333", false)]
    [InlineData(false, A350, "A359", false)]
    [InlineData(true, "", "", false)]
    public void The_a350s_own_alarms_belong_to_a_flight_in_it(bool flight, string title, string icao, bool watched) =>
        Assert.Equal(watched, IniBuildsA350Definition.InA350Flight(flight, title, icao));
}
