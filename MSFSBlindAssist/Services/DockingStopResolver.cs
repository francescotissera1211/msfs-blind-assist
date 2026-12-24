using MSFSBlindAssist.Database.Models;
using MSFSBlindAssist.Services.Gsx;

namespace MSFSBlindAssist.Services;

/// <summary>
/// Where docking stops the aircraft DATUM. The three along-track values are metres past the parking
/// position, for the occupancy clamp's log line.
/// </summary>
public readonly record struct DockingStop(
    double Latitude, double Longitude, double HeadingTrue, bool NosewheelUnknown,
    bool Clamped, double BaseStopAlong, double DesiredAlong, double ClampedAlong);

/// <summary>
/// Turns a stand's stop position into the point the aircraft datum must reach ([DCK-16]). Pure.
/// <para>
/// GSX's stop position (<c>parkingsystem_stopposition</c>, moved by the airport's <c>.py</c> offset) is
/// where the NOSEWHEEL stops; the simulator reports the datum, and a parking position is a datum
/// position. So the datum stops the nosewheel distance short of GSX's stop. Measured on the Safedock
/// display of OTHH A7 on 2026-12-24 (iniBuilds A350-900): 17.40 + 9.62 - 24.22 = 2.80 m past the
/// parking position reads "OK 0.1"; the datum on the stop itself read "TOO FAR 20.2 mt".
/// </para>
/// </summary>
public static class DockingStopResolver
{
    public static DockingStop Resolve(ParkingSpot gate, GsxOffset offset, double? nosewheelMetres)
    {
        double heading = gate.StopHeading ?? gate.Heading;

        // No GSX stop position: the parking position is a datum position already, and a .py offset
        // counts from a stop position this stand does not have. Deice pads keep the datum on their
        // stop: GSX's manual says their stop is a nosewheel point too, which nobody has measured.
        if (gate.StopLatitude is not { } stopLat || gate.StopLongitude is not { } stopLon || gate.IsDeiceArea)
            return new DockingStop(gate.StopLatitude ?? gate.Latitude, gate.StopLongitude ?? gate.Longitude,
                heading, false, false, 0, 0, 0);

        double nosewheel = nosewheelMetres ?? 0.0;
        DockingGeometry.ShiftStopMetres(stopLat, stopLon, heading, -nosewheel, 0.0, out double baseLat, out double baseLon);
        DockingGeometry.ShiftStopMetres(stopLat, stopLon, heading,
            offset.LongitudinalMetres - nosewheel, offset.LateralMetres, out double lat, out double lon);

        if (nosewheelMetres == null)
        {
            // Without the distance the datum would run as far as the nosewheel should. The parking
            // position is where the scenery puts a parked datum, so never go past it: short, not far.
            double past = DockingGeometry.AlongTrackFrom(gate.Latitude, gate.Longitude, lat, lon, heading);
            if (past > 0) DockingGeometry.ShiftStopMetres(lat, lon, heading, -past, 0.0, out lat, out lon);
            return new DockingStop(lat, lon, heading, true, false, 0, 0, 0);
        }

        if (gate.GateDistanceThreshold is not { } threshold)
            return new DockingStop(lat, lon, heading, false, false, 0, 0, 0);

        // Keep the datum inside the circle in which GSX counts the aircraft as parked ([DCK-18]).
        bool clamped = DockingGeometry.ClampStopToOccupancy(
            gate.Latitude, gate.Longitude, baseLat, baseLon, heading, threshold, ref lat, ref lon,
            out double baseAlong, out double desiredAlong, out double clampedAlong);
        return new DockingStop(lat, lon, heading, false, clamped, baseAlong, desiredAlong, clampedAlong);
    }
}
