using UnityEngine;
using UnityEngine.UI;

// The tutorial: a short first go at the game, shown one thing at a time. A welcome card goes straight into a match against
// easy bots. In the match it teaches the rules (no running with the ball, positions, passing, shooting) along with
// picking, moving, passing, shooting and intercepting, then lets the match play out to full time. Back in the menu it
// shows the team, making an athlete and training.
//
// The match's skill steps are practice, not tasks to tick off: each is done a few times (the count is on the hint bar),
// only a success counts, and after the first pass the defenders mark (see PassReps and the like).
//
// The match's lessons can't be skipped by a new player (Dec 2026: reviews said the game was hard to learn). They count as
// done once they are over (PlayOn), so nobody has to play the rest of that match again; the menu steps after it can be
// skipped. A replay from HOW TO PLAY can be skipped anywhere.
//
// The same component shows the rule cards in a person's other offline matches (SetupTips): the first time a rule is
// called, a card explains it, once per device.
//
// Its overlay is laid out in both scenes under a "Tutorial" object (from Design/UI/Tutorial.html): a card over a dimmed
// screen for a short explanation (the match stands still behind it), a hint bar while the player does what it asks, and
// an arrow at the button the step is about. SKIP asks first. GameSession keeps the step it is on.
public class NetballTutorial : MonoBehaviour {
    // The menu steps are saved by number (nb_tutorial_step), so the values stay as they are: the order they are played in
    // is Order's. The rules are taught where they matter: Positions before the first pick, PassRules after the first pass,
    // ShootRules before the shot. Steps after Play aren't saved (the match starts over from Play), so new ones can go
    // anywhere there
    public enum Step {
        None, Welcome, Team, Lineup, NewAthlete, Create, Train, Play,
        Match, Positions, Pick, Move, Pass, PassRules, PassPractice, Space, ShootRules, Shoot, Defend, Intercept, PlayOn, FullTime
    }
    // The order they are played in (and numbered by). Play isn't in it: that card only offers the match again to a player
    // who left it, and shows Welcome's number. NEXT goes to the next value in the enum, so the match's steps keep the same
    // order there
    static readonly Step[] Order = {
        Step.Welcome, Step.Match, Step.Positions, Step.Pick, Step.Move, Step.Pass, Step.PassRules, Step.PassPractice, Step.Space,
        Step.ShootRules, Step.Shoot, Step.Defend, Step.Intercept, Step.PlayOn, Step.FullTime, Step.Team, Step.Lineup,
        Step.NewAthlete, Step.Create, Step.Train
    };
    // The match's steps are practice, not one-off tasks (Josh, Dec 2026: the point is for players to get practice). Each skill
    // is done a few times, with the count on the hint bar, and only a success counts: a pass a teammate catches, a goal, a
    // pass won with CATCH
    const int PassReps = 3;             // the guided pass, then two more with the defenders marking (PassPractice)
    const int SpaceReps = 2;            // spot passes a teammate runs onto
    const int InterceptReps = 2;        // their passes won with CATCH
    const float NextFallback = 20f;     // a step with no success for this long (say, the bots keep the ball) offers NEXT
    const float MoveDistance = 2f;      // metres walked to finish the Move step
    const float PlayOnSeconds = 6f;     // the last hint goes by itself

    GameSession session;
    Step step;
    float stepStarted;
    bool inMatch;

    // The overlay
    RectTransform root, hint, arrow, target;
    GameObject dim, skipConfirm, hintNext, cardSkip, hintSkip;
    GameObject[] cardParts;
    Text cardStep, cardTitle, cardBody, cardNextLabel, hintStep, hintText;
    Vector2 hintHome;    // the design's place for the hint bar: top right of centre, clear of the match HUD
    bool cardShown;
    RectTransform[] shades;   // the spotlight: dark strips above, below, left and right of the target, which take every other tap
    bool spotlight;           // this step darkens everything but its target
    Button tapTarget;         // tapping it finishes the step
    const float SpotlightPad = 10f;

    // The menu
    Transform menu;
    int athletesAtStart;

    // The match
    NetballMatch match;
    NetballController controller;
    NetballTeamBrain bots;
    NetballTeamBrain ours;       // the player's own side: its AI teammates leave passes to the player in the Intercept step
    Vector3 moveFrom;
    NetballPlayer moveWho;
    NetballPlayer pointPlayer;   // the Pick step's arrow bobs over this teammate on the court
    int shotsAtStart, goalsAtStart, spotPassesAtStart, interceptsAtStart;
    int reps;                    // successes so far in this step
    float progressAt;            // when this step started or last had a success: NextFallback counts from here
    NetballPlayer seenHolder;    // the ball holder last frame, to spot a pass of ours being caught
    float fullTimeAt = -1f;

    // Rule cards: the first time a rule is called in a person's offline match (the tutorial's included), a card says what
    // it means. Each shows once on this device. tipsOnly: a normal match, with no tutorial steps
    const string TipSeenKey = "nb_rule_tip_";
    const float TipDelay = 1.2f;       // the call-out shows first, then the card
    bool tipsOnly, tipShown;
    string tipKey, tipTitle, tipBody;  // a card waiting to be shown (tipKey null: none)
    float tipAt;

    // A new player's first go can't be skipped: SKIP is only offered once the tutorial has been finished (a replay)
    bool Required { get { return !session.TutorialSeen; } }

    // =========================================================
    //  SET UP
    // =========================================================

    // The menu's part. It starts by itself the first time the game is opened, and after the tutorial's match it goes on
    // with the team, athlete and training steps
    public void SetupMenu(Transform menuCanvas) {
        session = GameSession.Ensure();
        menu = menuCanvas.Find("Menu");
        if (!Bind(menuCanvas)) return;

        var saved = (Step)session.TutorialStep;
        if (saved == Step.None && !session.TutorialSeen) saved = Step.Welcome;
        // The app closed during the tutorial's match: offer the match again
        if (saved >= Step.Match) saved = Step.Play;
        // The team steps come after the match. A new player who hasn't had its lessons (a save from before they moved
        // there, say) starts with the match
        if (!session.TutorialSeen && saved >= Step.Team && saved <= Step.Train) saved = Step.Play;
        Go(saved);
    }

    // HOW TO PLAY > TUTORIAL: from the start
    public void Replay() {
        Go(Step.Welcome);
    }

    // A training game is about to open the Training scene. Training is the tutorial's last step
    public void TrainingStarted() {
        if (step == Step.Train) Finish();
    }

    // The match's part. bots is the team the player plays against
    public void SetupMatch(NetballMatch match, NetballController controller, NetballTeamBrain bots, Transform gameCanvas) {
        session = GameSession.Ensure();
        this.match = match;
        this.controller = controller;
        this.bots = bots;
        ours = match.BrainOf(controller.humanSide);
        inMatch = true;
        if (!Bind(gameCanvas)) return;
        match.Flash += OnFlash;
        Go(Step.Match);
    }

    // A person's normal offline match: no steps, only the rule cards
    public void SetupTips(NetballMatch match, NetballController controller, Transform gameCanvas) {
        session = GameSession.Ensure();
        this.match = match;
        this.controller = controller;
        inMatch = true;
        tipsOnly = true;
        step = Step.None;
        if (!Bind(gameCanvas)) return;
        match.Flash += OnFlash;
    }

    bool Bind(Transform canvas) {
        root = canvas.Find("Tutorial") as RectTransform;
        if (root == null) {
            Debug.LogWarning("[Netball] No Tutorial overlay under " + canvas.name + ". Build it from Design/UI/Tutorial.html.");
            enabled = false;
            return false;
        }
        dim = root.Find("Tutorial Dim").gameObject;
        cardParts = new[] {
            root.Find("Tutorial Card").gameObject, root.Find("Card Step").gameObject, root.Find("Card Title").gameObject,
            root.Find("Card Body").gameObject, root.Find("Card Skip Button").gameObject, root.Find("Card Next Button").gameObject
        };
        cardStep = root.Find("Card Step").GetComponent<Text>();
        cardTitle = root.Find("Card Title").GetComponent<Text>();
        cardBody = root.Find("Card Body").GetComponent<Text>();
        cardNextLabel = Wire(root, "Card Next Button", Next).GetComponentInChildren<Text>();
        cardSkip = Wire(root, "Card Skip Button", AskSkip).gameObject;

        hint = (RectTransform)root.Find("Tutorial Hint");
        hintHome = hint.anchoredPosition;
        hintStep = hint.Find("Hint Step").GetComponent<Text>();
        hintText = hint.Find("Hint Text").GetComponent<Text>();
        hintSkip = Wire(hint, "Hint Skip Button", AskSkip).gameObject;
        hintNext = Wire(hint, "Hint Next Button", Next).gameObject;

        arrow = (RectTransform)root.Find("Tutorial Arrow");
        shades = new[] {
            (RectTransform)root.Find("Shade Top"), (RectTransform)root.Find("Shade Bottom"),
            (RectTransform)root.Find("Shade Left"), (RectTransform)root.Find("Shade Right")
        };
        skipConfirm = root.Find("Skip Confirm").gameObject;
        Wire(skipConfirm.transform, "Skip Yes Button", Skip);
        Wire(skipConfirm.transform, "Skip No Button", () => skipConfirm.SetActive(false));

        // The overlay is saved switched off in the scenes, so it doesn't cover them in the editor
        root.SetAsLastSibling();
        root.gameObject.SetActive(true);
        HideAll();
        return true;
    }

    static Button Wire(Transform parent, string name, UnityEngine.Events.UnityAction action) {
        var button = parent.Find(name).GetComponent<Button>();
        button.onClick.AddListener(action);
        return button;
    }

    // =========================================================
    //  STEPS
    // =========================================================

    void Go(Step next) {
        step = next;
        stepStarted = Time.unscaledTime;
        progressAt = stepStarted;
        reps = 0;
        if (!inMatch || step == Step.None) session.TutorialStep = (int)step;
        HideAll();
        if (match != null) {
            // The bots stand still and the clock waits while the basics are learned. In the interception practice they still
            // pass the ball around, so the player has passes to step into. Once the first pass is learned, the passing
            // practice has them mark, as in a match, so the player has to find space; they leave passes that don't come
            // right to them
            bool learning = step >= Step.Match && step <= Step.Intercept;
            bool marking = step == Step.PassPractice || step == Step.Space;
            bots.Passive = learning && !marking;
            bots.LeavePasses = marking;
            match.ClockHeld = learning;
            if (ours != null) ours.LeavePasses = step == Step.Intercept;
            seenHolder = match.Ball.Holder;
        }

        switch (step) {
            case Step.Welcome:
                ShowCard("WELCOME", "Netball is passing and shooting. Your first match is against easy bots, and shows you how as you go.", "PLAY");
                break;
            // Steps that ask for a tap darken the rest of the screen, and the tap itself moves the tutorial on
            case Step.Team:
                TapHint("Tap TEAM to see your athletes", Find(menu, "Main/ROSTER Button"));
                break;
            case Step.Lineup:
                TapHint("Your lineup: one athlete per position", Find(menu, "Roster/Lineup Chip 3 Button"), true);
                break;
            case Step.NewAthlete:
                TapHint("Tap NEW PLAYER to make an athlete", Find(menu, "Roster/New Athlete Button"));
                break;
            case Step.Create:
                athletesAtStart = session.Economy.State.athletes.Count;
                TapHint("Pick a look, then tap CREATE", Find(menu, "Create/Create Athlete Button"), true);
                break;
            case Step.Train:
                TapHint("Train a stat: each session is a quick game", Find(menu, "Roster/Training Row 0 Button"), true);
                break;
            case Step.Play:
                ShowCard("TIME TO PLAY", "Your first match is against easy bots.\nWe'll show you the controls as you go.", "PLAY");
                break;

            case Step.Match:
                // Shown once the line-up is over
                break;
            case Step.Positions:
                ShowCard("POSITIONS", "The letters on each shirt are positions, like GS or C.\n"
                    + "Each position has its own areas of the court, and stops at their edge.", "NEXT");
                break;
            case Step.Pick:
                // The heart of the game: the carrier stands still, so the player picks who gets the ball next
                ShowHint("Tap a teammate to pick your receiver", null);
                pointPlayer = OpenTeammate();
                break;
            case Step.Move:
                moveWho = null;
                ShowHint("Move them into space, away from defenders", Find(root.parent, "Variable Joystick"));
                break;
            case Step.Pass:
                // Darkened around PASS, but the step ends when a pass is caught, not on the tap
                ShowHint("Tap PASS to throw to your receiver", Find(root.parent, "Netball HUD/Action Buttons/PASS Button"));
                spotlight = true;
                break;
            case Step.PassRules:
                ShowCard("PASSING RULES", "Pass or shoot within 3 seconds, or the other team gets a free pass. "
                    + "A pass can't skip the centre third: someone must catch it there.", "NEXT");
                break;
            case Step.PassPractice:
                // The guided pass was the first. Now the defenders mark: the same pick, move and pass, twice more
                reps = 1;
                ShowHint(PassPracticeHint(), null);
                break;
            case Step.Space:
                // Passing into space: pick a spot on open court, and a teammate runs onto the ball
                controller.tutorialSpotPasses = true;
                spotPassesAtStart = controller.SpotPassesCaught;
                ShowHint(SpaceHint(), Find(root.parent, "Netball HUD/Action Buttons/PASS Button"));
                break;
            case Step.ShootRules:
                ShowCard("SHOOTING", "Only GS and GA can shoot,\nand only from inside the goal circle by the post.", "NEXT");
                break;
            case Step.Shoot:
                // Until it goes in: a miss is another go, not the end of the step
                shotsAtStart = match.Ball.shots;
                goalsAtStart = OurGoals();
                ShowHint(ShootHint(), Find(root.parent, "Netball HUD/Action Buttons/SHOOT Button"));
                break;
            case Step.Defend:
                ShowCard("DEFENDING", "When they pass, step into its path and press CATCH as the ball reaches you.\n"
                    + "By their goal, CATCH is BLOCK: jump as they shoot.", "TRY IT");
                PointAt(Find(root.parent, "Netball HUD/Action Buttons/CATCH Button"));
                break;
            case Step.Intercept:
                // Practice: the bots stand still and pass the ball around until the player has won it with CATCH twice
                interceptsAtStart = controller.InterceptsWon;
                ShowHint(InterceptHint(), Find(root.parent, "Netball HUD/Action Buttons/CATCH Button"));
                break;
            case Step.PlayOn:
                // The lessons are over: the tutorial won't ask for this match again, and the menu goes on to the team
                session.FinishTutorialLessons((int)Step.Team);
                ShowHint("Now play it out. Most goals wins!", null);
                break;
            case Step.FullTime:
                fullTimeAt = -1f;
                // Reached without PlayOn only when the match ended first
                session.FinishTutorialLessons((int)Step.Team);
                break;
        }
    }

    // NEXT on the card or the hint bar
    void Next() {
        if (tipShown) {
            // A rule card closes, and the step it came in on carries on (or, with no steps, the match)
            tipShown = false;
            HideAll();
            if (step != Step.None) Go(step);
            else if (!session.IsPaused) Time.timeScale = 1f;
            return;
        }
        switch (step) {
            case Step.Welcome:
            case Step.Play:
                session.TutorialStep = (int)Step.Match;
                session.StartTutorialMatch();
                return;
            case Step.FullTime:
                // The menu goes on to the team steps (saved at PlayOn)
                session.ReturnToMenu();
                return;
            case Step.Train:
                Finish();
                return;
            case Step.Match: Go(Step.Positions); return;
        }
        Go(step + 1);
    }

    // The last step is done
    void Finish() {
        session.EndTutorial();
        HideAll();
        step = Step.None;
    }

    void Update() {
        if (root == null) return;
        UpdateTip();
        // A rule card holds the step where it is: the step's own checks wait until it is closed
        if (step != Step.None && !tipShown) {
            float onFor = Time.unscaledTime - stepStarted;
            if (inMatch) UpdateMatch(onFor);
            else UpdateMenu();
            // A step the player is stuck on can be passed by: after a while with no success, not a while into the step
            if (step != Step.None && hint.gameObject.activeSelf && !hintNext.activeSelf && step != Step.PlayOn
                && Time.unscaledTime - progressAt > NextFallback) hintNext.SetActive(true);
        }
        // Nothing of ours on screen: the match's time is left alone
        if (step == Step.None && !tipShown) return;

        // The overlay steps aside for the pause menu, and a card holds the match still
        bool paused = session.IsPaused;
        if (root.gameObject.activeSelf == paused) root.gameObject.SetActive(!paused);
        if (inMatch && !paused) Time.timeScale = cardShown || skipConfirm.activeSelf ? 0f : 1f;

        PlaceArrow();
    }

    void UpdateMenu() {
        switch (step) {
            case Step.Team:
                if (Shown("Roster")) Go(Step.Lineup);
                break;
            case Step.NewAthlete:
                if (Shown("Create")) Go(Step.Create);
                break;
            case Step.Create:
                // Made one, or went back without: either way, on to training
                if (session.Economy.State.athletes.Count > athletesAtStart || Shown("Roster")) Go(Step.Train);
                break;
        }
    }

    void UpdateMatch(float onFor) {
        switch (step) {
            case Step.Match:
                // After the line-up, at the first centre pass
                if (match.CurrentCutscene == NetballMatch.Cutscene.None && match.CurrentPhase != NetballMatch.Phase.FullTime && !cardShown) {
                    // The rule new players miss most, so it comes first: with no pick, the stick moves the ball holder, who
                    // only gets one step (NetballPlayer.StepLimit)
                    ShowCard("NO RUNNING", "With the ball you get one step, then you can only turn.\n"
                        + "So pick a teammate, move them into space, then pass.", "NEXT");
                }
                break;
            case Step.Pick:
                var picked = controller.TargetAthlete;
                if (picked != null && picked != match.Ball.Holder) {
                    Go(Step.Move);
                    break;
                }
                // Keep pointing at someone worth passing to
                if (pointPlayer == null || pointPlayer == match.Ball.Holder) pointPlayer = OpenTeammate();
                break;
            case Step.Move:
                var who = controller.Current;
                if (who == null) break;
                if (who != moveWho) {
                    moveWho = who;
                    moveFrom = who.Position;
                }
                // Moved and the pass is on. A long walk counts too, so a crowded court can't hold the step up
                float walked = who != match.Ball.Holder ? NetballRules.Flat(who.Position, moveFrom) : 0f;
                bool open = controller.PassLaneState == NetballController.PassLane.Open;
                if ((walked > MoveDistance && open) || walked > MoveDistance * 3f) Go(Step.Pass);
                break;
            case Step.Pass:
                if (OurPassCaught()) Go(Step.PassRules);
                break;
            case Step.PassPractice:
                if (OurPassCaught()) {
                    Progress(reps + 1);
                    if (reps >= PassReps) {
                        Go(Step.Space);
                        break;
                    }
                }
                SetHint(PassPracticeHint());
                break;
            case Step.Space:
                int spot = controller.SpotPassesCaught - spotPassesAtStart;
                if (spot > reps) {
                    Progress(spot);
                    if (reps >= SpaceReps) {
                        Go(Step.ShootRules);
                        break;
                    }
                }
                SetHint(SpaceHint());
                break;
            case Step.Shoot:
                if (OurGoals() > goalsAtStart && !match.Ball.ShotInFlight) {
                    Go(Step.Defend);
                    break;
                }
                SetHint(ShootHint());
                break;
            case Step.Intercept:
                int won = controller.InterceptsWon - interceptsAtStart;
                if (won > reps) {
                    Progress(won);
                    if (reps >= InterceptReps) {
                        Go(Step.PlayOn);
                        break;
                    }
                }
                SetHint(InterceptHint());
                break;
            case Step.PlayOn:
                if (onFor > PlayOnSeconds) {
                    HideAll();
                    step = Step.FullTime;
                }
                break;
            case Step.FullTime:
                // A moment on the full-time shot, then the last card
                if (match.CurrentPhase != NetballMatch.Phase.FullTime || cardShown) break;
                if (fullTimeAt < 0f) fullTimeAt = Time.unscaledTime;
                if (Time.unscaledTime - fullTimeAt > 2.5f) {
                    ShowCard("FULL TIME", "That's the basics. Matches earn coins for athletes, training and kit.\nNext, meet your team.", "NEXT");
                }
                break;
        }
        // The match ended before the steps did: straight to the last card
        if (step < Step.FullTime && step > Step.Match && match.CurrentPhase == NetballMatch.Phase.FullTime) Go(Step.FullTime);
    }

    // The interception practice needs the bots to have the ball: with ours, the player scores first (the bots don't defend
    // in the practice), and the bots take the centre pass
    string InterceptHint() {
        return Count(OursHasBall() ? "Score, then win their pass back" : "Step into their pass, press CATCH", reps, InterceptReps);
    }

    // The passing practice. The bots may win a pass thrown to them: then the hint says to get it back first
    string PassPracticeHint() {
        return OursHasBall() ? Count("Pick, move into space, PASS", reps, PassReps) : "Win the ball back: CATCH their pass";
    }

    string SpaceHint() {
        return OursHasBall() ? Count("Tap a spot on open court, PASS", reps, SpaceReps) : "Win the ball back: CATCH their pass";
    }

    // SHOOT opens the aim: the hint says what FIRE does while it is open. A miss says to go again. A shot starts aimed just
    // outside the ring (NetballController.DefaultAimSide), so a miss is most often an aim that wasn't moved
    string ShootHint() {
        if (controller.ShotFocus) return "Aim at the ring, then press FIRE";
        if (!OursHasBall()) return "Win the ball back, then shoot again";
        return match.Ball.shots > shotsAtStart ? "Missed - aim at the ring, try again" : "Get GS or GA in the circle, then SHOOT";
    }

    // A hint with the step's count: "Pick, move into space, PASS  1/3"
    static string Count(string text, int done, int need) {
        return text + "   " + done + "/" + need;
    }

    // A success in a practice step: the count goes up, and the NEXT fallback starts again
    void Progress(int done) {
        reps = done;
        progressAt = Time.unscaledTime;
        hintNext.SetActive(false);
    }

    bool OursHasBall() {
        // After a goal the ball is the side taking the centre pass, not the side that scored
        if (match.CurrentPhase == NetballMatch.Phase.Restart && match.CurrentRestartKind == NetballMatch.RestartKind.CentrePass)
            return match.CentrePassSide == controller.humanSide;
        var holder = match.Ball.Holder;
        return holder != null ? holder.side == controller.humanSide : match.Ball.LastTouchSide == controller.humanSide;
    }

    int OurGoals() {
        return controller.humanSide == TeamSide.Red ? match.RedScore : match.GreenScore;
    }

    // True once when a pass of ours has just been caught by a teammate. Winning the bots' pass back doesn't count
    bool OurPassCaught() {
        var holder = match.Ball.Holder;
        if (holder == seenHolder) return false;
        seenHolder = holder;
        var thrower = match.Ball.LastThrower;
        return holder != null && thrower != null && holder != thrower
            && holder.side == controller.humanSide && thrower.side == controller.humanSide;
    }

    // Changes the hint bar's text only when it is different, so the canvas isn't rebuilt every frame
    void SetHint(string text) {
        if (hint.gameObject.activeSelf && hintText.text != text) hintText.text = text;
    }

    bool Shown(string panel) {
        var t = menu.Find(panel);
        return t != null && t.gameObject.activeInHierarchy;
    }

    // =========================================================
    //  SKIP
    // =========================================================

    void AskSkip() {
        skipConfirm.SetActive(true);
        skipConfirm.transform.SetAsLastSibling();
    }

    // The tutorial ends here. In the match, the match carries on as a normal one
    void Skip() {
        session.EndTutorial();
        HideAll();
        step = Step.None;
        if (match != null) {
            bots.Passive = false;
            bots.LeavePasses = false;
            if (ours != null) ours.LeavePasses = false;
            match.ClockHeld = false;
            if (!session.IsPaused) Time.timeScale = 1f;
        }
    }

    void OnDestroy() {
        if (match != null) match.Flash -= OnFlash;
        // Leaving the scene mid-card mustn't leave the next scene frozen
        if (inMatch && cardShown && session != null && !session.IsPaused) Time.timeScale = 1f;
    }

    // =========================================================
    //  RULE CARDS
    // =========================================================

    // Every call-out comes through here. One that is a rule the player hasn't had explained yet gets its card, a moment later
    void OnFlash(string message, Color colour) {
        if (tipKey != null || tipShown || string.IsNullOrEmpty(message)) return;
        if (!RuleCard(message, out string key, out string title, out string body)) return;
        if (PlayerPrefs.GetInt(TipSeenKey + key, 0) == 1) return;
        tipKey = key;
        tipTitle = title;
        tipBody = body;
        tipAt = Time.unscaledTime + TipDelay;
    }

    void UpdateTip() {
        if (tipKey == null || cardShown || session.IsPaused || Time.unscaledTime < tipAt) return;
        if (match == null || match.CurrentPhase == NetballMatch.Phase.FullTime) {
            tipKey = null;
            return;
        }
        PlayerPrefs.SetInt(TipSeenKey + tipKey, 1);
        PlayerPrefs.Save();
        HideAll();
        ShowCard(tipTitle, tipBody, "GOT IT");
        cardStep.text = "NETBALL RULE";
        cardSkip.SetActive(false);
        tipShown = true;
        tipKey = null;
    }

    // The rule behind a call-out, in plain words. The messages are NetballMatch's (IsLegalPass, WhyNoShot, FreePass and
    // the like); a new rule call-out needs its card added here. A card body holds 3 lines of about 55 characters (a "\n"
    // starts a new one) before it crowds the button
    static bool RuleCard(string message, out string key, out string title, out string body) {
        key = title = body = null;
        if (message.StartsWith("HELD OVER 3 SECONDS")) {
            key = "3s"; title = "3 SECONDS";
            body = "Pass or shoot within 3 seconds of catching the ball.\nHold it longer and the other team gets a free pass.";
        }
        else if (message.StartsWith("STEPPED WITH THE BALL") || message == NetballController.StepNotice) {
            key = "footwork"; title = "NO RUNNING";
            body = "With the ball you get one step, then you can only turn.\nTap a teammate first: the stick then moves them instead.";
        }
        else if (message.StartsWith("A PASS CAN'T CROSS BOTH TRANSVERSE LINES")) {
            key = "third"; title = "OVER A THIRD";
            body = "The court has three thirds. A pass can't skip over the centre third: someone has to catch it there on the way.";
        }
        else if (message.StartsWith("CENTRE PASS:")) {
            key = "centre"; title = "CENTRE PASS";
            body = "Each quarter, and play after each goal, starts with a centre pass.\nThat pass has to be caught in the centre third.";
        }
        else if (message.StartsWith("THROW-IN FROM THE GOAL LINE")) {
            key = "goalline"; title = "THROW-IN";
            body = "When the ball goes out over the goal line, the throw-in has to be caught in that same third.";
        }
        else if (message == "ONLY GS AND GA CAN SHOOT" || message == "GET INTO THE GOAL CIRCLE TO SHOOT") {
            key = "shoot"; title = "SHOOTING";
            body = "Only GS and GA can shoot,\nand only from inside the goal circle by the post.";
        }
        else if (message.StartsWith("NO SHOT FROM A FREE PASS")) {
            key = "freepass"; title = "FREE PASS";
            body = "The player taking a free pass can't shoot with it.\nPass it to a teammate first.";
        }
        else if (message.StartsWith("TOUCHED THE SHOT COMING DOWN")) {
            key = "falling"; title = "FALLING SHOT";
            body = "Nobody may touch a shot once it's falling to the ring.\nThe other team gets a penalty pass.";
        }
        else if (message.StartsWith("OUT OF COURT")) {
            key = "out"; title = "OUT OF COURT";
            body = "When the ball goes off the court, the other team throws it back in from where it went out.";
        }
        return key != null;
    }

    // =========================================================
    //  OVERLAY
    // =========================================================

    void HideAll() {
        if (root == null) return;
        dim.SetActive(false);
        foreach (var part in cardParts) part.SetActive(false);
        hint.gameObject.SetActive(false);
        arrow.gameObject.SetActive(false);
        skipConfirm.SetActive(false);
        foreach (var shade in shades) shade.gameObject.SetActive(false);
        if (tapTarget != null) tapTarget.onClick.RemoveListener(OnTargetTapped);
        tapTarget = null;
        spotlight = false;
        cardShown = false;
        target = null;
        pointPlayer = null;
    }

    // The nearest of ours to the ball carrier who can legally be passed to: the one the Pick step points at
    NetballPlayer OpenTeammate() {
        var holder = match.Ball.Holder;
        Vector3 from = holder != null ? holder.Position : match.Ball.Position;
        NetballPlayer best = null;
        float bestDist = float.MaxValue;
        foreach (var p in match.BrainOf(controller.humanSide).players) {
            if (p == holder) continue;
            if (holder != null && !match.IsLegalPass(holder.Position, p.Position)) continue;
            float d = NetballRules.Flat(p.Position, from);
            if (d < bestDist) {
                bestDist = d;
                best = p;
            }
        }
        return best;
    }

    // The arrow over a teammate on the court, pointing down at their head, and bobbing
    void PlaceArrowOverPlayer(NetballPlayer p) {
        foreach (var shade in shades) {
            if (shade.gameObject.activeSelf) shade.gameObject.SetActive(false);
        }
        var cam = Camera.main;
        bool show = cam != null && !cardShown && !skipConfirm.activeSelf;
        Vector2 head = Vector2.zero, feet = Vector2.zero;
        if (show) {
            var canvas = root.GetComponentInParent<Canvas>().rootCanvas;
            var uiCam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector3 headScreen = cam.WorldToScreenPoint(p.Position + Vector3.up * (p.Height + 0.3f));
            Vector3 feetScreen = cam.WorldToScreenPoint(p.Position);
            show = headScreen.z > 0f && feetScreen.z > 0f
                && RectTransformUtility.ScreenPointToLocalPointInRectangle(root, headScreen, uiCam, out head)
                && RectTransformUtility.ScreenPointToLocalPointInRectangle(root, feetScreen, uiCam, out feet);
        }
        if (arrow.gameObject.activeSelf != show) arrow.gameObject.SetActive(show);
        if (!show) return;
        float half = arrow.rect.height * 0.5f;
        float bob = Mathf.Abs(Mathf.Sin(Time.unscaledTime * 5f)) * 14f;
        // Over the head, pointing down. If that would cover the hint bar, under the feet, pointing up
        bool underFeet = false;
        if (hint.gameObject.activeSelf) {
            var corners = new Vector3[4];
            hint.GetWorldCorners(corners);
            Vector2 hMin = root.InverseTransformPoint(corners[0]);
            Vector2 hMax = root.InverseTransformPoint(corners[2]);
            float w = arrow.rect.width * 0.5f;
            underFeet = head.y + half * 2f + 14f > hMin.y && head.x + w > hMin.x && head.x - w < hMax.x;
        }
        arrow.localPosition = underFeet
            ? new Vector3(feet.x, feet.y - half - 8f - bob, 0f)
            : new Vector3(head.x, head.y + half + bob, 0f);
        arrow.localRotation = Quaternion.Euler(0f, 0f, underFeet ? 180f : 0f);
    }

    // A hint that asks for one tap: the rest of the screen is darkened and takes no taps, and tapping the button (which
    // still does its own job) moves the tutorial on
    void TapHint(string text, RectTransform button, bool nextNow = false) {
        ShowHint(text, button, nextNow);
        if (button == null) return;
        spotlight = true;
        tapTarget = button.GetComponent<Button>();
        if (tapTarget != null) tapTarget.onClick.AddListener(OnTargetTapped);
    }

    void OnTargetTapped() {
        // The step may already have moved on from the button's own action (a panel opened)
        if (tapTarget == null) return;
        Next();
    }

    string StepLine() {
        int number = System.Array.IndexOf(Order, step == Step.Play ? Step.Welcome : step) + 1;
        return "TUTORIAL  ·  " + number + " / " + Order.Length;
    }

    void ShowCard(string title, string body, string nextLabel) {
        dim.SetActive(true);
        foreach (var part in cardParts) part.SetActive(true);
        cardStep.text = StepLine();
        cardTitle.text = title;
        cardBody.text = body;
        cardNextLabel.text = nextLabel;
        cardSkip.SetActive(!Required && !tipsOnly);
        cardShown = true;
    }

    // The hint bar sits away from the button it points at: at the top for a button low on the screen, at the bottom for
    // one high up. In the match it keeps the design's place, clear of the scoreboard
    void ShowHint(string text, RectTransform pointAt, bool nextNow = false) {
        hint.gameObject.SetActive(true);
        hintStep.text = StepLine();
        hintText.text = text;
        hintNext.SetActive(nextNow);
        // Nothing to skip while the match plays out after the lessons
        hintSkip.SetActive(!Required && step != Step.PlayOn);
        PointAt(pointAt);
        if (inMatch) {
            hint.anchoredPosition = hintHome;
            return;
        }
        bool low = pointAt == null || Centre(pointAt).y < 0f;
        hint.anchoredPosition = new Vector2(0f, low ? hintHome.y : -hintHome.y);
    }

    void PointAt(RectTransform t) {
        target = t;
    }

    // The arrow points at the target from above, or from below for one near the top, and bobs. The match's action buttons
    // are clustered at the bottom right, so those are pointed at from the upper left, over the court
    void PlaceArrow() {
        if (pointPlayer != null) {
            PlaceArrowOverPlayer(pointPlayer);
            return;
        }
        bool show = target != null && target.gameObject.activeInHierarchy && !skipConfirm.activeSelf;
        if (arrow.gameObject.activeSelf != show) arrow.gameObject.SetActive(show);
        // The spotlight only while its button is on screen: a dialog in between (say, the cost of a new athlete) stays usable
        bool spot = spotlight && show && !cardShown;
        foreach (var shade in shades) {
            if (shade.gameObject.activeSelf != spot) shade.gameObject.SetActive(spot);
        }
        if (!show) return;

        var corners = new Vector3[4];
        target.GetWorldCorners(corners);
        Vector2 min = root.InverseTransformPoint(corners[0]);
        Vector2 max = root.InverseTransformPoint(corners[2]);
        if (spot) PlaceShades(min - Vector2.one * SpotlightPad, max + Vector2.one * SpotlightPad);
        float half = arrow.rect.height * 0.5f;
        float bob = Mathf.Abs(Mathf.Sin(Time.unscaledTime * 5f)) * 14f;
        float midY = (min.y + max.y) * 0.5f;
        if (inMatch && min.x > root.rect.width * 0.25f && midY < 0f) {
            // Down and to the right, at the button's top-left edge
            Vector2 tip = new Vector2(Mathf.Lerp(min.x, max.x, 0.2f), Mathf.Lerp(max.y, min.y, 0.2f));
            Vector2 back = new Vector2(-0.7071f, 0.7071f) * (half + 4f + bob);
            arrow.localPosition = new Vector3(tip.x + back.x, tip.y + back.y, 0f);
            arrow.localRotation = Quaternion.Euler(0f, 0f, 45f);
            return;
        }
        bool fromBelow = max.y > root.rect.height * 0.25f;
        float x = (min.x + max.x) * 0.5f;
        float y = fromBelow ? min.y - half - 8f - bob : max.y + half + 8f + bob;
        arrow.localPosition = new Vector3(x, y, 0f);
        arrow.localRotation = Quaternion.Euler(0f, 0f, fromBelow ? 180f : 0f);
    }

    // The four strips around the hole, each reaching well past the screen's edges (notches included)
    void PlaceShades(Vector2 holeMin, Vector2 holeMax) {
        float w = root.rect.width * 0.5f + 600f, h = root.rect.height * 0.5f + 600f;
        SetRect(shades[0], -w, holeMax.y, w, h);
        SetRect(shades[1], -w, -h, w, holeMin.y);
        SetRect(shades[2], -w, holeMin.y, holeMin.x, holeMax.y);
        SetRect(shades[3], holeMax.x, holeMin.y, w, holeMax.y);
    }

    static void SetRect(RectTransform rt, float xMin, float yMin, float xMax, float yMax) {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(Mathf.Max(0f, xMax - xMin), Mathf.Max(0f, yMax - yMin));
        rt.localPosition = new Vector3((xMin + xMax) * 0.5f, (yMin + yMax) * 0.5f, 0f);
    }

    Vector2 Centre(RectTransform t) {
        var corners = new Vector3[4];
        t.GetWorldCorners(corners);
        return root.InverseTransformPoint((corners[0] + corners[2]) * 0.5f);
    }

    static RectTransform Find(Transform parent, string path) {
        return parent == null ? null : parent.Find(path) as RectTransform;
    }
}
