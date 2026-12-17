using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// The practice tool (PLAY > OFFLINE > PRACTICE): a court the player sets up themselves, with no clock, score to win or pay.
// The PRACTICE button opens a panel that freezes play while things are changed: what to practise, who is on court in each
// team, which athlete plays where, and how the bots behave. While it is open, dragging a player on the court moves them and
// tapping one gives them the ball. PLAY carries on from there. RESET puts everyone back where they were set up.
// It runs as one of the match's drills (NetballMatch.StageDrill), so a goal, a ball out of court or a rule call stops play,
// and everyone is put back after a moment. The panel is "Practice" under the Netball HUD in the Play scene.
public class PracticeTool : MonoBehaviour {
    public enum Preset { Move, Pass, Shoot, Attack, Catch, Block, Defend, Full }

    const float ResetBeat = 1.4f;        // seconds from play stopping to everyone being put back
    const float TurnoverBeat = 1f;       // ...and from the other side winning the ball
    const float LoneShotAfter = 1.2f;    // a bot with nobody to pass to shoots after this long
    const float DragPickShare = 0.08f;   // a player is picked up this near the finger, as a share of the screen height
    const float DragStartShare = 0.015f; // a finger that moves less than this is a tap
    const float PlayerSpace = 0.9f;      // dragged players stay this far apart
    static readonly float[] Levels = { 0.2f, 0.5f, 0.85f };   // as MatchSettings.Difficulty
    static readonly string[] LevelNames = { "EASY", "NORMAL", "HARD" };
    static readonly float[] Speeds = { 1f, 0.5f, 0.25f };
    static readonly string[] SpeedNames = { "NORMAL", "HALF", "QUARTER" };

    NetballGame game;
    NetballMatch match;
    NetballController controller;
    NetballInput input;
    GameSession session;
    NetballCamera rig;
    NetballHUD hud;

    // The set-up: where each player on court starts, and who starts with the ball (nobody in a running practice)
    readonly Dictionary<NetballPlayer, Vector3> spots = new Dictionary<NetballPlayer, Vector3>();
    NetballPlayer starter;
    Preset preset;

    bool open;
    bool still;           // the bots stand and only play a ball that comes to them
    bool resetOnLoss;     // the other side winning the ball starts it again
    int level, speed;
    float resetAt;        // when everyone is put back, or 0
    float lostFor, heldFor, looseFor;
    int lockRole = -1;    // the position the stick stays with, or -1

    // The panel
    GameObject panel;
    readonly GameObject[] presetOn = new GameObject[8];
    readonly Text[] presetLabels = new Text[8];
    readonly GameObject[,] chipOn = new GameObject[2, 7];
    readonly Text[,] chipLabels = new Text[2, 7];
    Text positionText, athleteText, botsText, levelText, ruleText, speedText, lossText, lockText, hintText;
    static readonly Color OnInk = new Color(0.03f, 0.1f, 0.23f), OffInk = Color.white;

    // The athletes who can play for the player's team: the whole roster, and the stand-ins filling empty places
    class Choice {
        public AthleteSnapshot look;
        public float[] stats;
        public int standIn;
        public string name;
    }
    readonly List<Choice> pool = new List<Choice>();
    readonly Choice[] plays = new Choice[7];    // who plays each position now
    readonly Choice[] dressed = new Choice[7];  // whose body each position's player has on
    int swapRole = (int)PlayerRole.C;

    TeamSide Mine { get { return controller.humanSide; } }

    public bool IsOpen { get { return open; } }

    public void Setup(NetballGame game, NetballMatch match, NetballController controller, NetballInput input, Transform canvas, int difficulty) {
        this.game = game;
        this.match = match;
        this.controller = controller;
        this.input = input;
        session = GameSession.Ensure();
        rig = Camera.main != null ? Camera.main.GetComponent<NetballCamera>() : null;
        hud = game.GetComponent<NetballHUD>();
        level = Mathf.Clamp(difficulty, 0, 2);
        match.ClockHeld = true;

        BuildPool();
        Bind(canvas.Find("Netball HUD/Practice"));
        Use(Preset.Pass);
        Open(true);
        session.PauseChanged += OnPause;
    }

    void OnDestroy() {
        if (session != null) session.PauseChanged -= OnPause;
        if (session == null || !session.IsPaused) Time.timeScale = 1f;
    }

    // The pause menu goes over everything, and leaving from it must not leave time standing still
    void OnPause(bool paused) {
        if (paused && open) Open(false);
    }

    // =========================================================
    //  SET-UPS
    // =========================================================

    // A spot on the court seen from the player's side: x metres toward the goal they attack
    Vector3 Spot(float x, float z) {
        return NetballRules.FromTeam(Mine, new Vector2(x, z));
    }

    void Put(TeamSide side, PlayerRole role, float x, float z) {
        spots[PlayerOf(side, role)] = Spot(x, z);
    }

    NetballPlayer PlayerOf(TeamSide side, PlayerRole role) {
        return match.BrainOf(side).PlayerFor(role);
    }

    // Starts one of the ready-made practices. Everything in it can then be changed
    void Use(Preset which) {
        preset = which;
        spots.Clear();
        TeamSide us = Mine, them = NetballRules.Opponent(Mine);
        still = true;
        resetOnLoss = true;
        switch (which) {
            case Preset.Move:
                Put(us, PlayerRole.C, 0f, 0f);
                break;
            case Preset.Pass:
                Put(us, PlayerRole.C, 0f, 0f);
                Put(us, PlayerRole.WA, 4.5f, 3f);
                Put(us, PlayerRole.GA, 4.5f, -3f);
                Put(us, PlayerRole.WD, -4.5f, 2f);
                break;
            case Preset.Shoot:
                Put(us, PlayerRole.GS, 12.4f, 0.8f);
                break;
            case Preset.Attack:
                still = false;
                Put(us, PlayerRole.C, 1f, 0f);
                Put(us, PlayerRole.WA, 6f, 3.5f);
                Put(us, PlayerRole.GA, 6.5f, -3f);
                Put(us, PlayerRole.GS, 12f, -0.7f);
                Put(them, PlayerRole.C, 2.2f, 0.5f);
                Put(them, PlayerRole.WD, 7f, 2.7f);
                Put(them, PlayerRole.GD, 7.6f, -2.3f);
                Put(them, PlayerRole.GK, 13f, -0.4f);
                break;
            case Preset.Catch:
                // Two of theirs pass across the court, and the player is just off the line between them
                Put(them, PlayerRole.C, -4.2f, 1.5f);
                Put(them, PlayerRole.WA, 4.2f, 1.5f);
                Put(us, PlayerRole.C, 0.4f, 0f);
                break;
            case Preset.Block:
                // Their shooter, with the player's keeper between them and the post
                Put(them, PlayerRole.GS, -12f, 1.2f);
                Put(us, PlayerRole.GK, -13.02f, 0.78f);
                break;
            case Preset.Defend:
                still = false;
                Put(them, PlayerRole.C, -1f, 0f);
                Put(them, PlayerRole.WA, -6f, -3.5f);
                Put(them, PlayerRole.GA, -6.5f, 3f);
                Put(them, PlayerRole.GS, -12f, 0.7f);
                Put(us, PlayerRole.C, -2.2f, -0.5f);
                Put(us, PlayerRole.WD, -7f, -2.7f);
                Put(us, PlayerRole.GD, -7.6f, 2.3f);
                Put(us, PlayerRole.GK, -13f, 0.4f);
                break;
            case Preset.Full:
                still = false;
                resetOnLoss = false;
                foreach (var p in match.Players) spots[p] = NetballRules.CentrePassSpot(p.side, p.role, us);
                break;
        }
        bool theirs = which == Preset.Catch || which == Preset.Defend || which == Preset.Block;
        starter = which == Preset.Move ? null
            : PlayerOf(theirs ? them : us, which == Preset.Shoot || which == Preset.Block ? PlayerRole.GS : PlayerRole.C);
        lockRole = -1;
        if (!spots.ContainsKey(PlayerOf(us, (PlayerRole)swapRole))) swapRole = NextOnCourt(swapRole);
        ResetCourt();
        Refresh();
    }

    // Everyone back where they were set up, with the ball where it started
    public void ResetCourt() {
        resetAt = lostFor = heldFor = looseFor = 0f;
        var list = new List<NetballMatch.DrillSpot>();
        if (starter != null && spots.ContainsKey(starter)) list.Add(new NetballMatch.DrillSpot(starter.side, starter.role, spots[starter]));
        else starter = null;
        foreach (var kv in spots) {
            if (kv.Key != starter) list.Add(new NetballMatch.DrillSpot(kv.Key.side, kv.Key.role, kv.Value));
        }
        match.StageDrill(starter == null, list.ToArray());
        for (int r = 0; r < plays.Length; r++) Dress(r);
        ApplyBots();
        Settle();
        if (!open && rig != null) rig.CutToPlay();
    }

    // The court has changed under the controls: nothing picked, aimed or pressed before it carries over
    void Settle() {
        controller.ResetForDrill();
        controller.lockedAthlete = lockRole >= 0 ? PlayerOf(Mine, (PlayerRole)lockRole) : null;
        controller.tutorialSpotPasses = true;
    }

    void ApplyBots() {
        NetballTeamBrain ours = match.BrainOf(Mine), theirs = match.BrainOf(NetballRules.Opponent(Mine));
        ours.SetDifficulty(Levels[level]);
        theirs.SetDifficulty(Levels[level]);
        ours.Passive = theirs.Passive = still;
        ours.LeavePasses = still;   // standing teammates leave the catching to the player
        // A bot with nobody to pass to waits for the shot called in Update
        theirs.MinHold = OnCourt(theirs.side) == 1 ? 99f : still ? 1.3f : 0f;
    }

    int OnCourt(TeamSide side) {
        int n = 0;
        foreach (var p in spots.Keys) if (p.side == side) n++;
        return n;
    }

    // =========================================================
    //  PLAY
    // =========================================================

    void Update() {
        if (match == null) return;
        if (session.IsPaused) return;
        Time.timeScale = open ? 0f : Speeds[speed];
        if (open) {
            UpdateDrag();
            return;
        }

        if (resetAt > 0f) {
            if (Time.time >= resetAt) ResetCourt();
            return;
        }
        if (match.DrillStopped) {
            resetAt = Time.time + ResetBeat * Speeds[speed];
            return;
        }

        var holder = match.BallHolder;
        bool lost = resetOnLoss && starter != null && holder != null && holder.side != starter.side;
        lostFor = lost ? lostFor + Time.deltaTime : 0f;
        if (lostFor > TurnoverBeat) {
            ResetCourt();
            return;
        }

        // A loose ball nobody goes for (the bots are standing): start again rather than wait for the match to call it
        bool loose = still && match.Ball.CurrentState == NetballBall.State.Loose;
        looseFor = loose ? looseFor + Time.deltaTime : 0f;
        if (looseFor > (starter != null && starter.side == Mine ? 2.5f : 1.2f)) {
            ResetCourt();
            return;
        }

        // A bot on its own in the circle keeps shooting, so there is something to block
        bool lone = holder != null && holder.side != Mine && OnCourt(holder.side) == 1 && !match.Ball.ThrowPending && !match.AIShotPending;
        heldFor = lone ? heldFor + Time.deltaTime : 0f;
        if (heldFor > LoneShotAfter) {
            heldFor = 0f;
            match.ChooseShot(holder, 1.4f);
        }
    }

    // =========================================================
    //  THE COURT, WHILE THE PANEL IS OPEN
    //  Drag a player to move them, tap one to give them the ball
    // =========================================================

    NetballPlayer dragged;
    Vector2 dragFrom;
    Vector3 dragGrip;     // from the finger's spot on the court to the player's
    bool dragMoved;

    void UpdateDrag() {
        if (dragged == null) {
            if (!input.TryReadTap(out Vector2 tap)) return;
            dragged = PlayerAt(tap);
            if (dragged == null || !Ground(tap, out Vector3 at)) { dragged = null; return; }
            dragFrom = tap;
            dragGrip = dragged.Position - at;
            dragMoved = false;
            return;
        }
        if (input.TryReadHeld(out Vector2 finger)) {
            if (!dragMoved && (finger - dragFrom).magnitude < Screen.height * DragStartShare) return;
            dragMoved = true;
            if (Ground(finger, out Vector3 to)) MoveTo(dragged, to + dragGrip);
            return;
        }
        // Let go
        if (!dragMoved) GiveBall(dragged);
        else if (match.BallHolder == dragged) match.GiveBall(dragged);   // the holder's step is measured from the new spot
        dragged = null;
    }

    public void MoveTo(NetballPlayer p, Vector3 to) {
        to = NetballRules.NearestLegal(p.role, p.side, NetballRules.ClampToCourt(to));
        foreach (var other in match.Players) {
            if (other == p || !other.OnCourt) continue;
            Vector3 away = to - other.Position;
            away.y = 0f;
            if (away.magnitude >= PlayerSpace) continue;
            to = other.Position + (away.sqrMagnitude > 0.0001f ? away.normalized : Vector3.forward) * PlayerSpace;
        }
        to = NetballRules.NearestLegal(p.role, p.side, NetballRules.ClampToCourt(to));
        Vector3 face = match.BallHolder == p ? NetballRules.Hoop(p.side) : match.Ball.Position;
        p.SnapTo(to, face);
        spots[p] = to;
    }

    // The ball goes to them now, and they have it after a reset too
    public void GiveBall(NetballPlayer p) {
        match.GiveBall(p);
        starter = p;
        resetAt = lostFor = heldFor = 0f;
        Settle();
    }

    NetballPlayer PlayerAt(Vector2 screen) {
        var cam = Camera.main;
        if (cam == null) return null;
        NetballPlayer best = null;
        float bestDist = Screen.height * DragPickShare;
        foreach (var p in match.Players) {
            if (!p.OnCourt) continue;
            Vector3 at = cam.WorldToScreenPoint(p.Position + Vector3.up * 0.9f);
            float d = Vector2.Distance(at, screen);
            if (at.z <= 0f || d >= bestDist) continue;
            bestDist = d;
            best = p;
        }
        return best;
    }

    static bool Ground(Vector2 screen, out Vector3 at) {
        at = Vector3.zero;
        var cam = Camera.main;
        if (cam == null) return false;
        Ray ray = cam.ScreenPointToRay(screen);
        if (!new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float far)) return false;
        at = ray.GetPoint(far);
        return true;
    }

    // =========================================================
    //  WHO PLAYS
    // =========================================================

    // Brings a player on or takes them off, with play left as it is
    public void Toggle(NetballPlayer p) {
        if (spots.ContainsKey(p)) {
            if (p.side == Mine && OnCourt(Mine) == 1) {
                Say("KEEP AT LEAST ONE OF YOUR PLAYERS ON");
                return;
            }
            spots.Remove(p);
            bool hadBall = match.BallHolder == p || match.Ball.Receiver == p;
            match.TakeOffCourt(p);
            if (starter == p) starter = Nearest(p.side);
            if (hadBall) {
                var next = Nearest(p.side);
                if (next != null) match.GiveBall(next);
                else ResetCourt();
            }
        }
        else {
            spots[p] = FreeSpot(p);
            match.PutOnCourt(p, spots[p]);
            if (p.side == Mine) Dress((int)p.role);
        }
        if (lockRole >= 0 && !spots.ContainsKey(PlayerOf(Mine, (PlayerRole)lockRole))) lockRole = -1;
        if (!spots.ContainsKey(PlayerOf(Mine, (PlayerRole)swapRole))) swapRole = NextOnCourt(swapRole);
        ApplyBots();
        Settle();
        Refresh();
    }

    // The player of a side nearest the ball, or null with none on court
    NetballPlayer Nearest(TeamSide side) {
        NetballPlayer best = null;
        float bestDist = float.MaxValue;
        foreach (var p in spots.Keys) {
            float d = NetballRules.Flat(p.Position, match.Ball.Position);
            if (p.side != side || !p.OnCourt || d >= bestDist) continue;
            bestDist = d;
            best = p;
        }
        return best;
    }

    // Their usual place, or beside it when someone is standing there
    Vector3 FreeSpot(NetballPlayer p) {
        Vector3 home = NetballRules.NearestLegal(p.role, p.side, NetballRules.HomeSpot(p.side, p.role));
        for (int i = 0; i < 9; i++) {
            Vector3 at = i == 0 ? home : home + Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward * 1.6f;
            if (!NetballRules.IsAllowed(p.role, p.side, at)) continue;
            bool free = true;
            foreach (var other in match.Players) {
                if (other != p && other.OnCourt && NetballRules.Flat(other.Position, at) < 1.2f) free = false;
            }
            if (free) return at;
        }
        return home;
    }

    int NextOnCourt(int role) {
        for (int i = 1; i <= 7; i++) {
            int r = (role + i) % 7;
            if (spots.ContainsKey(PlayerOf(Mine, (PlayerRole)r))) return r;
        }
        return role;
    }

    void BuildPool() {
        var slots = session.Economy.Lineup(session.Team);
        foreach (var a in session.Economy.State.athletes) {
            if (!EconomyService.CanPlayFor(a, session.Team)) continue;
            var look = AthleteSnapshot.From(a);
            var choice = new Choice { look = look, stats = look.stats, name = string.IsNullOrEmpty(look.name) ? "ATHLETE" : look.name.ToUpperInvariant() };
            pool.Add(choice);
            for (int r = 0; r < plays.Length; r++) if (slots[r] == a) plays[r] = choice;
        }
        for (int r = 0; r < plays.Length; r++) {
            if (plays[r] == null) {
                var p = PlayerOf(Mine, (PlayerRole)r);
                plays[r] = new Choice {
                    look = AthleteSnapshot.Empty(), standIn = p.id, name = "TEAMMATE " + (PlayerRole)r,
                    stats = new[] { p.Speed, p.Agility, p.Accuracy, p.Height, p.Jump, p.Reach }
                };
                pool.Add(plays[r]);
            }
            dressed[r] = plays[r];
        }
    }

    // The next athlete takes the position. One who is playing somewhere else changes places with them
    void SwapAthlete(int step) {
        if (pool.Count < 2) return;
        int at = pool.IndexOf(plays[swapRole]);
        var next = pool[((at + step) % pool.Count + pool.Count) % pool.Count];
        int other = System.Array.IndexOf(plays, next);
        if (other >= 0) plays[other] = plays[swapRole];
        plays[swapRole] = next;
        Dress(swapRole);
        if (other >= 0) Dress(other);
        Settle();
        Refresh();
    }

    // Puts the chosen athlete's body and stats on a position's player. One who is off the court changes when they come on
    void Dress(int role) {
        var p = PlayerOf(Mine, (PlayerRole)role);
        var choice = plays[role];
        if (dressed[role] == choice || !p.OnCourt) return;
        dressed[role] = choice;
        float[] s = choice.stats;
        p.SetAttributes(s[0], s[1], s[2], s[3], s[4], s[5]);
        Vector3 at = p.Position, facing = p.transform.forward;
        p.SetOnCourt(false);   // clears what the old body was doing
        p.SetOnCourt(true);
        game.DressPlayer(p, choice.look, choice.standIn);
        p.SnapTo(at, at + facing);
    }

    // =========================================================
    //  THE PANEL
    // =========================================================

    void Bind(Transform root) {
        root.gameObject.SetActive(true);
        panel = root.Find("Practice Panel").gameObject;
        Press(root, "PRACTICE Button", () => Open(!open));
        Press(root, "RESET Button", ResetCourt);

        var t = panel.transform;
        for (int i = 0; i < 8; i++) {
            var which = (Preset)i;
            var b = Press(t, "Preset " + which + " Button", () => Use(which));
            presetOn[i] = b.Find("On").gameObject;
            presetLabels[i] = b.Find("Label").GetComponent<Text>();
        }
        for (int s = 0; s < 2; s++) {
            TeamSide side = s == 0 ? Mine : NetballRules.Opponent(Mine);
            for (int r = 0; r < 7; r++) {
                var p = PlayerOf(side, (PlayerRole)r);
                var b = Press(t, (s == 0 ? "Us " : "Them ") + (PlayerRole)r + " Button", () => Toggle(p));
                chipOn[s, r] = b.Find("On").gameObject;
                chipLabels[s, r] = b.Find("Label").GetComponent<Text>();
            }
        }
        positionText = Label(Press(t, "Swap Position Button", () => { swapRole = NextOnCourt(swapRole); Refresh(); }));
        athleteText = Label(Press(t, "Swap Athlete Button", () => SwapAthlete(1)));
        botsText = Label(Press(t, "Bots Button", () => { still = !still; ApplyBots(); Refresh(); }));
        levelText = Label(Press(t, "Level Button", () => { level = (level + 1) % 3; ApplyBots(); Refresh(); }));
        ruleText = Label(Press(t, "Three Second Button", () => { match.SetThreeSecondRule(!match.ThreeSecondRule); Refresh(); }));
        speedText = Label(Press(t, "Speed Button", () => { speed = (speed + 1) % Speeds.Length; Refresh(); }));
        lossText = Label(Press(t, "Loss Button", () => { resetOnLoss = !resetOnLoss; Refresh(); }));
        lockText = Label(Press(t, "Lock Button", NextLock));
        Press(t, "PLAY Button", () => Open(false));
        hintText = t.Find("Practice Hint").GetComponent<Text>();
    }

    Transform Press(Transform parent, string name, System.Action action) {
        var button = parent.Find(name).GetComponent<Button>();
        button.onClick.AddListener(() => action());
        return button.transform;
    }

    static Text Label(Transform button) {
        return button.Find("Label").GetComponent<Text>();
    }

    // Which of your players the stick stays with: whoever is nearest the ball, or one position
    void NextLock() {
        int from = lockRole;
        lockRole = -1;
        for (int r = from + 1; r < 7; r++) {
            if (!spots.ContainsKey(PlayerOf(Mine, (PlayerRole)r))) continue;
            lockRole = r;
            break;
        }
        Settle();
        Refresh();
    }

    public void Open(bool on) {
        open = on;
        dragged = null;
        panel.SetActive(on);
        controller.CancelShotFocus();
        if (!session.IsPaused) Time.timeScale = on ? 0f : Speeds[speed];
        if (hud != null) hud.settingUp = on;
        if (rig != null) {
            if (on) rig.ShowSetUp(PanelEdge() + 0.015f, 0.985f, 0.05f, 0.76f);
            else rig.CutToPlay();
        }
        if (on) Refresh();
    }

    // How far across the screen the panel reaches
    float PanelEdge() {
        Canvas.ForceUpdateCanvases();
        var corners = new Vector3[4];
        ((RectTransform)panel.transform).GetWorldCorners(corners);   // pixels, on an overlay canvas
        return corners[2].x / Screen.width;
    }

    const string Hint = "DRAG A PLAYER ON THE COURT TO MOVE THEM.\nTAP ONE TO GIVE THEM THE BALL.";

    void Say(string message) {
        hintText.text = message;
    }

    void Refresh() {
        for (int i = 0; i < 8; i++) Light(presetOn[i], presetLabels[i], (int)preset == i);
        for (int s = 0; s < 2; s++) {
            for (int r = 0; r < 7; r++) {
                var p = PlayerOf(s == 0 ? Mine : NetballRules.Opponent(Mine), (PlayerRole)r);
                Light(chipOn[s, r], chipLabels[s, r], spots.ContainsKey(p));
            }
        }
        positionText.text = ((PlayerRole)swapRole).ToString();
        athleteText.text = plays[swapRole].name;
        botsText.text = "BOTS: " + (still ? "STAND STILL" : "PLAY");
        levelText.text = "LEVEL: " + LevelNames[level];
        ruleText.text = "3 SECOND RULE: " + (match.ThreeSecondRule ? "ON" : "OFF");
        speedText.text = "SPEED: " + SpeedNames[speed];
        lossText.text = "BALL LOST: " + (resetOnLoss ? "RESET" : "PLAY ON");
        lockText.text = "YOU PLAY: " + (lockRole < 0 ? "ANYONE" : ((PlayerRole)lockRole).ToString());
        Say(Hint);
    }

    static void Light(GameObject on, Text label, bool lit) {
        if (on.activeSelf != lit) on.SetActive(lit);
        label.color = lit ? OnInk : OffInk;
    }
}
