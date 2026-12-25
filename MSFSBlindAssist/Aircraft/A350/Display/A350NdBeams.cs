using System.Globalization;

namespace MSFSBlindAssist.Aircraft.A350.Display;

/// <summary>
/// Where the ND's VOR and localizer bars and its bearing pointers stand. The ND draws the course pointer with its bar as one path, and a
/// bearing pointer as another, so a capture holds only the box round each: the reader takes the simulator's values the aircraft draws them
/// from instead. Null where a radio receives nothing or its value is unread: the ND then draws no bar and no pointer.
/// <para>Measured on the stand at OMDB, 2026-12-25, the VOR MIN tuned (bearing 168): course 165 (error +3.18 degrees) drew the bar 0.6 dots
/// to the right as seen along the course, course 170 (-1.82) to the left, course 120 (+48) at the outer dot on the right, course 350
/// (+178.18, away from the station) to the right again. So a VOR's dot is 5 degrees, and beyond 90 degrees the error counts from the other
/// end of the course. The arrow on the bar points along the course in every one of them, toward the station or away from it: it is no TO or
/// FROM. With ADV tuned, which was not received, the pointer had no bar and there was no needle. The first officer's ND shows VOR 2.</para>
/// <para>The localizer's dot is one degree, as measured on the PFD (<see cref="A350PfdDeviation"/>).</para>
/// </summary>
/// <param name="VorErrors">VOR 1's and VOR 2's course error in degrees (NAV RADIAL ERROR: positive with the course to the right).</param>
/// <param name="VorBearings">The magnetic bearing to VOR 1 and VOR 2.</param>
/// <param name="LocalizerError">The localizer's error in degrees, positive with the beam to the right.</param>
public sealed record A350NdBeams((double? One, double? Two) VorErrors, (double? One, double? Two) VorBearings, double? LocalizerError)
{
    private const double VorDegreesPerDot = 5, LocalizerDegreesPerDot = 1, OuterDot = 2;

    /// <summary>The radio the LS is tuned on, whichever ILS an ND names.</summary>
    private const int LsRadio = 3;

    /// <summary>The beams as the streamed values have them (<see cref="A350AVars"/>); <paramref name="cached"/> reads one by its key.</summary>
    public static A350NdBeams From(Func<string, double?> cached)
    {
        double? Received(int nav, string has, string name) =>
            cached(A350AVars.KeyOf(has, nav)) is >= 0.5 ? cached(A350AVars.KeyOf(name, nav)) : null;
        double? Bearing(int nav) => Received(nav, "NAV HAS NAV", "NAV RADIAL") is double radial ? radial + 180 : null;
        double? Error(int nav) => Received(nav, "NAV HAS NAV", "NAV RADIAL ERROR");
        return new((Error(1), Error(2)), (Bearing(1), Bearing(2)), Received(LsRadio, "NAV HAS LOCALIZER", "NAV RADIAL ERROR"));
    }

    /// <summary>"Deviation bar: 0.6 dots right, cyan" for the receiver an ND names ("VOR1", "ILS2"), as seen along the course; null where
    /// it draws no bar.</summary>
    public string? BarLine(string receiver) => receiver switch
    {
        "VOR1" => Vor(VorErrors.One),
        "VOR2" => Vor(VorErrors.Two),
        _ when receiver.StartsWith("ILS", StringComparison.Ordinal) || receiver.StartsWith("LOC", StringComparison.Ordinal) =>
            LocalizerError is double e ? $"Localizer bar: {Place(e / LocalizerDegreesPerDot)}, magenta" : null,
        _ => null,
    };

    /// <summary>"pointer at 168 on the compass" for a bearing pointer ("VOR1"); null where it draws none.</summary>
    public string? PointerWords(string name) => (name switch { "VOR1" => VorBearings.One, "VOR2" => VorBearings.Two, _ => null }) is double b
        ? string.Create(CultureInfo.InvariantCulture, $"pointer at {Compass(b):000} on the compass") : null;

    private static string? Vor(double? error) => error is double e ? $"Deviation bar: {Place(FromNearerEnd(e) / VorDegreesPerDot)}, cyan" : null;

    /// <summary>A course error counted from the end of the course the aircraft is on: 178 is 2 on the same side.</summary>
    private static double FromNearerEnd(double error) => Math.Abs(error) <= 90 ? error : Math.CopySign(180 - Math.Abs(error), error);

    private static string Place(double dots)
    {
        string side = dots > 0 ? "right" : "left";
        if (Math.Abs(dots) >= OuterDot) return "at full scale, " + side;
        double shown = Math.Round(Math.Abs(dots), 1, MidpointRounding.AwayFromZero);
        return shown == 0 ? "centered" : string.Create(CultureInfo.InvariantCulture, $"{shown:0.0} dots {side}");
    }

    /// <summary>Whole degrees, north as 360, as the course beside it is written.</summary>
    private static int Compass(double degrees) =>
        ((int)Math.Round(degrees, MidpointRounding.AwayFromZero) % 360 + 360) % 360 is var d && d == 0 ? 360 : d;
}
