namespace MSFSBlindAssist.Services;

/// <summary>
/// Which SIM_ON_GROUND deliveries are a flight's ([SIM-22]). The aircraft shown at the main menu and on Free Flight's
/// aircraft page stands somewhere too: "Airborne" was heard as an aircraft was chosen there (2026-12-24), and a take-off or a
/// landing was seen by everything that follows the ground state. So nothing is taken without a flight, nor for
/// <see cref="SettleMs"/> after one begins, as the first delivery can still be the menu's; then the state the flight begins
/// with is taken once, as a state and not as a landing (<see cref="GroundStateChange"/>). UI thread; the caller supplies the clock.
/// </summary>
internal sealed class GroundStateGate
{
    /// <summary>Longer than two of the 1 s batches SIM_ON_GROUND comes with.</summary>
    internal const long SettleMs = 3000;

    /// <summary>On the ground at this speed in that time is a landing (a simulator that stops "Sim" in its pause menu, left
    /// just before touchdown): the landing exit planner's own gate. A flight that begins on the ground stands still. A lift-off
    /// has no such mark: a flight that begins in the air is as fast, and an airborne value left from the menu's aircraft looks
    /// the same. So one in that time waits for its end and is then taken as the flight's first state: "Airborne", takeoff
    /// assist's hand-over and the go-around check come up to <see cref="SettleMs"/> late, not lost.</summary>
    internal const double LandingKnots = 40;

    private bool _noFlight;
    private long? _beganAt;
    private bool? _lastInFlight;

    /// <summary>A delivery that is not acted on by itself (the first snapshot).</summary>
    public void Seen(bool onGround, bool flightRunning, long nowMs)
    {
        Observe(flightRunning, nowMs);
        if (!_noFlight && _beganAt is null) _lastInFlight = onGround;
    }

    /// <summary>A change delivered: whether it is the flight's own, to be acted on now.</summary>
    public bool Accept(bool onGround, double? groundSpeedKnots, bool flightRunning, long nowMs)
    {
        Observe(flightRunning, nowMs);
        if (_noFlight) return false;
        if (_beganAt is not null)
        {
            if (!(onGround && groundSpeedKnots >= LandingKnots)) return false;
            _beganAt = null;
        }
        _lastInFlight = onGround;
        return true;
    }

    /// <summary>Whether a flight has begun and settled, its first state not taken yet. Ask on every tick.</summary>
    public bool IsDue(bool flightRunning, long nowMs)
    {
        Observe(flightRunning, nowMs);
        return !_noFlight && _beganAt is { } began && nowMs - began >= SettleMs;
    }

    /// <summary>Takes the state the flight begins with. True when it is said: a flight that begins in the air, unless the
    /// last one was left there. On the ground is where a flight is expected to begin.</summary>
    public bool Begin(bool onGround)
    {
        bool say = !onGround && _lastInFlight != false;
        _beganAt = null;
        _lastInFlight = onGround;
        return say;
    }

    /// <summary>The connection is gone.</summary>
    public void Reset()
    {
        _noFlight = false;
        _beganAt = null;
        _lastInFlight = null;
    }

    private void Observe(bool flightRunning, long nowMs)
    {
        if (!flightRunning)
        {
            _noFlight = true;
            _beganAt = null;
        }
        else if (_noFlight)
        {
            _noFlight = false;
            _beganAt = nowMs;
        }
    }
}
