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

    public void Setup(NetballMatch match, MatchSettings settings, bool human, TeamSide side) {
        this.match = match;
        this.settings = settings;
        this.human = human;
        this.side = side;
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

    void Begin() {
        running = true;
        played = 0f;
        ours = theirs = 0;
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
        // Kept here, so they are still known when the scene goes
        Quarter = match.Quarter;
        ours = side == TeamSide.Red ? match.RedScore : match.GreenScore;
        theirs = side == TeamSide.Red ? match.GreenScore : match.RedScore;
        if (!fullTime) return;
        running = false;
        GameAnalytics.Log("match_complete", ("mode", Mode), ("difficulty", settings.difficultyLevel),
            ("result", !human ? "none" : ours > theirs ? "win" : ours < theirs ? "loss" : "draw"),
            ("goals_for", ours), ("goals_against", theirs), ("played_seconds", Mathf.RoundToInt(played)));
        GameAnalytics.ShowScreen("results_" + Mode);
    }

    // The match is left or restarted before full time
    public void Left() {
        if (!running) return;
        running = false;
        GameAnalytics.Log("match_exit", ("mode", Mode), ("exit_by", ExitBy), ("quarter", Quarter),
            ("margin", ours - theirs), ("difficulty", settings.difficultyLevel), ("played_seconds", Mathf.RoundToInt(played)));
    }

    void OnDestroy() {
        Left();
        if (Current == this) Current = null;
    }
}
