# iniBuilds A350: the standby units' menus, full text

The rules in `.claude/rules/inibuilds-a350-standby.md`, with what was measured. Background: [inibuilds-a350.md](../inibuilds-a350.md).

## A350-62

The two standby units (the ISIS, unit 1, and the SND, unit 2) each draw one of two pictures, the flight display or the
navigation display, and their MODE key swaps them. Measured live on 2026-12-24 at a gate; the recordings are the fixtures
`v2_isis_*` and `v2_snd_*`. The gauge ("ISIS", 1) is what unit 1 draws; the gauges "SFD" and "SND" are taken as the two pictures
themselves (pressing the SND's MODE changed nothing in "SND", 2026-11-03), so unit 2 is read as the picture unit 1 does not show
(`StandbyGauge`). That was not yet recorded with the pictures swapped.

- **The menu** is drawn at y 265, at x 23 on the flight display and x 63 on the navigation display. While it is up on the flight
  display, the heading scale, the position and their sources are not drawn. A line's name and value are two texts on one place, the value padded
  with blanks. Before these rules the reader said "LS: SET SPD BUG 1:, white" and "Baro: 100, cyan".
- **A choice** draws two options, at y 265 and 288. The one in the cyan frame is what a push takes. On the flight display the
  option in cyan letters is the last one confirmed: DISPLAY METERS turned to ON drew ON white in the frame and OFF still cyan, and
  the push then set ON. It need not be in force: DISPLAY METERS, NAV and FIX exclude each other, and after FIX was chosen the METERS
  choice still drew ON cyan while its menu line read OFF and no meters were shown. So both options' colours are said, and nothing is
  claimed. On the navigation display the framed option is also the cyan one. CONFIRM / MODIFY has no frame: cyan is chosen.
- **An entry** is two rows (y 264 the latitude, 284 the longitude) of side, degrees, minutes and tenths; the cyan field is the one the
  knob turns, a push goes to the next.
- **INSERT** with waypoints in the plan points at an empty cyan frame under the plan's last one (TO, or NEXT when there is one).
  Three turns of the knob did not move it, so the line says only "INSERT below NEXT ...".
- **The plan on the navigation display** is no menu, though it stands where one does: FROM, TO and NEXT at y 248, 265 and 282 (label at
  x 20, waypoint at x 60; the waypoint of an INSERT has its label at x 16), and at x 217 the next leg, "074 T" over "224 NM". T is
  true: from N2515/E05121 to N2615/E05521 is 73.6 degrees true and 224 NM. Top right, "TO WPT" with the bearing over the
  distance to it; whether that bearing is true or magnetic is not drawn, so it is not said. The numbers are green, their units cyan.
- **The fix on the flight display** (DISPLAY FIX) is "FIX" and one text, ": 359d / 59NM".
- **Being set.** SET SPD BUG 1: 100 drew the same before and after the push that starts setting it, so the reader never claims it. This
  is also why there is no box to type a bug's value into: the knob's click would turn to another menu line when no value is being set.
- **Keys.** The unit shows a key's result one step late, 1 to 2 s after it. `StandbyKeyAsync` follows the unit for `StandbyWaitMs` and
  says each change; unchanged, the menu line that stays, else "pressed".
- **The altitude bug** is a short cyan stroke on the tape at x 238 to 254, read against the tape's labels (70 px each 500 ft). The speed bugs
  (100 and 103 knots) were not on the part of the tape drawn at a standstill, so their shape is not known and not read.
- **Minus and plus** changed nothing recorded, in the menu or out of it; the cockpit's titles for them are "-" and "+". What they do is not known.

Tests: `A350StandbyMenuTests`.

## A350-63

`A350TypedEntry.PlanIsis` writes the QNH one step short and clicks the knob the last step ([A350-14]). With the menu open that click
chooses another line or steps a bug, and after MODE it turns the navigation display's menu. `IsisKnobTaken` reads both from the draws:
the ISIS QNH row says why it was refused, and the Altimeter window's entry sets the sides and says it of the ISIS once. With LINKED
INSTR at CPT/FO & ISIS the captain's side carries the ISIS, no click of its own is sent, and nothing is said.

Tests: `A350StandbyMenuTests` (`The_typed_qnh_is_refused_while_the_knob_works_something_else`,
`The_altimeter_entry_leaves_the_isis_out_while_its_menu_is_open`).
