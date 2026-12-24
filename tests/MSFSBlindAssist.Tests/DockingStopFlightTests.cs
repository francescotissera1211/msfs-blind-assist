using MSFSBlindAssist.Database.Models;
using MSFSBlindAssist.Services;
using MSFSBlindAssist.Services.Gsx;
using MSFSBlindAssist.Settings;

namespace MSFSBlindAssist.Tests;

/// <summary>The docking manager flown along the axis of OTHH A7: where it stops the aircraft, and what it says.</summary>
[Collection("SettingsManagerGlobalState")]
public sealed class DockingStopFlightTests : IDisposable
{
    private readonly bool _enabled = SettingsManager.Current.DockingGuidanceEnabled;
    private readonly double _tone = SettingsManager.Current.TaxiGuidanceToneVolume, _beep = SettingsManager.Current.DockingBeepVolume;
    private readonly SpeechCapture _speech = new();
    private readonly DockingGuidanceManager _docking;
    private readonly ParkingSpot _gate = DockingNosewheelStopTests.OthhA7();
    private int _completed;

    public DockingStopFlightTests()
    {
        SettingsManager.Current.DockingGuidanceEnabled = true;
        SettingsManager.Current.TaxiGuidanceToneVolume = 0;
        SettingsManager.Current.DockingBeepVolume = 0;
        _docking = new DockingGuidanceManager(_speech);
        _docking.DockingCompleted += () => _completed++;
        _docking.SetDestinationGate(_gate);
        _docking.SetStopOffset(new GsxOffset(9.62, 0));
        _docking.SetNosewheelDistance(24.22);
        _docking.SetEngageRangeMetres(25);
    }

    public void Dispose()
    {
        _docking.Dispose();
        SettingsManager.Current.DockingGuidanceEnabled = _enabled;
        SettingsManager.Current.TaxiGuidanceToneVolume = _tone;
        SettingsManager.Current.DockingBeepVolume = _beep;
    }

    /// <summary>One frame with the datum <paramref name="past"/> metres past the parking position and <paramref name="right"/> of the axis.</summary>
    private void Frame(double past, double right = 0, double headingOff = 0, double speed = 1.0)
    {
        DockingGeometry.ShiftStopMetres(_gate.Latitude, _gate.Longitude, _gate.Heading, past, right, out double lat, out double lon);
        _docking.UpdatePosition(lat, lon, _gate.Heading + headingOff, 0, speed);
    }

    private void Roll(double from, double to, double right = 0, double headingOff = 0)
    {
        double step = to > from ? 0.25 : -0.25;
        for (double at = from; step > 0 ? at <= to : at >= to; at += step) Frame(at, right, headingOff);
    }

    [Fact]
    public void The_a350_docks_where_the_safedock_display_says_ok()
    {
        Roll(-15, 2.0);
        Assert.DoesNotContain(_speech.All, s => s.Contains("complete"));
        Roll(2.0, 2.8);
        Assert.Equal("GSX docking complete. Aligned with gate. Parking brake.", _speech.All[^1]);
        Assert.Equal(1, _completed);
    }

    [Fact]
    public void An_unknown_nosewheel_is_said_when_docking_engages()
    {
        _docking.SetNosewheelDistance(null);
        Roll(-15, -14);
        Assert.Contains("Nosewheel distance unknown, guiding to the parking position.", _speech.All[0]);
    }

    // The aircraft then stands on the parking position, short of GSX's stop: nothing GSX called complete.
    [Fact]
    public void An_unknown_nosewheel_ends_without_the_claim_that_gsx_docking_is_complete()
    {
        _docking.SetNosewheelDistance(null);
        Roll(-15, 0);
        Assert.Equal("Stop. Aligned with gate. Parking brake.", _speech.All[^1]);
    }
}
