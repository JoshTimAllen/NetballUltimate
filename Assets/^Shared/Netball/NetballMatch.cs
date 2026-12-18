using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// Match rules and flow: the clock and quarters, scoring, restarts (centre pass, throw-in, free pass, penalty pass), the
// three-second rule, shot blocks and full time. Seats act on the match through commands that name players by
// id (SetMoveInput, TryPass, TryShoot, TryCatch, TryBlock), so the same commands can come from a local seat or, later, over
// a network. The match reads no device input and draws every random number from one seeded generator, so a match can be
// replayed from its settings.
//
// Restarts can play as cut-scenes: the line-up before the match, a goal, the break between quarters, and the players
// walking back to their places for the centre pass. The quarter clock is stopped for every restart and cut-scene, and a
// cut-scene can be skipped (SkipCutscene), which puts everyone straight on their spots.
[DefaultExecutionOrder(-100)]
public class NetballMatch : MonoBehaviour {
    public enum Phase { Playing, Restart, FullTime }
    public enum RestartKind { CentrePass, ThrowIn, FreePass, PenaltyPass }
    public enum Cutscene { None, LineUp, Goal, QuarterBreak, Return }

    // How far (metres) a player in possession may move from where they stopped with the ball: a pivot on the landing
    // foot, not a step. Further than this is a footwork violation.
    public const float PivotRadius = 0.6f;

    [Header("Clock")]
    public float quarterLength = 120f;     // seconds per quarter. Set from the menu settings when the match is configured
    public int quarterCount = 4;
    public float quarterBreak = 4f;

    [Header("Restarts")]
    public float restartDelay = 3f;        // whistle countdown for a free pass or penalty pass
    public float throwInDelay = 2f;

    [Header("Three Second Rule")]
    public float threeSecondLimit = 3f;    // pass or shoot within 3 seconds of getting the ball (rules 11.4 and 9.6b)
    public float threeSecondGrace = 0.25f; // a moment's leeway before the violation is called
    public const float AIShotSetupSeconds = 1.6f; // how long a bot lines up a shot when the brain doesn't say (see ChooseShot)
    public bool ThreeSecondRule { get; private set; } = true;   // off: the ball can be held as long as you like

    // Aiming a shot: how far across the goal it can be aimed, how close a landing must be to the centre to go in, and how far
    // a shot can stray before accuracy and distance are counted
    public const float AimLimit = 0.6f;
    public const float AimHeightRange = 0.8f;    // how far above or below the ring a shot can be aimed (metres)
    public const float RingHeightWindow = 0.25f; // how far above or below the ring a landing can be and still go in
    public const float RingScoreRadius = 0.2f;
    public const float AimSpread = 1.2f;   // the aim's sway for accuracy and distance (NetballController.AimSway)

    // Cut-scene lengths (seconds)
    public const float LineUpSeconds = 10.5f;
    public const float GoalSeconds = 2.8f;
    const float ReturnMinSeconds = 1.5f;     // the walk back always shows for at least this long
    const float ReturnMaxSeconds = 8f;       // anyone not in place by then is put there
    const float CentrePassCountdown = 1.6f;  // after the players are set, the whistle
    const float FreePassCountdown = 1.2f;
    const float InPlace = 0.35f;             // metres from a spot that counts as standing on it

    public Phase CurrentPhase { get; private set; } = Phase.Restart;
    public int Quarter { get; private set; } = 1;
    public float QuarterTimeLeft { get; private set; }
    public int RedScore { get; private set; }
    public int GreenScore { get; private set; }
    public string RestartTitle { get; private set; } = "";
    public float RestartTimeLeft { get; private set; }

    // The cut-scene playing now, how long it has been on, and who it is about (the scorer of a goal)
    public Cutscene CurrentCutscene { get; private set; } = Cutscene.None;
    public float CutsceneTime { get; private set; }
    public NetballPlayer CutsceneSubject { get; private set; }
    public RestartKind CurrentRestartKind { get { return restartKind; } }
    // The side taking the coming centre pass (for the captions), and the side with the next one after that
    public TeamSide CentrePassSide { get; private set; }

    // Athletes hold the pose they are in (the line-up faces the camera) instead of turning to watch the ball
    public bool HoldPoses { get { return CurrentCutscene == Cutscene.LineUp; } }

    // The side of the court the line-up faces (where the camera is). Set when the match is built
    [HideInInspector] public float lineUpTowardZ = -1f;

    public bool IsPlaying { get { return CurrentPhase == Phase.Playing; } }

    // The player holding the ball right now, if anyone
    public NetballPlayer BallHolder { get { return ball != null ? ball.Holder : null; } }

    // The ball itself, for the athletes' hands to reach for
    public NetballBall Ball { get { return ball; } }

    // Every player in the match, ordered by id (red 0-6, green 7-13)
    public IReadOnlyList<NetballPlayer> Players { get { return players; } }

    // The match's random numbers, seeded from the settings so the same seed plays out the same way
    public System.Random Rng { get; private set; } = new System.Random(1);

    // The match's clock: the game time and this frame's step. Set at the start of each frame, before the match, the ball,
    // the players and the AI run, so the sim reads these instead of Time. A server can set them from its own tick
    public float Now { get; private set; }
    public float Dt { get; private set; }

    // Networking. The host runs the match and sends its state. A client's match is a view of it: it takes the state from
    // the host, and its commands go to the host instead of running here
    public NetballNet Net { get; set; }
    public bool IsClientView { get { return Net != null && Net.IsClient; } }

    // The tutorial: the quarter clock stands still while a step is being learned, and the player's side takes the first
    // centre pass so there is a ball to practise with
    public bool ClockHeld { get; set; }
    public TeamSide? FirstCentrePass { get; set; }

    // True from a centre pass until the first pass after it
    public bool CentrePassPending { get { return centrePassPending; } }

    // Whether a rule is on in this match (the Match Rules screen can switch some off)
    public bool Rule(MatchRule rule) {
        return MatchSettings.RuleOn(rulesOff, rule);
    }
    int rulesOff;

    // The player taking a free pass, who may pass but not shoot (rule 6.3), until the ball leaves their hands
    public NetballPlayer FreePassTaker { get { return freePassTaker; } }

    // One-off call-outs for the HUD (text, colour)
    public event Action<string, Color> Flash;
    // A free pass was given away: who by, and the rule's call-out. Only where the match is refereed (offline, or the host)
    public event Action<NetballPlayer, string> FreePassGiven;
    // Sound effects: whistles, goals, violations, full time, and the ball's passes, shots and catches
    public event Action<NetballSfx> Sfx;
    // An AI player has chosen to shoot: the shooter, and the goal. The camera shows the shot while it is set up
    public event Action<NetballPlayer, Vector3> ShotTaken;

    NetballBall ball;
    NetballTeamBrain red;
    NetballTeamBrain green;
    readonly List<NetballPlayer> players = new List<NetballPlayer>();

    float statsTimer;
    RestartKind restartKind;
    bool centrePassPending;   // the first pass after a centre pass must go to the centre third
    TeamSide nextCentrePass;  // centre passes alternate between the teams (rule 8.1)

    // Who takes the first centre pass: a fresh coin toss every time a match starts, a restart included. It is not taken from
    // the match seed, because a restart keeps the seed (same opponents) and would give the same toss every time. Only the
    // host or an offline match calls Begin; a guest is sent the host's centre pass with the rest of the match state.
    static TeamSide CoinToss() {
        return UnityEngine.Random.value < 0.5f ? TeamSide.Red : TeamSide.Green;
    }
    NetballPlayer restartTaker;
    Vector3 restartSpot;
    float restartWait;        // seconds the restart has waited for its taker to get to the spot
    readonly Dictionary<NetballPlayer, Vector3> restartTargets = new Dictionary<NetballPlayer, Vector3>();
    NetballPlayer freePassTaker;
    NetballPlayer penaltyInfringer;
    int goalLineThird = 2;    // a throw-in from the goal line must go into this third (rule 6.12). 2 is none

    // Takes the settings chosen in the menu. Call before Setup.
    public void Configure(MatchSettings settings) {
        ConfigureGame(settings.game);
        quarterLength = settings.QuarterSeconds;
        quarterCount = settings.QuarterCount;
        Rng = new System.Random(settings.seed);
        ThreeSecondRule = settings.threeSecondRule;
        rulesOff = settings.rulesOff;
        threeSecondGrace = 0.25f;   // the rulebook allows none. The scene may still hold the old, longer grace
    }

    // The room's game settings: the pass / shoot time and the restart whistle. A guest takes them again when the host starts
    // over from the lobby with new ones
    public void ConfigureGame(GameSettings game) {
        threeSecondLimit = game.PassShootSeconds;
        restartDelay = game.WhistleSeconds;
    }

    public void Setup(NetballBall ball, NetballTeamBrain red, NetballTeamBrain green) {
        this.ball = ball;
        this.red = red;
        this.green = green;
        NetballRules.EndsSwapped = false;

        players.Clear();
        players.AddRange(red.players);
        players.AddRange(green.players);
        players.Sort((a, b) => a.id.CompareTo(b.id));

        ball.Setup(this);
        ball.GoalScored += OnGoalScored;
        ball.WentOutOfCourt += OnWentOutOfCourt;
        ball.ShotReleased += OnShotReleased;
        ball.Effect += RaiseSfx;
    }

    void OnDestroy() {
        if (ball != null) {
            ball.GoalScored -= OnGoalScored;
            ball.WentOutOfCourt -= OnWentOutOfCourt;
            ball.ShotReleased -= OnShotReleased;
            ball.Effect -= RaiseSfx;
        }
        NetballRules.EndsSwapped = false;
    }

    // The match starts with the teams lined up across the middle, then a centre pass to the side that won the toss
    // It also starts a match over (an online host's RESTART or a rematch from the lobby), so the score and counts go back to 0
    public void Begin() {
        if (InDrill) LeaveDrill();
        Quarter = 1;
        QuarterTimeLeft = quarterLength;
        timeSignalled = false;
        whistleBlown = false;
        extensionTaker = null;
        RedScore = 0;
        GreenScore = 0;
        statsTimer = 0f;
        pendingShooter = null;
        freePassTaker = null;
        ReleaseInfringer();
        ball.ResetStats();
        NetballRules.EndsSwapped = false;
        nextCentrePass = FirstCentrePass ?? CoinToss();

        Vector3 facing = new Vector3(0f, 0f, lineUpTowardZ * 20f);
        foreach (var p in players) p.SnapTo(NetballRules.LineUpSpot(p.side, p.role, lineUpTowardZ), facing);

        StartCentrePass(Cutscene.LineUp);
    }

    // =========================================================
    //  DRILLS
    //  The tutorial teaches one thing at a time with only the players it needs. A drill puts those on their spots, takes
    //  everyone else off the court, and plays with no restarts: a goal, a ball out of court or a rule call stops it
    //  (DrillStopped), and the tutorial sets it up again. EndDrill starts the real match, from 0 - 0.
    //  The practice tool (PracticeTool) is one long drill that the player sets up themselves.
    // =========================================================

    public struct DrillSpot {
        public TeamSide side;
        public PlayerRole role;
        public Vector3 at;
        public DrillSpot(TeamSide side, PlayerRole role, Vector3 at) {
            this.side = side;
            this.role = role;
            this.at = at;
        }
    }

    public bool InDrill { get; private set; }
    public bool DrillStopped { get; private set; }

    // The first spot's player has the ball, or with ballOut nobody has: it lies off the court
    public void StageDrill(bool ballOut, params DrillSpot[] spots) {
        InDrill = true;
        DrillStopped = false;
        CurrentPhase = Phase.Playing;
        CurrentCutscene = Cutscene.None;
        RestartTitle = "";
        restartTargets.Clear();
        pendingShooter = null;
        freePassTaker = null;
        centrePassPending = false;
        goalLineThird = 2;
        looseFor = 0f;
        ReleaseInfringer();
        ball.Place(new Vector3(0f, 0f, NetballRules.SidelineZ + 1.5f));

        NetballPlayer first = null;
        foreach (var p in players) {
            int at = System.Array.FindIndex(spots, s => s.side == p.side && s.role == p.role);
            p.SetOnCourt(at >= 0);
            if (at < 0) continue;
            p.SnapTo(spots[at].at, spots[at].at + Vector3.right * NetballRules.AttackDir(p.side));
            if (at == 0) first = p;
        }
        if (!ballOut && first != null) ball.HoldBy(first);
    }

    // The practice tool changes a drill while it is on: a player comes on or goes off, the ball goes to someone, and the
    // three second rule is switched
    public void PutOnCourt(NetballPlayer p, Vector3 at) {
        if (!InDrill || p.OnCourt) return;
        p.SetOnCourt(true);
        p.SnapTo(at, at + Vector3.right * NetballRules.AttackDir(p.side));
    }

    public void TakeOffCourt(NetballPlayer p) {
        if (InDrill && p.OnCourt) p.SetOnCourt(false);
    }

    public void GiveBall(NetballPlayer p) {
        if (!InDrill || !p.OnCourt) return;
        DrillStopped = false;
        pendingShooter = null;
        freePassTaker = null;
        looseFor = 0f;
        ball.Place(p.Position);   // drops any pass or shot under way
        ball.HoldBy(p);
    }

    public void SetThreeSecondRule(bool on) {
        ThreeSecondRule = on;
    }

    public void EndDrill() {
        if (!InDrill) return;
        LeaveDrill();
        Begin();
    }

    void LeaveDrill() {
        InDrill = false;
        DrillStopped = false;
        foreach (var p in players) p.SetOnCourt(true);
    }

    public NetballTeamBrain BrainOf(TeamSide side) {
        return side == TeamSide.Red ? red : green;
    }

    public NetballPlayer PlayerById(int id) {
        foreach (var p in players) {
            if (p.id == id) return p;
        }
        return null;
    }

    public string ScoreLine() {
        return $"{TeamName(TeamSide.Red)} {RedScore} - {GreenScore} {TeamName(TeamSide.Green)}";
    }

    // What each side is called in this match: a country, a custom team's name, or RED and GREEN
    static string redName = "RED", greenName = "GREEN";

    public static void SetTeamNames(string red, string green) {
        redName = string.IsNullOrEmpty(red) ? "RED" : red.ToUpperInvariant();
        greenName = string.IsNullOrEmpty(green) || green.ToUpperInvariant() == redName ? (redName == "GREEN" ? "AWAY" : "GREEN") : green.ToUpperInvariant();
    }

    public static string TeamName(TeamSide side) {
        return side == TeamSide.Red ? redName : greenName;
    }

    public void Notice(string message) {
        Announce(message, Color.white);
    }

    // Random numbers for the match, from its own generator
    public float RandomValue() {
        return (float)Rng.NextDouble();
    }

    public float RandomRange(float min, float max) {
        return min + (max - min) * RandomValue();
    }

    // =========================================================
    //  NETWORK STATE
    //  The host writes the match as it is into every snapshot, twenty times a second. A client reads it into its view, in
    //  the same order.
    // =========================================================

    public void WriteState(BinaryWriter w) {
        w.Write((byte)CurrentPhase);
        w.Write(Quarter);
        w.Write(QuarterTimeLeft);
        w.Write(RedScore);
        w.Write(GreenScore);
        w.Write(RestartTitle);
        w.Write(RestartTimeLeft);
        w.Write(centrePassPending);
        w.Write((byte)CurrentCutscene);
        w.Write(CutsceneTime);
        w.Write(CutsceneSubject != null ? CutsceneSubject.id : -1);
        w.Write((byte)restartKind);
        w.Write((byte)CentrePassSide);
        w.Write(freePassTaker != null ? freePassTaker.id : -1);
        ball.WriteState(w);
        w.Write((byte)players.Count);
        foreach (var p in players) p.WriteState(w);
    }

    public void ReadState(BinaryReader r) {
        CurrentPhase = (Phase)r.ReadByte();
        Quarter = r.ReadInt32();
        QuarterTimeLeft = r.ReadSingle();
        RedScore = r.ReadInt32();
        GreenScore = r.ReadInt32();
        RestartTitle = r.ReadString();
        RestartTimeLeft = r.ReadSingle();
        centrePassPending = r.ReadBoolean();
        // A cut-scene is switched on or off by the host. This device plays it on its own clock, with its own camera
        var cutscene = (Cutscene)r.ReadByte();
        float cutsceneTime = r.ReadSingle();
        if (cutscene != CurrentCutscene) {
            CurrentCutscene = cutscene;
            CutsceneTime = cutsceneTime;
        }
        CutsceneSubject = PlayerById(r.ReadInt32());
        restartKind = (RestartKind)r.ReadByte();
        CentrePassSide = (TeamSide)r.ReadByte();
        freePassTaker = PlayerById(r.ReadInt32());
        // The teams change ends every quarter, so the ends follow from the quarter
        NetballRules.EndsSwapped = Rule(MatchRule.ChangeEnds) && Quarter % 2 == 0;
        ball.ReadState(r, this);
        r.ReadByte();   // the player count, which is always the same on both devices
        foreach (var p in players) p.ReadState(r);
    }

    // A notice from the host, shown on this device. It isn't sent on.
    public void ShowRemoteNotice(string message, Color colour) {
        Flash?.Invoke(message, colour);
    }

    public void PlaySfxFromHost(NetballSfx sfx) {
        Sfx?.Invoke(sfx);
    }

    public void ShowRemoteAIShot(int shooterId, Vector3 goal) {
        var shooter = PlayerById(shooterId);
        if (shooter != null) ShotTaken?.Invoke(shooter, goal);
    }

    // A summary every so often, so the way the game plays can be judged from the log
    void LogStats() {
        Debug.Log($"[Netball stats] passes {ball.passes}, catches {ball.catches}, interceptions {ball.interceptions}, "
            + $"shots {ball.shots} ({ball.shotsScored} in, {ball.blocks} blocked), loose landings {ball.drops}, out of court {ball.outs}, "
            + $"CATCH presses {ball.catchPresses} (won {ball.assistedCatches}), {ScoreLine()}");
    }

    // Every announcement is also written to the console, so a match can be followed from the log
    void Announce(string message, Color colour) {
        Debug.Log("[Netball " + Quarter + "Q " + QuarterTimeLeft.ToString("0") + "s] " + message);
        Flash?.Invoke(message, colour);
        if (Net != null && Net.IsHost) Net.SendNotice(message, colour);
    }

    void RaiseSfx(NetballSfx sfx) {
        Sfx?.Invoke(sfx);
        if (Net != null && Net.IsHost) Net.SendSfx(sfx);
    }

    // Where a player should stand during a restart
    public Vector3 RestartPositionOf(NetballPlayer p) {
        return restartTargets.TryGetValue(p, out Vector3 spot) ? spot : p.Position;
    }

    // Online, back in the lobby after a match: the match waits at its line-up until the host starts it over
    public bool Held { get; set; }

    void Update() {
        Now = Time.time;
        Dt = Time.deltaTime;
        if (ball == null || Held) return;   // not set up yet, or waiting behind the lobby
        if (IsClientView) {
            // A client's match takes the rules and the score from the host, and plays cut-scenes on its own clock. On a LAN
            // the guest runs its own team, so its AI moves the teammates here
            if (CurrentCutscene != Cutscene.None) CutsceneTime += Dt;
            if (IsPlaying) TickTeamsRunHere();
            return;
        }

        switch (CurrentPhase) {
            case Phase.Playing:
                UpdatePlaying();
                break;
            case Phase.Restart:
                UpdateRestart();
                break;
        }
    }

    // =========================================================
    //  COMMANDS
    //  Seats (the human or the AI) act through these, naming players by id. Nothing here reads device input.
    // =========================================================

    // Walking input for a player. Ignored outside play. On a guest's device it names the athlete the guest drives. A LAN
    // guest moves that athlete here; otherwise the input goes to the host
    public void SetMoveInput(int playerId, Vector3 direction) {
        var p = PlayerById(playerId);
        if (IsClientView) {
            Net.NoteControlled(playerId);
            if (p == null || !p.OwnedHere) {
                Net.SendMove(playerId, direction);
                return;
            }
        }
        if (p != null) p.SetInput(IsPlaying && !p.outOfPlay ? direction : Vector3.zero);
    }

    // Walks a player to a spot (tap to move, or back into the passing area). A guest's athlete is walked by the host,
    // unless the guest's own device moves it
    public void SetMoveTarget(int playerId, Vector3 point) {
        var p = PlayerById(playerId);
        if (p == null) return;
        if (IsClientView && !p.OwnedHere) {
            Net.SendMoveTarget(playerId, point, false);
            return;
        }
        p.MoveTo(point);
    }

    public void ClearMoveTarget(int playerId) {
        var p = PlayerById(playerId);
        if (p == null) return;
        if (IsClientView && !p.OwnedHere) {
            Net.SendMoveTarget(playerId, Vector3.zero, true);
            return;
        }
        p.StopMoving();
    }

    // A pass from one player to another. A target of -1 lets the team choose the best option, looking toward 'aim'.
    public bool TryPass(int fromId, int toId, Vector3 aim) {
        var from = PlayerById(fromId);
        if (from == null || !IsPlaying || ball.Holder != from) return false;
        if (IsClientView && !from.OwnedHere) {
            Net.SendPass(fromId, toId, aim);
            return true;
        }

        NetballPlayer to = toId >= 0 ? PlayerById(toId) : BrainOf(from.side).BestPassTarget(from, aim);
        if (to == null) {
            Notice("NO LEGAL PASS");
            return false;
        }
        return PassBy(from, to, BrainOf(from.side).StyleFor(from, to));
    }

    // A pass into space: thrown to a spot on the court for a teammate to run onto (see LeadPassFor). The teammate is the
    // receiver, so they run for it, and so does the defender marking them. receiverId picks who runs (the player's pick);
    // -1 lets the nearest teammate who may go there take it.
    public bool TryPassToSpot(int fromId, Vector3 spot, int receiverId = -1) {
        var from = PlayerById(fromId);
        if (from == null || !IsPlaying || ball.Holder != from || ball.ThrowPending) return false;
        if (IsClientView && !from.OwnedHere) {
            Net.SendPassToSpot(fromId, spot, receiverId);
            return true;
        }

        var chosen = receiverId >= 0 ? PlayerById(receiverId) : null;
        if (!LeadPassFor(from, spot, out NetballPlayer receiver, out Vector3 landing, chosen)) {
            Notice("NO LEGAL PASS THERE");
            return false;
        }
        PassReleased();

        ball.PassTo(from, landing, receiver);
        from.FaceTowards(landing);
        return true;
    }

    public const float LeadPassRange = 15f;   // a pass into space goes at most this far

    // A bot's pass into space for a teammate on a lead. Says nothing if it can't be made (the brain checks first)
    public bool LeadPassBy(NetballPlayer from, NetballPlayer to, Vector3 spot) {
        if (IsClientView || from == null || to == null || !IsPlaying || ball.Holder != from || ball.ThrowPending) return false;
        if (!LeadPassFor(from, spot, out NetballPlayer receiver, out Vector3 landing, to)) return false;
        PassReleased();
        ball.PassTo(from, landing, receiver);
        from.FaceTowards(landing);
        return true;
    }

    // Where a pass into space aimed at 'tap' goes, and who runs onto it. The spot is pulled into range and onto the court,
    // then each teammate's nearest legal point to it is tried: the one who can get closest to where the ball was aimed goes,
    // and if two can both get there, the nearer of them. A spot the pass rules refuse (over a third, say) doesn't count.
    public bool LeadPassFor(NetballPlayer from, Vector3 tap, out NetballPlayer receiver, out Vector3 spot, NetballPlayer only = null) {
        receiver = null;
        spot = Vector3.zero;
        if (from == null) return false;

        Vector3 offset = tap - from.Position;
        offset.y = 0f;
        if (offset.magnitude > LeadPassRange) tap = from.Position + offset.normalized * LeadPassRange;
        tap = NetballRules.ClampToCourt(tap);
        tap.y = 0f;

        float best = float.MaxValue;
        foreach (var p in BrainOf(from.side).players) {
            if (p == from || p.outOfPlay) continue;
            if (only != null && p != only) continue;   // the player's pick runs for it, if they picked someone
            Vector3 legal = NetballRules.NearestLegal(p.role, p.side, tap);
            if (!IsLegalPass(from.Position, legal)) continue;
            if (NetballRules.Flat(from.Position, legal) < NetballPlayer.BallSpace + 0.3f) continue;
            float cost = NetballRules.Flat(legal, tap) * 3f + NetballRules.Flat(p.Position, legal);
            if (cost >= best) continue;
            best = cost;
            receiver = p;
            spot = legal;
        }
        return receiver != null;
    }

    // A shot at the goal, aimed across it (aimZ metres to one side of the centre). Only from inside the goal circle.
    public bool TryShoot(int shooterId, float aimZ, float aimY) {
        var shooter = PlayerById(shooterId);
        if (shooter == null || !IsPlaying || ball.Holder != shooter) return false;

        if (!MayShoot(shooter)) {
            Notice(WhyNoShot(shooter));
            return false;
        }
        if (IsClientView && !shooter.OwnedHere) {
            Net.SendShoot(shooterId, aimZ, aimY);
            return true;
        }
        return ShootAt(shooter, aimZ, aimY);
    }

    // CATCH: a press that protects the ball from steals. See NetballBall.RequestCatch
    public bool TryCatch(int playerId) {
        var p = PlayerById(playerId);
        if (p == null) return false;
        if (IsClientView && !p.OwnedHere) {
            // The host makes the attempt. Here, it counts as made if the athlete could try
            Net.SendCatch(playerId);
            return ball.CanIntercept(p);
        }
        return ball.RequestCatch(p);
    }

    // BLOCK: the athlete jumps with both arms up to get a hand to a shot. Timed well, as the ball leaves the shooter's hands,
    // it knocks the shot away. See OnShotReleased
    public bool TryBlock(int playerId) {
        var p = PlayerById(playerId);
        if (p == null || !IsPlaying || p.outOfPlay || ball.Holder == p) return false;
        if (IsClientView && !p.OwnedHere) {
            Net.SendBlock(playerId);
            return true;
        }
        var shooter = ball.Holder != null ? ball.Holder : ball.ShotShooter;
        bool jumped = p.StartBlock();
        // The blocker goes up facing the shooter, with the arms over the ball
        if (jumped && shooter != null) p.LookAt(shooter.Position, NetballPlayer.BlockSeconds);
        // A person's jump just after the release still gets there if the ball hasn't reached their hands yet
        if (jumped && !IsClientView && ball.ShotInFlight && ball.ShotShooter != null && ball.ShotShooter.side != p.side
            && PersonBlocking(p)) {
            float flown = ball.FlightDuration - ball.FlightTimeLeft;
            string missed = BlockMiss(p, flown, p.BlockTime);
            if (missed == null) BlockShot(ball.ShotShooter, p);
            else Notice("BLOCK MISSED - " + missed);
        }
        return jumped;
    }

    // Skips the cut-scene playing now: everyone is put straight on their spot and the restart goes on. Returns false when
    // this device can't skip it (a client: the host runs the restart), so the caller can just cut its own camera away
    public bool SkipCutscene() {
        if (IsClientView || CurrentPhase != Phase.Restart || CurrentCutscene == Cutscene.None) return false;
        if (CurrentCutscene == Cutscene.Goal || CurrentCutscene == Cutscene.LineUp) ball.Place(restartSpot);
        foreach (var kv in restartTargets) kv.Key.SnapTo(kv.Value, FacePointFor(kv.Key));
        EndCutscene();
        RestartTimeLeft = Mathf.Min(RestartTimeLeft, 1.2f);
        return true;
    }

    // Whether a pass from one point to another is allowed: not over both transverse lines (rule 12.3), into the centre third
    // after a centre pass (rule 8.14), into the goal third after a throw-in from the goal line (rule 6.12), and long enough
    // for a defender to have a chance at it (rule 12.1). The reason is for the notice when it isn't
    public bool IsLegalPass(Vector3 from, Vector3 to, out string reason) {
        reason = null;
        if (Rule(MatchRule.OverAThird) && NetballRules.CrossesBothTransverseLines(from, to)) reason = "A PASS CAN'T CROSS BOTH TRANSVERSE LINES";
        else if (Rule(MatchRule.CentrePassThird) && centrePassPending && !NetballRules.InCentreThird(to)) reason = "CENTRE PASS: GO OVER THE TRANSVERSE LINE FIRST";
        else if (goalLineThird != 2 && NetballRules.ThirdOf(to) != goalLineThird) reason = "THROW-IN FROM THE GOAL LINE STAYS IN THIS THIRD";
        // The short pass rule (12.1) is built in: teammates are kept out of the 0.9 m ball space (NetballPlayer.BallSpace),
        // so a pass is never refused for being too short
        return reason == null;
    }

    public bool IsLegalPass(Vector3 from, Vector3 to) {
        return IsLegalPass(from, to, out _);
    }

    // Only the goal shooter or goal attack, in the goal circle, and not from a free pass
    public bool MayShoot(NetballPlayer p) {
        if (p == null || (p.role != PlayerRole.GS && p.role != PlayerRole.GA)) return false;
        if (p == freePassTaker && Rule(MatchRule.NoShotFromFreePass)) return false;
        return NetballRules.InAttackCircle(p.side, p.Position);
    }

    public string WhyNoShot(NetballPlayer p) {
        if (p.role != PlayerRole.GS && p.role != PlayerRole.GA) return "ONLY GS AND GA CAN SHOOT";
        if (p == freePassTaker && Rule(MatchRule.NoShotFromFreePass)) return "NO SHOT FROM A FREE PASS - PASS IT";
        return "GET INTO THE GOAL CIRCLE TO SHOOT";
    }

    public bool PassBy(NetballPlayer from, NetballPlayer to, NetballBall.PassStyle style = NetballBall.PassStyle.Chest) {
        if (CurrentPhase != Phase.Playing || ball.Holder != from || to == null || to == from || ball.ThrowPending) return false;

        if (!IsLegalPass(from.Position, to.Position, out string why)) {
            Notice(why);
            return false;
        }
        if (centrePassPending) Debug.Log($"[Netball] first pass after the centre pass goes to {to.role} at x {to.Position.x:0.0}");
        PassReleased();
        ball.Pass(from, to, style);
        from.FaceTowards(to.Position);
        return true;
    }

    // A pass is on its way: the centre pass, a goal-line throw-in, a free pass and a penalty pass are all taken
    // Host: a pass the guest's device threw has left the hands
    public void NotePassReleased() {
        PassReleased();
    }

    void PassReleased() {
        centrePassPending = false;
        goalLineThird = 2;
        freePassTaker = null;
        ReleaseInfringer();
    }

    // How long the athlete with the ball may keep it (rule 11.4, and rule 9.6b for a shooter)
    public float HoldLimitFor(NetballPlayer holder) {
        return threeSecondLimit;
    }

    // Shot blocks have no dice roll: the ball is blocked only if a defender's hands are where it passes, when it passes
    const float BlockRange = 2.3f;       // a defender further along the shot than this is too far off to reach it
    const float BallRadius = 0.11f;

    // A shot has left the shooter's hands. A defender in the air blocks it if, when the ball reaches their hands, it is no
    // higher than their hands are at that moment of the jump. So it comes down to the jump's timing (the hands are highest
    // BlockPeakSeconds in), the defender's height and jump, how close they are, and whether they are on the line of the
    // shot. A shooter beats the block by finding space, an angle round the defender, or a defender who jumped early.
    void OnShotReleased(NetballPlayer shooter) {
        if (IsClientView) return;   // the host is the referee
        ReleaseInfringer();
        freePassTaker = null;

        NetballPlayer blocker = null;
        float firstAt = float.MaxValue;
        string missed = null;   // why a person's jump didn't block it, so they can learn the timing
        foreach (var p in players) {
            if (p.side == shooter.side || !p.IsBlocking) continue;
            string why = BlockMiss(p, 0f, p.BlockTime);
            if (why != null) {
                if (PersonBlocking(p)) missed = why;
                continue;
            }
            ball.FlightLine(p.Position, out float along, out float _, out float _);
            if (along < firstAt) {
                firstAt = along;
                blocker = p;
            }
        }
        if (blocker != null) BlockShot(shooter, blocker);
        else if (missed != null) Notice("BLOCK MISSED - " + missed);
    }

    // Whether a defender in a block jump gets a hand to the shot in the air, or why not. flown: seconds since the release.
    // A bot's hands must be as high as the ball where they meet it, so a high loft beats any bot. A person's jump is judged on
    // timing and position only: in front of the shot, near enough, with the arms up as the ball gets there. Dec 2026 (Josh:
    // blocks almost never worked, because bots loft over a close defender, out of any jump's reach)
    const float PersonBlockFrom = 0.03f, PersonBlockUntil = 0.88f;   // the part of the 0.9 s jump with the arms up
    const float PersonBlockSpan = 1.6f;                             // a person's hands cover this much more to the side
    string BlockMiss(NetballPlayer p, float flown, float blockTime) {
        bool person = PersonBlocking(p);
        ball.FlightLine(p.Position, out float along, out float side, out float length);
        float span = p.BlockHandSpan * (person ? PersonBlockSpan : 1f);
        if (along <= 0f || along > BlockRange || side > span) return "OFF THE LINE";   // behind the shooter, or off the line
        float meet = Mathf.Max(0.2f, along - p.BlockArmForward);
        if (meet >= length) return "OFF THE LINE";
        float arrives = ball.FlightDuration * meet / length - flown;
        if (arrives < 0f) return "TOO LATE";   // the ball is already past
        float into = blockTime + arrives;    // how far into the jump the hands are when the ball gets there
        if (person) {
            if (into < PersonBlockFrom) return "TOO LATE";
            if (into > PersonBlockUntil) return "TOO EARLY";
            return null;
        }
        float ballAt = ball.HeightAtFlatDistance(meet);
        if (ballAt <= p.BlockHandHeight(into) + BallRadius) return null;
        float best = p.BlockHandHeight(NetballPlayer.BlockPeakSeconds) + BallRadius;
        return ballAt > best ? "SHOT TOO HIGH" : into < NetballPlayer.BlockPeakSeconds ? "TOO LATE" : "TOO EARLY";
    }

    // Whether a BLOCK pressed right now by this person's athlete would get a hand to the shot: they stand in its way, and it
    // is just leaving the shooter's hands. The BLOCK button lights up on it (NetballController.PressNow)
    const float BlockLead = 0.7f;   // seconds before the release from which a jump still has the arms up as the ball comes
    public bool BlockWouldWork(NetballPlayer p, NetballPlayer shooter) {
        if (p == null || shooter == null || p.IsBlocking) return false;
        // The light goes out a little before it is too late, so a press on its last frame still counts
        if (ball.ShotInFlight) return BlockMiss(p, ball.FlightDuration - ball.FlightTimeLeft, -0.06f) == null;
        if (ball.ShotWindUp != shooter) return false;
        Vector3 line = Flat(NetballRules.Hoop(shooter.side) - shooter.Position).normalized;
        Vector3 rel = Flat(p.Position - shooter.Position);
        float along = Vector3.Dot(rel, line);
        if (along <= 0f || along > BlockRange || (rel - line * along).magnitude > p.BlockHandSpan * PersonBlockSpan) return false;
        return shooter.ThrowReleaseIn(true) <= BlockLead;
    }

    // A person is jumping: the athlete they control here, or a LAN guest's on the host
    static bool PersonBlocking(NetballPlayer p) {
        return p.isControlled || p.DrivenRemotely;
    }

    // Shot defence on the way down. A defender still in the air from a late block who touches the ball as it drops to the
    // ring interferes with the shot (rule 9.7): a penalty pass, though a goal still stands. Returns true when play has stopped
    bool UpdateShotDefence() {
        if (!ball.ShotInFlight || ball.ShotShooter == null || ball.ShotProgress <= 0.55f) return false;
        var shooter = ball.ShotShooter;

        foreach (var p in players) {
            if (p.side == shooter.side || !p.IsBlocking) continue;
            // The hands where they are in the jump right now, close enough to the ball and as high as it
            if (NetballRules.Flat(p.Position, ball.Position) > p.Reach + 0.5f) continue;
            if (ball.Position.y > p.BlockHandHeight(p.BlockTime) + BallRadius) continue;
            if (!ball.TryDefend(p, true)) continue;
            return FoulOnShot(shooter, p);
        }
        return false;
    }

    // A block: the shot is knocked off course. It can't go in, and the ball is loose near the blocker. It goes back past the
    // blocker, off to the side the hands met it on: no dice
    void BlockShot(NetballPlayer shooter, NetballPlayer blocker) {
        Vector3 away = Flat(blocker.Position - shooter.Position);
        if (away.sqrMagnitude < 0.01f) away = Vector3.forward;
        away.Normalize();
        Vector3 across = new Vector3(away.z, 0f, -away.x);
        Vector3 flight = Flat(ball.LandingPoint - shooter.Position);
        float sideOf = flight.sqrMagnitude > 0.01f ? Vector3.Dot(Flat(blocker.Position - shooter.Position), new Vector3(flight.z, 0f, -flight.x).normalized) : 0f;

        Vector3 landing = blocker.Position + away * 1.6f - across * Mathf.Clamp(sideOf * 2f, -1.2f, 1.2f);
        ball.blocks++;
        // It comes down where the shooters and keepers can play it. Right under the post, the court's zones let nobody stand
        ball.Deflect(blocker, NetballRules.NearestLegal(PlayerRole.GS, shooter.side, NetballRules.ClampToCourt(landing)));
        Announce("BLOCKED BY " + TeamName(blocker.side) + " " + blocker.role, new Color(0.55f, 0.85f, 1f));
    }

    // Touching the shot on the way down. If the shot would have gone in, the goal stands. Otherwise it's a penalty pass to the
    // attacking team, from where the ball was touched.
    bool FoulOnShot(NetballPlayer shooter, NetballPlayer defender) {
        if (ball.ShotWouldScore) {
            Notice("INTERFERENCE WITH THE SHOT - THE GOAL STANDS");
            return false;
        }
        RaiseSfx(NetballSfx.Violation);
        PenaltyPass(defender, shooter, NetballRules.ClampToCourt(ball.Position), "TOUCHED THE SHOT COMING DOWN");
        return true;
    }

    // Aimed across the goal (aimZ), thrown flat or lofted (aimY, see NetballBall.ShotLoft). The shot is aimed at the ring, and
    // only goes in if it lands level with it and inside it. A higher loft is harder to block but less accurate.
    bool ShootAt(NetballPlayer shooter, float aimZ, float aimY) {
        Vector3 hoop = NetballRules.Hoop(shooter.side);
        float dist = NetballRules.Flat(shooter.Position, hoop);
        float loft = NetballBall.ShotLoft(aimY);
        Vector3 aim = new Vector3(hoop.x, NetballRules.HoopHeight, Mathf.Clamp(aimZ, -AimLimit, AimLimit));

        // No dice: the shot lands where it was aimed. Accuracy, distance and loft make the aim sway while it is lined up
        // (NetballController.AimSway), so letting go at the right moment is the skill
        Vector3 landing = aim;

        bool scores = NetballRules.Flat(landing, hoop) <= RingScoreRadius
            && Mathf.Abs(landing.y - NetballRules.HoopHeight) <= RingHeightWindow;

        shooter.FaceTowards(hoop);
        ball.ShootAt(shooter, landing, scores, NetballBall.ShotArcFor(aimY));
        return true;
    }

    // A bot's shot. Whether it goes in depends on the distance and the shooter's accuracy. A miss is aimed at the rim, so it
    // comes back off the ring as a rebound
    public bool ShootBy(NetballPlayer shooter) {
        if (CurrentPhase != Phase.Playing || ball.Holder != shooter || ball.ThrowPending) return false;
        if (!MayShoot(shooter)) return false;

        Vector3 hoop = NetballRules.Hoop(shooter.side);
        float dist = NetballRules.Flat(shooter.Position, hoop);
        bool scores = RandomValue() < ShotChance(dist) * shooter.Accuracy * (NearestOpponentInFront(shooter) < 1.6f ? 0.9f : 1f);

        Vector3 landing = hoop;
        if (!scores) {
            float angle = RandomRange(0f, Mathf.PI * 2f);
            float off = RandomRange(0.24f, 0.45f);
            landing += new Vector3(Mathf.Cos(angle) * off, RandomRange(-0.05f, 0.15f), Mathf.Sin(angle) * off);
        }

        // A bot lofts it over a defender close in front, and keeps it flatter (and more accurate) when free
        float loft = NearestOpponentInFront(shooter) < 1.6f ? RandomRange(0.65f, 0.95f) : RandomRange(0.35f, 0.6f);
        shooter.FaceTowards(hoop);
        ball.ShootAt(shooter, landing, scores, NetballBall.ArcForLoft(loft));
        return true;
    }

    // A bot has chosen to shoot. It lines the shot up for AIShotSetupSeconds, with the shot on the camera, so a defender can
    // get set for the block. Then the shot goes (see UpdatePendingShot). Returns false if the shot can't be chosen.
    // setupSeconds: how long the line-up takes (the brain makes it quicker on harder difficulties); 0 for the default
    public bool ChooseShot(NetballPlayer shooter, float setupSeconds = 0f) {
        if (CurrentPhase != Phase.Playing || ball.Holder != shooter || pendingShooter != null || ball.ThrowPending) return false;
        if (!MayShoot(shooter)) return false;

        pendingShooter = shooter;
        pendingShotAt = Now + (setupSeconds > 0f ? setupSeconds : AIShotSetupSeconds) * RandomRange(0.85f, 1.1f);
        ShotTaken?.Invoke(shooter, NetballRules.Hoop(shooter.side));
        if (Net != null && Net.IsHost) Net.SendAIShot(shooter.id, NetballRules.Hoop(shooter.side));
        return true;
    }

    public bool AIShotPending { get { return pendingShooter != null; } }

    // The bot lining up a shot right now, if any
    public NetballPlayer PendingShooter { get { return pendingShooter; } }

    // The bot's shot goes once its set-up time is up. If it has lost the ball, or play has stopped, the shot is dropped
    void UpdatePendingShot() {
        if (pendingShooter == null) return;
        if (CurrentPhase != Phase.Playing || ball.Holder != pendingShooter) {
            pendingShooter = null;
            return;
        }
        pendingShooter.LookAt(NetballRules.Hoop(pendingShooter.side), 0.2f);   // the shooter faces the net while setting up
        if (Now < pendingShotAt) return;

        var shooter = pendingShooter;
        pendingShooter = null;
        ShootBy(shooter);
    }

    NetballPlayer pendingShooter;
    float pendingShotAt;

    // How close the nearest opponent is between this shooter and the post (a long way when nobody is)
    float NearestOpponentInFront(NetballPlayer shooter) {
        Vector3 toHoop = Flat(NetballRules.Hoop(shooter.side) - shooter.Position).normalized;
        float best = 99f;
        foreach (var p in players) {
            if (p.side == shooter.side) continue;
            Vector3 rel = Flat(p.Position - shooter.Position);
            if (Vector3.Dot(rel, toHoop) < 0.2f) continue;
            best = Mathf.Min(best, rel.magnitude);
        }
        return best;
    }

    public static float ShotChance(float dist) {
        return Mathf.Clamp(0.97f - 0.055f * dist, 0.3f, 0.95f);
    }

    // =========================================================
    //  PLAY
    // =========================================================

    void UpdatePlaying() {
        if (DrillStopped) return;   // waiting for the tutorial to set the drill up again
        TickClock();
        if (UpdateEndOfPeriod()) return;

        UpdatePendingShot();

        statsTimer += Dt;
        if (statsTimer >= 20f) {
            statsTimer = 0f;
            LogStats();
        }

        if (UpdateDeadLooseBall()) return;

        var holder = ball.Holder;
        if (holder != null && ThreeSecondRule && ball.HoldTime > HoldLimitFor(holder) + threeSecondGrace) {
            FreePass(holder, holder.Position, "HELD OVER 3 SECONDS");
            return;
        }

        // Footwork: a player in possession gets one turn or step. Once their foot is down again they may not move until the ball
        // has gone, and they may never step on from the spot they stopped at
        if (holder != null && Rule(MatchRule.Footwork) && ball.AnchorLocked && !ball.ThrowPending
            && (holder.OneStep.Again || NetballRules.Flat(holder.Position, ball.HoldAnchor) > PivotRadius)) {
            FreePass(holder, ball.HoldAnchor, "STEPPED WITH THE BALL");
            return;
        }

        if (UpdateShotDefence()) return;

        TickTeamsRunHere();
    }

    // Each team's AI runs on the device that moves the team: the host's, or on a LAN the guest's for the guest's team
    void TickTeamsRunHere() {
        if (RunsHere(red)) red.Tick();
        if (RunsHere(green)) green.Tick();
    }

    static bool RunsHere(NetballTeamBrain brain) {
        return brain.players.Count > 0 && !brain.players[0].DrivenRemotely;
    }

    // A safety net: a loose ball nobody has picked up for a while (somewhere no player can get to it) is given to the
    // team that didn't touch it last, as a throw-in where it lies, so play never stalls. The log says where it was, so the
    // cause can be found
    const float LooseBallLimit = 4f;
    float looseFor;

    bool UpdateDeadLooseBall() {
        if (ball.CurrentState != NetballBall.State.Loose) {
            looseFor = 0f;
            return false;
        }
        looseFor += Dt;
        if (looseFor < LooseBallLimit) return false;
        looseFor = 0f;

        Vector3 spot = NetballRules.ClampToCourt(ball.Position);
        TeamSide side = NetballRules.Opponent(ball.LastTouchSide);
        string near = "";
        foreach (var p in players) {
            float d = NetballRules.Flat(p.Position, ball.Position);
            if (d < 3f) near += $" {p.side} {p.role} {d:0.0}m{(NetballRules.IsAllowed(p.role, p.side, ball.Position) ? "" : " (not allowed)")}";
        }
        Debug.LogWarning($"[Netball] loose ball not picked up for {LooseBallLimit}s at {ball.Position}, near:{near}");
        Announce("BALL NOT PLAYED - THROW-IN TO " + TeamName(side), Color.white);
        // Taken from the nearest spot the taker may stand on, not where nobody could reach
        var taker = NearestAllowed(side, spot);
        spot = NetballRules.NearestLegal(taker.role, side, spot);
        StartRestart(taker, spot, RestartKind.ThrowIn, TeamName(side) + "'S BALL - THROW-IN", throwInDelay);
        return true;
    }

    // =========================================================
    //  EVENTS FROM THE BALL
    // =========================================================

    void OnGoalScored(TeamSide scorer) {
        if (IsClientView) return;   // the host is the referee
        if (CurrentPhase != Phase.Playing) return;

        if (scorer == TeamSide.Red) RedScore++;
        else GreenScore++;

        RaiseSfx(NetballSfx.Goal);
        Announce("GOAL " + TeamName(scorer) + "!", new Color(1f, 0.85f, 0.2f));

        var shooter = ball.LastThrower;
        if (QuarterTimeLeft <= 0f) {
            EndQuarter();
            return;
        }
        // Centre passes alternate, whoever scored (rule 8.1). With that rule off, the team scored against restarts
        if (!Rule(MatchRule.CentrePassTurns)) nextCentrePass = NetballRules.Opponent(scorer);
        StartCentrePass(Cutscene.Goal);
        CutsceneSubject = shooter;
    }

    void OnWentOutOfCourt(Vector3 spot, TeamSide lastTouch) {
        if (IsClientView) return;   // the host is the referee
        if (CurrentPhase != Phase.Playing) return;
        if (QuarterTimeLeft <= 0f) {
            EndQuarter();
            return;
        }

        // The opposing team to the last touch takes the throw-in, in line with where the ball went out (rule 15.1). Over a
        // goal line, the throw-in must go into that goal third (rule 6.12)
        TeamSide throwingSide = NetballRules.Opponent(lastTouch);
        Vector3 edge = NetballRules.ClampToCourt(spot);
        bool goalLine = Mathf.Abs(spot.x) > NetballRules.GoalLineX && Mathf.Abs(spot.z) <= NetballRules.SidelineZ;
        NetballPlayer taker = NearestAllowed(throwingSide, edge);
        Debug.Log($"[Netball] ball out of court, {TeamName(throwingSide)} throw-in at {edge}");
        Announce("OUT OF COURT - THROW-IN TO " + TeamName(throwingSide), Color.white);
        StartRestart(taker, edge, RestartKind.ThrowIn, TeamName(throwingSide) + "'S BALL - THROW-IN", throwInDelay);
        if (goalLine) goalLineThird = NetballRules.ThirdOf(edge);
    }

    // A minor infringement (held ball, footwork, offside and the like): a free pass to the other team where it happened
    // (rule 6.1). The player taking it may not shoot (rule 6.3). The call-out says what happened in plain words, and the
    // banner whose ball it is
    void FreePass(NetballPlayer infringer, Vector3 spot, string why) {
        TeamSide other = NetballRules.Opponent(infringer.side);
        spot = NetballRules.ClampToCourt(spot);
        NetballPlayer taker = NearestAllowed(other, spot);

        FreePassGiven?.Invoke(infringer, why);
        RaiseSfx(NetballSfx.Violation);
        Announce(why + " - FREE PASS TO " + TeamName(other), new Color(1f, 0.35f, 0.35f));
        StartRestart(taker, spot, RestartKind.FreePass, TeamName(other) + "'S BALL - FREE PASS", FreePassCountdown);
        freePassTaker = taker;
    }

    // A major infringement (obstruction, contact): a penalty pass to the team it was against. The infringer stands out of
    // play beside the taker until the ball is released (rule 6.4). In the goal circle a goal shooter or goal attack may shoot
    void PenaltyPass(NetballPlayer infringer, NetballPlayer against, Vector3 spot, string why) {
        TeamSide other = against != null ? against.side : NetballRules.Opponent(infringer.side);
        spot = NetballRules.ClampToCourt(spot);
        NetballPlayer taker = against != null && NetballRules.IsAllowed(against.role, other, spot) ? against : NearestAllowed(other, spot);

        Announce(why + " - PENALTY PASS TO " + TeamName(other), new Color(1f, 0.35f, 0.35f));
        StartRestart(taker, spot, RestartKind.PenaltyPass, TeamName(other) + "'S BALL - PENALTY PASS", FreePassCountdown, Cutscene.None, infringer);
    }

    void ReleaseInfringer() {
        if (penaltyInfringer == null) return;
        penaltyInfringer.outOfPlay = false;
        penaltyInfringer = null;
    }

    // =========================================================
    //  THE END OF A PERIOD (World Netball rules 2024)
    //  The clock running out is the timekeeper's signal; the umpire's whistle, a moment later, ends the period (rule 4.6b).
    //  A shot that left the hands before the whistle is played out and counts if it goes in (rule 9.2). A penalty pass in
    //  the attacking goal circle awarded before the whistle is taken in extended time, and so is one for interference with a
    //  shot at the end (rules 2.3, 6.6, 9.2a), with any shot from it played out. Nothing else is extended: a free pass, a
    //  throw-in or a penalty pass anywhere else isn't taken. A centre pass still in the Centre's hands at the whistle is
    //  ruled not taken (rule 8.7), so that team takes the next one.
    // =========================================================

    const float WhistleDelay = 0.3f;   // the umpire blows on the timekeeper's signal, after a human moment's reaction
    bool timeSignalled;                // the clock has run out; the whistle is coming
    float whistleAt;
    bool whistleBlown;                 // the whistle has gone: only a shot in the air or an extended penalty pass is played out
    NetballPlayer extensionTaker;      // time is extended for this player's penalty pass in the attacking goal circle
    bool restartClockRuns;             // the clock runs during this restart (not the cut-scenes, not a quarter's first centre pass)

    void TickClock() {
        if (ClockHeld || timeSignalled) return;
        QuarterTimeLeft -= Dt;
        if (QuarterTimeLeft > 0f) return;
        QuarterTimeLeft = 0f;
        timeSignalled = true;
        whistleAt = Now + WhistleDelay;
        Announce("TIME", Color.white);
    }

    // After the timekeeper's signal: blows the whistle, plays out what the rules allow, then ends the period. True once the
    // period has ended (the caller stops there)
    bool UpdateEndOfPeriod() {
        if (!timeSignalled || Now < whistleAt) return false;
        if (!whistleBlown) {
            whistleBlown = true;
            RaiseSfx(NetballSfx.Whistle);
            if (ball.ShotInFlight) Announce("THE SHOT IN THE AIR STILL COUNTS", Color.white);
        }
        // A penalty pass in the attacking goal circle waiting to be taken, awarded before the whistle or for interference
        // with the last shot: time is extended for it, and for any further penalty at it
        bool penaltyInCircle = CurrentPhase == Phase.Restart && restartKind == RestartKind.PenaltyPass && restartTaker != null
            && NetballRules.InAttackCircle(restartTaker.side, restartSpot);
        if (penaltyInCircle) {
            if (extensionTaker != restartTaker) Announce("TIME EXTENDED FOR THE PENALTY PASS", Color.white);
            extensionTaker = restartTaker;
            return false;
        }
        if (ball.ShotInFlight) return false;
        // The extended penalty pass is being taken. Once the ball has gone (a pass), the period ends; a shot is played out above
        if (extensionTaker != null && CurrentPhase == Phase.Playing && (ball.Holder == extensionTaker || ball.ThrowPending)) return false;

        EndQuarter();
        return true;
    }

    void EndQuarter() {
        // A centre pass not taken by the whistle is ruled not taken (rule 8.7): the same team takes the next one
        bool centrePassNotTaken = (CurrentPhase == Phase.Restart && restartKind == RestartKind.CentrePass)
            || (CurrentPhase == Phase.Playing && centrePassPending && ball.Holder != null && ball.Holder == restartTaker);
        if (centrePassNotTaken) nextCentrePass = CentrePassSide;
        timeSignalled = false;
        whistleBlown = false;
        extensionTaker = null;
        QuarterTimeLeft = 0f;
        pendingShooter = null;
        if (Quarter >= quarterCount) {
            EndMatch();
            return;
        }

        Quarter++;
        QuarterTimeLeft = quarterLength;
        // The teams change ends after every quarter (rule 2.2)
        bool changeEnds = Rule(MatchRule.ChangeEnds);
        NetballRules.EndsSwapped = changeEnds && Quarter % 2 == 0;
        Announce("END OF QUARTER " + (Quarter - 1) + (changeEnds ? " - TEAMS CHANGE ENDS" : ""), Color.white);
        StartCentrePass(Cutscene.QuarterBreak);
    }

    void EndMatch() {
        CurrentPhase = Phase.FullTime;
        CurrentCutscene = Cutscene.None;
        RestartTitle = "FULL TIME";
        restartTargets.Clear();
        ReleaseInfringer();
        ball.Place(Vector3.zero);

        foreach (var p in players) p.StopMoving();

        LogStats();
        RaiseSfx(NetballSfx.FullTime);
        Announce("FULL TIME", new Color(1f, 0.85f, 0.2f));
        Debug.Log("Full time: " + ScoreLine());
    }

    // =========================================================
    //  RESTARTS
    // =========================================================

    // The next centre pass, taken by the side whose turn it is
    void StartCentrePass(Cutscene cutscene) {
        TeamSide side = nextCentrePass;
        string title = TeamName(side) + "'S TURN - CENTRE PASS";
        nextCentrePass = NetballRules.Opponent(side);
        CentrePassSide = side;
        NetballPlayer taker = BrainOf(side).PlayerFor(PlayerRole.C) ?? BrainOf(side).players[0];
        StartRestart(taker, NetballRules.CentreSpot, RestartKind.CentrePass, title, CentrePassCountdown, cutscene);
    }

    // The ball is placed on the spot and everyone goes to where they must stand until the whistle.
    // Centre pass: everyone goes to their centre pass spot (see NetballRules.CentrePassSpot).
    // Throw-in, free pass and penalty pass: players hold where they are, opponents at least 1 m from the taker, and the
    // infringer of a penalty pass beside the taker, out of play.
    void StartRestart(NetballPlayer taker, Vector3 spot, RestartKind kind, string title, float countdown,
        Cutscene cutscene = Cutscene.None, NetballPlayer infringer = null) {
        if (InDrill) {
            DrillStopped = true;
            return;
        }
        CurrentPhase = Phase.Restart;
        RestartTitle = title;
        RestartTimeLeft = countdown;
        restartTaker = taker;
        restartSpot = spot;
        restartKind = kind;
        restartWait = 0f;
        CurrentCutscene = cutscene;
        CutsceneTime = 0f;
        CutsceneSubject = null;
        restartClockRuns = cutscene != Cutscene.LineUp && cutscene != Cutscene.QuarterBreak;
        pendingShooter = null;
        centrePassPending = false;
        goalLineThird = 2;
        freePassTaker = null;
        ReleaseInfringer();
        // After a goal the ball drops through the net, and goes to the centre once the celebration is over
        if (cutscene != Cutscene.Goal) ball.Place(spot);
        RaiseSfx(NetballSfx.Whistle);

        restartTargets.Clear();
        foreach (var p in players) {
            p.SetInput(Vector3.zero);
            Vector3 target;
            if (p == taker) {
                target = spot;
            }
            else if (kind == RestartKind.CentrePass) {
                target = NetballRules.CentrePassSpot(p.side, p.role, taker.side);
            }
            else {
                target = p.Position;
            }

            if (p != taker && p.side != taker.side) {
                Vector3 away = Flat(target - spot);
                float dist = away.magnitude;
                if (dist < NetballRules.ContactSpace) {
                    Vector3 dir = dist > 0.05f ? away / dist : Vector3.forward;
                    target = spot + dir * NetballRules.ContactSpace;
                }
            }

            restartTargets[p] = p == taker ? target : NetballRules.ClampToRole(p.role, p.side, p.Position, target);
        }

        // The infringer of a penalty pass stands beside the taker, toward the middle of the court, and takes no part
        if (infringer != null) {
            Vector3 side = Flat(-spot);
            side = side.sqrMagnitude > 0.01f ? side.normalized : Vector3.forward;
            Vector3 beside = Vector3.Cross(Vector3.up, side) * 1.1f;
            restartTargets[infringer] = NetballRules.ClampToCourt(spot + beside);
            infringer.outOfPlay = true;
            penaltyInfringer = infringer;
        }
    }

    void UpdateRestart() {
        if (CurrentCutscene != Cutscene.None) {
            UpdateCutscene();
            return;
        }
        // The clock isn't held for a restart in play (a centre pass after a goal, a throw-in, a free or penalty pass), only
        // for the cut-scenes and the centre pass that opens a quarter. So a goal near the end can run the clock out first
        if (restartClockRuns) TickClock();
        if (UpdateEndOfPeriod()) return;

        MoveToRestartSpots(1f);
        if (restartTaker != null) restartTaker.FaceTowards(FacePointFor(restartTaker));

        // The countdown starts once the taker is on the spot (or has had long enough to get there)
        restartWait += Dt;
        bool takerReady = restartTaker == null || NetballRules.Flat(restartTaker.Position, restartSpot) <= InPlace || restartWait > 3f;
        if (!takerReady) return;

        RestartTimeLeft -= Dt;
        if (RestartTimeLeft <= 0f) ResumePlay();
    }

    // The cut-scenes. Everyone keeps walking to their spot, at a pace that suits the moment, and the restart's countdown
    // starts when the cut-scene ends
    void UpdateCutscene() {
        CutsceneTime += Dt;
        switch (CurrentCutscene) {
            case Cutscene.LineUp:
                // The teams stand in their rows for the cameras, then walk out to their places
                if (CutsceneTime >= LineUpSeconds) StartReturn();
                break;

            case Cutscene.Goal:
                // The scorer's teammates in the circle go to congratulate them. Everyone else starts walking back
                foreach (var kv in restartTargets) {
                    var p = kv.Key;
                    if (CutsceneSubject != null && p != CutsceneSubject && p.side == CutsceneSubject.side
                        && NetballRules.Flat(p.Position, CutsceneSubject.Position) < 7f) {
                        p.MoveTo(CutsceneSubject.Position + Flat(p.Position - CutsceneSubject.Position).normalized * 1.1f, 0.5f);
                    }
                    else if (p == CutsceneSubject) {
                        p.StopMoving();
                    }
                    else {
                        p.MoveTo(kv.Value, 0.35f);
                    }
                }
                if (CutsceneTime >= GoalSeconds) {
                    ball.Place(restartSpot);
                    StartReturn();
                }
                break;

            case Cutscene.QuarterBreak:
                // A slow walk to the other end, with the break's length on the clock
                MoveToRestartSpots(0.5f);
                if (CutsceneTime >= quarterBreak) StartReturn();
                break;

            case Cutscene.Return:
                MoveToRestartSpots(0.72f);
                bool allSet = AllInPlace();
                if ((allSet && CutsceneTime >= ReturnMinSeconds) || CutsceneTime >= ReturnMaxSeconds) {
                    foreach (var kv in restartTargets) {
                        if (NetballRules.Flat(kv.Key.Position, kv.Value) > InPlace) kv.Key.SnapTo(kv.Value, FacePointFor(kv.Key));
                    }
                    EndCutscene();
                }
                break;
        }
    }

    void StartReturn() {
        CurrentCutscene = Cutscene.Return;
        CutsceneTime = 0f;
    }

    void EndCutscene() {
        CurrentCutscene = Cutscene.None;
        CutsceneTime = 0f;
        restartWait = 0f;
    }

    void MoveToRestartSpots(float pace) {
        foreach (var kv in restartTargets) {
            // Close enough: stop and face the ball, so the team looks set
            if (NetballRules.Flat(kv.Key.Position, kv.Value) <= InPlace * 0.5f) kv.Key.StopMoving();
            else kv.Key.MoveTo(kv.Value, pace);
        }
    }

    bool AllInPlace() {
        foreach (var kv in restartTargets) {
            if (NetballRules.Flat(kv.Key.Position, kv.Value) > InPlace) return false;
        }
        return true;
    }

    // Where a player looks while waiting for a restart: the taker looks up the court, everyone else at the ball
    Vector3 FacePointFor(NetballPlayer p) {
        if (p == restartTaker) return restartKind == RestartKind.CentrePass ? NetballRules.Hoop(p.side) : NetballRules.CentreSpot;
        return restartSpot;
    }

    // Whistle: the ball goes to the taker and play goes on
    void ResumePlay() {
        CurrentPhase = Phase.Playing;
        CurrentCutscene = Cutscene.None;
        restartTargets.Clear();
        ball.HoldBy(restartTaker);
        centrePassPending = restartKind == RestartKind.CentrePass;
        if (restartKind == RestartKind.FreePass) freePassTaker = restartTaker;
        // A penalty pass's infringer stays out of play until the ball is released (see PassReleased)
        RaiseSfx(NetballSfx.Whistle);
        Announce("PLAY ON", new Color(0.8f, 1f, 0.8f));
    }

    // The nearest player who may stand at the spot, or just the nearest player if nobody may
    NetballPlayer NearestAllowed(TeamSide side, Vector3 spot) {
        NetballPlayer best = null;
        float bestDist = float.MaxValue;
        NetballPlayer fallback = null;
        float fallbackDist = float.MaxValue;

        foreach (var p in BrainOf(side).players) {
            float d = NetballRules.Flat(p.Position, spot);
            if (d < fallbackDist) {
                fallbackDist = d;
                fallback = p;
            }
            if (NetballRules.IsAllowed(p.role, side, spot) && d < bestDist) {
                bestDist = d;
                best = p;
            }
        }
        return best ?? fallback;
    }

    static Vector3 Flat(Vector3 v) {
        return new Vector3(v.x, 0f, v.z);
    }
}
