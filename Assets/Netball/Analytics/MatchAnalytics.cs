using UnityEngine;

// Reports a match's start, its end, and matches left early. NetballGame adds it once the match is built.
public class MatchAnalytics : MonoBehaviour {
    public static MatchAnalytics Current { get; private set; }

    // What ended the match early, set by the button that did it
    public static string ExitBy = "other";

    public string Mode { get; private set; }
    public int Quarter { get; private set; } = 1;

    NetballMatch match;
    MatchSettings settings;
    bool human, running;
    TeamSide side;
    float played;
    int ours, theirs;
    int steppedCalls, heldCalls;     // free passes the person's team gave away
    int frames, slowFrames;
    float frameTime;

    public void Setup(NetballMatch match, MatchSettings settings, bool human, TeamSide side) {
        this.match = match;
        this.settings = settings;
        this.human = human;
        this.side = side;
        match.FreePassGiven += OnFreePass;
        Mode = ModeOf(GameSession.Ensure());
        Current = this;
        Begin();
    }

    string ModeOf(GameSession session) {
        if (session.Role == NetRole.Host) return "online_host";
        if (session.Role == NetRole.Client) return "online_guest";
        if (session.Practice) return "practice";
        if (session.Tutorial) return "tutorial";
        return human ? "offline" : "watch";
    }

    void OnFreePass(NetballPlayer by, string why) {
        if (!human || by.side != side) return;
        if (why.StartsWith("STEPPED")) steppedCalls++;
        else if (why.StartsWith("HELD")) heldCalls++;
    }

    void Begin() {
        running = true;
        played = 0f;
        ours = theirs = 0;
        steppedCalls = heldCalls = 0;
        frames = slowFrames = 0;
        frameTime = 0f;
        Quarter = 1;
        ExitBy = "other";
        GameAnalytics.ShowScreen("match_" + Mode);
        GameAnalytics.Log("match_start", ("mode", Mode), ("difficulty", settings.difficultyLevel),
            ("quarters", settings.QuarterCount), ("quarter_seconds", Mathf.RoundToInt(settings.QuarterSeconds)));
    }

    void Update() {
        if (match == null) return;
        bool fullTime = match.CurrentPhase == NetballMatch.Phase.FullTime;
        if (!running) {
            if (!fullTime) Begin();      // an online rematch plays in the same scene
            return;
        }
        played += Time.deltaTime;
        // How smoothly it runs on this phone. A frame over a second is the app coming back from the background
        float frame = Time.unscaledDeltaTime;
        if (frame < 1f && !LoadingScreen.Showing) {
            frames++;
            frameTime += frame;
            if (frame > 0.05f) slowFrames++;
        }
        // Kept here, so they are still known when the scene goes
        Quarter = match.Quarter;
        ours = side == TeamSide.Red ? match.RedScore : match.GreenScore;
        theirs = side == TeamSide.Red ? match.GreenScore : match.RedScore;
        if (!fullTime) return;
        running = false;
        GameAnalytics.Log("match_complete", ("mode", Mode), ("difficulty", settings.difficultyLevel),
            ("result", !human ? "none" : ours > theirs ? "win" : ours < theirs ? "loss" : "draw"),
            ("goals_for", ours), ("goals_against", theirs), ("played_seconds", Mathf.RoundToInt(played)));
        Stats("full_time");
        GameAnalytics.ShowScreen("results_" + Mode);
    }

    // The match is left or restarted before full time
    public void Left() {
        if (!running) return;
        running = false;
        GameAnalytics.Log("match_exit", ("mode", Mode), ("exit_by", ExitBy), ("quarter", Quarter),
            ("margin", ours - theirs), ("difficulty", settings.difficultyLevel), ("played_seconds", Mathf.RoundToInt(played)));
        Stats("left");
    }

    // How the match played and ran. The ball counts both teams together; CATCH presses are the person's,
    // and the two free pass counts their team's. An online guest's
    // match is skipped, as the host reports it
    void Stats(string ended) {
        var ball = match != null ? match.Ball : null;
        if (ball == null || Mode == "online_guest") return;
        GameAnalytics.Log("match_stats", ("mode", Mode), ("ended", ended), ("difficulty", settings.difficultyLevel),
            ("passes", ball.passes), ("interceptions", ball.interceptions), ("shots", ball.shots), ("shots_scored", ball.shotsScored),
            ("out_of_court", ball.outs), ("catch_presses", ball.catchPresses), ("catch_wins", ball.assistedCatches),
            ("footwork_calls", steppedCalls), ("held_calls", heldCalls),
            ("average_fps", frameTime > 0f ? Mathf.RoundToInt(frames / frameTime) : 0),
            ("slow_percent", frames > 0 ? Mathf.RoundToInt(100f * slowFrames / frames) : 0));
    }

    void OnDestroy() {
        Left();
        if (match != null) match.FreePassGiven -= OnFreePass;
        if (Current == this) Current = null;
    }
}
