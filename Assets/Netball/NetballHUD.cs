using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Match HUD: scoreboard, clock, who you control, the three-second meter, the restart banner, call-outs, the action
// buttons, the cut-scene captions and SKIP, the pause menu and the full-time results. Its layout is in the Play scene, under the game canvas, in the
// "Netball HUD" object. This script finds those pieces and wires them up. The HUD reads the match and raises input
// requests; it never changes the match itself.
public class NetballHUD : MonoBehaviour {
    static readonly Color Gold = NetballUI.Gold;
    static readonly Color RedLabel = new Color(1f, 0.4f, 0.4f);
    static readonly Color GreenLabel = new Color(0.45f, 1f, 0.55f);
    static readonly Color Green = new Color(0.35f, 0.9f, 0.45f);
    static readonly Color Amber = new Color(1f, 0.75f, 0.2f);
    static readonly Color Red = new Color(1f, 0.3f, 0.3f);

    NetballMatch match;
    NetballBall ball;
    NetballController controller;
    NetballInput input;
    NetballCamera rig;
    GameSession session;
    bool hasHuman;
    bool built;

    Text redScoreText, greenScoreText, quarterText, clockText, controlText, hintText, bannerText, flashText, holdText;
    Text bannerKicker, bannerCount;
    GameObject redPossession, greenPossession;   // the ball by the team that has it, on the scorebug
    Text resultTitle, resultScore, resultStats, payoutText;
    PlayerOfTheMatch award;
    // The rewarded ad on the results card (+50% of the match's coins). NetballGame turns it on when one is due
    public Button WatchAdButton { get; private set; }
    GameObject joystickObject;
    GameObject holdGroup, flashObject, bannerObject, actionGroup, pauseButtonObject, resultsCard, pauseMenu;
    GameObject switchButtonObject, aimGroup;
    RectTransform holdFill;
    Image holdFillImage;
    float meterWidth;   // the fill's full width, inside the meter's frame
    Button passButton, shootButton, catchButton, cancelButton;
    GameObject blockButtonObject, youBoxObject;
    GameObject catchGlow, blockGlow;   // the gold ring and NOW! on CATCH and BLOCK while a press would win the ball
    Text shootLabel;
    float flashUntil;
    // The practice tool's panel is open: the buttons make room for the view of the court
    [System.NonSerialized] public bool settingUp;

    // The cut-scene overlay: letterbox bars, a kicker, a title and a caption, and SKIP. It fades in and out
    GameObject cutsceneGroup;
    CanvasGroup cutsceneFade;
    Text cutsceneKicker, cutsceneTitle, cutsceneCaption;

    // Small movements that make the HUD feel alive. A score that goes up pops, a call-out punches in and fades out, the
    // restart banner springs in and its countdown beats each second, the possession ball pops up by the team that wins the
    // ball, the three-second meter throbs once time is up, and the clock beats red through a quarter's last ten seconds.
    // They only change sizes and colours, never what the HUD says
    static readonly Color ScoreFlash = new Color(0.93f, 0.6f, 0.05f);
    int shownRed = -1, shownGreen = -1;
    bool redPopPending, greenPopPending;
    float redPopAt = -10f, greenPopAt = -10f;
    Color redScoreColour, greenScoreColour, clockColour;
    float flashShownAt = -10f;
    Color flashColour = Color.white;
    string lastCount;
    float countPopAt = -10f;
    bool bannerWasUp;
    float bannerUpAt = -10f;
    bool redHadBall, greenHadBall;
    float redBallAt = -10f, greenBallAt = -10f;
    int lastClockSecond = -1;
    float clockBeatAt = -10f;

    public void Setup(NetballMatch match, NetballBall ball, NetballController controller, NetballInput input,
        Canvas canvas, bool humanPlays, NetballCamera rig) {
        this.match = match;
        this.ball = ball;
        this.controller = controller;
        this.input = input;
        this.rig = rig;
        hasHuman = humanPlays;
        session = GameSession.Ensure();

        Bind(canvas.transform.Find("Netball HUD"));

        match.Flash += ShowFlash;
        session.PauseChanged += OnPauseChanged;
        built = true;
    }

    void OnDestroy() {
        if (match != null) match.Flash -= ShowFlash;
        if (session != null) session.PauseChanged -= OnPauseChanged;
    }

    void Update() {
        if (!built) return;

        bool fullTime = match.CurrentPhase == NetballMatch.Phase.FullTime;
        bool restart = match.CurrentPhase == NetballMatch.Phase.Restart;

        redScoreText.text = match.RedScore.ToString();
        greenScoreText.text = match.GreenScore.ToString();
        quarterText.text = "Q" + match.Quarter;
        clockText.text = session.Practice ? "--:--" : FormatClock(match.QuarterTimeLeft);   // practice has no clock
        controlText.text = ControlLine();

        resultsCard.SetActive(fullTime);
        if (fullTime) {
            resultTitle.text = ResultText();
            resultScore.text = match.ScoreLine();
            ShowStats(StatsText());
        }
        if (award != null) award.Tick();

        // A cut-scene takes the screen: the letterbox and its captions, and the controls and call-outs step aside
        bool cutscene = rig != null ? rig.ShowingCutscene : match.CurrentCutscene != NetballMatch.Cutscene.None;
        UpdateCutscene(cutscene);
        if (input.ConsumeSkip() && cutscene) SkipCutscene();

        bool bannerUp = restart && !cutscene;
        bannerObject.SetActive(bannerUp);
        if (bannerUp) {
            // "QUARTER 2 - CENTRE PASS" reads as a small "QUARTER 2" over a big "CENTRE PASS"
            string title = match.RestartTitle ?? "";
            int split = title.IndexOf(" - ", System.StringComparison.Ordinal);
            bannerKicker.text = split >= 0 ? title.Substring(0, split) : "RESTART";
            bannerText.text = split >= 0 ? title.Substring(split + 3) : title;
            int seconds = Mathf.CeilToInt(match.RestartTimeLeft);
            bannerCount.text = seconds > 0 ? seconds.ToString() : "GO";
        }
        AnimateBanner(bannerUp);

        var holder = ball.Holder;
        redPossession.SetActive(holder != null && holder.side == TeamSide.Red);
        greenPossession.SetActive(holder != null && holder.side == TeamSide.Green);
        AnimateScorebug(cutscene);
        bool showMeter = holder != null && match.IsPlaying && (match.ThreeSecondRule || (controller != null && controller.ShotFocus));
        holdGroup.SetActive(showMeter && !settingUp);
        if (showMeter) UpdateHoldMeter(holder);

        // Action buttons belong to a human seat, and are hidden on the results card and in cut-scenes. Pause stays up in watch mode.
        actionGroup.SetActive(hasHuman && !fullTime && !cutscene && !settingUp);
        // The controls guide is on the pause screen only: play stays clear of it
        if (hintText.gameObject.activeSelf) hintText.gameObject.SetActive(false);
        // The results card sits over the full-time shot on the left, so the call-outs and the stick step aside for it
        controlText.gameObject.SetActive(!cutscene && !fullTime);
        if (youBoxObject != null) youBoxObject.SetActive(!cutscene && !fullTime);
        // The stick is for a person in play: not in cut-scenes, AI against AI or the results
        if (joystickObject != null) {
            bool stick = hasHuman && !cutscene && !fullTime;
            if (joystickObject.activeSelf != stick) joystickObject.SetActive(stick);
        }
        // Not in cut-scenes: the letterbox covers it there (only its edge showed) and takes the taps
        pauseButtonObject.SetActive(!fullTime && !cutscene);
        passButton.interactable = match.IsPlaying && (controller == null || !controller.passOff);
        shootButton.interactable = controller != null && controller.CanShoot;
        catchButton.interactable = controller != null && controller.CanCatch;

        // BLOCK takes CATCH's place when an opponent is about to shoot near the athlete in control
        if (blockButtonObject != null) {
            bool block = controller != null && controller.BlockMode;
            blockButtonObject.SetActive(block);
            catchButton.gameObject.SetActive(!block);
        }

        ShowPressNow(controller != null && controller.PressNow);

        // Aiming a shot: FIRE takes it, CANCEL leaves the aim without shooting, and the switch button waits
        bool aiming = controller != null && controller.ShotFocus;
        shootLabel.text = aiming ? "FIRE" : "SHOOT";
        cancelButton.gameObject.SetActive(aiming);
        switchButtonObject.SetActive(GameSession.Ensure().Settings.switchButton && !aiming);
        aimGroup.SetActive(aiming);

        // Call-outs step aside for cut-scenes and the results card (which says FULL TIME itself)
        if (flashObject.activeSelf && (Time.time > flashUntil || cutscene || fullTime || settingUp)) flashObject.SetActive(false);
        WatchStory(cutscene, fullTime);
        if (flashObject.activeSelf) AnimateFlash();

        UpdateLabels();
    }

    // CATCH or BLOCK lights up and beats while a press would win the ball (NetballController.PressNow)
    void ShowPressNow(bool now) {
        if (catchGlow != null && catchGlow.activeSelf != now) catchGlow.SetActive(now);
        if (blockGlow != null && blockGlow.activeSelf != now) blockGlow.SetActive(now);
        float scale = now ? 1.06f + 0.06f * Mathf.Sin(Time.unscaledTime * 16f) : 1f;
        SetScale(catchButton, scale);
        if (blockButtonObject != null) SetScale(blockButtonObject.transform, scale);
    }

    // 0 outside 0..1. Rises quickly to 1 in the first fifth, then eases back down to 0
    static float Bump(float u) {
        if (u <= 0f || u >= 1f) return 0f;
        return u < 0.2f ? Mathf.Sin(u / 0.2f * Mathf.PI * 0.5f) : 0.5f + 0.5f * Mathf.Cos((u - 0.2f) / 0.8f * Mathf.PI);
    }

    // 0 to 1 with a small overshoot at the end, like a spring settling
    static float EaseOutBack(float u) {
        u = Mathf.Clamp01(u) - 1f;
        const float c = 1.70158f;
        return 1f + (c + 1f) * u * u * u + c * u * u;
    }

    // Only writes a scale that has changed: any write to a UI transform makes its canvas rebuild, and most frames nothing moves
    static void SetScale(Component c, float scale) {
        var t = c.transform;
        if (Mathf.Abs(t.localScale.x - scale) < 0.00001f && Mathf.Abs(t.localScale.y - scale) < 0.00001f) return;
        t.localScale = new Vector3(scale, scale, 1f);
    }

    // The scores pop when they go up, the possession ball pops up by the team that wins the ball, and the clock beats red
    // through the last ten seconds of a quarter. A goal's cut-scene covers the scorebug with its letterbox, so the new score
    // pops when the scorebug is back in view
    void AnimateScorebug(bool cutscene) {
        float now = Time.unscaledTime;

        int red = match.RedScore, green = match.GreenScore;
        if (shownRed >= 0 && red > shownRed) redPopPending = true;
        if (shownGreen >= 0 && green > shownGreen) greenPopPending = true;
        if (red < shownRed) redPopPending = false;
        if (green < shownGreen) greenPopPending = false;
        shownRed = red;
        shownGreen = green;
        if (!cutscene) {
            if (redPopPending) redPopAt = now;
            if (greenPopPending) greenPopAt = now;
            redPopPending = greenPopPending = false;
        }
        float redPop = Bump((now - redPopAt) / 0.6f), greenPop = Bump((now - greenPopAt) / 0.6f);
        SetScale(redScoreText, 1f + 0.45f * redPop);
        SetScale(greenScoreText, 1f + 0.45f * greenPop);
        redScoreText.color = Color.Lerp(redScoreColour, ScoreFlash, redPop);
        greenScoreText.color = Color.Lerp(greenScoreColour, ScoreFlash, greenPop);

        bool redBall = redPossession.activeSelf, greenBall = greenPossession.activeSelf;
        if (redBall && !redHadBall) redBallAt = now;
        if (greenBall && !greenHadBall) greenBallAt = now;
        redHadBall = redBall;
        greenHadBall = greenBall;
        if (redBall) SetScale(redPossession.transform, EaseOutBack((now - redBallAt) / 0.25f));
        if (greenBall) SetScale(greenPossession.transform, EaseOutBack((now - greenBallAt) / 0.25f));

        float left = match.QuarterTimeLeft;
        bool lastSeconds = left > 0f && left <= 10f && match.CurrentPhase != NetballMatch.Phase.FullTime;
        int second = Mathf.CeilToInt(left);
        if (lastSeconds && second != lastClockSecond && lastClockSecond >= 0) clockBeatAt = now;
        lastClockSecond = second;
        float beat = lastSeconds ? Bump((now - clockBeatAt) / 0.45f) : 0f;
        SetScale(clockText, 1f + 0.18f * beat);
        clockText.color = lastSeconds ? Color.Lerp(Red, Color.white, 0.5f * beat) : clockColour;
    }

    // The restart banner springs in when it comes up, and its countdown number beats each time it changes
    void AnimateBanner(bool up) {
        float now = Time.unscaledTime;
        if (up && !bannerWasUp) bannerUpAt = now;
        bannerWasUp = up;
        if (!up) return;
        SetScale(bannerObject.transform, 0.9f + 0.1f * EaseOutBack((now - bannerUpAt) / 0.3f));

        if (bannerCount.text != lastCount) {
            lastCount = bannerCount.text;
            countPopAt = now;
        }
        SetScale(bannerCount, 1f + 0.35f * Bump((now - countPopAt) / 0.4f));
    }

    // A call-out punches in a little big and settles, then fades out over its last moments
    void AnimateFlash() {
        float age = Time.time - flashShownAt, left = flashUntil - Time.time;
        float punch = 1f - Mathf.Clamp01(age / 0.2f);
        SetScale(flashText, 1f + 0.22f * punch * punch);
        float alpha = Mathf.Clamp01(age / 0.08f) * Mathf.Clamp01(left / 0.35f);
        flashText.color = new Color(flashColour.r, flashColour.g, flashColour.b, flashColour.a * alpha);
    }

    // Each athlete's role label, shown only when the setting is on. The pick is gold, the athlete with the ball is white,
    // and teammates use their team colour.
    void UpdateLabels() {
        // Always on in the tutorial and practice, so a new player learns who plays where
        var session = GameSession.Ensure();
        bool on = session.Settings.playerLabels || session.Tutorial || session.Practice;
        var target = controller != null ? controller.TargetAthlete : null;
        var holder = ball.Holder;
        foreach (var p in match.Players) {
            Color colour = p == target ? Gold : p == holder ? Color.white : p.side == TeamSide.Red ? RedLabel : GreenLabel;
            p.SetLabel(on, colour);
        }
    }

    // The letterbox fades in while a cut-scene plays, with what it is showing: who is lined up, who scored, the walk back
    void UpdateCutscene(bool on) {
        if (cutsceneGroup == null) return;
        float alpha = cutsceneFade != null ? cutsceneFade.alpha : (cutsceneGroup.activeSelf ? 1f : 0f);
        alpha = Mathf.MoveTowards(alpha, on ? 1f : 0f, Time.unscaledDeltaTime * 4f);
        if (cutsceneFade != null) {
            cutsceneFade.alpha = alpha;
            cutsceneFade.blocksRaycasts = on;
        }
        cutsceneGroup.SetActive(cutsceneFade != null ? alpha > 0.001f : on);
        if (!on) return;

        CutsceneText(out string kicker, out string title, out string caption);
        if (cutsceneKicker != null) cutsceneKicker.text = kicker;
        if (cutsceneTitle != null) cutsceneTitle.text = title;
        if (cutsceneCaption != null) cutsceneCaption.text = caption;
    }

    void CutsceneText(out string kicker, out string title, out string caption) {
        switch (match.CurrentCutscene) {
            case NetballMatch.Cutscene.LineUp:
                // One line while the teams line up, whoever the camera is on
                kicker = "QUARTER " + match.Quarter;
                title = NetballMatch.TeamName(TeamSide.Red) + "  V  " + NetballMatch.TeamName(TeamSide.Green);
                caption = "PLAYERS TAKE THEIR PLACES";
                return;

            case NetballMatch.Cutscene.Goal:
                var scorer = match.CutsceneSubject;
                kicker = scorer != null ? NetballMatch.TeamName(scorer.side) : "";
                title = "GOAL!";
                string who = scorer == null ? "" : (string.IsNullOrEmpty(scorer.athleteName) ? scorer.role.ToString() : scorer.athleteName.ToUpper());
                // Their second goal on, the count: "GS - 3RD GOAL"
                int goals = scorer != null && award != null ? award.GoalsBy(scorer) : 0;
                if (goals >= 2) who += " - " + Ordinal(goals) + " GOAL";
                if (who.Length > 0) who += "   ";
                caption = who + match.ScoreLine();
                return;

            case NetballMatch.Cutscene.QuarterBreak:
                // "HALF TIME - JAMAICA LEAD BY 2", "END OF QUARTER 1 - ALL SQUARE"
                int ended = match.Quarter - 1;
                bool half = match.quarterCount % 2 == 0 && match.quarterCount >= 4 && ended == match.quarterCount / 2;
                kicker = (half ? "HALF TIME" : "END OF QUARTER " + ended) + " - " + LeadLine();
                title = "QUARTER " + match.Quarter;
                caption = (match.Rule(MatchRule.ChangeEnds) ? "TEAMS CHANGE ENDS   " : "") + match.ScoreLine();
                return;

            default:
                kicker = "CENTRE PASS";
                title = NetballMatch.TeamName(match.CentrePassSide);
                caption = match.Rule(MatchRule.CentrePassTurns) ? "CENTRE PASSES TAKE TURNS, WHOEVER SCORED" : "THE TEAM SCORED AGAINST RESTARTS";
                return;
        }
    }

    string LeadLine() {
        int gap = match.RedScore - match.GreenScore;
        if (gap == 0) return "ALL SQUARE";
        return NetballMatch.TeamName(gap > 0 ? TeamSide.Red : TeamSide.Green) + " LEAD BY " + Mathf.Abs(gap);
    }

    static string Ordinal(int n) {
        int tens = n % 100;
        string end = tens >= 11 && tens <= 13 ? "TH" : (n % 10 == 1 ? "ST" : n % 10 == 2 ? "ND" : n % 10 == 3 ? "RD" : "TH");
        return n + end;
    }

    // SKIP, or Enter: everyone goes straight to their places. A client can only cut its own camera away
    void SkipCutscene() {
        if (!match.SkipCutscene() && rig != null) rig.SkipCutsceneHere();
    }

    string ControlLine() {
        if (!hasHuman) return "WATCHING THE AI";

        var you = controller != null ? controller.Current : null;
        if (you == null) return "";

        var holder = ball.Holder;
        if (holder == you) return $"YOU: {you.role} ({NetballMatch.TeamName(you.side)})  -  YOU HAVE THE BALL";
        // A teammate has the ball and you're moving the receiver: say both, and whether the pass is on
        if (holder != null && holder.side == you.side) {
            string lane = controller.PassLaneState == NetballController.PassLane.Open ? "  -  OPEN"
                : controller.PassLaneState == NetballController.PassLane.Risky ? "  -  MARKED"
                : controller.PassLaneState == NetballController.PassLane.Blocked ? "  -  NO PASS" : "";
            return $"{holder.role} HAS THE BALL  -  YOU: {you.role}{lane}";
        }
        return $"YOU: {you.role} ({NetballMatch.TeamName(you.side)})";
    }

    void UpdateHoldMeter(NetballPlayer holder) {
        float held = ball.HoldTime;
        float limit = match.HoldLimitFor(holder);
        float total = limit + match.threeSecondGrace;
        string team = NetballMatch.TeamName(holder.side);

        // Aiming a shot doesn't stop the clock: a shooter has three seconds too
        bool aiming = controller != null && controller.ShotFocus;

        Color colour;
        if (held < limit) {
            colour = Color.Lerp(Green, Amber, held / limit);
            holdText.text = aiming ? $"AIMING  -  {limit - held:0.0}s TO SHOOT" : $"{team} HOLDING  -  {limit - held:0.0}s TO PASS";
        }
        else {
            colour = Color.Lerp(Amber, Red, Mathf.InverseLerp(limit, total, held));
            holdText.text = aiming ? "AIMING  -  SHOOT NOW!" : $"{team} HOLDING  -  PASS NOW!";
        }

        holdFill.sizeDelta = new Vector2(meterWidth * Mathf.Clamp01(held / total), holdFill.sizeDelta.y);
        holdFillImage.color = colour;
        holdText.color = colour;
        // Time is up: the meter throbs until the ball goes
        SetScale(holdGroup.transform, held >= limit ? 1f + 0.035f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 14f)) : 1f);
    }

    string ResultText() {
        if (match.RedScore == match.GreenScore) return "DRAW";

        TeamSide winner = match.RedScore > match.GreenScore ? TeamSide.Red : TeamSide.Green;
        if (hasHuman && controller != null && controller.humanSide == winner) return "YOU WIN!";
        return NetballMatch.TeamName(winner) + " WINS";
    }

    // The match's numbers, for the results card: three lines, as in the design (Design/UI/Results.html). A fourth line ran
    // under the coins line, so the blocks share the last line
    string StatsText() {
        return $"Passes {ball.passes}     Catches {ball.catches}     Interceptions {ball.interceptions}\n"
            + $"Shots {ball.shots} ({ball.shotsScored} in)     Loose balls {ball.drops}     Out of court {ball.outs}\n"
            + $"Blocked {ball.blocks}     Catch tries {ball.catchPresses} (won {ball.assistedCatches})";
    }

    // The stats keep their designed size unless big numbers make a line too wide (or the block too tall) for its box; then
    // the text and its letter spacing shrink together, instead of a line wrapping down into the coins line
    int statsDesignSize;
    float statsDesignSpacing;
    UILetterSpacing statsSpacing;
    string statsShown;

    void ShowStats(string stats) {
        if (stats == statsShown) return;
        statsShown = stats;
        resultStats.text = stats;
        if (statsDesignSize <= 0) {
            statsDesignSize = resultStats.fontSize;
            statsSpacing = resultStats.GetComponent<UILetterSpacing>();
            statsDesignSpacing = statsSpacing != null ? statsSpacing.Spacing : 0f;
            resultStats.horizontalOverflow = HorizontalWrapMode.Overflow;
        }
        float scale = FitScale(resultStats, stats, statsDesignSize, statsDesignSpacing, resultStats.rectTransform.rect.size);
        resultStats.fontSize = Mathf.Max(10, Mathf.FloorToInt(statsDesignSize * scale));
        if (statsSpacing != null) statsSpacing.Spacing = statsDesignSpacing * resultStats.fontSize / statsDesignSize;
    }

    // What the match paid, shown on the results card. Empty when no person played (AI-only matches pay nothing)
    // Leaving an offline match from the results card: the interstitial plays first when one is due (AdService decides)
    void BetweenMatches(string choice, System.Action then) {
        string blocked = session.Role != NetRole.Offline ? "online" : AdService.Instance == null ? "not_started" : AdService.Instance.Blocked(AdPlacement.BetweenMatches);
        GameAnalytics.Log("results_exit", ("choice", choice), ("ad", blocked ?? "shown"));
        if (session.Role != NetRole.Offline || AdService.Instance == null) {
            then();
            return;
        }
        AdService.Instance.BetweenMatches(then);
    }

    public void ShowPayout(string text) {
        payoutText.text = text;
    }

    // An interception gets a call-out like a block's, in the same colour
    static readonly Color MomentColour = new Color(0.55f, 0.85f, 1f);
    static readonly Color StoryColour = new Color(1f, 0.77f, 0.2f);

    // The match's story in call-outs: a run of goals, a lead changing hands, a side drawing level, the final minute. Read
    // from the score, so both devices tell it the same. A goal's line waits for its cut-scene and restart to finish
    int storyRed, storyGreen, streak;
    TeamSide streakSide, leader;
    bool hadLeader, finalMinuteSaid, storyLevel = true;
    string storyPending;
    float lastInterceptCall = -100f;
    const float InterceptCallGap = 8f;   // AI matches intercept often; one call-out every few seconds is plenty

    void WatchStory(bool cutscene, bool fullTime) {
        int red = match.RedScore, green = match.GreenScore;
        if (red < storyRed || green < storyGreen) {
            // A new match
            storyRed = storyGreen = streak = 0;
            hadLeader = finalMinuteSaid = false;
            storyLevel = true;
            storyPending = null;
        }
        if (red != storyRed || green != storyGreen) {
            TeamSide scorer = red > storyRed ? TeamSide.Red : TeamSide.Green;
            streak = scorer == streakSide ? streak + 1 : 1;
            streakSide = scorer;
            storyRed = red;
            storyGreen = green;
            string team = NetballMatch.TeamName(scorer);
            storyPending = null;
            bool wasLevel = storyLevel;
            storyLevel = red == green;
            if (red == green) {
                if (red >= 1) storyPending = team + " DRAW LEVEL";
            } else {
                TeamSide ahead = red > green ? TeamSide.Red : TeamSide.Green;
                if (hadLeader && ahead != leader) storyPending = team + " TAKE THE LEAD";
                // Caught, then straight back ahead
                else if (hadLeader && wasLevel) storyPending = team + " BACK IN FRONT";
                leader = ahead;
                hadLeader = true;
            }
            if (streak >= 3) storyPending = team + " - " + streak + " GOALS IN A ROW";
        }
        if (fullTime) {
            storyPending = null;
            return;
        }
        // The last minute of the last quarter, when quarters are long enough for it to mean something
        if (!finalMinuteSaid && match.Quarter >= match.quarterCount && match.quarterLength > 90f
            && match.CurrentPhase == NetballMatch.Phase.Playing && match.QuarterTimeLeft <= 60f) {
            finalMinuteSaid = true;
            int gap = Mathf.Abs(red - green);
            storyPending = gap == 0 ? "FINAL MINUTE - ALL SQUARE" : gap == 1 ? "FINAL MINUTE - ONE GOAL IN IT" : "FINAL MINUTE";
        }
        // Once play is on again and the match's own "PLAY ON" has gone, so neither covers the other
        if (storyPending != null && !cutscene && !flashObject.activeSelf && match.CurrentPhase == NetballMatch.Phase.Playing) {
            ShowFlash(storyPending, StoryColour);
            storyPending = null;
        }
    }

    public void WatchMoments(PlayMoments moments) {
        if (award != null) award.Setup(match, moments);
        moments.Intercepted += by => {
            if (by == null) return;
            // Never over a call-out still showing, and not again within a few seconds, unless it's the human's own steal
            bool yours = hasHuman && controller != null && controller.Current == by;
            if (!yours && (flashObject.activeSelf || Time.time - lastInterceptCall < InterceptCallGap)) return;
            lastInterceptCall = Time.time;
            ShowFlash("INTERCEPTED BY " + NetballMatch.TeamName(by.side) + " " + by.role, MomentColour);
        };
    }

    void ShowFlash(string message, Color colour) {
        flashText.text = message;
        flashText.color = colour;
        flashColour = colour;
        flashObject.SetActive(true);
        flashUntil = Time.time + 2f;
        flashShownAt = Time.time;
    }

    void OnPauseChanged(bool paused) {
        if (pauseMenu != null) pauseMenu.SetActive(paused);
    }

    static string FormatClock(float seconds) {
        int s = Mathf.CeilToInt(Mathf.Max(0f, seconds));
        return $"{s / 60}:{s % 60:00}";
    }

    // =========================================================
    //  BIND
    //  The HUD's pieces are found by name in the scene, and the buttons are given their actions here.
    // =========================================================

    // Calls down when a button is pressed and up when it is let go. PASS throws on release, so it needs both.
    static void PressAndRelease(GameObject go, System.Action down, System.Action up) {
        var trigger = go.AddComponent<EventTrigger>();
        AddTrigger(trigger, EventTriggerType.PointerDown, down);
        AddTrigger(trigger, EventTriggerType.PointerUp, up);
    }

    static void AddTrigger(EventTrigger trigger, EventTriggerType type, System.Action action) {
        var entry = new EventTrigger.Entry { eventID = type };
        entry.callback.AddListener(_ => action());
        trigger.triggers.Add(entry);
    }

    // The "Press Now" piece on a button, switched off until it is time
    static GameObject GlowOf(Button button) {
        var glow = button.transform.Find("Press Now");
        if (glow == null) return null;
        glow.gameObject.SetActive(false);
        return glow.gameObject;
    }

    static Button ButtonAt(Transform parent, string name) {
        return parent.Find(name).GetComponent<Button>();
    }

    // A piece that newer layouts have and older scenes may not: null when it isn't there
    static T Optional<T>(Transform parent, string name) where T : Component {
        var child = parent != null ? parent.Find(name) : null;
        return child != null ? child.GetComponent<T>() : null;
    }

    // A team name in the scorebug, fitted to its box. A name that fits keeps the designed size; a longer one shrinks; a long
    // name of more than one word ("TRINIDAD AND TOBAGO") goes onto two lines rather than getting too small to read. The letter
    // spacing counts towards the width and shrinks with the text (Unity's best fit can't see it, so names ran off the box)
    static void FitTeamName(Text text, string name) {
        var spacing = text.GetComponent<UILetterSpacing>();
        float designSpacing = spacing != null ? spacing.Spacing : 0f;
        int designSize = text.fontSize;
        Vector2 box = text.rectTransform.rect.size;
        text.resizeTextForBestFit = false;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;

        string best = name;
        float bestScale = FitScale(text, name, designSize, designSpacing, box);
        if (bestScale < 0.75f) {
            for (int i = name.IndexOf(' '); i > 0; i = name.IndexOf(' ', i + 1)) {
                string twoLines = name.Substring(0, i) + "\n" + name.Substring(i + 1);
                // Two lines sit a little smaller than one, so they don't crowd the box
                float scale = Mathf.Min(0.8f, FitScale(text, twoLines, designSize, designSpacing, box));
                if (scale > bestScale + 0.05f) {
                    best = twoLines;
                    bestScale = scale;
                }
            }
        }

        text.text = best;
        text.fontSize = Mathf.Max(10, Mathf.FloorToInt(designSize * bestScale));
        if (spacing != null) spacing.Spacing = designSpacing * text.fontSize / designSize;
    }

    // How much text has to shrink (at most 1) for its widest line, letter spacing included, and its height to fit the box
    static float FitScale(Text text, string s, int size, float spacing, Vector2 box) {
        text.fontSize = size;
        text.text = s;
        int longest = 0;
        foreach (string line in s.Split('\n')) longest = Mathf.Max(longest, line.Length);
        float width = text.preferredWidth + spacing * Mathf.Max(0, longest - 1);
        float height = text.preferredHeight;
        float scale = 1f;
        if (width > box.x && width > 0f) scale = Mathf.Min(scale, box.x / width);
        if (height > box.y && height > 0f) scale = Mathf.Min(scale, box.y / height);
        return scale;
    }

    // A piece anywhere under parent, at any depth: null when it isn't there
    static T Deep<T>(Transform parent, string name) where T : Component {
        foreach (var t in parent.GetComponentsInChildren<Transform>(true)) {
            if (t.name == name) return t.GetComponent<T>();
        }
        return null;
    }

    void Bind(Transform root) {
        // The scorebug's numbers and names sit inside its art, so they move with the bar
        var bug = root.Find("Scoreboard Art");
        redScoreText = bug.Find("Red Score").GetComponent<Text>();
        greenScoreText = bug.Find("Green Score").GetComponent<Text>();
        quarterText = bug.Find("Quarter Label").GetComponent<Text>();
        clockText = bug.Find("Clock").GetComponent<Text>();
        redScoreColour = redScoreText.color;
        greenScoreColour = greenScoreText.color;
        clockColour = clockText.color;
        controlText = root.Find("You Control").GetComponent<Text>();
        var youBox = root.Find("You Box");
        youBoxObject = youBox != null ? youBox.gameObject : null;

        // The scorebug's team names. Teams are named by side for now; the art keeps a small kit-colour tab at each end
        FitTeamName(bug.Find("Red Name").GetComponent<Text>(), NetballMatch.TeamName(TeamSide.Red));
        FitTeamName(bug.Find("Green Name").GetComponent<Text>(), NetballMatch.TeamName(TeamSide.Green));
        redPossession = bug.Find("Red Possession").gameObject;
        greenPossession = bug.Find("Green Possession").gameObject;

        hintText = root.Find("Controls Hint").GetComponent<Text>();
        hintText.text = HintLine();
        hintText.gameObject.SetActive(false);

        // Three second meter
        holdGroup = root.Find("Three Second Meter").gameObject;
        holdText = holdGroup.transform.Find("Hold Label").GetComponent<Text>();
        holdFill = (RectTransform)holdGroup.transform.Find("Fill");
        holdFillImage = holdFill.GetComponent<Image>();
        // The fill is anchored to the meter's left edge, with the same inset on the right
        meterWidth = ((RectTransform)holdGroup.transform).rect.width - 2f * holdFill.offsetMin.x;

        bannerObject = root.Find("Restart Banner").gameObject;
        bannerText = bannerObject.transform.Find("Banner Text").GetComponent<Text>();
        bannerKicker = bannerObject.transform.Find("Banner Kicker").GetComponent<Text>();
        bannerCount = bannerObject.transform.Find("Banner Count").GetComponent<Text>();

        flashObject = root.Find("Call-out").gameObject;
        flashText = flashObject.GetComponent<Text>();

        // Action buttons (bottom right). The move stick stays bottom left.
        actionGroup = root.Find("Action Buttons").gameObject;
        passButton = ButtonAt(actionGroup.transform, "PASS Button");
        // PASS throws when it is let go
        PressAndRelease(passButton.gameObject, input.PassDown, input.PassUp);

        // The MOVE buttons belonged to tap to move, which was taken out. A scene that still has them hides them
        foreach (var old in new[] { "MOVE Left Button", "MOVE Right Button" }) {
            var move = actionGroup.transform.Find(old);
            if (move != null) move.gameObject.SetActive(false);
        }

        shootButton = ButtonAt(actionGroup.transform, "SHOOT Button");
        shootButton.onClick.AddListener(() => input.RequestShoot());
        shootLabel = shootButton.GetComponentInChildren<Text>();

        // CANCEL takes SWITCH's place while aiming a shot: it leaves the aim without shooting
        cancelButton = ButtonAt(actionGroup.transform, "CANCEL Button");
        cancelButton.onClick.AddListener(() => { if (controller != null) controller.CancelShotFocus(); });

        catchButton = ButtonAt(actionGroup.transform, "CATCH Button");
        catchButton.onClick.AddListener(() => input.RequestCatch());

        // BLOCK sits where CATCH is, and is the same press: the controller decides which it is
        var blockButton = Optional<Button>(actionGroup.transform, "BLOCK Button");
        if (blockButton != null) {
            blockButton.onClick.AddListener(() => input.RequestCatch());
            blockButtonObject = blockButton.gameObject;
            blockButtonObject.SetActive(false);
            blockGlow = GlowOf(blockButton);
        }
        catchGlow = GlowOf(catchButton);

        var switchButton = ButtonAt(actionGroup.transform, "SWITCH Button");
        switchButton.onClick.AddListener(() => input.RequestSwitch());
        switchButtonObject = switchButton.gameObject;
        switchButtonObject.SetActive(GameSession.Ensure().Settings.switchButton);

        ApplyControlsLayout();

        // Pause, top right, clear of the scoreboard
        var pause = ButtonAt(root, "PAUSE Button");
        pause.onClick.AddListener(() => session.Pause());
        pauseButtonObject = pause.gameObject;

        aimGroup = root.Find("Shot Aim").gameObject;

        // The cut-scene overlay
        var cut = root.Find("Cutscene");
        if (cut != null) {
            cutsceneGroup = cut.gameObject;
            cutsceneFade = cut.GetComponent<CanvasGroup>();
            if (cutsceneFade != null) cutsceneFade.alpha = 0f;
            // The captions sit inside the caption plate, so they are looked for anywhere under the overlay
            cutsceneKicker = Deep<Text>(cut, "Cutscene Kicker");
            cutsceneTitle = Deep<Text>(cut, "Cutscene Title");
            // A long title shrinks to fit its box instead of running off it. The scene's width fitter (UIFitTextWidth) does
            // this on one line, letter spacing included; best fit is the fallback for a layout without one
            if (cutsceneTitle != null && cutsceneTitle.GetComponent<UIFitTextWidth>() == null) {
                cutsceneTitle.horizontalOverflow = HorizontalWrapMode.Wrap;
                cutsceneTitle.resizeTextMaxSize = cutsceneTitle.fontSize;
                cutsceneTitle.resizeTextMinSize = Mathf.Max(12, cutsceneTitle.fontSize / 2);
                cutsceneTitle.resizeTextForBestFit = true;
            }
            cutsceneCaption = Deep<Text>(cut, "Cutscene Caption");
            var skip = Optional<Button>(cut, "SKIP Button");
            if (skip != null) skip.onClick.AddListener(SkipCutscene);
            cutsceneGroup.SetActive(false);
        } else {
            Debug.LogWarning("[Netball] The HUD has no Cutscene overlay. Cut-scenes play without captions; Enter skips them");
        }

        // Full time: a results card in the middle, with a rematch and a way back to the menu
        resultsCard = root.Find("Results Card").gameObject;
        resultTitle = resultsCard.transform.Find("Result").GetComponent<Text>();
        resultScore = resultsCard.transform.Find("Final Score").GetComponent<Text>();
        resultStats = resultsCard.transform.Find("Match Stats").GetComponent<Text>();
        payoutText = resultsCard.transform.Find("Coins Earned").GetComponent<Text>();
        // The player of the match, beside the results card (an older layout has none)
        award = Optional<PlayerOfTheMatch>(root, "Player Of The Match");
        payoutText.text = "";   // the design's sample. ShowPayout fills it when a person played
        var stick = root.parent.Find("Variable Joystick");
        joystickObject = stick != null ? stick.gameObject : null;
        var rematch = ButtonAt(resultsCard.transform, "REMATCH Button");
        rematch.onClick.AddListener(() => BetweenMatches("rematch", session.RestartMatch));
        var resultsMenu = ButtonAt(resultsCard.transform, "MAIN MENU Button");
        resultsMenu.onClick.AddListener(() => BetweenMatches("menu", session.ReturnToMenu));
        WatchAdButton = Optional<Button>(resultsCard.transform, "WATCH AD Button");
        if (WatchAdButton != null) WatchAdButton.gameObject.SetActive(false);
        var resultsLobby = Optional<Button>(resultsCard.transform, "LOBBY Button");
        if (resultsLobby != null) resultsLobby.onClick.AddListener(() => session.ReturnToLobby());

        // Pause menu. It takes every click while open.
        pauseMenu = root.Find("Pause Menu").gameObject;
        var resume = ButtonAt(pauseMenu.transform, "RESUME Button");
        resume.onClick.AddListener(() => session.Resume());
        var restart = ButtonAt(pauseMenu.transform, "RESTART MATCH Button");
        restart.onClick.AddListener(() => { MatchAnalytics.ExitBy = "restart"; session.RestartMatch(); });
        var pauseLobby = Optional<Button>(pauseMenu.transform, "LOBBY Button");
        if (pauseLobby != null) pauseLobby.onClick.AddListener(() => { MatchAnalytics.ExitBy = "lobby"; session.ReturnToLobby(); });
        var pauseMenuButton = ButtonAt(pauseMenu.transform, "MAIN MENU Button");
        pauseMenuButton.onClick.AddListener(() => { MatchAnalytics.ExitBy = "pause_menu"; session.ReturnToMenu(); });

        // CAMERA ZOOM, the same setting as in Settings: each press brings the top view closer, then back to normal
        var zoom = Optional<Button>(pauseMenu.transform, "Camera Zoom Button");
        if (zoom != null) {
            var zoomLabel = Optional<Text>(zoom.transform, "Label");
            System.Action showZoom = () => {
                if (zoomLabel != null) zoomLabel.text = "ZOOM: " + NetballCamera.ZoomNames[Mathf.Clamp(session.Settings.cameraZoomIndex, 0, NetballCamera.ZoomNames.Length - 1)];
            };
            showZoom();
            zoom.onClick.AddListener(() => {
                session.SetCameraZoom((session.Settings.cameraZoomIndex + 1) % NetballCamera.ZoomScales.Length);
                showZoom();
            });
        }

        // Online, only the host restarts the match (for both players) and takes both back to the lobby. The guest keeps
        // RESUME and MAIN MENU, and offline there is no lobby. The buttons left close up, in the design's order
        bool host = session.Role == NetRole.Host, guest = session.Role == NetRole.Client;
        CloseUp(new[] { resume, restart, pauseLobby, pauseMenuButton }, new[] { true, !guest, host, true });
        CloseUp(new[] { rematch, resultsLobby, resultsMenu }, new[] { !guest, host, true });
        // No QUIT: the game is left from the main menu or the phone, never from a button
        var quit = pauseMenu.transform.Find("QUIT Button");
        if (quit != null) quit.gameObject.SetActive(false);
        // The controls guide shows here, on the pause screen, and nowhere during play
        var guide = Optional<Text>(pauseMenu.transform, "Controls Guide");
        if (guide != null) guide.text = hasHuman ? GuideLines() : "WATCHING THE AI";
    }

    // Shows the buttons that are wanted and moves them into the first places, top down, so no gap is left where one is
    // hidden. A button the scene doesn't have (null) leaves its place empty
    static void CloseUp(Button[] buttons, bool[] shown) {
        var places = new System.Collections.Generic.List<Vector2>();
        foreach (var b in buttons) {
            if (b != null) places.Add(((RectTransform)b.transform).anchoredPosition);
        }
        places.Sort((a, b) => b.y.CompareTo(a.y));
        int next = 0;
        for (int i = 0; i < buttons.Length; i++) {
            if (buttons[i] == null) continue;
            buttons[i].gameObject.SetActive(shown[i]);
            if (shown[i]) ((RectTransform)buttons[i].transform).anchoredPosition = places[next++];
        }
    }

    // Moves the controls to where the player put them in the controls editor, or mirrors them for the left hand
    void ApplyControlsLayout() {
        if (input.moveJoystick != null) ControlsLayout.Apply((RectTransform)input.moveJoystick.transform, ControlsLayout.Stick);
        ControlsLayout.Apply((RectTransform)switchButtonObject.transform, ControlsLayout.Switch);
        ControlsLayout.Apply((RectTransform)cancelButton.transform, ControlsLayout.Switch);
        ControlsLayout.Apply((RectTransform)catchButton.transform, ControlsLayout.Catch);
        if (blockButtonObject != null) ControlsLayout.Apply((RectTransform)blockButtonObject.transform, ControlsLayout.Catch);
        ControlsLayout.Apply((RectTransform)passButton.transform, ControlsLayout.Pass);
        ControlsLayout.Apply((RectTransform)shootButton.transform, ControlsLayout.Shoot);
    }

    // The controls hint along the bottom, for the controls the settings have chosen
    string HintLine() {
        var settings = GameSession.Ensure().Settings;
        return "Move: WASD / arrows / stick  ·  Pass: Space  ·  Pick: click a teammate or Q / E  ·  Spot: click open court  ·  Shoot: U  ·  Catch / block: C"
            + (settings.switchButton ? "  ·  Switch: Tab" : "");
    }

    // A phone or tablet with no keyboard: the guide names the on-screen controls, not keys
    static bool TouchOnly {
        get {
            return Application.isMobilePlatform
                || (UnityEngine.InputSystem.Touchscreen.current != null && UnityEngine.InputSystem.Keyboard.current == null);
        }
    }

    // The same guide in two lines, for the pause screen
    string GuideLines() {
        var settings = GameSession.Ensure().Settings;
        if (TouchOnly) {
            return "TAP A TEAMMATE: PICK  ·  STICK: MOVE THEM"
                + "\nTAP OPEN COURT: PICK A SPOT  ·  PASS: THROW"
                + "\nSHOOT IN THE CIRCLE  ·  CATCH: WIN IT BACK";
        }
        return "MOVE: WASD / STICK  ·  PASS: SPACE  ·  PICK: TAP TEAMMATE OR Q / E  ·  SPOT: TAP OPEN COURT"
            + "\nSHOOT: U  ·  CATCH / BLOCK: C" + (settings.switchButton ? "  ·  SWITCH: TAB" : "");
    }
}
