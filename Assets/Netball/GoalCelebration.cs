using System.Collections.Generic;
using UnityEngine;

// The players' celebrations, as a look on this device only (every device plays its own cut-scenes, and the match never
// reads these). After a goal the scorer cheers, and the teammates who come over clap. At full time the winners cheer and the
// other team applauds; in a draw both teams applaud. The poses are Kevin Iglesias clips in the athletes' Animator controller
// ("Cheer F", "Cheer F 2", "Clap F" and the same with M), picked by the athlete's body. A pose only starts on an athlete who
// is standing still, so nobody slides along in one, and it stops when the cut-scene ends.
public class GoalCelebration : MonoBehaviour {
    const float StillSpeed = 0.4f;     // metres per second: slower than this counts as standing
    const float CheerSeconds = 1.33f;  // the clips' own lengths (30 frames a second, played at their own speed)
    const float Cheer2Seconds = 0.93f;
    const float ClapSeconds = 2.37f;

    enum Kind { Cheer, Clap }

    class State {
        public float freeAt;   // when the current pose (and the pause after it) is over
        public int count;      // poses played this time
    }

    NetballMatch match;
    NetballMatch.Cutscene lastCutscene = NetballMatch.Cutscene.None;
    bool wasFullTime;
    readonly Dictionary<NetballPlayer, State> states = new Dictionary<NetballPlayer, State>();

    public void Setup(NetballMatch m) {
        match = m;
    }

    void Update() {
        if (match == null) return;
        var cutscene = match.CurrentCutscene;
        bool fullTime = match.CurrentPhase == NetballMatch.Phase.FullTime;

        if (cutscene != lastCutscene || fullTime != wasFullTime) {
            if (lastCutscene == NetballMatch.Cutscene.Goal || wasFullTime) StopAll();
            states.Clear();
            lastCutscene = cutscene;
            wasFullTime = fullTime;
        }

        if (cutscene == NetballMatch.Cutscene.Goal) Goal();
        else if (fullTime) FullTime();
    }

    // The scorer cheers over and over through the cut-scene; teammates who reach them clap, twice at most
    void Goal() {
        var scorer = match.CutsceneSubject;
        if (scorer == null) return;
        foreach (var p in match.Players) {
            if (p.side != scorer.side) continue;
            if (p == scorer) Pose(p, Kind.Cheer, 99, 0f, 0.15f);
            else if (NetballRules.Flat(p.Position, scorer.Position) < 2.2f) Pose(p, Kind.Clap, 2, Random.Range(0.05f, 0.35f), 0.3f);
        }
    }

    // The winners cheer a few times, the others applaud once or twice
    void FullTime() {
        int red = match.RedScore, green = match.GreenScore;
        foreach (var p in match.Players) {
            bool won = red != green && (p.side == TeamSide.Red) == (red > green);
            if (won) Pose(p, Kind.Cheer, 4, Random.Range(0.1f, 0.9f), Random.Range(0.2f, 0.8f));
            else Pose(p, Kind.Clap, 2, Random.Range(0.4f, 1.4f), Random.Range(0.5f, 1.5f));
        }
    }

    // Starts the next pose for an athlete who is standing still, once their last one (and its pause) is over. A cheer
    // alternates the two cheer clips
    void Pose(NetballPlayer p, Kind kind, int most, float firstDelay, float pause) {
        if (!states.TryGetValue(p, out State s)) {
            s = new State { freeAt = Time.time + firstDelay };
            states[p] = s;
        }
        if (Time.time < s.freeAt || s.count >= most) return;
        if (new Vector3(p.Velocity.x, 0f, p.Velocity.z).magnitude > StillSpeed) {
            p.StopLook();
            return;
        }

        var body = p.GetComponent<NetballPlayerBody>();
        string sex = body == null || body.Female ? "F" : "M";
        string state;
        float seconds;
        if (kind == Kind.Clap) {
            state = "Clap " + sex;
            seconds = ClapSeconds;
        } else if (s.count % 2 == 0) {
            state = "Cheer " + sex;
            seconds = CheerSeconds;
        } else {
            state = "Cheer " + sex + " 2";
            seconds = Cheer2Seconds;
        }
        // Half the time the other hand leads (the controller's " Mirror" copies), so not everyone cheers right-handed
        if (Random.value < 0.5f) state += " Mirror";
        p.PlayLook(state, seconds);
        s.count++;
        s.freeAt = Time.time + seconds + pause;
    }

    void StopAll() {
        foreach (var p in match.Players) p.StopLook();
    }
}
