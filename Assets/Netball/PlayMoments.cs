using System;
using UnityEngine;

// Spots the moments of play the match doesn't announce itself, for the HUD and the crowd: an interception (a pass caught by
// the other team; not a rebound off a shot), and a block (the match does announce those, with "BLOCKED BY"). It works
// from what every device shows (the ball's state, who threw it and who holds it), so a guest sees the same moments as the
// host. Looks and sound only: the match never reads it.
public class PlayMoments : MonoBehaviour {
    public event Action<NetballPlayer> Intercepted;
    public event Action Blocked;
    public event Action<TeamSide> BlockedBy;   // the same block, with the side that blocked it

    NetballMatch match;
    NetballBall ball;
    NetballBall.State lastState;
    bool passInFlight;           // a pass (not a shot or its rebound) is in the air
    TeamSide passingSide;
    bool shotGoing;              // a shot, and then its rebound, until someone has the ball

    public void Setup(NetballMatch m) {
        if (match != null) match.Flash -= OnFlash;
        match = m;
        ball = m != null ? m.Ball : null;
        if (match != null) match.Flash += OnFlash;
    }

    void OnDestroy() {
        if (match != null) match.Flash -= OnFlash;
    }

    void OnFlash(string message, Color colour) {
        if (!message.StartsWith("BLOCKED BY", StringComparison.Ordinal)) return;
        Blocked?.Invoke();
        // The call-out reads "BLOCKED BY <team> <position>", on the host and the guest alike
        string rest = message.Substring("BLOCKED BY ".Length);
        if (rest.StartsWith(NetballMatch.TeamName(TeamSide.Red) + " ", StringComparison.Ordinal)) BlockedBy?.Invoke(TeamSide.Red);
        else if (rest.StartsWith(NetballMatch.TeamName(TeamSide.Green) + " ", StringComparison.Ordinal)) BlockedBy?.Invoke(TeamSide.Green);
    }

    void Update() {
        if (ball == null) return;
        var state = ball.CurrentState;
        if (ball.ShotInFlight) shotGoing = true;

        if (state == NetballBall.State.InFlight && !shotGoing && !passInFlight && ball.LastThrower != null) {
            passInFlight = true;
            passingSide = ball.LastThrower.side;
        }
        if (state != lastState) {
            if (state == NetballBall.State.Held) {
                var holder = ball.Holder;
                if (passInFlight && holder != null && holder.side != passingSide && match.IsPlaying) Intercepted?.Invoke(holder);
                passInFlight = false;
                shotGoing = false;
            }
            else if (state == NetballBall.State.Dead || state == NetballBall.State.Loose) {
                passInFlight = false;
                if (state == NetballBall.State.Dead) shotGoing = false;
            }
            lastState = state;
        }
    }
}
