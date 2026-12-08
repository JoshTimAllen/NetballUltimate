using UnityEngine;
using UnityEngine.UI;

// The tutorial: a short first go at the game, shown one thing at a time. In the menu it shows the team, making an athlete
// and training, then starts a match against easy bots. In the match it teaches moving, passing, shooting and defending,
// then lets the match play out to full time.
//
// Its overlay is laid out in both scenes under a "Tutorial" object (from Design/UI/Tutorial.html): a card over a dimmed
// screen for a short explanation (the match stands still behind it), a hint bar while the player does what it asks, and
// an arrow at the button the step is about. SKIP asks first. GameSession keeps the step it is on.
public class NetballTutorial : MonoBehaviour {
    // Numbered across the whole tutorial: the menu's steps, then the match's
    public enum Step { None, Welcome, Team, Lineup, NewAthlete, Create, Train, Play, Match, Pick, Move, Pass, Space, Shoot, Defend, PlayOn, FullTime }
    const int StepCount = (int)Step.FullTime;
    const float NextFallback = 12f;     // a step the player can't finish (say, the bots have the ball) offers NEXT after this long
    const float MoveDistance = 2f;      // metres walked to finish the Move step
    const float PlayOnSeconds = 6f;     // the last hint goes by itself

    GameSession session;
    Step step;
    float stepStarted;
    bool inMatch;

    // The overlay
    RectTransform root, hint, arrow, target;
    GameObject dim, skipConfirm, hintNext;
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
    Vector3 moveFrom;
    NetballPlayer moveWho;
    NetballPlayer pointPlayer;   // the Pick step's arrow bobs over this teammate on the court
    int passesAtStart, shotsAtStart, spotPassesAtStart;
    float fullTimeAt = -1f;

    // =========================================================
    //  SET UP
    // =========================================================

    // The menu's part. It starts by itself the first time the game is opened, and goes on where it was after training
    public void SetupMenu(Transform menuCanvas) {
        session = GameSession.Ensure();
        menu = menuCanvas.Find("Menu");
        if (!Bind(menuCanvas)) return;

        var saved = (Step)session.TutorialStep;
        if (saved == Step.None && !session.TutorialSeen) saved = Step.Welcome;
        // The app closed during the tutorial's match: offer the match again
        if (saved >= Step.Match) saved = Step.Play;
        Go(saved);
    }

    // HOW TO PLAY > TUTORIAL: from the start
    public void Replay() {
        Go(Step.Welcome);
    }

    // A training game is about to open the Training scene. The tutorial goes on from the next step when the menu is back
    public void TrainingStarted() {
        if (step == Step.Train) session.TutorialStep = (int)Step.Play;
    }

    // The match's part. bots is the team the player plays against
    public void SetupMatch(NetballMatch match, NetballController controller, NetballTeamBrain bots, Transform gameCanvas) {
        session = GameSession.Ensure();
        this.match = match;
        this.controller = controller;
        this.bots = bots;
        inMatch = true;
        if (!Bind(gameCanvas)) return;
        Go(Step.Match);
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
        Wire(root, "Card Skip Button", AskSkip);

        hint = (RectTransform)root.Find("Tutorial Hint");
        hintHome = hint.anchoredPosition;
        hintStep = hint.Find("Hint Step").GetComponent<Text>();
        hintText = hint.Find("Hint Text").GetComponent<Text>();
        Wire(hint, "Hint Skip Button", AskSkip);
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
        if (!inMatch || step == Step.None) session.TutorialStep = (int)step;
        HideAll();
        if (match != null) {
            // The bots stand still and the clock waits while the basics are learned
            bool learning = step >= Step.Match && step <= Step.Shoot;
            bots.Passive = learning;
            match.ClockHeld = learning;
        }

        switch (step) {
            case Step.Welcome:
                ShowCard("WELCOME", "Netball is passing and shooting: you can't run with the ball.\nLet's set up your team, then play a match.", "NEXT");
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
                passesAtStart = match.Ball.passes;
                // Darkened around PASS, but the step ends when a pass is caught, not on the tap
                ShowHint("Tap PASS to throw to your receiver", Find(root.parent, "Netball HUD/Action Buttons/PASS Button"));
                spotlight = true;
                break;
            case Step.Space:
                // Passing into space: pick a spot on open court, and a teammate runs onto the ball
                controller.tutorialSpotPasses = true;
                spotPassesAtStart = controller.SpotPassesCaught;
                ShowHint("Tap open court for a spot, then PASS", Find(root.parent, "Netball HUD/Action Buttons/PASS Button"));
                break;
            case Step.Shoot:
                shotsAtStart = match.Ball.shots;
                ShowHint("Get GS or GA in the circle, then SHOOT", Find(root.parent, "Netball HUD/Action Buttons/SHOOT Button"));
                break;
            case Step.Defend:
                ShowCard("DEFENDING", "When they have the ball, press CATCH to win it back.\nNear their goal, CATCH becomes BLOCK.", "NEXT");
                PointAt(Find(root.parent, "Netball HUD/Action Buttons/CATCH Button"));
                break;
            case Step.PlayOn:
                ShowHint("Now play it out. Most goals wins!", null);
                break;
            case Step.FullTime:
                fullTimeAt = -1f;
                break;
        }
    }

    // NEXT on the card or the hint bar
    void Next() {
        switch (step) {
            case Step.Play:
                session.TutorialStep = (int)Step.Match;
                session.StartTutorialMatch();
                return;
            case Step.FullTime:
                session.EndTutorial();
                session.ReturnToMenu();
                return;
            case Step.Match: Go(Step.Pick); return;
        }
        Go(step + 1);
    }

    void Update() {
        if (root == null || step == Step.None) return;
        float onFor = Time.unscaledTime - stepStarted;

        if (inMatch) UpdateMatch(onFor);
        else UpdateMenu();
        if (step == Step.None) return;

        // A step the player is stuck on can be passed by
        if (hint.gameObject.activeSelf && !hintNext.activeSelf && onFor > NextFallback && step != Step.PlayOn) hintNext.SetActive(true);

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
                    ShowCard("YOUR MATCH", "You're " + NetballMatch.TeamName(controller.humanSide) + ". Most goals by full time wins.\n"
                        + "The player with the ball can't move: pick a teammate, get them into space, then pass.", "NEXT");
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
                var holder = match.Ball.Holder;
                if (match.Ball.passes > passesAtStart && holder != null && holder.side == controller.humanSide) Go(Step.Space);
                break;
            case Step.Space:
                if (controller.SpotPassesCaught > spotPassesAtStart) Go(Step.Shoot);
                break;
            case Step.Shoot:
                var thrower = match.Ball.LastThrower;
                if (match.Ball.shots > shotsAtStart && thrower != null && thrower.side == controller.humanSide && !match.Ball.ShotInFlight) Go(Step.Defend);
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
                    ShowCard("FULL TIME", "Matches earn coins. Spend them on athletes, training and kit in the SHOP.\nThat's the basics. Have fun!", "FINISH");
                }
                break;
        }
        // The match ended before the steps did: straight to the last card
        if (step < Step.FullTime && step > Step.Match && match.CurrentPhase == NetballMatch.Phase.FullTime) Go(Step.FullTime);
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
            match.ClockHeld = false;
            if (!session.IsPaused) Time.timeScale = 1f;
        }
    }

    void OnDestroy() {
        // Leaving the scene mid-card mustn't leave the next scene frozen
        if (inMatch && cardShown && session != null && !session.IsPaused) Time.timeScale = 1f;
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
        return "TUTORIAL  ·  " + (int)step + " / " + StepCount;
    }

    void ShowCard(string title, string body, string nextLabel) {
        dim.SetActive(true);
        foreach (var part in cardParts) part.SetActive(true);
        cardStep.text = StepLine();
        cardTitle.text = title;
        cardBody.text = body;
        cardNextLabel.text = nextLabel;
        cardShown = true;
    }

    // The hint bar sits away from the button it points at: at the top for a button low on the screen, at the bottom for
    // one high up. In the match it keeps the design's place, clear of the scoreboard
    void ShowHint(string text, RectTransform pointAt, bool nextNow = false) {
        hint.gameObject.SetActive(true);
        hintStep.text = StepLine();
        hintText.text = text;
        hintNext.SetActive(nextNow);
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
