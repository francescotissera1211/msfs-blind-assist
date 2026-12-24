using MSFSBlindAssist.Accessibility;
using MSFSBlindAssist.Aircraft.A350;
using MSFSBlindAssist.Aircraft.A350.Display;
using MSFSBlindAssist.Utils.Logging;

namespace MSFSBlindAssist.Aircraft;

/// <summary>The A350's two standby units, the ISIS (unit 1) and the SND (unit 2), by unit: what each draws, whichever picture its MODE
/// key gives it, for their windows and for the read-back of their keys ([A350-62]).</summary>
public partial class IniBuildsA350Definition
{
    /// <summary>The captain's unit's own gauge: its index is the unit's number.</summary>
    private static readonly A350DisplayPanel IsisUnit = A350DisplayPanel.OfGauge("ISIS", "A350_DISP_ISIS", "ISIS", 1, A350StandbyDisplays.Read);

    /// <summary>The gauge that shows what a unit draws now. Unit 1 has a gauge of its own, and before its first draw the flight picture's
    /// is read. Unit 2 draws the other of the two pictures, whose gauges ("SFD", "SND") keep theirs wherever MODE puts them.</summary>
    private A350DisplayPanel StandbyGauge(int unit)
    {
        var own = Pfd?.Latest(IsisUnit.Gauge!, IsisUnit.Index);
        if (unit == 1 && own != null) return IsisUnit;
        bool swapped = own != null && !DrewDark(IsisUnit, own) && A350StandbyDisplays.Picture(own) == A350StandbyPicture.Navigation;
        string key = unit == 1 || swapped ? SfdDisplay : SndDisplayKey;
        return DisplayPanels.First(d => d.Key == key);
    }

    /// <summary>A unit's window feed: what the unit draws, and a first line while MODE has given it the other unit's picture.</summary>
    internal Forms.A350.A350DisplayFeed StandbyFeed(int unit) => new(
        _ => PanelCapture(StandbyGauge(unit)),
        async _ =>
        {
            var gauge = StandbyGauge(unit);
            var fresh = await FreshPanelCaptureAsync(gauge);
            // The unit's own gauge failing leaves the picture's, which draws the same while MODE has swapped nothing.
            return fresh is { Ok: false } && gauge == IsisUnit ? await FreshPanelCaptureAsync(DisplayPanels.First(d => d.Key == SfdDisplay)) : fresh;
        },
        _ => IsDark(StandbyGauge(unit)),
        (capture, _) => A350StandbyDisplays.Read(capture))
    {
        Said = _ => PanelCapture(StandbyGauge(unit)) is { } drawn && !DrewDark(IsisUnit, drawn)
            && A350StandbyDisplays.Picture(drawn) is var picture && picture != HomePicture(unit) ? Shows(picture) : null,
        Crash = CrashSentence,
        Refused = DisplaysRefused,
    };

    private static A350StandbyPicture HomePicture(int unit) => unit == 1 ? A350StandbyPicture.Flight : A350StandbyPicture.Navigation;

    private static string Shows(A350StandbyPicture picture) =>
        picture == A350StandbyPicture.Flight ? "Shows the standby flight display." : "Shows the standby navigation display.";

    /// <summary>The unit a panel row works: 1 the ISIS, 2 the SND, 0 for any other row and for the typed QNH.</summary>
    internal static int StandbyUnitOf(string rowKey)
    {
        if (!rowKey.StartsWith("A350_ISIS_", StringComparison.Ordinal)) return 0;
        string key = rowKey.Split('#')[0];
        return key.EndsWith("_1", StringComparison.Ordinal) ? 1 : key.EndsWith("_2", StringComparison.Ordinal) ? 2 : 0;
    }

    /// <summary>Why the ISIS's knob does not turn its QNH now: its menu is open, or the unit shows the navigation display; else null.</summary>
    private string? IsisKnobTaken()
    {
        if (Pfd is not { } pfd) return null;
        if (pfd.Latest(IsisUnit.Gauge!, IsisUnit.Index) is { } own && !DrewDark(IsisUnit, own)
            && A350StandbyDisplays.Picture(own) == A350StandbyPicture.Navigation) return A350BaroEntry.IsisShowsNavigation;
        // The flight picture's gauge, drawn every other tick, tells the menu sooner than the unit's own, drawn now and then.
        return PanelCapture(DisplayPanels.First(d => d.Key == SfdDisplay)) is { } sfd && A350StandbyDisplays.Menu(sfd) != null
            ? A350BaroEntry.IsisMenuOpen : null;
    }

    /// <summary>How long a standby key's result is waited for, and how often it is looked for. The unit draws a key's result one step late,
    /// 1 to 2 s after it (measured 2026-12-24), and a tick of the monitor can take 1.2 s.</summary>
    internal const int StandbyWaitMs = 3600, StandbyPollMs = 200;

    /// <summary>What a unit shows that its keys change: its menu line, its STD or baro line, its picture, or dark.</summary>
    private sealed record StandbyShown(A350StandbyPicture? Picture, string? Menu, string? Baro);

    private StandbyShown? StandbyNow(int unit)
    {
        var gauge = StandbyGauge(unit);
        if (PanelCapture(gauge) is not { } drawn) return null;
        if (DrewDark(gauge, drawn)) return new StandbyShown(null, null, null);
        var baro = A350StandbyDisplays.Read(drawn).FirstOrDefault(l => l.StartsWith("STD,", StringComparison.Ordinal) || l.StartsWith("Baro:", StringComparison.Ordinal));
        return new StandbyShown(A350StandbyDisplays.Picture(drawn), A350StandbyDisplays.Menu(drawn), baro);
    }

    private readonly Dictionary<int, (int Press, bool Owed)> _standbyPress = new();   // the UI thread's own: each unit's latest key
    private int _standbySeq;

    /// <summary>A key of a standby unit sent: its result is said once the unit's screen shows it, the menu line first. True when that
    /// is the press's confirmation; false when "&lt;name&gt; pressed" is still owed now: nothing is drawn to read back, or no menu
    /// is up and the key (LS/DIR TO, minus, plus) opens none.</summary>
    private bool ReadStandbyKeyBack(int unit, A350PlacedRow row, ScreenReaderAnnouncer announcer)
    {
        if (StandbyNow(unit) is not { } before) return false;
        bool shows = row.Key.StartsWith("A350_ISIS_MENU", StringComparison.Ordinal) || row.Key.StartsWith("A350_ISIS_MODE", StringComparison.Ordinal)
            || row.Key.StartsWith("A350_ISIS_KNOB", StringComparison.Ordinal) && before.Baro != null;
        bool owed = before.Menu != null || shows || _standbyPress.TryGetValue(unit, out var last) && last.Owed;
        int press = ++_standbySeq;
        _standbyPress[unit] = (press, owed);
        _ = StandbyKeyAsync(unit, SaidName(row.Key, row.Name), before, press, owed, announcer);
        return owed;
    }

    /// <summary>Follows a unit's screen after a key and says each change of what its keys work; unchanged to the end, the menu line that
    /// stays, else "&lt;name&gt; pressed". Not only the first change: with keys pressed close together an earlier one's result
    /// shows first. A newer key of the unit takes over.</summary>
    private async Task StandbyKeyAsync(int unit, string name, StandbyShown before, int press, bool owed, ScreenReaderAnnouncer announcer)
    {
        bool Stale() => _disposed || _standbyPress.GetValueOrDefault(unit).Press != press;
        try
        {
            for (int waited = 0; waited < StandbyWaitMs; waited += StandbyPollMs)
            {
                // Pressed again at each look: the monitor then draws the unit on every tick of the wait.
                Pfd?.Pressed(IsisUnit.Gauge!, IsisUnit.Index);
                if (unit == 2 && StandbyGauge(2) is { Key: SndDisplayKey } snd) Pfd?.Pressed(snd.Gauge!, snd.Index);
                await Delay(StandbyPollMs);
                if (Stale()) return;
                if (StandbyNow(unit) is not { } now || now == before) continue;
                string? said = Change(name, before, now);
                before = now;
                if (said == null) continue;
                announcer.Announce(said);
                owed = false;
                _standbyPress[unit] = (press, false);
            }
            if (owed) announcer.Announce(before.Menu ?? $"{name} pressed");
        }
        catch (Exception ex)
        {
            Log.Warn("A350", $"Read-back of {name} failed: {ex.Message}");
        }
        finally
        {
            if (_standbyPress.GetValueOrDefault(unit).Press == press) _standbyPress.Remove(unit);
        }
    }

    /// <summary>What a key changed on a unit's screen, in one sentence; null for nothing a key does.</summary>
    private static string? Change(string name, StandbyShown before, StandbyShown now)
    {
        if (now.Picture is not { } picture) return $"{name} pressed, its screen is dark";
        var said = new List<string>();
        if (before.Picture != picture) said.Add(Shows(picture).TrimEnd('.'));
        if (now.Menu != null && now.Menu != before.Menu) said.Add(now.Menu);
        else if (now.Menu == null && before.Menu != null) said.Add("Menu closed");
        if (now.Baro != before.Baro && now.Baro != null && now.Menu == null) said.Add(now.Baro);
        return said.Count == 0 ? null : string.Join(". ", said);
    }
}
