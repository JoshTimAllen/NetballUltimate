using System.Collections.Generic;
using UnityEngine;

// The AI for one team. Netball is played in pairs: every player has an opposite number on the other team (WA and WD, GA
// and GD, GS and GK, and the two Centres), and the two stay together all over the court. Each player keeps to their own
// zone (rule 3.11).
//
// With the ball, an attacker stands near a spot that moves up and down the court with the play, and every so often makes a
// lead: a sharp run of a few metres away from their defender, into space, to get free for a pass. After a lead that isn't
// passed to, they reset back toward their spot. Only players who can take the next pass lead. A player whose zone is two
// thirds away from the ball (the shooter and keeper at the far end) stands and waits, walking when they move at all.
//
// Without the ball, each player marks their opposite number: between them and the ball, goal-side near the goal, and never
// closer than 1 m to the player with the ball (rule 16.1). Defenders read their player's movement a moment late, which is
// what lets a good lead get free. They go for passes that come past them, and jump to block a shot as it leaves the hands.
public class NetballTeamBrain {
    const float ThinkInterval = 0.1f;
    const float LeadChance = 0.45f;   // per look, the chance a waiting attacker makes a lead
    const int MaxLeaders = 2;         // attackers leading at once

    public readonly TeamSide side;
    public readonly List<NetballPlayer> players = new List<NetballPlayer>();

    readonly NetballMatch match;
    readonly NetballBall ball;
    float difficulty;

    // The human seat's side: its athlete in possession passes and shoots only when the player says so, through the controller
    public bool HumanSeat;

    // Set by the tutorial while it teaches the basics: the team doesn't run or mark (see Tick)
    public bool Passive;

    // The tutorial's drills: the ball holder waits at least this long before passing on, so a new player can see it coming
    public float MinHold;

    // Set by the tutorial's interception practice on the person's own side: their AI teammates leave the passes to them
    public bool LeavePasses;

    // How well this team's players read a pass coming past them: a share of the interception's chance (see NetballBall).
    // Bots playing against a person intercept less on the easier levels (Dec 2026: in AI v AI tests they took 37-47% of
    // all passes on every level). Hard is as it was (0.84); Normal is 0.28 instead of 0.70, Easy 0.09 instead of 0.58.
    // Several defenders can each try for one pass, so the share of passes lost falls less than this. A person's own AI
    // teammates keep the full value
    public float InterceptSkill {
        get {
            if (LeavePasses) return 0f;
            float skill = Mathf.Lerp(0.5f, 0.9f, difficulty);
            return HumanSeat ? skill : skill * ByLevel(0.15f, 0.4f, 1f);
        }
    }

    // How long after a pass is thrown the bots start to step into its line (CutIntoPass): they read it later on the easier
    // levels, so fewer get there in time. Hard reacts at once, as before
    float CutReadDelay { get { return HumanSeat ? 0f : ByLevel(0.45f, 0.25f, 0f); } }

    // A value for each level, from the difficulty MatchSettings.Difficulty gives (0.2 easy, 0.5 normal, 0.85 hard)
    float ByLevel(float easy, float normal, float hard) {
        if (difficulty >= 0.85f) return hard;
        if (difficulty <= 0.5f) return Mathf.Lerp(easy, normal, Mathf.InverseLerp(0.2f, 0.5f, difficulty));
        return Mathf.Lerp(normal, hard, Mathf.InverseLerp(0.5f, 0.85f, difficulty));
    }

    // What an attacker is doing: waiting near their spot, leading into space, or coming back after a lead
    enum Move { Hold, Lead, Reset }

    class Mind {
        public Move move = Move.Hold;
        public Vector3 spot;
        public bool hasSpot;
        public float until;
        public float pace = 0.5f;
        public Vector3 markSeen;         // where a defender last saw their player (they react a moment late)
        public float markReadAt = -1f;
        public Vector3 markRun;          // how their player was moving when last seen, so the defender can head them off
        public float markSeenAt;
        public NetballPlayer blockFor;   // the shooter a block is being timed for
        public float blockJitter;
    }

    readonly Dictionary<NetballPlayer, Mind> minds = new Dictionary<NetballPlayer, Mind>();

    float nextThink;
    bool hadBall;
    NetballPlayer chaser;
    NetballPlayer decidingFor;
    float firstLook;      // the holder looks for a pass from this long after the catch
    float mustGo;         // and passes to the best option by this long, even if nobody is free
    float nextPassLook;
    bool shotConsidered;

    public NetballTeamBrain(TeamSide side, NetballMatch match, NetballBall ball, float difficulty) {
        this.side = side;
        this.match = match;
        this.ball = ball;
        this.difficulty = difficulty;
    }

    // The practice tool changes the bots' level while they play
    public void SetDifficulty(float value) {
        difficulty = value;
    }

    public void Tick() {
        // Its own centre pass is the exception: that pass must be caught in the centre third, so the team breaks into it as
        // usual (Think), or the centre would hold the ball for ever (the tutorial has the 3 second rule off)
        bool ownCentrePass = match.CentrePassPending && ball.Holder != null && ball.Holder.side == side;
        if (Passive && !ownCentrePass) {
            // The tutorial's first steps: this team stands where it is and only moves the ball on, so a new player can
            // learn to move, pass and shoot without being chased
            foreach (var p in players) {
                if (!Free(p) || p == ball.Holder) continue;
                // A pass thrown to them is still met
                if (ball.CurrentState == NetballBall.State.InFlight && ball.Receiver == p)
                    p.MoveTo(NetballRules.ClampToRole(p.role, side, p.Position, ball.LandingPoint), 1f);
                else p.StopMoving();
            }
            DecideWithBall();
            return;
        }
        if (match.Now >= nextThink) {
            nextThink = match.Now + ThinkInterval;
            Think();
        }
        DecideWithBall();
        TimeBlocks();
    }

    public NetballPlayer PlayerFor(PlayerRole role) {
        foreach (var p in players) {
            if (p.role == role) return p;
        }
        return null;
    }

    public static bool CanShootFrom(NetballPlayer p) {
        return (p.role == PlayerRole.GS || p.role == PlayerRole.GA) && NetballRules.InAttackCircle(p.side, p.Position);
    }

    NetballTeamBrain Other { get { return match.BrainOf(NetballRules.Opponent(side)); } }

    // The player on the other team in this player's pair
    NetballPlayer Opposite(NetballPlayer p) {
        var pair = Other.PlayerFor(NetballRules.MarkingRole(p.role));
        return pair != null && pair.OnCourt ? pair : null;
    }

    // Who this player marks. With their opposite number off the court (only in a drill or the practice tool), the nearest
    // opponent nobody else is there to mark, the one with the ball first
    NetballPlayer MarkOf(NetballPlayer p) {
        var mark = Opposite(p);
        if (mark != null) return mark;
        float best = float.MaxValue;
        foreach (var o in Other.players) {
            if (!o.OnCourt) continue;
            var pair = PlayerFor(NetballRules.MarkingRole(o.role));
            if (pair != null && pair.OnCourt) continue;
            float d = NetballRules.Flat(p.Position, o.Position) - (o == ball.Holder ? 5f : 0f);
            if (d < best) {
                best = d;
                mark = o;
            }
        }
        return mark;
    }

    // Players the AI moves: not the one a person is steering, and not one standing out of play
    static bool Free(NetballPlayer p) {
        return !p.isControlled && !p.outOfPlay;
    }

    Mind MindOf(NetballPlayer p) {
        if (!minds.TryGetValue(p, out Mind m)) {
            m = new Mind();
            minds[p] = m;
        }
        return m;
    }

    // Where the play is: the ball, or where a pass in the air will come down
    Vector3 PlaySpot() {
        Vector3 at = ball.CurrentState == NetballBall.State.InFlight ? ball.LandingPoint : ball.Position;
        at.y = 0f;
        return at;
    }

    // How involved a player is in the play: 0 out of it (their zone is two thirds away from the ball), 1 a back-up option
    // behind the ball, 2 an option for the next pass going forward
    static int Involvement(NetballPlayer p, Vector3 play) {
        int third = NetballRules.TeamThirdOf(p.side, play);
        bool near = false;
        bool forward = false;
        for (int t = -1; t <= 1; t++) {
            if (!NetballRules.PlaysInThird(p.role, t) || Mathf.Abs(t - third) > 1) continue;
            near = true;
            if (t >= third) forward = true;
        }
        if (!near) return 0;
        return forward ? 2 : 1;
    }

    // =========================================================
    //  POSITIONING
    // =========================================================

    void Think() {
        if (ball.CurrentState == NetballBall.State.Dead) return;   // a restart: the match places everyone

        if (ball.ShotInFlight) {
            ThinkRebound();
            return;
        }

        var holder = ball.Holder;
        bool ours = holder != null ? holder.side == side
            : ball.CurrentState == NetballBall.State.InFlight && ball.Receiver != null && ball.Receiver.side == side;
        if (ours != hadBall) {
            // Possession changed: every attacker starts again from waiting near their spot
            hadBall = ours;
            foreach (var m in minds.Values) {
                m.move = Move.Hold;
                m.hasSpot = false;
                m.until = 0f;
            }
        }

        if (ball.CurrentState == NetballBall.State.InFlight) {
            // A deflection, a rebound or a pass to a spot: anyone's ball
            if (ball.Receiver == null) ThinkLoose(ball.LandingPoint);
            else if (ball.Receiver.side == side) ThinkAttack(null);
            else ThinkDefend(null);
            return;
        }

        if (holder == null) ThinkLoose(ball.Position);
        else if (holder.side == side) ThinkAttack(holder);
        else ThinkDefend(holder);
    }

    // Where a player waits when they are not leading: a spot in their part of the court, which moves up and down with the
    // ball. The goal shooter waits at the top of the circle and the keeper in front of their own, however far away the ball is
    Vector3 BaseSpot(NetballPlayer p, Vector3 play) {
        Vector2 b = NetballRules.ToTeam(side, play);
        float f = b.x;
        float y = b.y;
        Vector2 s;
        switch (p.role) {
            case PlayerRole.GS: s = new Vector2(Mathf.Clamp(f + 7f, 10.6f, 12.4f), -0.6f + y * 0.15f); break;
            case PlayerRole.GA: s = new Vector2(Mathf.Clamp(f + 4.5f, 2.5f, 10.2f), -2.6f + y * 0.2f); break;
            case PlayerRole.WA: s = new Vector2(Mathf.Clamp(f + 3.2f, 1f, 9.2f), 4.2f + y * 0.15f); break;
            case PlayerRole.C: s = new Vector2(Mathf.Clamp(f + 1.5f, -7.5f, 8.5f), 0.8f + y * 0.35f); break;
            case PlayerRole.WD: s = new Vector2(Mathf.Clamp(f - 1.2f, -9.2f, 3.5f), -4.2f + y * 0.15f); break;
            case PlayerRole.GD: s = new Vector2(Mathf.Clamp(f - 3.8f, -10.2f, 2.5f), 2.6f + y * 0.2f); break;
            default: s = new Vector2(Mathf.Clamp(f - 7f, -12.4f, -7.5f), 0.6f + y * 0.15f); break;   // GK
        }
        s.y = Mathf.Clamp(s.y + p.LateralOffset, -6.2f, 6.2f);
        return NetballRules.NearestLegal(p.role, side, NetballRules.FromTeam(side, s));
    }

    // Our ball (holder is null while our pass is in the air). The receiver goes to meet the pass. Everyone else waits near
    // their spot, and those who can take the next pass lead into space now and again
    void ThinkAttack(NetballPlayer holder) {
        Vector3 play = PlaySpot();
        bool holding = holder != null && ball.CurrentState == NetballBall.State.Held && !ball.ThrowPending;

        int leading = 0;
        foreach (var p in players) {
            if (p != holder && Free(p) && MindOf(p).move == Move.Lead) leading++;
        }

        foreach (var p in players) {
            if (p == holder) {
                if (Free(p)) p.StopMoving();
                continue;
            }
            if (!Free(p)) continue;

            if (ball.CurrentState == NetballBall.State.InFlight && ball.Receiver == p) {
                p.MoveTo(NetballRules.ClampToRole(p.role, side, p.Position, ball.LandingPoint), 1f);
                continue;
            }

            var m = MindOf(p);
            int involvement = Involvement(p, play);
            Vector3 home = BaseSpot(p, play);

            switch (m.move) {
                case Move.Lead:
                    if (match.Now >= m.until || NetballRules.Flat(p.Position, m.spot) < 0.3f) {
                        m.move = Move.Reset;
                        m.until = match.Now + match.RandomRange(0.7f, 1.3f);
                        m.pace = 0.65f;
                        leading--;
                    }
                    break;

                case Move.Reset:
                    m.spot = home;
                    if (match.Now >= m.until || NetballRules.Flat(p.Position, home) < 0.6f) {
                        m.move = Move.Hold;
                        m.hasSpot = false;
                        m.until = match.Now + match.RandomRange(0.3f, 0.9f);
                    }
                    break;

                default:
                    bool canLead = holding && involvement == 2;
                    // Straight after the centre pass whistle, the attackers break over the transverse line
                    bool breakNow = canLead && match.CentrePassPending && p.role != PlayerRole.GS && p.role != PlayerRole.GK;
                    if (canLead && (breakNow || (match.Now >= m.until && leading < MaxLeaders && match.RandomValue() < LeadChance))) {
                        m.move = Move.Lead;
                        m.spot = ChooseLead(p, holder);
                        m.pace = 1f;
                        m.until = match.Now + match.RandomRange(0.55f, 0.95f);
                        leading++;
                        break;
                    }
                    if (canLead && match.Now >= m.until) m.until = match.Now + match.RandomRange(0.25f, 0.6f);

                    // Waiting: small steps now and again keep a defender busy. Out of the play, they just stand
                    float drift = NetballRules.Flat(m.spot, home);
                    if (!m.hasSpot || drift > (involvement == 0 ? 2.5f : 1.4f) || (involvement > 0 && !canLead && match.Now >= m.until)) {
                        Vector3 jitter = involvement == 0 ? Vector3.zero
                            : new Vector3(match.RandomRange(-0.7f, 0.7f), 0f, match.RandomRange(-0.7f, 0.7f));
                        m.spot = NetballRules.NearestLegal(p.role, side, home + jitter);
                        m.hasSpot = true;
                        if (!canLead) m.until = match.Now + (involvement == 2 ? match.RandomRange(1.0f, 2.2f) : match.RandomRange(2.5f, 4.5f));
                    }
                    m.pace = involvement == 0 ? 0.35f : involvement == 1 ? 0.45f : 0.55f;
                    break;
            }

            Vector3 target = NetballRules.ClampToRole(p.role, side, p.Position, m.spot);
            if (m.move == Move.Hold && NetballRules.Flat(p.Position, target) < 0.4f) p.StopMoving();
            else p.MoveTo(target, m.pace);
        }
    }

    // A lead: a run of a few metres, away from the defender and into space, toward goal where possible, to a spot the ball
    // can legally be passed to
    Vector3 ChooseLead(NetballPlayer p, NetballPlayer holder) {
        Vector3 from = p.Position;
        var defender = Opposite(p);
        Vector3 awayFromDefender = defender != null ? Flat(from - defender.Position) : Vector3.zero;
        if (awayFromDefender.sqrMagnitude > 0.0001f) awayFromDefender.Normalize();
        Vector3 holderPos = holder != null ? holder.Position : PlaySpot();
        float fromF = NetballRules.ToTeam(side, from).x;

        Vector3 best = from;
        float bestScore = float.MinValue;
        for (int i = 0; i < 12; i++) {
            float angle = i * 30f + match.RandomRange(-10f, 10f);
            Vector3 dir = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
            Vector3 c = from + dir * match.RandomRange(2.5f, 4.5f);
            if (!NetballRules.IsAllowed(p.role, side, c) || NetballRules.NearSideline(c, 0.7f)) continue;
            if (!match.IsLegalPass(holderPos, c)) continue;

            float s = Vector3.Dot(dir, awayFromDefender) * 6f;                      // lose the defender
            s += Mathf.Clamp01((NearestOpponentDistance(c) - 1f) / 3f) * 10f;      // into space
            s += (NetballRules.ToTeam(side, c).x - fromF) * 1.1f;                   // toward goal
            float fromHolder = NetballRules.Flat(holderPos, c);
            if (fromHolder < 3f) s -= 10f;
            else if (fromHolder <= 11f) s += 5f;
            else if (fromHolder > 14f) s -= 6f;
            if (LaneClearance(holderPos, c) < 1.2f) s -= 8f;
            foreach (var t in players) {
                if (t == p) continue;
                float dt = NetballRules.Flat(t.Position, c);
                if (dt < 2.5f) s -= (2.5f - dt) * 5f;
            }
            if ((p.role == PlayerRole.GS || p.role == PlayerRole.GA) && NetballRules.InAttackCircle(side, c)) s += 4f;
            s += match.RandomRange(-2f, 2f);

            if (s > bestScore) {
                bestScore = s;
                best = c;
            }
        }
        return best;
    }

    // Their ball (holder is null while their pass is in the air). Each player marks their opposite number
    void ThinkDefend(NetballPlayer holder) {
        Vector3 play = PlaySpot();
        Vector3 ourHoop = NetballRules.Hoop(NetballRules.Opponent(side));
        float reaction = Mathf.Lerp(0.5f, 0.28f, difficulty);
        float gap = Mathf.Lerp(1.6f, 1.1f, difficulty);

        foreach (var p in players) {
            if (!Free(p)) continue;
            var mark = MarkOf(p);
            if (mark == null) {
                // Nobody to mark: hold a place in their own part of the court
                p.MoveTo(BaseSpot(p, play), 0.55f);
                continue;
            }
            var m = MindOf(p);

            // A defender sees their player's movement a moment late
            if (match.Now >= m.markReadAt) {
                m.markSeen = mark.Position;
                m.markRun = Flat(mark.Velocity);
                m.markSeenAt = match.Now;
                m.markReadAt = match.Now + reaction * match.RandomRange(0.75f, 1.25f);
            }
            // Once they notice their player running, they go for where that player is heading (the time since they looked,
            // plus a little anticipation, more on harder levels), not where they were, so a lead gets chased down and cut off
            float running = m.markRun.magnitude;
            Vector3 heading = m.markSeen;
            if (running > 1.2f) {
                float ahead = (match.Now - m.markSeenAt) + Mathf.Lerp(0.2f, 0.45f, difficulty);
                heading += Vector3.ClampMagnitude(m.markRun * ahead, 2.6f);
            }

            Vector3 spot;
            float pace;
            if (mark == holder) {
                // Defending the ball: just over a metre away (rule 16.1 asks for 0.9 m), between them and the goal
                Vector3 anchor = ball.AnchorLocked ? ball.HoldAnchor : holder.Position;
                Vector3 toGoal = Flat(ourHoop - anchor);
                toGoal = toGoal.sqrMagnitude > 0.01f ? toGoal.normalized : Vector3.right;
                spot = anchor + toGoal * 1.1f;
                // Where the zone stops them getting goal-side, they step back toward where they are instead, still 1.1 m
                // away, rather than standing on top of the shooter (obstruction)
                if (NetballRules.Flat(NetballRules.ClampToRole(p.role, side, p.Position, spot), anchor) < 1f) {
                    Vector3 back = Flat(p.Position - anchor);
                    spot = anchor + (back.sqrMagnitude > 0.0001f ? back.normalized : -toGoal) * 1.1f;
                }
                pace = 0.8f;
            }
            else if (CutIntoPass(p, mark, out Vector3 cut)) {
                // Their pass to my player comes past me: step into its line ahead of the ball
                spot = cut;
                pace = 1f;
            }
            else if (ball.CurrentState == NetballBall.State.InFlight && ball.Receiver == mark
                && NetballRules.Flat(p.Position, ball.LandingPoint) < NetballRules.Flat(mark.Position, ball.LandingPoint)) {
                // Their pass is going to my player and I am nearer where it comes down: go for the ball. From behind,
                // there is no catching up with it, so I keep marking
                spot = ball.LandingPoint;
                pace = 1f;
            }
            else {
                // Off the ball: between my player and the ball, and goal-side when they are near the goal
                Vector3 toBall = Flat(play - heading);
                Vector3 toGoal = Flat(ourHoop - heading);
                float w = toGoal.magnitude < 7f ? 0.3f : 0.55f;
                // A player on the run is leading for a pass: step more into the line from the ball, to intercept it
                if (running > 2f) w = Mathf.Min(0.85f, w + 0.25f);
                Vector3 dir = toBall.normalized * w + toGoal.normalized * (1f - w);
                if (dir.sqrMagnitude < 0.0001f) dir = toGoal;
                dir.Normalize();
                float g = gap + (Involvement(mark, play) == 0 ? 0.4f : 0f);
                if (running > 2f) g *= 0.75f;   // tighter on a moving player
                spot = heading + dir * g;
                pace = NetballRules.Flat(p.Position, spot) > 2f || running > 2.5f ? 1f : 0.75f;
                if (holder != null) spot = KeepAway(spot, ball.AnchorLocked ? ball.HoldAnchor : holder.Position, 1.05f);
            }

            spot = NetballRules.ClampToRole(p.role, side, p.Position, spot);
            if (NetballRules.Flat(p.Position, spot) < 0.25f) p.StopMoving();
            else p.MoveTo(spot, pace);
        }
    }

    // A pass in the air to the player I mark: the nearest point on its line that I can get a hand to before the ball gets
    // there, and that my zone lets me stand on
    bool CutIntoPass(NetballPlayer p, NetballPlayer mark, out Vector3 cut) {
        cut = Vector3.zero;
        if (ball.CurrentState != NetballBall.State.InFlight || ball.Receiver != mark || ball.FlightDuration <= 0f) return false;
        if (ball.FlightDuration - ball.FlightTimeLeft < CutReadDelay) return false;
        ball.FlightLine(p.Position, out float along, out float off, out float length);
        if (length < 0.5f || off > 3f) return false;
        float ballAlong = (1f - ball.FlightTimeLeft / ball.FlightDuration) * length;
        if (along < ballAlong + 0.5f || along > length) return false;
        float ballThere = (along - ballAlong) / length * ball.FlightDuration;
        float meThere = Mathf.Max(0f, off - p.Reach) / (NetballPlayer.BaseTopSpeed * p.Speed) + 0.1f;
        if (meThere > ballThere) return false;
        Vector3 start = Flat(ball.FlightStartPoint);
        cut = start + Flat(ball.LandingPoint - ball.FlightStartPoint).normalized * along;
        return NetballRules.IsAllowed(p.role, side, cut);
    }

    // A ball nobody has: the nearest of ours who may go there chases it, and everyone else holds their place
    void ThinkLoose(Vector3 spot) {
        NetballPlayer c = PickChaser(spot);
        chaser = c;

        // A teammate going for a live ball while an opponent is closing in presses CATCH to protect it
        if (c != null && ball.IsLive && OpponentWithin(ball.Position, 1.6f)) ball.RequestCatch(c);

        foreach (var p in players) {
            if (!Free(p)) continue;
            if (p == c) {
                // To the ball, or as near to it as their zone lets them stand, which is close enough to pick it up
                p.MoveTo(NetballRules.NearestLegal(p.role, side, spot), 1f);
                continue;
            }
            Vector3 home = BaseSpot(p, spot);
            if (NetballRules.Flat(p.Position, home) < 0.5f) p.StopMoving();
            else p.MoveTo(home, 0.55f);
        }
    }

    // A shot in the air. The shooting side's goal shooter and goal attack go to the front of the post for the rebound. The
    // defending side's keeper and goal defence step between their player and the post, to block them out
    void ThinkRebound() {
        var shooter = ball.ShotShooter;
        if (shooter == null) return;
        Vector3 hoop = NetballRules.Hoop(shooter.side);
        Vector3 post = new Vector3(hoop.x, 0f, 0f);
        Vector3 outward = new Vector3(-Mathf.Sign(hoop.x), 0f, 0f);
        bool attacking = shooter.side == side;

        foreach (var p in players) {
            if (!Free(p)) continue;
            Vector3 spot;
            if (attacking) {
                if (p.role != PlayerRole.GS && p.role != PlayerRole.GA) continue;
                float angle = p.role == PlayerRole.GS ? -30f : 30f;
                spot = post + Quaternion.Euler(0f, angle, 0f) * outward * 1.7f;
            } else {
                if (p.role != PlayerRole.GK && p.role != PlayerRole.GD) continue;
                var mark = Opposite(p);
                if (mark == null) continue;
                spot = mark.Position + Flat(post - mark.Position).normalized * 0.9f;
            }
            p.MoveTo(NetballRules.ClampToRole(p.role, side, p.Position, spot), 0.9f);
        }
    }

    // The nearest player who can get to the ball: from inside their zone, close enough to pick it up. A ball on or just
    // past a zone line (by the post, on the circle) still counts: it used to have no chaser at all, and sat there until the
    // quarter ended. The current chaser keeps the job unless someone is clearly closer, so two players don't swap back and
    // forth. The passer of a ball nobody touched can't play it
    NetballPlayer PickChaser(Vector3 spot) {
        NetballPlayer best = null;
        float bestDist = float.MaxValue;
        foreach (var p in players) {
            if (!CanChase(p, spot)) continue;
            float d = NetballRules.Flat(p.Position, spot);
            if (d < bestDist) {
                bestDist = d;
                best = p;
            }
        }

        bool keepCurrent = chaser != null && chaser != best && players.Contains(chaser) && CanChase(chaser, spot);
        if (keepCurrent && best != null && NetballRules.Flat(chaser.Position, spot) <= bestDist + 1.5f) {
            return chaser;
        }
        return best;
    }

    bool CanChase(NetballPlayer p, Vector3 spot) {
        if (!Free(p) || p == ball.RepossessionLocked) return false;
        if (NetballRules.IsAllowed(p.role, side, spot)) return true;
        return NetballRules.Flat(NetballRules.NearestLegal(p.role, side, spot), spot) < NetballBall.PickupReach * 0.9f;
    }

    // Moves a spot out to at least 'distance' from a point
    static Vector3 KeepAway(Vector3 spot, Vector3 from, float distance) {
        Vector3 d = Flat(spot - from);
        if (d.magnitude >= distance) return spot;
        Vector3 dir = d.sqrMagnitude > 0.0001f ? d.normalized : Vector3.forward;
        return new Vector3(from.x, 0f, from.z) + dir * distance;
    }

    // =========================================================
    //  BLOCKS
    // =========================================================

    // A defender in front of a shooter whose shot is leaving the hands jumps to block it, timed so the jump is at its height
    // as the ball goes. The harder the AI, the better the timing
    void TimeBlocks() {
        var shooter = ball.ShotWindUp;
        if (shooter == null || shooter.side == side) return;

        Vector3 toHoop = Flat(NetballRules.Hoop(shooter.side) - shooter.Position).normalized;
        float lead = 0.38f;   // the jump is highest about this far into it
        foreach (var p in players) {
            if (!Free(p) || p.IsBlocking) continue;
            float d = NetballRules.Flat(p.Position, shooter.Position);
            // With the obstruction rule off a defender may block from closer, but not from on top of the shooter
            float closest = match.Rule(MatchRule.Obstruction) ? NetballRules.ObstructionDistance : 0.5f;
            if (d > 2.2f || d < closest) continue;
            if (Vector3.Dot(Flat(p.Position - shooter.Position).normalized, toHoop) < 0.4f) continue;

            var m = MindOf(p);
            if (m.blockFor != shooter) {
                m.blockFor = shooter;
                // Bots read the wind-up like a person would: easy ones are often well off, hard ones rarely
                m.blockJitter = match.RandomRange(-1f, 1f) * Mathf.Lerp(0.35f, 0.1f, difficulty);
            }
            if (shooter.ThrowReleaseIn() <= lead + m.blockJitter) {
                p.StartBlock();
                m.blockFor = null;
            }
        }
    }

    // =========================================================
    //  DECISIONS WITH THE BALL
    // =========================================================

    // The bot with the ball looks up after the catch, then shoots (from the circle) or passes to a teammate who is free. If
    // nobody gets free, it passes to the best option before the three seconds are up
    void DecideWithBall() {
        var holder = ball.Holder;
        if (holder == null || holder.side != side) {
            decidingFor = null;
            return;
        }
        if (holder.isControlled || HumanSeat || ball.ThrowPending || match.AIShotPending) return;

        if (decidingFor != holder) {
            decidingFor = holder;
            shotConsidered = false;
            // Real netballers move the ball on quickly, well inside the three seconds. A harder bot sees the pass sooner and
            // gives up waiting for a free teammate sooner (about 0.4 s and 1.6 s on easy, 0.25 s and 1.2 s on hard)
            firstLook = Mathf.Lerp(0.45f, 0.2f, difficulty) * holder.Hurry + match.RandomRange(-0.05f, 0.1f);
            mustGo = Mathf.Min(2.4f, Mathf.Lerp(1.7f, 1.1f, difficulty) * holder.Hurry + match.RandomRange(-0.1f, 0.1f));
        }
        float held = ball.HoldTime;
        if (held < Mathf.Max(firstLook, MinHold)) return;

        // A shot is thought about once, when the catch is in the circle
        if (!shotConsidered && match.MayShoot(holder)) {
            shotConsidered = true;
            if (WantsToShoot(holder)) {
                match.ChooseShot(holder, Mathf.Lerp(1.4f, 0.9f, difficulty));
                return;
            }
        }

        if (match.Now < nextPassLook) return;
        nextPassLook = match.Now + 0.12f;

        // A teammate breaking into open space gets the ball thrown into that space
        if (TryLeadPassAny(holder)) return;

        NetballPlayer target = BestPassTarget(holder, null, out bool safe);
        if (target == null) {
            if (held >= mustGo && match.MayShoot(holder)) match.ShootBy(holder);
            return;
        }
        if (safe) {
            match.PassBy(holder, target, StyleFor(holder, target));
        } else if (held >= mustGo) {
            // Time is nearly up and nobody is free: the safest pass there is, wherever it goes
            var safest = BestPassTarget(holder, null, out _, true);
            if (safest != null) match.PassBy(holder, safest, StyleFor(holder, safest));
        }
    }

    // A teammate running onto a lead gets the ball thrown into the space they are running to, not to where they are now, when
    // that space is open: a run of 1.2-7 m, no opponent within 1.6 m of the spot, a clear lane, and a legal pass. Of those
    // on a lead, the most open spot goes
    bool TryLeadPassAny(NetballPlayer holder) {
        NetballPlayer best = null;
        Vector3 bestSpot = Vector3.zero;
        float bestOpen = 0f;
        foreach (var t in players) {
            if (t == holder || t.outOfPlay) continue;
            var m = MindOf(t);
            if (m.move != Move.Lead) continue;
            Vector3 spot = NetballRules.ClampToRole(t.role, side, t.Position, m.spot);
            float run = NetballRules.Flat(t.Position, spot);
            if (run < 1.2f || run > 7f) continue;
            float d = NetballRules.Flat(holder.Position, spot);
            if (d < 3f || d > NetballMatch.LeadPassRange) continue;
            if (!match.IsLegalPass(holder.Position, spot)) continue;
            float open = NearestOpponentDistance(spot);
            if (open < 1.6f || LaneClearance(holder.Position, spot) < 1.2f) continue;
            if (open > bestOpen) {
                bestOpen = open;
                best = t;
                bestSpot = spot;
            }
        }
        return best != null && match.LeadPassBy(holder, best, bestSpot);
    }

    // Close in, a shooter nearly always shoots. Further out they'd rather pass to the other shooter if that one is closer and free
    bool WantsToShoot(NetballPlayer holder) {
        Vector3 hoop = NetballRules.Hoop(side);
        float d = NetballRules.Flat(holder.Position, hoop);
        float willing = holder.ShootWillingness * (d < 2.5f ? 1.1f : d < 3.6f ? 0.9f : 0.55f);
        var other = PlayerFor(holder.role == PlayerRole.GS ? PlayerRole.GA : PlayerRole.GS);
        if (other != null && match.MayShoot(other) && NetballRules.Flat(other.Position, hoop) < d - 1.5f
            && NearestOpponentDistance(other.Position) > 1.8f) willing *= 0.4f;
        return match.RandomValue() < willing;
    }

    // How the ball goes to a teammate: a high ball over a tight defender to a shooter in the circle (caught with a jump),
    // now and again a lob for a long pass or a low pass for a short one, and a flat chest pass otherwise
    public NetballBall.PassStyle StyleFor(NetballPlayer holder, NetballPlayer to) {
        var marker = Other.PlayerFor(NetballRules.MarkingRole(to.role));
        float d = NetballRules.Flat(holder.Position, to.Position);
        bool tight = marker != null && NetballRules.Flat(marker.Position, to.Position) < 1.7f;
        if (NetballRules.InAttackCircle(side, to.Position) && tight) return NetballBall.PassStyle.Lob;
        if (d > 13f && match.RandomValue() < 0.4f) return NetballBall.PassStyle.Lob;
        if (d < 7f && match.RandomValue() < 0.25f) return NetballBall.PassStyle.Low;
        return NetballBall.PassStyle.Chest;
    }

    // The teammate with the best option. 'aim' (optional) is a direction the human is facing, which is a bonus.
    public NetballPlayer BestPassTarget(NetballPlayer holder, Vector3? aim) {
        return BestPassTarget(holder, aim, out _);
    }

    // Each teammate is judged where they will be when the ball gets there, so a player on a lead is passed to ahead of them.
    // Illegal passes are never options. 'safe' says the chosen one is free: room around them and a clear lane
    NetballPlayer BestPassTarget(NetballPlayer holder, Vector3? aim, out bool safe, bool safest = false) {
        NetballPlayer best = null;
        float bestScore = float.MinValue;
        safe = false;
        Vector2 from = NetballRules.ToTeam(side, holder.Position);
        bool holderInCircle = NetballRules.InAttackCircle(side, holder.Position);

        foreach (var t in players) {
            if (t == holder || t.outOfPlay) continue;

            float flight = Mathf.Clamp(NetballRules.Flat(holder.Position, t.Position) / NetballBall.ChestSpeed, 0.3f, 1.5f);
            Vector3 catchAt = t.Position + t.Velocity * flight;
            catchAt.y = 0f;
            if (!NetballRules.IsAllowed(t.role, side, catchAt)) catchAt = t.Position;

            float d = NetballRules.Flat(holder.Position, catchAt);
            if (d < 2.5f || d > 24f) continue;
            if (!match.IsLegalPass(holder.Position, catchAt) || !match.IsLegalPass(holder.Position, t.Position)) continue;

            float score = 0f;

            // Open players are good options. Defenders are judged where they are heading too
            float open = NearestOpponentDistance(catchAt, flight * 0.6f);
            score += Mathf.Clamp01((open - 1.2f) / 2.5f) * 35f;

            // A pass through a defender is a turnover waiting to happen
            float lane = LaneClearance(holder.Position, catchAt);
            score += lane < 1.1f ? -30f : Mathf.Clamp01((lane - 1.1f) / 2f) * 10f;

            // Moving the ball forward, toward the hoop. This is what keeps the ball moving into scoring positions.
            score += (NetballRules.ToTeam(side, catchAt).x - from.x) * 2.5f;

            // Getting the ball to a shooter in the circle is worth the most
            if (!holderInCircle && NetballRules.InAttackCircle(side, catchAt) && (t.role == PlayerRole.GS || t.role == PlayerRole.GA)) score += 18f;
            if (CanShootFrom(t)) score += 6f;

            // Medium-length passes are safest. Risk-takers are less bothered by a long ball.
            score -= Mathf.Abs(d - 8f) * 0.8f / holder.Risk;

            // A receiver tight to the sideline tends to run the ball out
            if (NetballRules.NearSideline(catchAt, 1.2f)) score -= 10f;

            // Don't keep passing straight back
            if (ball.LastThrower == t) score -= 8f;

            if (aim.HasValue) {
                Vector3 dir = Flat(catchAt - holder.Position).normalized;
                score += Vector3.Dot(aim.Value.normalized, dir) * 25f;
            }

            score += match.RandomRange(-1f, 1f) * Mathf.Lerp(7f, 1.5f, difficulty);

            // Under pressure, the room around the receiver and the lane count most, then going forward
            float forward = NetballRules.ToTeam(side, catchAt).x - from.x;
            if (safest) score = Mathf.Min(open, 4f) * 10f + Mathf.Min(lane, 4f) * 8f + forward * 1.2f + match.RandomRange(0f, 2f);

            if (score > bestScore) {
                bestScore = score;
                best = t;
                // A shooter in the circle is fed with a high ball over their defender, so a little less room will do
                bool feed = (t.role == PlayerRole.GS || t.role == PlayerRole.GA) && NetballRules.InAttackCircle(side, catchAt);
                safe = (open >= 1.5f && lane >= 1.0f) || (feed && open >= 0.9f && lane >= 0.7f);
            }
        }
        return best;
    }

    bool OpponentWithin(Vector3 p, float radius) {
        foreach (var o in Other.players) {
            if (NetballRules.Flat(p, o.Position) <= radius) return true;
        }
        return false;
    }

    // The nearest opponent to a point, with the opponents moved on along their run for 'ahead' seconds
    float NearestOpponentDistance(Vector3 p, float ahead = 0f) {
        float best = 99f;
        foreach (var o in Other.players) {
            best = Mathf.Min(best, NetballRules.Flat(p, o.Position + o.Velocity * ahead));
        }
        return best;
    }

    // Closest any opponent gets to the line from a to b
    float LaneClearance(Vector3 a, Vector3 b) {
        float best = 99f;
        Vector3 ab = Flat(b - a);
        float len2 = ab.sqrMagnitude;

        foreach (var o in Other.players) {
            Vector3 ao = Flat(o.Position - a);
            float t = len2 > 0.001f ? Mathf.Clamp01(Vector3.Dot(ao, ab) / len2) : 0f;
            Vector3 closest = a + ab * t;
            best = Mathf.Min(best, NetballRules.Flat(closest, o.Position));
        }
        return best;
    }

    static Vector3 Flat(Vector3 v) {
        return new Vector3(v.x, 0f, v.z);
    }
}
