using UnityEngine;

// Human control for one seat. Two athletes matter:
//   AthleteInPossession: whoever holds the ball. Only this athlete can pass or shoot.
//   TargetAthlete: the teammate you picked by clicking or tapping them. The joystick moves them and the CATCH button is
//   pressed by them. With no pick, the joystick drives the athlete in possession, or the nearest teammate when the other
//   side has the ball.
// A pick is dropped when it is out of range or can't be passed to legally, and after any catch by either team.
// The controller only reads input and sends commands to the match, naming players by id.
public class NetballController : MonoBehaviour {
    // A pick may be at most this far from the ball carrier (metres)
    const float TargetRange = 15f;

    // A tap this close to a teammate (as a share of the screen height) picks them
    const float TapRadiusShare = 0.14f;
    const float BodyTapMetres = 0.5f;     // with the ball: a teammate is picked by a tap this close to their body
    const float FingerTapShare = 0.035f;  // ...or this share of the screen height, whichever is bigger

    // A walked-back athlete is aimed this far inside the passable area, so they stop inside it
    const float ReturnMargin = 0.5f;

    // A CATCH pressed a moment before the ball is in reach still counts, once it is
    const float CatchBufferSeconds = 0.5f;

    // BLOCK replaces CATCH when an opponent has the ball in their goal circle and the athlete in control is this close
    const float BlockRange = 3.5f;

    public TeamSide humanSide = TeamSide.Red;

    NetballMatch match;
    NetballBall ball;
    NetballInput input;
    NetballPlayer current;          // the athlete the joystick drives this frame
    NetballPlayer targetAthlete;    // the teammate picked by a tap, or null
    float stepNoticeAt;             // when the player may next be told the ball holder has had their one step
    float stepPushFor;              // seconds the stick has pushed the ball holder against the edge of their step
    NetballPlayer switchPick;
    float switchUntil;
    // Committed defending: while the stick steers one of ours and the other side has the ball (or its pass is in the
    // air), control stays with them, so a pass doesn't hand the stick to someone else who then runs the wrong way.
    // A pass thrown while steering keeps that athlete for its whole flight. Letting go of the stick ends the commit
    const float StickCommitSeconds = 0.4f;
    float stickCommitUntil;
    NetballPlayer flightCommit;
    int flightCommitId = -1;
    const float KeepSteeredMetres = 1f;       // the steered athlete keeps control on their pass if this near the lane as the pick
    const float MarkerPreferenceMetres = 1.5f; // the receiver's marker is picked unless someone is this much nearer the lane
    bool stickWaitRelease;
    bool pickReturning;             // the picked athlete is outside the passable area and is being walked back in
    int catchesSeen;
    // The throw spot: set with a tap on open court while one of ours has the ball, and thrown to with PASS
    bool hasThrowSpot;
    Vector3 throwSpot;
    NetballPlayer throwHolder;      // the athlete who set the spot. The spot clears when the ball goes to anyone else
    GameObject throwMarker;
    GameObject leadMarker;          // where a pass into space will come down, while it is in the air
    bool leadThrown;                // we threw a pass into space; the runner is taken up once it is in the air
    NetballPlayer leadRunner;       // our athlete running onto a pass into space: in control, and sent to the landing spot
    // The receiver of one of our passes runs onto the ball by themselves, the pick included, until the player moves them
    NetballPlayer runReceiver;      // whose run this is: the receiver of our pass in the air
    NetballPlayer runSentFor;       // the receiver last sent to the landing spot while in our control
    bool runCancelled;              // the player moved them after the throw: they're the player's to move now
    bool runStickArmed;             // the stick has been let go since the throw, so a push now is a new move

    // Shot aim (see ShotFocus). The aim is metres across the goal from its centre
    bool shotFocus;
    NetballPlayer shotShooter;
    float shotAim;                  // across the goal
    float shotAimY;                 // the loft (NetballBall.ShotLoft): HoopHeight is the middle, higher throws higher
    float aimStartedAt;             // when this aim started: the sway follows the clock from here
    LineRenderer shotCurve;
    const int ArcPoints = 24;   // the arc, from the hands to the aim point
    const int DropPoints = 6;   // the drop from the aim point to the court beneath it
    const float AimSpeed = 0.8f;    // metres of aim per second with the move stick fully across
    const float InputBlankSeconds = 0.35f;   // after a catch by one of ours, that athlete can't move, pass or shoot this long
    const float DefaultAimSide = 0.4f;   // a shot starts aimed this far to the shooter's side, just outside the ring
    const float AimSwipeMetres = 1.5f;   // a swipe across the whole screen turns the aim this far

    // The ball carrier last frame, and when input is next allowed after a new one
    NetballPlayer lastHolder;
    float inputBlankUntil;
    NetballPlayer blankedAthlete;   // the athlete who caught the ball, who is blanked for a moment
    float catchBufferUntil;         // a CATCH press waiting for the ball to come into reach
    NetballPlayer cutRunner;        // our defender sent into the other side's pass by a CATCH press (see RunIntoPass)
    int cutFlightId = -1;

    // The athlete the joystick drives this frame (the pick, or the default)
    public NetballPlayer Current { get { return current; } }

    public NetballPlayer TargetAthlete { get { return targetAthlete; } }

    // Passes into space: a tap on open court with the ball picks a spot. The tutorial keeps them off until its own step, so
    // its first steps (tap a teammate) aren't taken over. SpotPassesCaught counts the ones a teammate caught, for that step
    public bool tutorialSpotPasses;
    public int SpotPassesCaught { get; private set; }
    bool SpotPassesOn { get { return !GameSession.Ensure().Tutorial || tutorialSpotPasses; } }

    public NetballPlayer AthleteInPossession { get { return ball != null ? ball.Holder : null; } }

    bool SwitchEnabled { get { return GameSession.Ensure().Settings.switchButton; } }

    // Shot aim. SHOOT starts the aim, which pauses the three second clock and swings the view round to the side of the shooter.
    // A drag or swipe (or the move stick) swings the aim across the goal, the curve shows the trajectory as it changes, and
    // FIRE takes the shot. The aim can be cancelled, so the shooter can decide it isn't a good shot, and the clock runs again
    public bool ShotFocus { get { return shotFocus; } }

    public void CancelShotFocus() {
        if (shotFocus) ExitShotFocus();
    }

    NetballCamera ShotCamera { get { return Camera.main != null ? Camera.main.GetComponent<NetballCamera>() : null; } }

    // Only the athlete in possession shoots: a goal shooter or goal attack, inside the goal circle, and not from a free pass
    public bool CanShoot {
        get {
            var holder = AthleteInPossession;
            return match != null && match.IsPlaying && holder != null && holder.side == humanSide && match.MayShoot(holder);
        }
    }

    // CATCH protects the ball from steals. Auto-catch still happens without it.
    // Their pass in the air counts from the moment it is thrown: a press then sends the defender into its path (RunIntoPass)
    public bool CanCatch {
        get { return match != null && match.IsPlaying && (BlockMode || TheirPass || TheirWindUp || InterceptorFor() != null); }
    }

    bool TheirPass {
        get { return ball.CurrentState == NetballBall.State.InFlight && ball.Kind == NetballBall.FlightKind.Pass && ball.LastTouchSide != humanSide; }
    }

    // One of theirs is winding up a pass: a press of CATCH now waits for the throw and goes with it (UpdateCutRun)
    bool TheirWindUp { get { return ball.PassWindUpTo != null && ball.Holder != null && ball.Holder.side != humanSide; } }

    // A press of CATCH (or BLOCK) right now should win the ball: the button lights up, so a new player learns when to press.
    // CATCH: their pass, with the ball in clean reach or the defender in control able to get into its path first. BLOCK: they
    // stand in front of the shooter, whose shot is just going. Off again once it has been pressed
    public bool PressNow {
        get {
            if (match == null || !match.IsPlaying || cutRunner != null || catchBufferUntil > 0f || earlyCatch) return false;
            var shooter = BlockShooter;
            if (shooter != null) return match.BlockWouldWork(current, shooter);
            if (TheirWindUp) return WindUpCut();
            return TheirPass && (InterceptorFor(true) != null || CutPoint(0f, out _, out _));
        }
    }

    // =========================================================
    //  THE TUTORIAL'S DRILLS (NetballTutorial, NetballMatch.StageDrill)
    // =========================================================

    // What a drill leaves out: taps on the court, and PASS, until it teaches them
    [System.NonSerialized] public bool tapsOff, passOff;
    // The practice tool: the stick stays with this athlete (until a teammate is picked), instead of going to whoever is
    // nearest the ball. Null in a match
    [System.NonSerialized] public NetballPlayer lockedAthlete;
    public bool HasThrowSpot { get { return hasThrowSpot; } }
    // Times a teammate has been taken up by tapping the court near them and pushing the stick (HandSpotToRunner)
    public int SpotPicks { get; private set; }

    // A drill has just been set up: nothing picked, aimed or pressed before it carries over
    public void ResetForDrill() {
        if (shotFocus) ExitShotFocus();
        ClearTarget();
        ClearThrowSpot();
        SetCurrent(null);
        lastHolder = ball.Holder;
        inputBlankUntil = 0f;
        catchesSeen = ball.catches;
        catchBufferUntil = 0f;
        cutRunner = null;
        cutFlightId = -1;
        earlyCatch = false;
        leadThrown = false;
        leadRunner = null;
        runReceiver = runSentFor = null;
        switchPick = null;
        flightCommit = null;
        flightCommitId = -1;
        stickCommitUntil = 0f;
        stickWaitRelease = false;
        carriedStick = input.Move;
    }

    // An opponent has the ball in their goal circle, near the athlete in control: the CATCH button becomes BLOCK, a jump
    // with both arms up, to time with the shot leaving the shooter's hands. It stays BLOCK for the start of their shot, as
    // a jump just after the release can still get there (NetballMatch.TryBlock)
    public bool BlockMode { get { return BlockShooter != null; } }

    const float LateBlockShare = 0.3f;   // BLOCK stays up for this share of the shot's flight

    // The opponent a BLOCK press goes up against: the one about to shoot, or the one whose shot has just gone
    NetballPlayer BlockShooter {
        get {
            if (match == null || !match.IsPlaying || current == null) return null;
            var shooter = AthleteInPossession;
            if (shooter == null && ball.ShotInFlight && ball.ShotProgress < LateBlockShare) shooter = ball.ShotShooter;
            if (shooter == null || shooter.side == humanSide) return null;
            if (!NetballRules.InAttackCircle(shooter.side, shooter.Position)) return null;
            return NetballRules.Flat(current.Position, shooter.Position) <= BlockRange ? shooter : null;
        }
    }

    public void Setup(NetballMatch match, NetballBall ball, NetballInput input, TeamSide side) {
        this.match = match;
        this.ball = ball;
        this.input = input;
        humanSide = side;
        BuildMarkers();
        BuildShotCurve();
    }

    void Update() {
        if (match == null || input == null) return;

        // A paused match takes no commands
        if (Time.timeScale <= 0f) return;

        // One of ours catches the ball: that athlete can't move, pass or shoot for a moment, so the catch can be seen before
        // anything is pressed. Presses in that moment are dropped, not stored up
        if (ball.Holder != lastHolder) {
            lastHolder = ball.Holder;
            if (lastHolder != null && lastHolder.side == humanSide) {
                inputBlankUntil = Time.time + InputBlankSeconds;
                blankedAthlete = lastHolder;
                carriedStick = input.Move;
                // The tutorial has the 3 second rule off, but it still tells the player the rule so they learn it. Nothing is penalised
                if (GameSession.Ensure().Tutorial && !match.InDrill) match.Notice("PASS WITHIN 3 SECONDS");
            }
        }
        bool blank = Time.time < inputBlankUntil && ball.Holder != null && ball.Holder == blankedAthlete;

        // Any catch by either team drops the pick, and control passes to whoever has the ball
        if (ball.catches != catchesSeen) {
            catchesSeen = ball.catches;
            ClearTarget();
        }

        // A tap or click picks a teammate. Only tapping the same one again drops the pick. With the ball, a tap on open court
        // picks a spot to pass to. The throw spot clears when the ball moves to anyone else, or the match stops
        if (hasThrowSpot && (ball.Holder != throwHolder || !match.IsPlaying)) ClearThrowSpot();

        if (shotFocus) UpdateShotFocus();

        if (!shotFocus && input.TryReadTap(out Vector2 tap) && !tapsOff) SelectTarget(tap);

        // A picked athlete who can't intercept the ball is dropped: the ball is low enough for them to reach, but in an area they
        // may not enter. Or it is in flight to a spot they may not receive it on. Control then goes to the nearest of ours who
        // may stand there
        if (targetAthlete != null && ball.Holder == null) {
            bool inReach = ball.Position.y <= targetAthlete.StandReach + targetAthlete.Jump * 1.5f;
            bool cantIntercept = inReach && !NetballRules.IsAllowed(targetAthlete.role, targetAthlete.side, ball.Position);
            bool cantReceive = ball.CurrentState == NetballBall.State.InFlight
                && !NetballRules.IsAllowed(targetAthlete.role, targetAthlete.side, ball.LandingPoint);
            if (cantIntercept || cantReceive) {
                match.Notice(targetAthlete.role + " CAN'T GO THERE");
                ClearTarget();
            }
        }

        // A picked athlete who is outside where a pass to them would be legal and in range is walked back in. They can't be
        // controlled until they are back, and the notice says why, once, when they step out
        bool returning = targetAthlete != null && targetAthlete != runReceiver && !PickCanStandAt(targetAthlete, targetAthlete.Position);
        if (returning && !pickReturning) match.Notice(WhyNotPassable(targetAthlete));
        if (!returning && pickReturning && targetAthlete != null) { match.ClearMoveTarget(targetAthlete.id); runSentFor = null; }   // back in: control is theirs again
        pickReturning = returning;
        if (returning) match.SetMoveTarget(targetAthlete.id, ReturnSpot(targetAthlete));

        if (input.ConsumeSwitch() && SwitchEnabled) CycleSwitch();
        UpdateLeadRun();
        HandSpotToRunner();
        SetCurrent(ChooseControlled());
        UpdateReceiverRun();

        if (stickWaitRelease && input.Move.sqrMagnitude <= 0.01f) stickWaitRelease = false;
        bool carried = CarriedStick() && current != null && current == ball.Holder;
        if (current != null) {
            Vector3 direction = match.IsPlaying && !carried && !stickWaitRelease && !pickReturning && !shotFocus && !(blank && current == blankedAthlete)
                ? MoveDirection(input.Move) : Vector3.zero;
            match.SetMoveInput(current.id, direction);
            UpdateStepNotice(direction, carried);
        }

        // In the blank moment the catcher's passes and shots are dropped, not stored up for later
        if (blank || passOff) {
            input.ConsumePassRelease();
            input.ConsumePass();
            input.ConsumeShoot();
        }

        if (input.ConsumePickNext() && !tapsOff) CycleTarget(1);
        if (input.ConsumePickPrev() && !tapsOff) CycleTarget(-1);
        // The pass goes when PASS is let go. A spot aimed while it was held is thrown to, otherwise the pick or the best option
        if (input.ConsumePassRelease() && !shotFocus) ThrowOnRelease();
        if (input.ConsumePass() && !shotFocus) TryPass();
        if (input.ConsumeShoot()) ShootPressed();
        if (input.ConsumeCatch()) CatchPressed();
        UpdateCutRun();
        UpdateCatchBuffer();
        UpdatePassLine();
    }

    // A stick still held from the run to the ball isn't asking for the one movement with it (FootworkStep), so it doesn't use
    // it up: it counts again once it has been let go or pushed another way
    Vector2 carriedStick;
    const float CarriedTurn = 40f;
    bool CarriedStick() {
        if (carriedStick.sqrMagnitude < 0.01f || !match.Rule(MatchRule.Footwork)) return false;
        if (input.Move.sqrMagnitude > 0.01f && Vector2.Angle(input.Move, carriedStick) < CarriedTurn) return true;
        carriedStick = Vector2.zero;
        return false;
    }

    // The stick moves the ball holder one step at most (NetballPlayer.StepLimit). Pushing on against the edge of it means the
    // player is trying to run with the ball, so the notice says why they've stopped. Only after a moment of pushing, so a step
    // out on purpose isn't nagged
    public const string StepNotice = "ONE STEP WITH THE BALL - TAP A TEAMMATE";
    const float StepPushSeconds = 0.4f;
    const float StepNoticeSeconds = 4f;
    void UpdateStepNotice(Vector3 direction, bool carried) {
        var holder = ball.Holder;
        bool pushing = holder != null && holder == current && holder.side == humanSide
            && (holder.PushingStepEdge(direction) || carried && input.Move.sqrMagnitude > 0.1f);
        if (!pushing) {
            stepPushFor = 0f;
            return;
        }
        stepPushFor += Time.deltaTime;
        if (stepPushFor < StepPushSeconds || Time.time < stepNoticeAt) return;
        stepNoticeAt = Time.time + StepNoticeSeconds;
        match.Notice(StepNotice);
    }

    // The pick if there is one. Otherwise the athlete in possession, the switch athlete, or the nearest teammate
    NetballPlayer ChooseControlled() {
        if (targetAthlete != null) return targetAthlete;
        if (leadRunner != null) return leadRunner;
        if (lockedAthlete != null && lockedAthlete.OnCourt) return lockedAthlete;

        var holder = ball.Holder;
        if (holder != null && holder.side == humanSide) return holder;

        if (SwitchEnabled && switchPick != null && Time.time < switchUntil && switchPick.side == humanSide) return switchPick;

        NetballPlayer committed = CommittedDefender();
        if (committed != null) return committed;

        // The nearest player of ours to the ball, or to the spot the ball is heading for
        // A pass in flight is followed to where it lands. A shot is followed where it is, so the athlete near it is the one who can take it
        Vector3 spot = ball.CurrentState == NetballBall.State.InFlight && !ball.ShotInFlight ? ball.LandingPoint : ball.transform.position;
        NetballPlayer nearest = null;
        float nearestDist = float.MaxValue;
        foreach (var p in match.BrainOf(humanSide).players) {
            if (p.outOfPlay) continue;
            // Someone who may not stand where the ball is comes after everyone who may (the penalty only matters if nobody may)
            float d = NetballRules.Flat(p.Position, spot) + (NetballRules.IsAllowed(p.role, p.side, spot) ? 0f : 1000f);
            if (d < nearestDist) {
                nearestDist = d;
                nearest = p;
            }
        }

        // Stay with the current player unless someone is clearly nearer, so control doesn't flicker
        if (current != null && current.side == humanSide && current != nearest
            && NetballRules.IsAllowed(current.role, current.side, spot) && NetballRules.Flat(current.Position, spot) <= nearestDist + 2f) {
            return current;
        }
        return nearest;
    }

    // The defender the player is steering, kept in control through the other side's pass (see stickCommitUntil)
    NetballPlayer CommittedDefender() {
        bool steering = input.Move.sqrMagnitude > 0.04f;
        if (steering) stickCommitUntil = Time.time + StickCommitSeconds;

        var holder = ball.Holder;
        bool theirPass = ball.CurrentState == NetballBall.State.InFlight && !ball.ShotInFlight && ball.LastTouchSide != humanSide;
        bool defending = (holder != null && holder.side != humanSide) || theirPass;

        // A pass of theirs: control goes straight away to the defender for that pass and stays with them until the flight ends.
        // The athlete being steered keeps it if they are about as near the lane as that defender
        if (!theirPass) {
            flightCommit = null;
            flightCommitId = -1;
        }
        else if (ball.FlightId != flightCommitId) {
            flightCommitId = ball.FlightId;
            NetballPlayer pick = PassDefender(out float pickLane);
            bool steered = Time.time < stickCommitUntil && current != null && current.side == humanSide;
            if (steered && (pick == null || current == pick || LaneDistance(current) <= pickLane + KeepSteeredMetres)) flightCommit = current;
            else {
                flightCommit = pick;
                // A stick still held from the athlete before doesn't move the new one until it is let go
                if (pick != null && pick != current) stickWaitRelease = true;
            }
        }

        if (theirPass && flightCommit != null) return flightCommit;
        if (!defending || current == null || current.side != humanSide) return null;
        if (Time.time < stickCommitUntil) return current;
        return null;
    }

    // How far an athlete is from the line of the pass in flight, or 1000 more when they may not stand where they would meet it
    float LaneDistance(NetballPlayer p) {
        ball.FlightLine(p.Position, out float along, out float side, out float length);
        float onLine = Mathf.Clamp(along, 0f, length);
        float d = Mathf.Sqrt(side * side + (along - onLine) * (along - onLine));
        Vector3 meet = Vector3.Lerp(ball.FlightStartPoint, ball.LandingPoint, length > 0.01f ? onLine / length : 1f);
        bool allowed = NetballRules.IsAllowed(p.role, p.side, meet) || NetballRules.IsAllowed(p.role, p.side, ball.LandingPoint);
        return d + (allowed ? 0f : 1000f);
    }

    // The defender for the other side's pass: the one nearest its line who may go there. The one marking the receiver
    // goes first unless someone else is clearly nearer
    NetballPlayer PassDefender(out float lane) {
        NetballPlayer best = null;
        float bestScore = float.MaxValue;
        lane = float.MaxValue;
        PlayerRole marker = ball.Receiver != null ? NetballRules.MarkingRole(ball.Receiver.role) : (PlayerRole)(-1);
        foreach (var p in match.BrainOf(humanSide).players) {
            if (p.outOfPlay) continue;
            float d = LaneDistance(p);
            float score = d - (ball.Receiver != null && p.role == marker ? MarkerPreferenceMetres : 0f);
            if (score < bestScore) {
                bestScore = score;
                best = p;
                lane = d;
            }
        }
        return best;
    }

    void SetCurrent(NetballPlayer p) {
        if (p == current) return;
        if (current != null) current.SetControlled(false);
        current = p;
        if (current != null) current.SetControlled(true);
    }

    void CycleSwitch() {
        Vector3 spot = ball.transform.position;
        NetballPlayer pick = null;
        float bestDist = float.MaxValue;
        foreach (var p in match.BrainOf(humanSide).players) {
            if (p == current || p.outOfPlay) continue;
            float d = NetballRules.Flat(p.Position, spot);
            if (d < bestDist) {
                bestDist = d;
                pick = p;
            }
        }
        switchPick = pick;
        switchUntil = Time.time + 4f;
    }

    // The spot a picked athlete is walked back to: where the line from the ball carrier (or the ball) to them crosses
    // out of the passable area, moved a little back towards the carrier, so they stop inside the area and not just short of it
    Vector3 ReturnSpot(NetballPlayer pick) {
        var holder = ball.Holder;
        Vector3 origin = holder != null && holder.side == humanSide ? holder.Position : ball.Position;
        float lo = 0f;
        float hi = 1f;
        for (int i = 0; i < 12; i++) {
            float mid = (lo + hi) * 0.5f;
            if (PickCanStandAt(pick, Vector3.Lerp(origin, pick.Position, mid))) lo = mid;
            else hi = mid;
        }

        Vector3 edge = Vector3.Lerp(origin, pick.Position, lo);
        Vector3 inward = origin - edge;
        inward.y = 0f;
        if (inward.sqrMagnitude < 0.0001f) return edge;
        return edge + inward.normalized * Mathf.Min(ReturnMargin, inward.magnitude);
    }

    // Where a picked athlete may stand: in range of the ball carrier, and a pass from them to there would be legal.
    // With no one of ours in possession (the other side has the ball, or it is loose), the range is measured from the ball.
    bool PickCanStandAt(NetballPlayer pick, Vector3 at) {
        var holder = ball.Holder;
        if (holder == pick) return true;
        if (holder != null && holder.side == humanSide) {
            return NetballRules.Flat(holder.Position, at) <= TargetRange && LegalThrow(holder.Position, at);
        }
        return NetballRules.Flat(ball.Position, at) <= TargetRange;
    }

    // Whether a pass from one point to another is allowed by the court rules
    bool LegalThrow(Vector3 from, Vector3 to) {
        return match.IsLegalPass(from, to);
    }

    // The notice for a teammate who can't be the pass target right now
    string WhyNotPassable(NetballPlayer p) {
        var holder = ball.Holder;
        bool ours = holder != null && holder.side == humanSide;
        float dist = NetballRules.Flat(ours ? holder.Position : ball.Position, p.Position);
        return dist > TargetRange ? "TARGET OUT OF RANGE" : "NO LEGAL PASS TO THEM";
    }

    // The teammate nearest the tap, if it is close enough. Picking the current pick again, or tapping empty court, drops it.
    void SelectTarget(Vector2 screen) {
        Camera cam = Camera.main;
        if (cam == null) return;

        // With the ball in our hands, open court picks a spot to pass to, so a teammate is only picked by a tap on their body
        // (about half a metre either side of them, never less than a fingertip). Otherwise the generous radius makes picking easy
        var carrier = ball.Holder;
        bool spotsOn = carrier != null && carrier.side == humanSide && SpotPassesOn;
        float radius = Screen.height * TapRadiusShare;
        NetballPlayer hit = null;
        float bestDist = float.MaxValue;
        foreach (var p in match.BrainOf(humanSide).players) {
            if (p.outOfPlay) continue;
            // The hitbox is the athlete's body on screen, feet to head, so a tap anywhere along them lands
            Vector3 feet = cam.WorldToScreenPoint(p.Position);
            Vector3 head = cam.WorldToScreenPoint(p.Position + Vector3.up * p.Height);
            if (feet.z <= 0f || head.z <= 0f) continue;

            float reach = radius;
            if (spotsOn) {
                Vector3 side = cam.WorldToScreenPoint(p.Position + Vector3.up * (p.Height * 0.5f) + cam.transform.right * BodyTapMetres);
                Vector3 middle = cam.WorldToScreenPoint(p.Position + Vector3.up * (p.Height * 0.5f));
                reach = Mathf.Max(Screen.height * FingerTapShare, Vector2.Distance(side, middle));
            }
            float d = DistanceToSegment(screen, feet, head);
            if (d < reach && d < bestDist) {
                bestDist = d;
                hit = p;
            }
        }

        // With the ball in our hands, a tap on open court picks that spot to pass to, and a marker shows it on the ground. The
        // pick stays picked and in our control, and is the one who runs onto the ball (moved to the nearest point they may
        // stand on). With no pick, PASS sends the nearest teammate who may go there
        var holder = ball.Holder;
        if (hit == null && holder != null && holder.side == humanSide && SpotPassesOn) {
            SetThrowSpot(screen);
            return;
        }

        // Only tapping the pick again drops it. A tap on empty court leaves the pick alone, so a stray tap never loses it
        if (hit == null) return;
        if (hit == targetAthlete) {
            ClearTarget();
            return;
        }

        SetTarget(hit);
    }

    // The court floor under a screen point, or false if the point isn't over the floor
    static bool GroundUnder(Vector2 screen, out Vector3 point) {
        point = Vector3.zero;
        Camera cam = Camera.main;
        if (cam == null) return false;

        Ray ray = cam.ScreenPointToRay(screen);
        if (!new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float enter)) return false;
        point = ray.GetPoint(enter);
        return true;
    }

    // Shortest screen distance from a tap to the line between an athlete's feet and head
    static float DistanceToSegment(Vector2 tap, Vector3 feet, Vector3 head) {
        Vector2 a = feet;
        Vector2 ab = (Vector2)head - a;
        float t = ab.sqrMagnitude > 0f ? Mathf.Clamp01(Vector2.Dot(tap - a, ab) / ab.sqrMagnitude) : 0f;
        return Vector2.Distance(tap, a + ab * t);
    }

    // Q and E step the pick through the teammates, nearest the ball first. Keyboard players use this instead of clicking.
    void CycleTarget(int step) {
        var order = new System.Collections.Generic.List<NetballPlayer>(match.BrainOf(humanSide).players);
        // The tutorial teaches picking who gets the ball, so there Q / E step only through the receivers
        if (GameSession.Ensure().Tutorial && ball.Holder != null) order.Remove(ball.Holder);
        order.RemoveAll(p => p.outOfPlay);
        if (order.Count == 0) return;

        Vector3 from = ball.transform.position;
        order.Sort((a, b) => NetballRules.Flat(a.Position, from).CompareTo(NetballRules.Flat(b.Position, from)));

        int index = targetAthlete == null
            ? (step > 0 ? 0 : order.Count - 1)
            : (order.IndexOf(targetAthlete) + step + order.Count) % order.Count;
        SetTarget(order[index]);
    }

    void SetTarget(NetballPlayer p) {
        if (targetAthlete != null) targetAthlete.SetTargeted(false);
        targetAthlete = p;
        pickReturning = false;
        if (targetAthlete != null) {
            targetAthlete.SetTargeted(true);
            if (hasThrowSpot) ClearThrowSpot();   // a new pick starts without a spot: PASS goes to them until a spot is tapped
        }
    }

    // The teammate a spot pass is for: the pick, while there is one who isn't the carrier
    NetballPlayer SpotRunner(NetballPlayer holder) {
        return targetAthlete != null && targetAthlete != holder && !targetAthlete.outOfPlay ? targetAthlete : null;
    }

    void ClearTarget() {
        SetTarget(null);
    }

    // A tap on open court with the ball: the spot the ball goes to with PASS. It is moved onto the court, into range, and
    // onto the nearest point a teammate may stand on (see NetballMatch.LeadPassFor). A tap no pass can go to is refused.
    void SetThrowSpot(Vector2 screen) {
        var holder = ball.Holder;
        if (!GroundUnder(screen, out Vector3 tap)) return;
        var runner = SpotRunner(holder);
        if (!match.LeadPassFor(holder, tap, out _, out Vector3 spot, runner)) {
            match.Notice(runner != null ? "NO LEGAL PASS TO " + runner.role + " THERE" : "NO LEGAL PASS THERE");
            return;
        }

        throwSpot = spot;
        throwHolder = holder;
        hasThrowSpot = true;
        spotStickArmed = input.Move.sqrMagnitude <= 0.04f;
        throwMarker.transform.position = spot + Vector3.up * 0.03f;
        throwMarker.SetActive(true);
    }

    // A spot picked, then the stick pushed: the closest teammate who may legally go to the spot becomes the pick.
    // Only a push that starts after the spot was picked counts
    bool spotStickArmed;
    void HandSpotToRunner() {
        if (!hasThrowSpot) return;
        if (input.Move.sqrMagnitude <= 0.04f) { spotStickArmed = true; return; }
        if (!spotStickArmed) return;
        var holder = ball.Holder;
        if (holder == null || holder != throwHolder || current != holder) return;

        NetballPlayer closest = null;
        float closestDist = float.MaxValue;
        foreach (var p in match.BrainOf(humanSide).players) {
            if (p == holder || p.outOfPlay || !NetballRules.IsAllowed(p.role, p.side, throwSpot)) continue;
            float d = NetballRules.Flat(p.Position, throwSpot);
            if (d < closestDist) { closestDist = d; closest = p; }
        }
        if (closest == null) return;

        SpotPicks++;
        Vector3 spot = throwSpot;
        SetTarget(closest);
        throwSpot = spot;
        throwHolder = holder;
        hasThrowSpot = true;
        throwMarker.SetActive(true);
    }

    // A pass into space in the air to one of ours: that athlete takes control and runs to where it comes down, and a ring
    // marks the spot. The stick still steers them; let go and they carry on to the spot.
    void UpdateLeadRun() {
        bool flying = ball.CurrentState == NetballBall.State.InFlight && !ball.ShotInFlight
            && ball.Receiver != null && ball.Receiver.side == humanSide;
        if (leadThrown && flying) {
            leadRunner = ball.Receiver;
            leadThrown = false;
        }
        if (leadThrown && ball.Holder == null && !ball.ThrowPending && !flying) leadThrown = false;   // the throw never went
        if (leadRunner != null && (!flying || ball.Receiver != leadRunner || !match.IsPlaying)) {
            if (ball.Holder == leadRunner) SpotPassesCaught++;
            leadRunner = null;
        }

        leadMarker.SetActive(leadRunner != null);
        if (leadRunner != null) leadMarker.transform.position = new Vector3(ball.LandingPoint.x, 0.03f, ball.LandingPoint.z);
    }

    // Any pass of ours in the air: the receiver runs to where it comes down, a teammate the player picked included (the team AI
    // runs the ones not in our control). If the player moves them after the throw, with the stick or a tap to move, the run is
    // called off and they're the player's to move. A stick already held when PASS went doesn't count until it is let go.
    // Taking control clears any spot an athlete was walking to, so the spot is sent again whenever control comes to them.
    void UpdateReceiverRun() {
        bool flying = match.IsPlaying && ball.CurrentState == NetballBall.State.InFlight && !ball.ShotInFlight
            && ball.Receiver != null && ball.Receiver.side == humanSide;
        var receiver = flying ? ball.Receiver : null;
        bool stickHeld = input.Move.sqrMagnitude > 0.04f;
        if (receiver != runReceiver) {
            runReceiver = receiver;
            runSentFor = null;
            runCancelled = false;
            runStickArmed = !stickHeld;
        }
        if (receiver == null || runCancelled) return;
        if (current != receiver) {
            runSentFor = null;
            return;
        }

        if (!stickHeld) runStickArmed = true;
        else if (runStickArmed) {
            runCancelled = true;
            match.ClearMoveTarget(receiver.id);
            return;
        }
        if (runSentFor == receiver) return;
        runSentFor = receiver;
        match.SetMoveTarget(receiver.id, NetballRules.ClampToRole(receiver.role, receiver.side, receiver.Position, ball.LandingPoint));
    }

    void ClearThrowSpot() {
        hasThrowSpot = false;
        throwHolder = null;
        throwMarker.SetActive(false);
    }

    // PASS let go: a spot aimed while it was held gets the ball. Otherwise it's the pick or the best option.
    void ThrowOnRelease() {
        var holder = ball.Holder;
        bool toSpot = hasThrowSpot && holder != null && holder == throwHolder && holder.side == humanSide;
        Vector3 spot = throwSpot;
        ClearThrowSpot();

        if (toSpot) {
            var runner = SpotRunner(holder);
            if (match.TryPassToSpot(holder.id, spot, runner != null ? runner.id : -1)) leadThrown = true;
        }
        else TryPass();
    }

    // Soft markers on the ground: the throw spot picked with a tap, and where a pass into space will come down
    void BuildMarkers() {
        throwMarker = BuildSpotMarker("Throw Spot", new Color(1f, 0.85f, 0.25f), 1.8f);
        leadMarker = BuildSpotMarker("Pass Landing Spot", new Color(1f, 0.85f, 0.25f), 1.8f);
    }

    // =========================================================
    //  PASS LINE
    //  While one of ours has the ball and a teammate is picked, a line on the court joins them, so the player sees who PASS
    //  throws to and whether it's on: green when the lane is clear, amber when a defender is in the lane or on the
    //  receiver, red when the pass can't be made (out of range, or against the court rules)
    // =========================================================

    public enum PassLane { None, Open, Risky, Blocked }
    public PassLane PassLaneState { get; private set; }

    const float LaneDefenderGap = 1.1f;      // a defender this close to the line is in the lane
    const float ReceiverDefenderGap = 1.2f;  // a defender this close to the receiver is on them
    // The lane is judged for the HUD and the tutorial (OPEN, MARKED, NO PASS). Nothing is drawn on the court
    void UpdatePassLine() {
        var holder = ball.Holder;
        var pick = targetAthlete;
        bool judge = match.IsPlaying && !shotFocus && !hasThrowSpot && holder != null && holder.side == humanSide
            && pick != null && pick != holder && !pick.outOfPlay;
        PassLaneState = judge ? JudgeLane(holder, pick) : PassLane.None;
    }

    PassLane JudgeLane(NetballPlayer holder, NetballPlayer pick) {
        if (!PickCanStandAt(pick, pick.Position)) return PassLane.Blocked;
        var other = match.BrainOf(humanSide == TeamSide.Red ? TeamSide.Green : TeamSide.Red);
        Vector3 a = holder.Position, b = pick.Position;
        a.y = b.y = 0f;
        Vector3 ab = b - a;
        float len2 = ab.sqrMagnitude;
        foreach (var o in other.players) {
            Vector3 p = o.Position;
            p.y = 0f;
            if (Vector3.Distance(p, b) < ReceiverDefenderGap) return PassLane.Risky;
            float t = len2 > 0f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2) : 0f;
            // Only the stretch between them: a defender right beside the carrier isn't in the lane
            if (t > 0.1f && t < 0.95f && Vector3.Distance(p, a + ab * t) < LaneDefenderGap) return PassLane.Risky;
        }
        return PassLane.Open;
    }

    // A soft glowing target flat on the court, hidden until a spot is set: a bright ring that fades out at its edges, a faint
    // fill and a small centre dot, with no hard outline. Drawn like the team markers (Sprites/Default, just above the court)
    static Texture2D spotTexture;

    public static GameObject BuildSpotMarker(string name, Color colour, float size) {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = name;
        Object.Destroy(go.GetComponent<Collider>());
        go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        go.transform.localScale = new Vector3(size, size, 1f);

        var renderer = go.GetComponent<MeshRenderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        var material = new Material(Shader.Find("Sprites/Default"));
        material.mainTexture = SpotTexture();
        material.color = colour;
        material.renderQueue = 2990;
        renderer.sharedMaterial = material;
        go.AddComponent<SpotPulse>();
        go.SetActive(false);
        return go;
    }

    static Texture2D SpotTexture() {
        if (spotTexture != null) return spotTexture;
        const int n = 128;
        spotTexture = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Spot Marker" };
        var pixels = new Color32[n * n];
        for (int y = 0; y < n; y++) {
            for (int x = 0; x < n; x++) {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float ring = Mathf.Exp(-Mathf.Pow((r - 0.72f) / 0.07f, 2f));        // the bright ring
                float glow = Mathf.Exp(-Mathf.Pow((r - 0.72f) / 0.2f, 2f)) * 0.35f; // its soft halo
                float fill = r < 0.72f ? 0.12f : 0f;                                 // a faint inside
                float dot = Mathf.Exp(-Mathf.Pow(r / 0.09f, 2f)) * 0.9f;             // the centre
                float a = Mathf.Clamp01(Mathf.Max(ring, glow) + fill + dot) * Mathf.Clamp01((1f - r) * 6f);
                pixels[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }
        spotTexture.SetPixels32(pixels);
        spotTexture.Apply();
        return spotTexture;
    }

    static Material MarkerMaterial(Color colour) {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        var material = new Material(shader);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", colour);
        if (material.HasProperty("_Color")) material.SetColor("_Color", colour);
        return material;
    }

    // Only the athlete in possession passes. With a pick, the pass goes to the pick, and only if they are where a pass to
    // them is legal and in range. With no pick, the match picks the best option, looking toward where the passer is moving
    // or facing.
    void TryPass() {
        var holder = ball.Holder;
        if (holder == null || holder.side != humanSide) return;
        leadThrown = false;

        // A spot picked on the court gets the ball, for the pick to run onto if there is one
        if (hasThrowSpot && holder == throwHolder) {
            Vector3 spot = throwSpot;
            var runner = SpotRunner(holder);
            ClearThrowSpot();
            if (match.TryPassToSpot(holder.id, spot, runner != null ? runner.id : -1)) leadThrown = true;
            return;
        }

        Vector3 aim = holder.Velocity.sqrMagnitude > 0.5f ? holder.Velocity : holder.transform.forward;
        if (targetAthlete == null) {
            match.TryPass(holder.id, -1, aim);
        } else if (targetAthlete == holder) {
            match.Notice("PICK A TEAMMATE TO PASS TO");
        } else if (PickCanStandAt(targetAthlete, targetAthlete.Position)) {
            match.TryPass(holder.id, targetAthlete.id, aim);
        } else {
            match.Notice(WhyNotPassable(targetAthlete));
        }
    }

    // SHOOT: starts the aim, or fires if the aim is already on
    void ShootPressed() {
        if (ball.ThrowPending) return;   // the last shot is still leaving the hand
        if (shotFocus) {
            FireShot();
            return;
        }

        var holder = ball.Holder;
        if (holder == null || holder.side != humanSide) return;
        if (!CanShoot) {
            match.Notice(match.WhyNoShot(holder));
            return;
        }
        EnterShotFocus(holder);
    }

    // The curve that shows where a shot will go while it is being aimed
    void BuildShotCurve() {
        var go = new GameObject("Shot Curve");
        shotCurve = go.AddComponent<LineRenderer>();
        shotCurve.useWorldSpace = true;
        shotCurve.positionCount = ArcPoints + DropPoints;
        shotCurve.startWidth = 0.08f;
        shotCurve.endWidth = 0.08f;
        shotCurve.material = MarkerMaterial(new Color(1f, 0.95f, 0.4f));
        go.SetActive(false);
    }

    void EnterShotFocus(NetballPlayer shooter) {
        shotFocus = true;
        shotShooter = shooter;
        shotAim = (shooter.Position.z < 0f ? -1f : 1f) * DefaultAimSide;
        shotAimY = NetballRules.HoopHeight;
        aimStartedAt = Time.time;

        var cam = ShotCamera;
        if (cam != null) cam.SetShotView(true, shooter.Position, NetballRules.Hoop(shooter.side));
        shotCurve.gameObject.SetActive(true);
    }

    // Leaves the aim. keepShotView leaves the camera on the shot, for FireShot to hold or put back
    void ExitShotFocus(bool keepShotView = false) {
        shotFocus = false;
        shotShooter = null;

        var cam = ShotCamera;
        if (cam != null && !keepShotView) cam.SetShotView(false, Vector3.zero, Vector3.zero);
        shotCurve.gameObject.SetActive(false);
    }

    // While aiming, the shooter stays put and faces the net, the move stick swings the aim, and the curve follows it.
    // The aim ends by itself if the ball leaves the shooter or the match stops
    void UpdateShotFocus() {
        var shooter = shotShooter;
        if (!match.IsPlaying || shooter == null || ball.Holder != shooter) {
            ExitShotFocus();
            return;
        }

        ReadAimDrag();
        shotAim = Mathf.Clamp(shotAim + input.Move.x * AimAcross() * AimSpeed * Time.deltaTime, -NetballMatch.AimLimit, NetballMatch.AimLimit);
        shotAimY = Mathf.Clamp(shotAimY + input.Move.y * AimSpeed * Time.deltaTime,
            NetballRules.HoopHeight - NetballMatch.AimHeightRange, NetballRules.HoopHeight + NetballMatch.AimHeightRange);
        shooter.LookAt(NetballRules.Hoop(shooter.side), 0.2f);
        DrawShotCurve(shooter);
    }

    // A drag or swipe that starts off the buttons turns the aim, with a touch or with the mouse. The seat's input reads the drag
    void ReadAimDrag() {
        Vector2 drag = input.ReadAimDrag();
        shotAim += drag.x * AimAcross() / Screen.width * AimSwipeMetres;
        shotAimY += drag.y / Screen.height * AimSwipeMetres;
    }

    // Right on the screen, as a way across the goal: the shot view looks from a different side at each end, and the teams
    // change ends every quarter, so the stick and swipes follow the view and not a fixed direction
    float AimAcross() {
        var cam = ShotCamera;
        return cam != null ? cam.ShotRightAlongZ : 1f;
    }

    // The full path of the shot, drawn with the same arc the ball flies: from the hands, through the ring, and down to the court
    // beneath it (on easy, see below)
    void DrawShotCurve(NetballPlayer shooter) {
        Vector3 start = NetballBall.HandOf(shooter);
        Vector3 end = AimPoint(shooter) + new Vector3(0f, 0f, AimSway(shooter));
        float arc = NetballBall.ShotArcFor(shotAimY);   // up/down on the aim throws higher or flatter
        for (int i = 0; i < ArcPoints; i++) {
            float t = i / (float)(ArcPoints - 1);
            Vector3 p = Vector3.Lerp(start, end, t);
            p.y += arc * 4f * t * (1f - t);
            shotCurve.SetPosition(i, p);
        }
        // On easy the line runs down to the court beneath the ring, which shows where the shot ends. On normal and hard it stops
        // at the ring, so the drop is left to the player
        bool groundLine = GameSession.Ensure().Settings.difficultyLevel == 0;
        for (int j = 0; j < DropPoints; j++) {
            float f = j / (float)(DropPoints - 1);
            float y = groundLine ? end.y * (1f - f) : end.y;
            shotCurve.SetPosition(ArcPoints + j, new Vector3(end.x, y, end.z));
        }
    }

    // The point on the goal the aim is set to: across the ring, level with it. Up and down sets the loft (see DrawShotCurve)
    Vector3 AimPoint(NetballPlayer shooter) {
        Vector3 hoop = NetballRules.Hoop(shooter.side);
        return new Vector3(hoop.x, NetballRules.HoopHeight, Mathf.Clamp(shotAim, -NetballMatch.AimLimit, NetballMatch.AimLimit));
    }

    // The aim's sway across the goal, in metres: a slow drift side to side that the curve shows, so the shot can be let go as
    // it crosses the ring. Bigger for a less accurate shooter, a longer shot, a higher loft, and a defender close in front
    // (the same sizes the old random spread had). No dice: it follows the clock from when the aim started
    float AimSway(NetballPlayer shooter) {
        Vector3 hoop = NetballRules.Hoop(shooter.side);
        float dist = NetballRules.Flat(shooter.Position, hoop);
        float loft = NetballBall.ShotLoft(shotAimY);
        float amp = Mathf.Max(0.02f, (1.1f - shooter.Accuracy) * NetballMatch.AimSpread * (0.8f + dist / 15f) * Mathf.Lerp(0.8f, 1.4f, loft));
        float near = 99f;
        foreach (var p in match.BrainOf(humanSide == TeamSide.Red ? TeamSide.Green : TeamSide.Red).players) near = Mathf.Min(near, NetballRules.Flat(p.Position, shooter.Position));
        amp *= Mathf.Lerp(1.4f, 1f, Mathf.Clamp01((near - 0.9f) / 1.2f));
        float t = Time.time - aimStartedAt;
        return amp * (0.75f * Mathf.Sin(t * 3.8f + shooter.id) + 0.25f * Mathf.Sin(t * 6.1f + shooter.id * 2f));
    }

    // FIRE: the shot goes at the aim point as it is now, sway and all, and the clock runs again
    void FireShot() {
        var shooter = shotShooter;
        float aim = shooter != null ? Mathf.Clamp(shotAim + AimSway(shooter), -NetballMatch.AimLimit, NetballMatch.AimLimit) : shotAim;
        float aimY = shotAimY;
        ExitShotFocus(keepShotView: true);
        bool fired = shooter != null && match.TryShoot(shooter.id, aim, aimY);

        // The view of a shot that went stays up until the ball falls. One that didn't goes back to following the play
        var cam = ShotCamera;
        if (cam == null) return;
        if (fired) cam.HoldShot(shooter);
        else cam.SetShotView(false, Vector3.zero, Vector3.zero);
    }

    // The athlete of ours who can reach the ball best. The one being controlled goes first if they can reach it
    // cleanOnly: only an athlete with the ball inside their clean reach (one whose CATCH takes it). A clean take comes first,
    // the athlete in control first among equals
    NetballPlayer InterceptorFor(bool cleanOnly = false) {
        NetballPlayer best = null;
        bool bestClean = false;
        float bestChance = -1f;
        foreach (var p in match.BrainOf(humanSide).players) {
            if (!ball.CanIntercept(p)) continue;
            var plan = NetballIntercept.Best(p, ball.Position);
            float chance = plan.chance + (p == current ? 0.5f : 0f);
            if ((plan.clean && !bestClean) || (plan.clean == bestClean && chance > bestChance)) {
                best = p;
                bestClean = plan.clean;
                bestChance = chance;
            }
        }
        return cleanOnly && !bestClean ? null : best;
    }

    // CATCH, or BLOCK when an opponent is about to shoot. A CATCH pressed a moment early waits for the ball to come into reach
    void CatchPressed() {
        if (BlockMode) {
            // The jump goes the moment BLOCK is pressed: timing it against the shooter's wind-up is the skill
            TryBlock();
            return;
        }
        // Pressed as they wind up the pass: it goes with the throw
        if (TheirWindUp) {
            earlyCatch = true;
            return;
        }
        // A clean take now goes now. Otherwise the press waits a moment for the ball to come into clean reach
        if (InterceptorFor(true) == null) {
            if (ball.IsLive) catchBufferUntil = Time.time + CatchBufferSeconds;
            RunIntoPass();
            return;
        }
        TryCatch();
    }

    // CATCH during the other side's pass, with the ball not yet in reach: the defender in control runs to the first point
    // of its flight they can get to before the ball does, and the press waits there for it. The catch itself is still made
    // only inside their reach. Dec 2026 (Josh: "spoon feed players"). A new push of the stick takes the run over; one already
    // held when CATCH was pressed doesn't count until it is let go
    void RunIntoPass() {
        if (!CutPoint(0.1f, out Vector3 at, out float t)) return;
        cutRunner = current;
        cutFlightId = ball.FlightId;
        if (input.Move.sqrMagnitude > 0.01f) stickWaitRelease = true;
        match.SetMoveTarget(current.id, at);
        catchBufferUntil = Time.time + t + CatchBufferSeconds;
    }

    // The first point of their pass the defender in control can be at before the ball, and when the ball gets there. late:
    // how far behind the ball they may be and still try
    bool CutPoint(float late, out Vector3 at, out float t) {
        at = Vector3.zero;
        t = 0f;
        if (!TheirPass || current == null || current.side != humanSide || current.outOfPlay) return false;
        float reachUp = current.StandReach + current.Jump * 1.5f;   // as high as a jump intercept goes (NetballIntercept)
        float left = ball.FlightTimeLeft;
        for (t = 0.05f; t <= left + 0.001f; t += 0.05f) {
            at = ball.PointIn(t);
            if (at.y > reachUp) continue;
            at.y = 0f;
            if (!NetballRules.IsAllowed(current.role, current.side, at)) continue;
            float run = Mathf.Max(0f, NetballRules.Flat(current.Position, at) - current.Reach * 0.6f);
            if (run / current.maxSpeed <= t + late) return true;
        }
        return false;
    }

    // Whether the defender in control could cut off the pass being wound up: CATCH lights up this much before it is thrown, so
    // there is time to see the light and press
    const float EarlyLight = 0.7f;
    bool earlyCatch;
    bool WindUpCut() {
        var from = ball.Holder;
        var to = ball.PassWindUpTo;
        if (current == null || current.side != humanSide || current.outOfPlay) return false;
        float release = from.ThrowReleaseIn(true);
        if (release > EarlyLight) return false;
        float flight = NetballBall.FlatPassTime(from.Position, to.Position);
        for (float f = 0.2f; f <= 0.9f; f += 0.1f) {
            Vector3 at = Vector3.Lerp(from.Position, to.Position, f);
            if (!NetballRules.IsAllowed(current.role, current.side, at)) continue;
            float run = Mathf.Max(0f, NetballRules.Flat(current.Position, at) - current.Reach * 0.6f);
            if (run / current.maxSpeed <= f * flight) return true;
        }
        return false;
    }

    // The run into a pass ends with the flight: caught, landed or knocked away
    void UpdateCutRun() {
        if (earlyCatch && !TheirWindUp) {
            earlyCatch = false;
            if (TheirPass) CatchPressed();
        }
        if (cutRunner == null) return;
        if (ball.CurrentState == NetballBall.State.InFlight && ball.FlightId == cutFlightId && match.IsPlaying) return;
        if (current == cutRunner) match.ClearMoveTarget(cutRunner.id);
        stickWaitRelease = false;
        cutRunner = null;
        cutFlightId = -1;
        catchBufferUntil = 0f;
    }

    void UpdateCatchBuffer() {
        if (catchBufferUntil <= 0f) return;
        if (!ball.IsLive || !match.IsPlaying) {
            catchBufferUntil = 0f;
            return;
        }
        if (InterceptorFor(true) != null) {
            catchBufferUntil = 0f;
            TryCatch();
        }
        else if (Time.time >= catchBufferUntil) {
            catchBufferUntil = 0f;
            // Never came into clean reach: a grab at the fingertips (a miss), or nothing near at all
            if (InterceptorFor() != null) TryCatch();
            else match.Notice("OUT OF REACH");
        }
    }

    // CATCH: the attempt is made by whichever of our athletes can reach the ball best
    void TryCatch() {
        var interceptor = InterceptorFor();
        if (interceptor == null) return;
        bool caught = match.TryCatch(interceptor.id);
        if (caught) InterceptsWon++;
        if (!match.IsClientView) match.Notice(caught ? "INTERCEPTED" : "MISSED");
    }

    // Balls won with the CATCH button this match (the tutorial's interception practice counts them)
    public int InterceptsWon { get; private set; }

    // BLOCK: the athlete in control jumps with both arms up. The 0.9 m (rule 16.1) is built in: the ball space keeps the
    // blocker far enough away, so the block always goes up
    void TryBlock() {
        var blocker = current;
        var shooter = BlockShooter;
        if (blocker == null || shooter == null) return;
        match.TryBlock(blocker.id);
    }

    // Screen directions turned into court directions, using the camera's view
    static Vector3 MoveDirection(Vector2 input) {
        Vector3 forward = Vector3.forward;
        Vector3 right = Vector3.right;
        Camera cam = Camera.main;
        if (cam != null) {
            forward = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            right = Vector3.ProjectOnPlane(cam.transform.right, Vector3.up).normalized;
        }
        return Vector3.ClampMagnitude(right * input.x + forward * input.y, 1f);
    }
}
