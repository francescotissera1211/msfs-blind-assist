using MSFSBlindAssist.Services.Gsx.Remote;

namespace MSFSBlindAssist.Services;

/// <summary>
/// Tells the taxi guidance that the own aircraft rolls tail-first. The steering tone points from the nose to the route, so followed
/// backwards it swings the tail away from the route, and nothing said so: at OTHH on 2026-12-26 a tug the simulator still had attached
/// pulled an A350 back at 2 kt after GSX's pushback was over, and the tone turned it 80 degrees round towards the terminal. The movement
/// is read from the position alone (<see cref="GroundTrafficLogic.EffectiveDirection"/>, as the traffic monitor reads a pushback):
/// ground speed has no sign.
/// </summary>
public sealed class BackwardsMovement
{
    /// <summary>Samples are taken this far apart: the frames come 30 times a second and the track is measured over metres.</summary>
    public const double SampleSec = 0.25;
    /// <summary>Tail-first for this long before it is said, so an aircraft that rocks back on its brakes says nothing.</summary>
    public const double SayAfterSec = 1.5;
    /// <summary>Standing or rolling forwards this long ends it: the next roll backwards is said again.</summary>
    public const double OverAfterSec = 5.0;

    private readonly List<PositionFix> _history = new();
    private DateTime? _sinceUtc;
    private DateTime _lastUtc;
    private bool _said;

    /// <summary>The aircraft rolls tail-first now: the steering tone would point the wrong way.</summary>
    public bool IsBackwards { get; private set; }

    /// <summary>One position frame. True once a roll backwards has lasted <see cref="SayAfterSec"/>: the frame to say it in. Never while
    /// <paramref name="gsxPushes"/>, and the time starts as GSX ends: a roll that outlasts its pushback is said.</summary>
    public bool Step(double lat, double lon, double headingTrue, double gsKts, DateTime utc, Func<bool>? gsxPushes = null)
    {
        if (_history.Count > 0)
        {
            double since = (utc - _history[^1].Utc).TotalSeconds;
            if (since >= 0.0 && since < SampleSec) return false;
            // The clock went back, or the frames stopped (a pause, a hold): nothing before it is a track of now.
            if (since < 0.0 || since > GroundTrafficLogic.ReversingMaxGapSec) Reset();
        }
        var now = new PositionFix(lat, lon, utc);
        var anchor = GroundTrafficLogic.TrackAnchor(_history, now, GroundTrafficLogic.OwnReversingMinMoveM);
        bool moving = anchor != null && gsKts >= GroundTrafficLogic.ReversingMinGsKts;
        IsBackwards = moving && GroundTrafficLogic.EffectiveDirection(headingTrue, gsKts, anchor, now, GroundTrafficLogic.OwnReversingMinMoveM) != headingTrue;
        GroundTrafficLogic.AddToHistory(_history, now);

        if (!IsBackwards)
        {
            _sinceUtc = null;
            if ((utc - _lastUtc).TotalSeconds >= OverAfterSec) _said = false;
            return false;
        }
        _lastUtc = utc;
        _sinceUtc ??= utc;
        if (_said) return false;
        if (gsxPushes?.Invoke() == true) _sinceUtc = utc;
        if ((utc - _sinceUtc.Value).TotalSeconds < SayAfterSec) return false;
        _said = true;
        return true;
    }

    /// <summary>Forgets the track and what was said.</summary>
    private void Reset()
    {
        _history.Clear();
        _sinceUtc = null;
        _said = false;
        IsBackwards = false;
    }

    /// <summary>GSX is pushing the aircraft back and says so itself, step by step.</summary>
    public static bool IsGsxPushback(IReadOnlyList<GsxServiceState>? services) =>
        services?.Any(s => s.Id == "Departure" && s.State == "performing") == true;
}
