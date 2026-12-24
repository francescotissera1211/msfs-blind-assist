namespace MSFSBlindAssist.Aircraft.A350.Display;

/// <summary>
/// The speed brake and the ground spoilers on the PFD's wing symbol at the bottom left, drawn as shapes alone (2.0.0: the module's
/// <c>PFD::DrawLowerPartLeft</c>, checked against the recordings of 2026-12-24 with the lever at none, half and full).
/// <list type="bullet">
/// <item>With the speed brake out (over 0.2 of its travel) a thin green pointer stands on the wing, hinged at about x 140, y 919, before two
/// white marks: half (35 degrees up) and full (55). It turns with the brake; with the ground spoilers out it stands upright (90).</item>
/// <item>With the ground spoilers armed or out a cyan arrow points down at the wing (x 124 to 137, y 884 to 898). Armed with the brake in, the
/// pointer lies along the wing, 11 degrees down.</item>
/// <item>With the brake in and nothing armed neither is drawn, and nothing is said.</item>
/// </list>
/// The pointer is read by its box, height over width, which grows with its angle: 0.81 at half, 1.35 at full, 7 upright.
/// </summary>
public static class A350PfdSpeedBrake
{
    /// <summary>The box's height over its width where one word gives way to the next: at 0.4, 0.65, 0.9 and 1.05 of the travel.</summary>
    private const float HalfFrom = 0.56f, HalfTo = 0.89f, FullFrom = 1.2f, FullTo = 1.5f;

    /// <summary>The line in the flaps line's style, or null where the symbol shows neither.</summary>
    public static string? Line(A350DrawCapture capture)
    {
        var fills = (capture.Shapes ?? Array.Empty<DrawnShape>()).Where(s => s.Kind == "fill").ToList();
        var pointer = fills.FirstOrDefault(s => s.X0 is >= 120 and < 145 && s.X1 < 175 && s.Y0 is >= 880 and < 922 && s.Y1 is >= 916 and < 930);
        bool armed = fills.Any(s => s.X0 is >= 121 and < 127 && s.X1 is >= 134 and < 140 && s.Y0 is >= 881 and < 887 && s.Y1 is >= 895 and < 901
            && A350Rgba.NameOf(s.Colour) == "cyan");
        string? brake = null;
        if (pointer is not null && pointer.Y1 < 925)   // lower, it lies along the wing: the brake is in
        {
            float steepness = (pointer.Y1 - pointer.Y0) / (pointer.X1 - pointer.X0);
            string color = A350Rgba.NameOf(pointer.Colour);
            if (steepness > FullTo)
                return $"Ground spoilers: extended, {color}";
            brake = "Speed brake: " + (steepness < HalfFrom ? "less than half" : steepness < HalfTo ? "half" : steepness < FullFrom ? "more than half" : "full")
                + ", " + color;
        }
        return !armed ? brake : brake is null ? "Ground spoilers: armed, cyan" : brake + "; ground spoilers: armed, cyan";
    }
}
