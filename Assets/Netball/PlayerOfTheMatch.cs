using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// The "PLAYER OF THE MATCH" card beside the results at full time (on "Player Of The Match" in Play.unity's HUD). It counts
// each athlete's goals and interceptions on this device as the match is played (from the goal sound and PlayMoments, which
// both devices get), and at full time names the one with the most: 2 points a goal, 3 an interception, goals first on a tie.
// No card when nobody scored or intercepted. Looks only: nothing here is sent or changes the match.
public class PlayerOfTheMatch : MonoBehaviour {
    public Text kicker;      // "PLAYER OF THE MATCH"
    public Text title;       // the athlete's name, or team and position
    public Text detail;      // the position and team under a name, and the numbers
    public CanvasGroup fade;

    const float ShowAfter = 1.4f;    // after the results card, so they don't arrive together
    const float SlideTime = 0.45f;
    const float SlideFrom = 160f;    // pixels to the right

    class Line { public int goals, intercepts; }
    readonly Dictionary<NetballPlayer, Line> lines = new Dictionary<NetballPlayer, Line>();

    NetballMatch match;
    RectTransform rect;
    Vector2 home;
    float fullTimeAt = -1f;
    bool picked;
    int lastTotal;

    public void Setup(NetballMatch m, PlayMoments moments) {
        if (match != null) match.Sfx -= OnSfx;
        match = m;
        if (match != null) match.Sfx += OnSfx;
        if (moments != null) moments.Intercepted += by => { if (by != null) LineOf(by).intercepts++; };
        rect = (RectTransform)transform;
        home = rect.anchoredPosition;
        gameObject.SetActive(false);
        enabled = true;
    }

    void OnDestroy() {
        if (match != null) match.Sfx -= OnSfx;
    }

    Line LineOf(NetballPlayer p) {
        Line line;
        if (!lines.TryGetValue(p, out line)) lines[p] = line = new Line();
        return line;
    }

    // Goals this athlete has scored in the match so far (the goal cut-scene's caption counts them)
    public int GoalsBy(NetballPlayer p) {
        Line line;
        return p != null && lines.TryGetValue(p, out line) ? line.goals : 0;
    }

    void OnSfx(NetballSfx sfx) {
        if (sfx != NetballSfx.Goal || match == null) return;
        var shooter = match.Ball != null ? match.Ball.LastThrower : null;
        if (shooter != null) LineOf(shooter).goals++;
    }

    // The HUD calls this every frame; the card runs itself from here because it sits switched off until full time
    public void Tick() {
        if (match == null) return;
        // A rematch starts the count again
        int total = match.RedScore + match.GreenScore;
        if (total < lastTotal) lines.Clear();
        lastTotal = total;

        bool fullTime = match.CurrentPhase == NetballMatch.Phase.FullTime;
        if (!fullTime) {
            if (fullTimeAt >= 0f) {
                fullTimeAt = -1f;
                picked = false;
                lines.Clear();
                gameObject.SetActive(false);
            }
            return;
        }
        if (fullTimeAt < 0f) fullTimeAt = Time.unscaledTime;
        float t = Time.unscaledTime - fullTimeAt - ShowAfter;
        if (t < 0f) return;
        if (!picked) {
            picked = true;
            if (!Pick()) return;
            gameObject.SetActive(true);
        }
        if (!gameObject.activeSelf) return;
        float k = Mathf.Clamp01(t / SlideTime);
        float ease = 1f - (1f - k) * (1f - k) * (1f - k);
        rect.anchoredPosition = home + new Vector2(SlideFrom * (1f - ease), 0f);
        if (fade != null) fade.alpha = ease;
    }

    // Fills the card with the best athlete; false when nobody did anything worth naming
    bool Pick() {
        NetballPlayer best = null;
        Line bestLine = null;
        int bestScore = 0;
        foreach (var pair in lines) {
            if (pair.Key == null) continue;
            int score = pair.Value.goals * 2 + pair.Value.intercepts * 3;
            if (score > bestScore || (score == bestScore && bestLine != null && pair.Value.goals > bestLine.goals)) {
                best = pair.Key;
                bestLine = pair.Value;
                bestScore = score;
            }
        }
        if (best == null) return false;

        string team = NetballMatch.TeamName(best.side);
        bool named = !string.IsNullOrEmpty(best.athleteName);
        if (kicker != null) kicker.text = "PLAYER OF THE MATCH";
        if (title != null) title.text = named ? best.athleteName.ToUpperInvariant() : team;
        string numbers = Count(bestLine.goals, "GOAL") + (bestLine.goals > 0 && bestLine.intercepts > 0 ? "   " : "") + Count(bestLine.intercepts, "INTERCEPTION");
        if (detail != null) detail.text = RoleName(best.role) + (named ? " - " + team : "") + "\n" + numbers;
        return true;
    }

    static string Count(int n, string what) {
        return n <= 0 ? "" : n + " " + what + (n == 1 ? "" : "S");
    }

    static string RoleName(PlayerRole role) {
        switch (role) {
            case PlayerRole.GS: return "GOAL SHOOTER";
            case PlayerRole.GA: return "GOAL ATTACK";
            case PlayerRole.WA: return "WING ATTACK";
            case PlayerRole.C: return "CENTRE";
            case PlayerRole.WD: return "WING DEFENCE";
            case PlayerRole.GD: return "GOAL DEFENCE";
            default: return "GOAL KEEPER";
        }
    }
}
