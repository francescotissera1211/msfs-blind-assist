using MSFSBlindAssist.Services.Gsx;

namespace MSFSBlindAssist.Tests;

/// <summary>
/// [DCK-47] and [DCK-48] at the files: a profile's own Python is read as written, its handler script's offset
/// replaces the stop function's, and an offset that exists but cannot be read is null, never zero.
/// </summary>
public sealed class GsxStopOffsetResolverTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("gsx-offset-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static GsxAircraftId Ac(string icao, double wingspan)
    {
        GsxAircraftIdMap.TryResolve(icao, wingspan, out var ac);
        return ac;
    }

    private static readonly GsxAircraftId B77W = Ac("B77W", 64.8), A320 = Ac("A320", 34.1);

    private double? Along(string icao, string? group, string letter, int number, string suffix, GsxAircraftId ac)
    {
        GsxOffset? offset = new GsxStopOffsetResolver(new GsxProfileLocator(_dir)).Resolve(icao, group, letter, number, suffix, ac);
        return offset?.LongitudinalMetres;
    }

    private void Write(string name, string text) => File.WriteAllText(Path.Combine(_dir, name), text);

    private static string Stands(params string[] entries)
        => "parkings = {\n" + string.Join("", entries.Select(e => "\t" + e + ",\n")) + "}\n";

    // ---- the handler script -------------------------------------------------

    // eddm-Sw2026: the .py functions all return nothing, the tables are in the handler.
    private const string MunichHandler =
        "AIRLINES = {\"DLH\", \"UAL\"}\n" +
        "def _texture():\n    a = (getattr(aircraft, \"icaoAirline\", \"\") or \"\").strip().upper()\n" +
        "    if a in AIRLINES:\n        return \"ONE\"\n    return \"TWO\"\n\n" +
        "def _calc(major, minor, specific, general):\n" +
        "    if major in specific:\n        table, fallback = specific[major]\n        result = table.get(minor)\n" +
        "        if result is None:\n            result = table.get(fallback)\n" +
        "    else:\n        result = general.get(major, 0)\n    return result or 0\n\n" +
        "def offset_for(number, suffix, major, minor):\n" +
        "    raw = str(number or \"\").strip().upper()\n" +
        "    digits = \"\".join(ch for ch in raw if ch.isdigit())\n" +
        "    g = int(digits) if digits else 0\n    sfx = str(suffix or \"\").strip().upper()\n" +
        "    t777 = {200: 12, 300: 14}\n" +
        "    def main():\n        return _calc(major, minor, {777: (t777, 200)}, {0: 0, 321: 2})\n" +
        "    def heavy(extra=6):\n        return _calc(major, minor, {777: ({200: 16, 300: 18}, 200)}, {0: 0, 330: extra})\n" +
        "    if sfx == \"A\":\n        if g in (202, 204):\n            return heavy()\n        return 0\n" +
        "    if g in (110, 155):\n        return main()\n    return 0\n\n" +
        "def _apply():\n    gate = getGate()\n    if gate:\n        gate.handlingTexture = _texture()\n" +
        "        gate.setStopPositionOffset(offset_for(getattr(gate, \"number\", 0), getattr(gate, \"suffix\", \"\"),\n" +
        "            getattr(aircraft, \"idMajor\", 0), getattr(aircraft, \"idMinor\", 0)))\n\n" +
        "def onEnterAirport(self):\n    setVdgsUnits('metric')\n    _apply()\n\n" +
        "def onAirportBeforeVehicleSelect(self):\n    _apply()\n\n" +
        "def onAircraftEngaged(self):\n    runAsync(somethingElse)\n";

    [Fact]
    public void An_offset_set_by_the_handler_script_replaces_the_profiles_own()
    {
        Write("eddm-Sw2026.py", Stands("GATE : {\n\t\t155 : (Names, neutral, ),\n\t\t110 : (Names, neutral, ),\n\t}",
            "GATE_A : {\n\t\t202 : (Names, neutral, ),\n\t}") + "def neutral(aircraftData):\n    return Distance.fromMeters(3)\n");
        Write("eddm-Sw2026_handler.py", MunichHandler);

        Assert.Equal(14.0, Along("EDDM", "GATE", "", 155, "", B77W));
        Assert.Equal(0.0, Along("EDDM", "GATE", "", 155, "", A320));      // a zero it sets counts too
        Assert.Equal(18.0, Along("EDDM", "GATE_A", "A", 202, "", B77W));  // the group's letter is its "suffix"
    }

    // ltfm: the handler speaks up only for a sub-position GSX itself chooses, which nobody publishes.
    private const string IstanbulHandler =
        "RULES = [\n    (\"a3\", \"a3l\", {777: 9}),\n    (\"a3\", \"a3r\", {777: 9}),\n]\n" +
        "def _name(value):\n    try:\n        return \"\".join(c for c in str(value or \"\").lower() if c.isalnum())\n" +
        "    except Exception as error:\n        print(\"failed: %s\" % str(error))\n        return \"\"\n" +
        "def _rule(gate_key, mars_key):\n    for parent, mars, table in RULES:\n" +
        "        if (gate_key == parent or gate_key == \"gate\" + parent) and mars_key == mars:\n            return parent, mars, table\n    return None\n" +
        "def _run(hook, self_obj, args, kwargs):\n    if getattr(getAirport(), \"icao\", None) != \"LTFM\":\n        return\n" +
        "    gate = getGate()\n    rule = _rule(_name(getattr(gate, \"uiGateName\", \"\")), _name(getattr(gate, \"activeMarsId\", None)))\n" +
        "    if rule is None:\n        return\n    parent, mars, table = rule\n" +
        "    gate.setStopPositionOffset(table.get(getattr(aircraft, \"idMajor\", None), 0))\n" +
        "def onEnterAirport(self, *args, **kwargs):\n    _run(\"onEnterAirport\", self, args, kwargs)\n";

    [Fact]
    public void A_handler_script_that_sets_nothing_at_a_stand_leaves_the_profiles_own()
    {
        Write("ltfm-x.py", Stands("GATE_A : {\n\t\t3 : (Names, five, ),\n\t\t5 : (Names, five, ),\n\t}")
            + "def five(aircraftData):\n    return Distance.fromMeters(5)\n");
        Write("ltfm-x_handler.py", IstanbulHandler);

        Assert.Equal(5.0, Along("LTFM", "GATE_A", "A", 5, "L", B77W));
        Assert.Null(Along("LTFM", "GATE_A", "A", 3, "", B77W));   // nine, or the profile's five
    }

    // Everyone else's handler: textures and display boards.
    [Fact]
    public void A_handler_script_without_an_offset_changes_nothing()
    {
        Write("othh-x.py", Stands("GATE_A : {\n\t\t7 : (Names, own, ),\n\t}") + "def own(aircraftData):\n    return Distance.fromMeters(9.62)\n");
        Write("othh-x_handler.py", "# gate.setStopPositionOffset(3) is not used here\ndef onEnterAirport(self):\n    gate.handlingTexture = 'QR'\n");
        Assert.Equal(9.62, Along("OTHH", "GATE_A", "A", 7, "", B77W));
    }

    [Theory]
    [InlineData("gate.setStopPositionOffset(measuredOffset(gate))")]
    [InlineData("gate.setStopPositionOffset(4 if aircraft.isCargo else 6)")]
    [InlineData("with something() as x:\n        gate.setStopPositionOffset(4)")]
    [InlineData("while True:\n        x = 1\n    gate.setStopPositionOffset(4)")]
    [InlineData("runAsync(_later)\ndef _later():\n    getGate().setStopPositionOffset(4)")]
    public void A_handler_offset_that_cannot_be_read_is_not_a_zero(string body)
    {
        Write("eddm-x.py", Stands("GATE : {\n\t\t1 : (Names, own, ),\n\t}") + "def own(aircraftData):\n    return Distance.fromMeters(1)\n");
        Write("eddm-x_handler.py", "def onEnterAirport(self):\n    gate = getGate()\n    " + body + "\n");
        Assert.Null(Along("EDDM", "GATE", "", 1, "", B77W));
    }

    // Both ways of a condition nobody can answer give the same offset: it is known all the same.
    [Fact]
    public void An_unknown_that_does_not_change_the_offset_does_not_matter()
    {
        Write("eddm-x.py", Stands("GATE : {\n\t\t1 : (Names, own, ),\n\t}")
            + "def own(aircraftData):\n    if weather.isWet and aircraftData.idMajor > 700:\n        note = 1\n    return Distance.fromMeters(1.5)\n");
        Assert.Equal(1.5, Along("EDDM", "GATE", "", 1, "", B77W));
    }

    // ---- two functions at one stand -----------------------------------------

    // EDDL C2: "(name, gatecGeneral, terminal_heavyc02)"; the first lists the narrowbodies, the second the heavies.
    [Fact]
    public void A_stand_with_two_stop_functions_takes_the_one_that_lists_the_aircraft()
    {
        Write("eddl-x.py", Stands("GATE_C : {\n\t\t2 : (Names, general, heavy, ),\n\t\t3 : (Names, general, unreadable, ),\n\t}") +
            "def general(aircraftData):\n    myTable = {0: 0, 320: 0.5}\n    if aircraftData.idMajor == 737:\n" +
            "        return Distance.fromMeters( {800: 0.03}.get(aircraftData.idMinor,0) )\n    else:\n" +
            "        return Distance.fromMeters( myTable.get(aircraftData.idMajor,0))\n" +
            "def heavy(aircraftData):\n    myTable777 = {200: 11.2, 300: 15.63}\n" +
            "    if aircraftData.idMajor == 777:\n        return Distance.fromMeters( myTable777.get(aircraftData.idMinor,0) )\n" +
            "    return Distance.fromMeters( {747: 9}.get(aircraftData.idMajor,0) )\n" +
            "def unreadable(aircraftData):\n    return somewhere.lookup(aircraftData)\n");

        Assert.Equal(15.63, Along("EDDL", "GATE_C", "C", 2, "", B77W));
        Assert.Equal(0.5, Along("EDDL", "GATE_C", "C", 2, "", A320));
        Assert.Equal(0.03, Along("EDDL", "GATE_C", "C", 2, "", Ac("B738", 35.8)));
        Assert.Null(Along("EDDL", "GATE_C", "C", 3, "", B77W));
    }

    // ---- what the shape matching misread --------------------------------------

    [Theory]
    [InlineData("    table = {320: 3.5}\n    try:\n        return Distance.fromMeters(table[aircraftData.idMajor])\n    except KeyError:\n        return Distance.fromMeters(7)\n", 7.0, 3.5)]
    [InlineData("    a, b = (2, 4.5)\n    if aircraftData.icaoTypeDesignator in ['B77W', \"B772\"] or aircraftData.idMajor in (787, 350):\n        return Distance.fromMeters(b)\n    elif aircraftData.idMajor == 320:\n        return Distance.fromMeters(a)\n    return Distance()\n", 4.5, 2.0)]
    [InlineData("\ttable = {\n\t\t777: BASE + 1,\t# the long one\n\t\t0: -2.5,\n\t}\n\treturn Distance.fromMeters(table.get(aircraftData.idMajor, table[0]))\n", 11.0, -2.5)]
    [InlineData("    return Distance.fromMeters(6.1 if aircraftData.aircraftGroup == \"ARC-E\" else 0 if aircraftData.aircraftGroup != 'ARC-C' else 1)\n", 6.1, 1.0)]
    [InlineData("    return Distance.fromFeet(10)\n", 3.048, 3.048)]
    [InlineData("    return helper(aircraftData, {777: 8}, other={320: 9})\n", 8.0, 9.0)]
    [InlineData("    return Distance.fromMeters(aircraftData.idMajor.nothing.at.all)\n", 0.0, 0.0)]   // the profile's own mistake
    public void The_function_is_worked_out_as_written(string body, double b77w, double a320)
    {
        Write("eddm-x.py", Stands("GATE : {\n\t\t1 : (Names, own, ),\n\t}")
            + "BASE = 10\ndef helper(ad, table, other=None):\n    table = dict(table)\n    table.update(other or {})\n    return Distance.fromMeters(table.get(ad.idMajor, 0))\n"
            + "@AlternativeStopPositions\ndef own(aircraftData):\n" + body);
        Assert.Equal(b77w, Along("EDDM", "GATE", "", 1, "", B77W)!.Value, 6);
        Assert.Equal(a320, Along("EDDM", "GATE", "", 1, "", A320)!.Value, 6);
    }

    // A profile is a downloaded file: whatever is in it, the answer comes, and quickly.
    [Theory]
    [InlineData("    while True:\n        pass\n")]
    [InlineData("    return own(aircraftData)\n")]
    [InlineData("    return [[x for x in range(9999)] for y in range(9999)]\n")]
    [InlineData("    return (((((((((((((((((\n")]
    [InlineData("    return 'not closed\n")]
    [InlineData("    return lambda x: x\n")]
    [InlineData("    return Distance.fromMeters(1e999)\n")]
    [InlineData("\n")]
    public void A_function_that_cannot_be_worked_out_is_not_a_zero(string body)
    {
        Write("eddm-x.py", Stands("GATE : {\n\t\t1 : (Names, own, ),\n\t}") + "def own(aircraftData):\n" + body);
        Assert.Null(Along("EDDM", "GATE", "", 1, "", B77W));
    }

    [Fact]
    public void Deep_nesting_does_not_end_the_app()
    {
        Write("eddm-x.py", Stands("GATE : {\n\t\t1 : (Names, own, ),\n\t}")
            + "def own(aircraftData):\n    return " + new string('(', 200_000) + "1" + new string(')', 200_000) + "\n");
        Assert.Null(Along("EDDM", "GATE", "", 1, "", B77W));
    }

    [Fact]
    public void No_profile_no_function_and_no_aircraft_are_a_plain_zero()
    {
        Assert.Equal(0.0, Along("EDDM", "GATE", "", 1, "", B77W));
        Write("eddm-x.py", Stands("GATE : {\n\t\t1 : (Names, ),\n\t}"));
        Assert.Equal(0.0, Along("EDDM", "GATE", "", 1, "", B77W));
        Assert.Equal(0.0, Along("EDDM", "GATE", "", 1, "", null!));
    }
}
