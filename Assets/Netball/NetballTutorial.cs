using UnityEngine;
using UnityEngine.UI;

// The tutorial: it teaches the controls one at a time, then plays a match against easy bots. Back in the menu it shows the
// team, making an athlete and training.
//
// Each control is its own drill with only the players it needs on the court (Josh, Dec 2026): one player alone to learn
// running, the ball holder and a teammate to learn picking, and so on (Stage, NetballMatch.StageDrill). Each is done a few
// times (the count is on the hint bar), only a success counts, and anything else sets the same drill up again. After the last
// one the real match starts from its line-up, 0 - 0, with everyone back on the court.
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
    // is Order's. Steps after Play aren't saved (the match starts over from Play), so new ones can go anywhere there.
    // Cards: Match, Positions, NoRunning, PassRules, ShootRules, Defend, PlayOn, FullTime. The rest are drills
    public enum Step {
        None, Welcome, Team, Lineup, NewAthlete, Create, Train, Play,
        Match, Move, Positions, NoRunning, Pick, MovePick, NearPick, PassPick, Footwork, PassRules, PassSpot, PassPractice,
        ShootRules, Shoot, Defend, Catch, Block, PlayOn, FullTime
    }
    // The order they are played in (and numbered by). Play isn't in it: that card only offers the match again to a player
    // who left it, and shows Welcome's number. NEXT goes to the next value in the enum, so the match's steps keep the same
    // order there
    static readonly Step[] Order = {
        Step.Welcome, Step.Match, Step.Move, Step.Positions, Step.NoRunning, Step.Pick, Step.MovePick, Step.NearPick,
        Step.PassPick, Step.Footwork, Step.PassRules, Step.PassSpot, Step.PassPractice, Step.ShootRules, Step.Shoot, Step.Defend,
        Step.Catch, Step.Block, Step.PlayOn, Step.FullTime, Step.Team, Step.Lineup, Step.NewAthlete, Step.Create, Step.Train
    };

    // How many times each drill is done. 0: not a drill
    static int Need(Step s) {
        switch (s) {
            case Step.Move: return 3;      // a ring in each goal third, then back to the middle
            case Step.Shoot: return 1;     // a goal
            case Step.Pick:
            case Step.MovePick:
            case Step.NearPick:
            case Step.PassPick:
            case Step.Footwork:
            case Step.PassSpot:
            case Step.PassPractice:
            case Step.Catch:
            case Step.Block: return 2;
        }
        return 0;
    }
    const float NextFallback = 20f;     // a step with no success for this long (say, the bots keep the ball) offers NEXT
    const float RingReach = 0.9f;       // metres from a ring's middle that count as being on it
    const float Beat = 1.1f;            // a success or a miss is seen for this long before the next go
    const float SlowMotion = 0.25f;     // the first catch and the first block slow right down while the button is lit
    const float SlowAgain = 8f;         // ...and so do later ones, for a player who hasn't had a success for this many seconds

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
    GameObject ring;             // the gold ring on the court: where to run, or where to tap
    NetballPlayer pointPlayer;   // the arrow bobs over this player on the court
    bool pointRing;              // ...or over the ring
    int shotsAtStart, goalsAtStart, spotPassesAtStart, spotPicksAtStart, interceptsAtStart, blocksAtStart;
    float restageAt;             // when the next go is set up (0: this one is still on)
    float stagedAt;
    string beatHint;             // what the hint bar says until then
    bool movedAgain;             // the umpire called footwork in this go
    bool turned;                 // Footwork: the one turn has been made, and the foot is down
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

    // The athlete steps can be passed by for someone who already has one
    bool HasAthlete { get { return session.Economy.State.athletes.Count > 0; } }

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
        // The app closed part way through them: from the main menu, the way to every one of them is TEAM
        if (saved > Step.Team && saved <= Step.Train) saved = Step.Team;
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
        ring = NetballController.BuildSpotMarker("Drill Ring", new Color(1f, 0.85f, 0.25f), 2.4f);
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

    static float reportedAt;
    static Step reported = Step.None;   // a step that is shown again isn't reported again

    void Go(Step next) {
        if (next != Step.None && next != reported) {
            reported = next;
            GameAnalytics.Log("tutorial_step", ("step", next.ToString()), ("step_number", (int)next),
                ("previous_seconds", step == Step.None ? 0 : Mathf.RoundToInt(Time.unscaledTime - reportedAt)));
            reportedAt = Time.unscaledTime;
        }
        step = next;
        stepStarted = Time.unscaledTime;
        progressAt = stepStarted;
        reps = 0;
        if (!inMatch || step == Step.None) session.TutorialStep = (int)step;
        HideAll();
        restageAt = 0f;
        if (Need(step) > 0) Stage();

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
                // Someone who already has an athlete can go straight on: another one costs coins
                if (HasAthlete) TapHint("Make another athlete, or tap NEXT", Find(menu, "Roster/New Athlete Button"), true);
                else TapHint("Tap NEW PLAYER to make an athlete", Find(menu, "Roster/New Athlete Button"));
                break;
            case Step.Create:
                athletesAtStart = session.Economy.State.athletes.Count;
                // No spotlight: the name and the look are picked all over this screen. Making the athlete moves it on (UpdateMenu)
                ShowHint(HasAthlete ? "Name them and tap CREATE, or tap NEXT" : "Type a name, pick a look, tap CREATE",
                    Find(menu, "Create/Create Athlete Button"), true);
                break;
            case Step.Train:
                TapHint("Train a stat: each session is a quick game", Find(menu, "Roster/Training Row 0 Button"), true);
                break;
            case Step.Play:
                ShowCard("TIME TO PLAY", "Your first match is against easy bots.\nWe'll show you the controls as you go.", "PLAY");
                break;

            case Step.Match:
                // Shown once the match has begun (UpdateMatch)
                break;
            case Step.Positions:
                ShowCard("POSITIONS", "The letters on each shirt are positions, like GS or C.\n"
                    + "Each position has its own areas of the court, and stops at their edge.", "NEXT");
                break;
            case Step.NoRunning:
                // The rule new players miss most: with no pick, the stick moves the ball holder, who only gets one movement
                // (FootworkStep). The Footwork drill has them do it
                ShowCard("NO RUNNING", "With the ball you get one turn or step. When you stop, your foot is down: "
                    + "move again and it's a free pass.\nSo pick a teammate and move them instead.", "NEXT");
                break;
            case Step.PassRules:
                ShowCard("PASSING RULES", "Pass or shoot within 3 seconds, or the other team gets a free pass. "
                    + "A pass can't skip the centre third: someone must catch it there.", "NEXT");
                break;
            case Step.ShootRules:
                ShowCard("SHOOTING", "Only GS and GA can shoot,\nand only from inside the goal circle by the post.", "NEXT");
                break;
            case Step.Defend:
                ShowCard("DEFENDING", "CATCH lights up gold when a press will win the ball.\n"
                    + "By their goal it turns into BLOCK, and lights up the same way.", "TRY IT");
                PointAt(Find(root.parent, "Netball HUD/Action Buttons/CATCH Button"));
                break;
            case Step.PlayOn:
                // The lessons are over: the tutorial won't ask for them again, and the menu goes on to the team
                session.FinishTutorialLessons((int)Step.Team);
                ShowCard("MATCH TIME", "Now use it all in a real match against easy bots.\nMost goals wins!", "PLAY");
                break;
            case Step.FullTime:
                fullTimeAt = -1f;
                break;
        }
    }

    // =========================================================
    //  DRILLS
    // =========================================================

    // A place on the court: x is metres toward the hoop the player's side attacks (the same way in every drill)
    Vector3 Spot(float x, float z) { return NetballRules.FromTeam(controller.humanSide, new Vector2(x, z)); }
    NetballMatch.DrillSpot Us(PlayerRole role, float x, float z) { return new NetballMatch.DrillSpot(TeamSide.Red, role, Spot(x, z)); }
    NetballMatch.DrillSpot Them(PlayerRole role, float x, float z) { return new NetballMatch.DrillSpot(TeamSide.Green, role, Spot(x, z)); }

    // Sets this step's drill up for its next go: only the players it needs, the first of them with the ball. The player's
    // side is always Red here
    void Stage() {
        restageAt = 0f;
        stagedAt = Time.time;
        beatHint = null;
        movedAgain = turned = false;
        bool second = reps % 2 == 1;
        Vector3? at = null;
        match.ClockHeld = true;

        switch (step) {
            case Step.Move:
                match.StageDrill(true, Us(PlayerRole.C, reps == 0 ? 0f : reps == 1 ? 8f : -8f, reps == 0 ? 0f : reps == 1 ? 2.5f : -2.5f));
                at = reps == 0 ? Spot(8f, 2.5f) : reps == 1 ? Spot(-8f, -2.5f) : Spot(0f, 0f);
                break;
            case Step.Pick:
                match.StageDrill(false, Us(PlayerRole.C, 0f, 0f), Us(PlayerRole.WA, 4f, 3f), Us(PlayerRole.WD, -4f, 2f));
                break;
            case Step.MovePick:
                match.StageDrill(false, Us(PlayerRole.C, -2f, 0f), Us(PlayerRole.WA, 2f, 3f));
                at = second ? Spot(7f, 3.5f) : Spot(3.5f, -2.5f);
                break;
            case Step.NearPick:
                match.StageDrill(false, Us(PlayerRole.C, 0f, 0f), Us(PlayerRole.WA, 4f, 3f), Us(PlayerRole.WD, -4f, 2f));
                at = second ? Spot(-3.2f, -1f) : Spot(3.2f, 0.2f);
                break;
            case Step.PassPick:
                if (second) match.StageDrill(false, Us(PlayerRole.C, 0f, 0f), Us(PlayerRole.WA, 4.5f, 2.5f), Us(PlayerRole.WD, -4.5f, 2f));
                else match.StageDrill(false, Us(PlayerRole.C, 0f, 0f), Us(PlayerRole.WA, 4.5f, 2.5f));
                break;
            case Step.Footwork:
                // The teammate is behind them, once on each side, so there is a turn to make
                if (second) match.StageDrill(false, Us(PlayerRole.C, 0f, 0f), Us(PlayerRole.WD, -4.5f, -2.5f));
                else match.StageDrill(false, Us(PlayerRole.C, 0f, 0f), Us(PlayerRole.WA, 4.5f, 2.5f));
                break;
            case Step.PassSpot:
                match.StageDrill(false, Us(PlayerRole.C, -2f, 0f), Us(PlayerRole.WA, 2f, 3.5f));
                at = second ? Spot(7f, 2f) : Spot(3.5f, -1.5f);
                break;
            case Step.PassPractice:
                match.StageDrill(false, Us(PlayerRole.C, -1f, 0f), Us(PlayerRole.WA, 4f, 3.5f), Us(PlayerRole.GA, 4f, -2.5f),
                    Them(PlayerRole.WD, 3f, 2.6f), Them(PlayerRole.GD, 3f, -1.8f));
                break;
            case Step.Shoot:
                match.StageDrill(false, Us(PlayerRole.GS, 12.4f, 0.8f));
                break;
            case Step.Catch:
                // Two of theirs pass across the court, and the player is just off the line between them
                match.StageDrill(false, Them(PlayerRole.C, -4.2f, 1.5f), Them(PlayerRole.WA, 4.2f, 1.5f), Us(PlayerRole.C, 0.4f, 0f));
                break;
            case Step.Block:
                // Their shooter, with the player's keeper between them and the post
                match.StageDrill(false, Them(PlayerRole.GS, -12f, 1.2f), Us(PlayerRole.GK, -13.02f, 0.78f));
                break;
        }
        controller.ResetForDrill();

        // Their defenders only mark in the last passing drill, and there they leave passes that don't come right to them
        bots.Passive = step != Step.PassPractice;
        bots.LeavePasses = step == Step.PassPractice;
        bots.MinHold = step == Step.Catch ? 1.3f : step == Step.Block ? 99f : 0f;   // the block drill calls the shot itself
        ours.Passive = true;
        ours.LeavePasses = true;
        controller.tapsOff = step == Step.Move || step == Step.Shoot || step == Step.Catch || step == Step.Block;
        controller.passOff = step == Step.Move || step == Step.Pick || step == Step.MovePick || step == Step.NearPick;
        controller.tutorialSpotPasses = step == Step.NearPick || step == Step.PassSpot || step == Step.PassPractice;

        ring.SetActive(at.HasValue);
        if (at.HasValue) ring.transform.position = at.Value + Vector3.up * 0.03f;

        seenHolder = match.Ball.Holder;
        shotsAtStart = match.Ball.shots;
        goalsAtStart = OurGoals();
        spotPassesAtStart = controller.SpotPassesCaught;
        spotPicksAtStart = controller.SpotPicks;
        interceptsAtStart = controller.InterceptsWon;
        blocksAtStart = match.Ball.blocks;
        if (!hint.gameObject.activeSelf) ShowHint("", null);
        GuideDrill();
    }

    // The drills are over: everyone plays again, and the controls are as in any match
    void LeaveDrills() {
        bots.Passive = bots.LeavePasses = false;
        bots.MinHold = 0f;
        ours.Passive = ours.LeavePasses = false;
        controller.tapsOff = controller.passOff = false;
        controller.tutorialSpotPasses = true;
        match.ClockHeld = false;
        ring.SetActive(false);
        controller.ResetForDrill();
        match.EndDrill();
    }

    // This go worked: it counts, and after a moment the next one (or the next step) starts
    void Done() {
        Progress(reps + 1);
        EndGo("Nice!");
    }

    // This go didn't work out: the same one again
    void Again(string why) {
        EndGo(why);
    }

    void EndGo(string text) {
        beatHint = Count(text, reps, Need(step));
        restageAt = Time.time + Beat;
        SetHint(beatHint);
        PointAtNothing();
    }

    void PointAtNothing() {
        target = null;
        pointPlayer = null;
        pointRing = false;
    }

    // One frame of a drill: has it worked, has it gone wrong, and what to do next
    void UpdateDrill() {
        if (restageAt > 0f) {
            if (Time.time < restageAt) return;
            if (reps >= Need(step)) Go(step + 1);
            else Stage();
            return;
        }
        var ball = match.Ball;
        var holder = ball.Holder;
        bool theirs = holder != null && holder.side != controller.humanSide;
        bool lost = match.DrillStopped || ball.CurrentState == NetballBall.State.Loose;
        if (match.DrillStopped && movedAgain) {
            Again("You moved again: free pass to them");
            return;
        }
        if (step == Step.Footwork && holder != null && holder.OneStep.FootDown) turned = true;

        switch (step) {
            case Step.Move:
                if (OnRing(controller.Current)) { Done(); return; }
                break;
            case Step.Pick:
                if (controller.TargetAthlete == Wanted()) { Done(); return; }
                break;
            case Step.MovePick:
                if (controller.TargetAthlete != null && OnRing(controller.TargetAthlete)) { Done(); return; }
                break;
            case Step.NearPick:
                if (controller.SpotPicks > spotPicksAtStart) { Done(); return; }
                // Picked by a tap on the player: that works too, but this drill is the other way
                if (controller.TargetAthlete != null) { Again("That works too! Now tap the court"); return; }
                break;
            case Step.Footwork:
                if (OurPassCaught()) {
                    if (turned) Done();
                    else Again("Turn with the stick first, then pass");
                    return;
                }
                if (lost) { Again("Missed. Try again"); return; }
                break;
            case Step.PassPick:
            case Step.PassPractice:
                if (OurPassCaught()) { Done(); return; }
                if (theirs) { Again("They got it. Try again"); return; }
                if (lost) { Again("Missed. Try again"); return; }
                break;
            case Step.PassSpot:
                if (controller.SpotPassesCaught > spotPassesAtStart) { Done(); return; }
                if (OurPassCaught()) { Again("Tap the ring first, then PASS"); return; }
                if (lost) { Again("Missed. Try again"); return; }
                break;
            case Step.Shoot:
                if (OurGoals() > goalsAtStart) { Done(); return; }
                // A shot starts aimed just outside the ring (NetballController.DefaultAimSide), so a miss is most often an aim
                // that wasn't moved
                if (ball.shots > shotsAtStart && !ball.ShotInFlight) { Again("Missed. Move the aim onto the ring"); return; }
                if (lost) { Again("Try again"); return; }
                break;
            case Step.Catch:
                if (controller.InterceptsWon > interceptsAtStart) { Done(); return; }
                if (holder != null && !theirs) { Again("Got it! Now win one with CATCH"); return; }
                if (lost) { Again("Try again"); return; }
                break;
            case Step.Block:
                if (ball.blocks > blocksAtStart) { Done(); return; }
                if (ball.shots > shotsAtStart && !ball.ShotInFlight) { Again("Wait for the gold light, then press"); return; }
                if (lost) { Again("Try again"); return; }
                if (theirs && Time.time - stagedAt > 1.2f && !match.AIShotPending && !ball.ThrowPending) match.ChooseShot(holder, 1.4f);
                break;
        }
        GuideDrill();
    }

    // The teammate a picking drill asks for
    NetballPlayer Wanted() {
        return ours.PlayerFor(reps % 2 == 1 && step != Step.MovePick && step != Step.PassSpot ? PlayerRole.WD : PlayerRole.WA);
    }

    bool OnRing(NetballPlayer p) {
        return p != null && NetballRules.Flat(p.Position, ring.transform.position) < RingReach;
    }

    // What to do this moment, on the hint bar, with the arrow at it. It changes as the player does each part
    void GuideDrill() {
        PointAtNothing();
        var picked = controller.TargetAthlete;
        var holder = match.Ball.Holder;
        bool ready = holder != null && !match.Ball.ThrowPending;   // the ball is in hand, not on its way
        string who = Wanted().role.ToString();
        string text;
        switch (step) {
            case Step.Move:
                var you = controller.Current;
                bool still = reps == 0 && (you == null || you.Velocity.sqrMagnitude < 0.2f);
                text = "Push the stick to run to the ring";
                if (still) PointAt(Find(root.parent, "Variable Joystick"));
                else pointRing = true;
                break;
            case Step.Pick:
                text = "Tap " + who + " to pick them";
                pointPlayer = Wanted();
                break;
            case Step.MovePick:
                text = picked == null ? "Tap " + who + " to pick them" : "Push the stick: " + who + " runs to the ring";
                if (picked == null) pointPlayer = Wanted();
                else pointRing = true;
                break;
            case Step.NearPick:
                text = controller.HasThrowSpot ? "Now push the stick: " + who + " is closest" : "Tap the court near " + who;
                if (controller.HasThrowSpot) PointAt(Find(root.parent, "Variable Joystick"));
                else pointRing = true;
                break;
            case Step.PassPick:
                text = picked == null ? "Tap " + who + " to pick them" : "Now tap PASS";
                if (!ready) text = "There it goes!";
                else if (picked == null) pointPlayer = Wanted();
                else PointAt(ActionButton("PASS"));
                break;
            case Step.Footwork:
                if (!ready) text = "There it goes!";
                else if (picked != null && turned) {
                    text = "Now tap PASS";
                    PointAt(ActionButton("PASS"));
                }
                else if (turned) {
                    text = "Foot down: don't move. Tap " + who;
                    pointPlayer = Wanted();
                }
                else if (holder.OneStep.Moving) text = "Let go: your foot comes down";
                else {
                    text = "Push the stick once to turn to " + who;
                    PointAt(Find(root.parent, "Variable Joystick"));
                }
                break;
            case Step.PassSpot:
                text = controller.HasThrowSpot ? "Now tap PASS" : "Tap the ring to aim there";
                if (!ready) text = who + " runs onto it!";
                else if (controller.HasThrowSpot) PointAt(ActionButton("PASS"));
                else pointRing = true;
                break;
            case Step.PassPractice:
                text = "Pick, move away from defenders, PASS";
                break;
            case Step.Shoot:
                text = controller.ShotFocus ? "Aim at the ring, then press FIRE" : "Press SHOOT";
                if (ready) PointAt(ActionButton("SHOOT"));
                break;
            case Step.Catch:
                text = "Press CATCH when it lights up";
                PointAt(ActionButton("CATCH"));
                break;
            case Step.Block:
                text = "Press BLOCK when it lights up";
                PointAt(ActionButton("BLOCK"));
                break;
            default:
                return;
        }
        SetHint(Count(text, reps, Need(step)));
    }

    RectTransform ActionButton(string name) {
        return Find(root.parent, "Netball HUD/Action Buttons/" + name + " Button");
    }

    // NEXT on the card or the hint bar
    void Next() {
        if (tipShown) {
            // A rule card closes, and the step it came in on carries on (or, with no steps, the match)
            tipShown = false;
            HideAll();
            if (step != Step.None && step != Step.FullTime) Go(step);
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
            case Step.NewAthlete:
                // On without making one
                Go(Step.Train);
                return;
            case Step.Create:
                // Back to the team without making one: training is there
                var back = Find(menu, "Create/BACK Button");
                if (back != null) back.GetComponent<Button>().onClick.Invoke();
                Go(Step.Train);
                return;
            case Step.Train:
                Finish();
                return;
            case Step.PlayOn:
                // The real match, from its line-up. FullTime waits for it to end
                LeaveDrills();
                Go(Step.FullTime);
                return;
        }
        Go(step + 1);
    }

    // The last step is done
    void Finish() {
        GameAnalytics.Log("tutorial_complete");
        session.EndTutorial();
        HideAll();
        step = Step.None;
    }

    void Update() {
        if (root == null) return;
        UpdateTip();
        // A rule card holds the step where it is: the step's own checks wait until it is closed
        if (step != Step.None && !tipShown) {
            if (inMatch) UpdateMatch();
            else UpdateMenu();
            // A step the player is stuck on can be passed by: after a while with no success, not a while into the step
            if (step != Step.None && hint.gameObject.activeSelf && !hintNext.activeSelf
                && Time.unscaledTime - progressAt > NextFallback) hintNext.SetActive(true);
        }
        // Nothing of ours on screen: the match's time is left alone
        if (step == Step.None && !tipShown) return;

        // The overlay steps aside for the pause menu, and a card holds the match still
        bool paused = session.IsPaused;
        if (root.gameObject.activeSelf == paused) root.gameObject.SetActive(!paused);
        if (inMatch && !paused) Time.timeScale = cardShown || skipConfirm.activeSelf ? 0f : SlowNow ? SlowMotion : 1f;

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

    // The first catch and the first block: time slows while the button is lit, so there is time to see it and press
    bool SlowNow { get { return (step == Step.Catch || step == Step.Block) 
        && (reps == 0 || Time.unscaledTime - progressAt > SlowAgain) && restageAt <= 0f && controller.PressNow; } }

    void UpdateMatch() {
        if (Need(step) > 0) {
            UpdateDrill();
            return;
        }
        switch (step) {
            case Step.Match:
                // The match has begun: the first drill's player takes the court at once, with no line-up to sit through
                if (cardShown || match.CurrentPhase == NetballMatch.Phase.FullTime) break;
                if (!match.InDrill) match.StageDrill(true, Us(PlayerRole.C, 0f, 0f));
                match.ClockHeld = true;
                ShowCard("LEARN TO PLAY", "We'll go through the controls one at a time:\nrun, pick, pass, shoot and defend. Then a real match.", "NEXT");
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
        GameAnalytics.Log("tutorial_exit", ("step", step.ToString()), ("step_number", (int)step));
        session.EndTutorial();
        HideAll();
        step = Step.None;
        if (match != null) {
            if (match.InDrill) LeaveDrills();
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
        if (match.InDrill) {   // the drills explain themselves
            if (message != null && message.StartsWith("STEPPED WITH THE BALL")) movedAgain = true;
            return;
        }
        if (tipKey != null || tipShown || string.IsNullOrEmpty(message)) return;
        if (!RuleCard(message, out string key, out string title, out string body)) return;
        if (!RemoteSettings.RuleCardsOn || PlayerPrefs.GetInt(TipSeenKey + key, 0) == 1) return;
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
        GameAnalytics.Log("rule_card", ("rule", tipKey));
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
            body = "With the ball you get one turn or step. When you stop, your foot is down: move again and it's a free pass.\n"
                + "Tap a teammate: the stick then moves them instead.";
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
        pointRing = false;
        if (ring != null) ring.SetActive(false);
    }

    // The arrow over a teammate on the court, pointing down at their head, and bobbing
    void PlaceArrowOver(Vector3 at, float height) {
        foreach (var shade in shades) {
            if (shade.gameObject.activeSelf) shade.gameObject.SetActive(false);
        }
        var cam = Camera.main;
        bool show = cam != null && !cardShown && !skipConfirm.activeSelf;
        Vector2 head = Vector2.zero, feet = Vector2.zero;
        if (show) {
            var canvas = root.GetComponentInParent<Canvas>().rootCanvas;
            var uiCam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector3 headScreen = cam.WorldToScreenPoint(at + Vector3.up * height);
            Vector3 feetScreen = cam.WorldToScreenPoint(at);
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
        // NEW PLAYER opens the create screen. NEXT on that step goes past it
        if (step == Step.NewAthlete) Go(Step.Create);
        else Next();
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
        hintSkip.SetActive(!Required);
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
            PlaceArrowOver(pointPlayer.Position, pointPlayer.Height + 0.3f);
            return;
        }
        if (pointRing && ring != null) {
            PlaceArrowOver(ring.transform.position, 0.5f);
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
