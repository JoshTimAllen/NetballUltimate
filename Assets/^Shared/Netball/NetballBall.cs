using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// The ball. It is held by a player, in flight, loose on the floor, or dead during a restart.
// Passes and shots are scripted arcs, so they are predictable. Catching is automatic when an athlete's reach covers the
// ball, and the catch they make depends on how high it is: a jump catch above the head, a low catch near the floor, the
// regular catch between. The receiver gets ready for the catch just before the ball arrives. CATCH is an interception
// attempt: the game picks the best kind for where the ball is and how close it is, and the athlete's attributes decide
// how likely it is to work. Defenders the AI runs make the same attempts when a pass comes past them.
public class NetballBall : MonoBehaviour {
    public enum State { Dead, Held, InFlight, Loose }

    // How a pass travels: a flat chest pass, a high lob over a defender (caught with a jump), or a low pass (caught low)
    public enum PassStyle { Chest, Lob, Low }

    // What is in the air: a pass, a shot, a deflection off a defender, or a rebound off the goalpost
    public enum FlightKind { Pass, Shot, Deflection, Rebound }

    public const float PassSpeed = 13f;
    public const float ChestSpeed = 14f;
    public const float LobSpeed = 10.5f;
    public const float LowSpeed = 12.5f;
    public const float ThrowerLockout = 0.35f;   // the shooter can't take their own rebound straight away
    public const float MinCatchTime = 0.2f;      // nothing can be caught in the first moments of flight
    public const float DropLockout = 0.6f;       // the player who dropped a loose ball waits before picking it up
    public const float PickupReach = 1.0f;
    public const float WatchRange = 6f;         // athletes this close to the ball turn to watch it
    public const float WatchTime = 0.2f;        // how long a turn to watch the ball lasts (refreshed while it is close)
    public const float CatchCooldown = 1f;       // after a missed attempt the athlete waits this long
    public const float PassAccuracyScale = 1.2f; // metres of aim error for an athlete with no accuracy
    public const float CatchAheadSeconds = 0.22f;// the receiver starts the catch this long before the ball arrives
    const float ReceiverReachBonus = 0.25f;      // the receiver is reaching for the ball, so gets a little further
    const float JumpCatchExtraReach = 0.8f;      // flat metres past the catch range a receiver running onto the ball can dive
    const float JumpCatchMinSpeed = 1.5f;        // metres a second toward the ball, facing it, before the dive is on
    const float InterceptReachShare = 0.7f;      // anyone else takes a pass without trying only when it comes nearly at them
    const float OpenSideOffset = 0.5f;           // a pass is put this far to the side of the receiver away from their defender
    const float WideReboundMiss = 0.45f;         // a miss off the far side of the ring by more than this goes over the goal line
    const float Gravity = 9.8f;

    // How high the shooter throws, from the up/down aim: 0 is a flat shot, 1 a high loft. A flat shot is easier to keep on
    // target but a tall defender can reach it; a high loft gets over the hands but spreads more. The aim curve uses the same
    // arc, so what is shown is what flies
    public static float ShotLoft(float aimHeight) {
        return Mathf.Clamp01((aimHeight - (NetballRules.HoopHeight - NetballMatch.AimHeightRange)) / (2f * NetballMatch.AimHeightRange));
    }

    public static float ShotArcFor(float aimHeight) {
        return ArcForLoft(ShotLoft(aimHeight));
    }

    // The arc for a loft from 0 (flat) to 1 (high). Flat shots can be blocked by most defenders who time the jump, the middle
    // only by tall ones who time it well, and high lofts by nobody (see NetballMatch.OnShotReleased)
    public static float ArcForLoft(float loft) {
        return Mathf.Lerp(0.6f, 3.0f, Mathf.Clamp01(loft));
    }

    // A shot went in (the side that scored)
    public event Action<TeamSide> GoalScored;
    // The ball landed outside the court (the landing spot and the side that last touched it)
    public event Action<Vector3, TeamSide> WentOutOfCourt;
    // A shot has left the shooter's hands. The match checks for a block
    public event Action<NetballPlayer> ShotReleased;
    // Sound effects for passes, shots and catches
    public event Action<NetballSfx> Effect;

    // Running totals, for checking how the game plays out
    [HideInInspector] public int passes, catches, interceptions, shots, shotsScored, drops, outs, catchPresses, assistedCatches, blocks;

    // A match started over: its counts start again
    public void ResetStats() {
        passes = catches = interceptions = shots = shotsScored = drops = outs = catchPresses = assistedCatches = blocks = 0;
    }

    NetballMatch match;

    public State CurrentState { get; private set; } = State.Dead;
    public NetballPlayer Holder { get; private set; }
    public NetballPlayer Receiver { get; private set; }
    public NetballPlayer LastThrower { get; private set; }
    public TeamSide LastTouchSide { get; private set; }
    public Vector3 LandingPoint { get; private set; }
    public FlightKind Kind { get { return kind; } }

    public float HoldTime { get { return CurrentState == State.Held ? holdElapsed : 0f; } }
    public Vector3 Position { get { return transform.position; } }
    public bool IsLive { get { return CurrentState == State.InFlight || CurrentState == State.Loose; } }

    // The pivot spot for footwork: where the athlete with the ball comes to a stop. Set once they have stopped.
    public Vector3 HoldAnchor { get; private set; }
    public bool AnchorLocked { get { return anchorLocked; } }

    // The player who released the last pass may not touch it again until someone else has (rule 11.6). Null when nobody is
    // locked out: after a shot (a rebound off the post is anyone's), a deflection, or once another player has touched it
    public NetballPlayer RepossessionLocked { get { return repossessionLock; } }

    float holdElapsed;        // seconds held. Aiming a shot counts too: a shooter has three seconds as well (rule 9.6b)

    // A pass or shot in the hand, waiting for the animation to reach its release point. The clock doesn't run meanwhile
    NetballPlayer pendingThrower;
    System.Action pendingLaunch;
    bool pendingIsShot;
    // A throw this device can't see starting (another device runs the thrower). It shows the flag the host sends
    bool replicatedThrowPending;
    public bool ThrowPending {
        get { return pendingThrower != null || (Holder != null && Holder.DrivenRemotely && replicatedThrowPending); }
    }

    // The shooter whose shot is leaving the hands right now (the throw has started, the ball hasn't gone yet). Defenders
    // time their block jumps from this
    public NetballPlayer ShotWindUp { get { return pendingThrower != null && pendingIsShot ? pendingThrower : null; } }

    // Who a flat pass is about to go to, while the thrower winds up (null: no such throw). A defender can get ready for it
    NetballPlayer pendingTo;
    bool pendingLob;
    public NetballPlayer PassWindUpTo { get { return pendingThrower != null && !pendingIsShot && !pendingLob ? pendingTo : null; } }

    // How long a flat pass between two points is in the air
    public static float FlatPassTime(Vector3 from, Vector3 to) { return Mathf.Clamp(NetballRules.Flat(from, to) / ChestSpeed, 0.3f, 1.9f); }

    // The pose plays, and the ball leaves the hand when it reaches the release point (or after the fallback time)
    void StartThrow(NetballPlayer from, string pose, float fallbackSeconds, bool shot, System.Action launch) {
        pendingThrower = from;
        pendingLaunch = launch;
        pendingIsShot = shot;
        from.StartThrow(pose, fallbackSeconds);
    }

    void UpdatePendingThrow() {
        if (Holder != pendingThrower) {
            pendingThrower = null;
            pendingLaunch = null;
            return;
        }
        if (!pendingThrower.ThrowReleaseReached) return;

        var throwerNow = pendingThrower;
        var launch = pendingLaunch;
        pendingThrower = null;
        pendingLaunch = null;
        throwerNow.EndThrow();
        launch();
    }

    bool anchorLocked;
    const float SettleSeconds = 0.12f;   // a caught ball eases into the hand over this long
    Vector3 settleFrom;
    float settleLeft;
    // A flight is a throw under gravity: it leaves flightStart at flightVelocity and falls at flightGravity, reaching
    // flightEnd after flightTime. Knowing those, any device can work out where the ball is at any moment of the flight
    Vector3 flightStart;
    Vector3 flightEnd;
    Vector3 flightVelocity;
    float flightGravity;
    float flightTime;
    float flightClock;
    float arcHeight;
    // A missed shot's rebound is rolled when the shot leaves the hands, so every device sends it the same way
    bool hasRebound;
    Vector3 reboundEnd;
    float reboundTime;
    float reboundArc;
    FlightKind kind;
    bool shotScores;
    bool catchPrepared;       // the receiver has started the catch for this pass
    NetballPlayer thrower;
    NetballPlayer repossessionLock;
    float looseSince;
    NetballPlayer lastDropper;
    float dropSpeed;          // a goal falls through the net
    bool dropping;
    readonly HashSet<NetballPlayer> interceptTried = new HashSet<NetballPlayer>();

    public void Setup(NetballMatch m) {
        match = m;
    }

    // =========================================================
    //  NETWORK
    //  The device that runs the athlete in possession owns the ball. It throws, and sends the launch: where the ball left
    //  the hands, its velocity and the gravity it falls at, where it lands, and for a shot whether it goes in and where a
    //  miss rebounds. The other device flies the same flight, starting half a ping in, so both see the ball in the same
    //  place. Each device decides catches and pickups only for the athletes it runs, and sends them as holds. The host is
    //  the referee: it places the ball for restarts, and when both devices claim the same ball, the host's claim stands.
    //  Every launch and placing has an id, so a claim on a ball that has since moved on is turned down.
    // =========================================================

    const byte EventLaunch = 0;
    const byte EventHold = 1;
    const byte EventPlace = 2;
    const byte EventSync = 3;
    const int GuestFlightBit = 0x10000000;   // ids made on a guest's device, so they never match the host's
    const int ReboundBit = 0x20000000;       // a rebound's id is its shot's id with this set, on every device

    public int FlightId { get; private set; }
    int flightCounter;
    bool applyingRemote;

    NetballNet Net { get { return match != null ? match.Net : null; } }
    bool Sharing { get { return Net != null && !applyingRemote; } }

    int NextFlightId() {
        flightCounter = (flightCounter + 1) & 0x0FFFFFFF;
        return flightCounter | (match.IsClientView ? GuestFlightBit : 0);
    }

    // Where the ball is this long after it left the hands
    Vector3 FlightPoint(float clock) {
        float t = Mathf.Clamp(clock, 0f, flightTime);
        return flightStart + flightVelocity * t + Vector3.down * (0.5f * flightGravity * t * t);
    }

    void ShareLaunch() {
        if (!Sharing) return;
        Net.SendBall(w => {
            w.Write(EventLaunch);
            WriteFlight(w);
        });
    }

    void ShareHold(NetballPlayer player, bool isCatch) {
        if (!Sharing) return;
        Net.SendBall(w => {
            w.Write(EventHold);
            w.Write(FlightId);
            w.Write(player.id);
            w.Write(isCatch);
        });
    }

    // Host: the whole ball, to put a guest's device right after a claim the host turned down
    public void WriteSync(BinaryWriter w) {
        w.Write(EventSync);
        w.Write((byte)CurrentState);
        w.Write(IdOf(Holder));
        w.Write(flightClock);
        w.Write(transform.position.x);
        w.Write(transform.position.y);
        w.Write(transform.position.z);
        WriteFlight(w);
    }

    void WriteFlight(BinaryWriter w) {
        w.Write(FlightId);
        w.Write(IdOf(thrower));
        w.Write(IdOf(Receiver));
        w.Write((byte)kind);
        NetballWire.Write(w, flightStart);
        NetballWire.Write(w, flightVelocity);
        w.Write(flightGravity);
        w.Write(flightTime);
        NetballWire.Write(w, flightEnd);
        w.Write(shotScores);
        w.Write(hasRebound);
        NetballWire.Write(w, reboundEnd);
        w.Write(reboundTime);
        w.Write(reboundArc);
    }

    void ReadFlight(BinaryReader r) {
        FlightId = r.ReadInt32();
        thrower = match.PlayerById(r.ReadInt32());
        Receiver = match.PlayerById(r.ReadInt32());
        kind = (FlightKind)r.ReadByte();
        flightStart = NetballWire.ReadVector(r);
        flightVelocity = NetballWire.ReadVector(r);
        flightGravity = NetballWire.ReadFinite(r);
        flightTime = Mathf.Max(0.2f, NetballWire.ReadFinite(r));
        flightEnd = NetballWire.ReadVector(r);
        shotScores = r.ReadBoolean();
        hasRebound = r.ReadBoolean();
        reboundEnd = NetballWire.ReadVector(r);
        reboundTime = NetballWire.ReadFinite(r);
        reboundArc = NetballWire.ReadFinite(r);
        arcHeight = flightGravity * flightTime * flightTime / 8f;
    }

    // A ball event from the other device. fromHost: the host's word always stands. From the guest, a throw or a catch is
    // only taken while it still fits the ball here. Returns false when the host turns it down
    public bool ApplyRemote(BinaryReader r, bool fromHost) {
        byte type = r.ReadByte();
        bool accepted = false;
        applyingRemote = true;
        try {
            switch (type) {
                case EventLaunch:
                    accepted = ApplyLaunch(r, fromHost);
                    break;
                case EventHold:
                    accepted = ApplyHold(r, fromHost);
                    break;
                case EventPlace:
                    if (!fromHost) break;
                    int id = r.ReadInt32();
                    Place(NetballWire.ReadVector(r));
                    FlightId = id;
                    accepted = true;
                    break;
                case EventSync:
                    if (fromHost) ApplySync(r);
                    accepted = true;
                    break;
            }
        }
        finally {
            applyingRemote = false;
        }
        // A shot from the other device: the host checks it for a block now, and a block it calls is sent on like any throw
        if (remoteShooter != null) {
            var shooter = remoteShooter;
            remoteShooter = null;
            ShotReleased?.Invoke(shooter);
        }
        return accepted;
    }

    NetballPlayer remoteShooter;

    bool ApplyLaunch(BinaryReader r, bool fromHost) {
        // Read it all first, then check it against the ball here
        var before = (FlightId, thrower, Receiver, kind, flightStart, flightVelocity, flightGravity, flightTime, flightEnd, shotScores,
            hasRebound, reboundEnd, reboundTime, reboundArc, arcHeight);
        ReadFlight(r);
        if (!fromHost && (!match.IsPlaying || thrower == null || Holder != thrower)) {
            (FlightId, thrower, Receiver, kind, flightStart, flightVelocity, flightGravity, flightTime, flightEnd, shotScores,
                hasRebound, reboundEnd, reboundTime, reboundArc, arcHeight) = before;
            return false;
        }

        pendingThrower = null;
        pendingLaunch = null;
        if (thrower != null) StartFlightFrom(thrower);
        // The other device threw a moment ago: the ball has been in the air for about half a ping
        flightClock = Net != null ? Net.OneWaySeconds : 0f;
        transform.position = FlightPoint(flightClock);

        if (kind == FlightKind.Pass) {
            passes++;
            match.NotePassReleased();
        }
        else if (kind == FlightKind.Shot) {
            shots++;
            remoteShooter = thrower;
        }
        if (Net != null && Net.IsHost) match.PlaySfxFromHost(kind == FlightKind.Shot ? NetballSfx.Shoot : NetballSfx.Pass);
        return true;
    }

    // The bookkeeping a flight starts with, wherever it was thrown
    void StartFlightFrom(NetballPlayer from) {
        ascentTried.Clear();
        descentTried.Clear();
        interceptTried.Clear();
        catchPrepared = false;
        dropping = false;
        repossessionLock = kind == FlightKind.Pass && match.Rule(MatchRule.Repossession) ? from : null;
        Holder = null;
        LastThrower = from;
        LastTouchSide = from.side;
        LandingPoint = new Vector3(flightEnd.x, 0f, flightEnd.z);
        CurrentState = State.InFlight;
    }

    bool ApplyHold(BinaryReader r, bool fromHost) {
        int id = r.ReadInt32();
        NetballPlayer player = match.PlayerById(r.ReadInt32());
        bool isCatch = r.ReadBoolean();
        if (player == null) return fromHost;
        if (!fromHost && (id != FlightId || !IsLive || !match.IsPlaying)) return false;

        if (isCatch) {
            catches++;
            if (CurrentState == State.InFlight && kind == FlightKind.Pass && thrower != null && player.side != thrower.side) interceptions++;
            if (Net != null && Net.IsHost) match.PlaySfxFromHost(NetballSfx.Catch);
        }
        pendingThrower = null;
        pendingLaunch = null;
        HoldBy(player);
        return true;
    }

    void ApplySync(BinaryReader r) {
        var state = (State)r.ReadByte();
        NetballPlayer holder = match.PlayerById(r.ReadInt32());
        float clock = r.ReadSingle();
        Vector3 at = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        ReadFlight(r);
        pendingThrower = null;
        pendingLaunch = null;
        if (state == State.Held && holder != null) {
            HoldBy(holder);
            return;
        }
        Holder = null;
        CurrentState = state;
        flightClock = clock;
        transform.position = at;
    }

    public void HoldBy(NetballPlayer player) {
        HoldBy(player, false);
    }

    void HoldBy(NetballPlayer player, bool isCatch) {
        Holder = player;
        CurrentState = State.Held;
        holdElapsed = 0f;
        anchorLocked = false;
        HoldAnchor = player.Position;
        player.OneStep.Reset();
        LastTouchSide = player.side;
        Receiver = null;
        thrower = null;
        kind = FlightKind.Pass;
        dropping = false;
        if (player != repossessionLock) repossessionLock = null;
        settleFrom = transform.position;
        settleLeft = isCatch && NetballRules.Flat(settleFrom, player.Position) < 3f ? SettleSeconds : 0f;
        if (settleLeft <= 0f) transform.position = HandOf(player);
        ShareHold(player, isCatch);
    }

    // Puts the ball down on a spot for a restart. Nobody can pick it up until it is given to a player.
    public void Place(Vector3 spot) {
        if (Sharing) {
            FlightId = NextFlightId();
            int id = FlightId;
            Net.SendBall(w => {
                w.Write(EventPlace);
                w.Write(id);
                NetballWire.Write(w, spot);
            });
        }
        pendingThrower = null;
        pendingLaunch = null;
        Holder = null;
        Receiver = null;
        thrower = null;
        repossessionLock = null;
        kind = FlightKind.Pass;
        dropping = false;
        CurrentState = State.Dead;
        transform.position = new Vector3(spot.x, NetballRules.BallRadius, spot.z);
    }

    // A pass: the ball stays in the hand until the animation releases it, so it leaves from where the hand is
    public void Pass(NetballPlayer from, NetballPlayer to, PassStyle style = PassStyle.Chest) {
        if (ThrowPending) return;
        pendingTo = to;
        pendingLob = style == PassStyle.Lob;
        StartThrow(from, NetballPlayer.PassPose, 1.5f, false, () => LaunchPass(from, to, style));
    }

    void LaunchPass(NetballPlayer from, NetballPlayer to, PassStyle style) {
        Vector3 start = HandOf(from);
        Vector3 aim = to.Position;
        float speed = SpeedFor(style);
        float time = 0f;

        // Lead the receiver so the ball meets them where they are going
        for (int i = 0; i < 2; i++) {
            time = Mathf.Clamp(NetballRules.Flat(start, aim) / speed, 0.3f, 1.9f);
            aim = to.Position + to.Velocity * time;
        }

        // The ball goes to the receiver's open side, away from the defender marking them
        aim += OpenSide(to, aim) * OpenSideOffset;

        // A less accurate passer drops the ball a little short, more on a long pass. No dice: the same pass lands the same
        aim = ShortOfMark(start, aim, from);

        // The lead can carry the aim past the sideline. A pass that goes over is out, and the other side takes the throw-in
        aim.y = AimHeight(style, to);
        Launch(start, aim, time, ArcFor(style, NetballRules.Flat(start, aim)), from, to, FlightKind.Pass);
        passes++;
        Effect?.Invoke(NetballSfx.Pass);
        ShareLaunch();
    }

    // The way from the nearest opponent to the receiver, flat on the court (zero with no opponent close by)
    Vector3 OpenSide(NetballPlayer to, Vector3 at) {
        NetballPlayer near = null;
        float nearest = 2.5f;
        foreach (var o in match.Players) {
            if (o.side == to.side) continue;
            float d = NetballRules.Flat(o.Position, at);
            if (d < nearest) {
                nearest = d;
                near = o;
            }
        }
        if (near == null) return Vector3.zero;
        Vector3 away = at - near.Position;
        away.y = 0f;
        return away.sqrMagnitude > 0.0001f ? away.normalized : Vector3.zero;
    }

    static float SpeedFor(PassStyle style) {
        switch (style) {
            case PassStyle.Lob: return LobSpeed;
            case PassStyle.Low: return LowSpeed;
        }
        return ChestSpeed;
    }

    // Where the pass arrives: over the receiver's head for a lob (a jump catch), at the knees for a low pass, the chest otherwise
    static float AimHeight(PassStyle style, NetballPlayer to) {
        switch (style) {
            case PassStyle.Lob: return to.StandReach + to.Jump * 0.7f;
            case PassStyle.Low: return 0.6f;
        }
        return to.Height * 0.74f;
    }

    // How high above the straight line the ball rises at the middle of the pass
    static float ArcFor(PassStyle style, float distance) {
        switch (style) {
            case PassStyle.Lob: return Mathf.Clamp(1.4f + distance * 0.06f, 1.6f, 2.4f);
            case PassStyle.Low: return Mathf.Clamp(0.15f + distance * 0.02f, 0.15f, 0.4f);
        }
        return Mathf.Clamp(0.8f + distance * 0.06f, 1.0f, 1.6f);
    }

    // A pass into space: thrown to a spot for a teammate to run onto. The ball leaves the hand at the release point, like any
    // other pass, and hangs long enough for the runner to get there at full speed, so a longer run means a higher, slower ball
    public void PassTo(NetballPlayer from, Vector3 spot, NetballPlayer runner) {
        if (ThrowPending) return;
        pendingTo = null;   // into space: no receiver to read it from
        StartThrow(from, NetballPlayer.PassPose, 1.5f, false, () => LaunchPassTo(from, spot, runner));
    }

    const float LeadPassMaxTime = 2.2f;   // the longest a pass into space hangs in the air

    void LaunchPassTo(NetballPlayer from, Vector3 spot, NetballPlayer runner) {
        Vector3 start = HandOf(from);
        Vector3 aim = spot;

        // A less accurate passer drops the ball a little short, more on a long pass. No dice: the same pass lands the same
        aim = ShortOfMark(start, aim, from);
        if (runner != null) aim = NetballRules.NearestLegal(runner.role, runner.side, aim);
        aim.y = NetballRules.ChestHeight;

        float flat = NetballRules.Flat(start, aim);
        float time = flat / ChestSpeed;
        if (runner != null) {
            float run = Mathf.Max(0f, NetballRules.Flat(runner.Position, aim) - runner.Reach);
            time = Mathf.Max(time, run / runner.maxSpeed + 0.3f);
        }
        time = Mathf.Clamp(time, 0.3f, LeadPassMaxTime);
        // A ball in the air longer has to go higher: a real throw rises g t^2 / 8 above its straight line
        float arc = Mathf.Clamp(Mathf.Max(ArcFor(PassStyle.Chest, flat), Gravity * time * time / 8f * 0.75f), 1f, 4.2f);
        Launch(start, aim, time, arc, from, runner, FlightKind.Pass);
        passes++;
        Effect?.Invoke(NetballSfx.Pass);
        ShareLaunch();
    }

    // Where a pass lands for its passer's accuracy: short of the mark by (1.1 - accuracy) x PassAccuracyScale, scaled up to
    // the full amount over 12 m. A typical passer is about 0.1 m short, a poor one over 0.3 m
    Vector3 ShortOfMark(Vector3 start, Vector3 aim, NetballPlayer from) {
        Vector3 back = start - aim;
        back.y = 0f;
        float length = back.magnitude;
        if (length < 0.01f) return aim;
        float error = Mathf.Max(0f, 1.1f - from.Accuracy) * PassAccuracyScale * Mathf.Clamp(length / 12f, 0.3f, 1f);
        return aim + back / length * error;
    }

    // A shot to a chosen landing point on the goal. It only goes in if that point is inside the ring. A miss comes back off
    // the ring (see Rebound).
    public void ShootAt(NetballPlayer shooter, Vector3 landing, bool scores, float arc) {
        if (ThrowPending) return;
        StartThrow(shooter, NetballPlayer.ShotPose, 1.5f, true, () => LaunchShotAt(shooter, landing, scores, arc));
    }

    void LaunchShotAt(NetballPlayer shooter, Vector3 landing, bool scores, float arc) {
        Vector3 start = HandOf(shooter);
        float time = Mathf.Clamp(NetballRules.Flat(start, landing) / PassSpeed * 1.2f, 0.6f, 1.4f);
        Launch(start, landing, time, arc, shooter, null, FlightKind.Shot);
        shotScores = scores;
        if (!scores) RollRebound();
        shots++;
        Effect?.Invoke(NetballSfx.Shoot);
        ShareLaunch();
        ShotReleased?.Invoke(shooter);
    }

    // Shot defence: who has already had their go at the shot on the way down
    readonly HashSet<NetballPlayer> ascentTried = new HashSet<NetballPlayer>();
    readonly HashSet<NetballPlayer> descentTried = new HashSet<NetballPlayer>();

    // The shot in the air: whether it is a shot, who took it, whether it would go in, and how far through its flight it is
    public bool ShotInFlight { get { return CurrentState == State.InFlight && kind == FlightKind.Shot; } }
    public NetballPlayer ShotShooter { get { return kind == FlightKind.Shot ? thrower : null; } }
    public bool ShotWouldScore { get { return shotScores; } }
    public float ShotProgress { get { return flightTime > 0f ? flightClock / flightTime : 0f; } }
    // Where the ball in the air will be this many seconds from now (CATCH runs a person's defender into a pass with it)
    public Vector3 PointIn(float seconds) {
        return FlightPoint(flightClock + seconds);
    }

    // Seconds until the ball in the air comes down. 0 when it isn't in the air
    public float FlightTimeLeft { get { return CurrentState == State.InFlight ? Mathf.Max(0f, flightTime - flightClock) : 0f; } }

    // How high the ball in the air is when it has travelled this far along the floor from where it left the hands
    public float HeightAtFlatDistance(float distance) {
        float total = NetballRules.Flat(flightStart, flightEnd);
        float t = total > 0.01f ? Mathf.Clamp01(distance / total) : 0f;
        return Mathf.Lerp(flightStart.y, flightEnd.y, t) + arcHeight * 4f * t * (1f - t);
    }

    // Where a spot is against the ball's line of flight: how far along it from where the ball left the hands, how far to the
    // side of it, and the flat length of the whole flight
    public void FlightLine(Vector3 at, out float along, out float side, out float length) {
        Vector3 line = flightEnd - flightStart;
        line.y = 0f;
        length = line.magnitude;
        Vector3 rel = at - flightStart;
        rel.y = 0f;
        if (length < 0.01f) {
            along = 0f;
            side = rel.magnitude;
            return;
        }
        Vector3 dir = line / length;
        along = Vector3.Dot(rel, dir);
        side = (rel - dir * along).magnitude;
    }

    // Where the ball left the hands on its current flight
    public Vector3 FlightStartPoint { get { return flightStart; } }

    // How long the flight in the air takes from leaving the hands to coming down
    public float FlightDuration { get { return flightTime; } }

    // Each athlete gets one go at a shot on the way up, and one on the way down. True the first time
    public bool TryDefend(NetballPlayer p, bool descending) {
        return (descending ? descentTried : ascentTried).Add(p);
    }

    // Whether an athlete can get a hand to the ball right now, jumping if they need to
    public bool InReachOf(NetballPlayer q) {
        Vector3 at = transform.position;
        return at.y <= q.StandReach + q.Jump * 1.5f && NetballRules.Flat(q.Position, at) <= q.Reach + 0.5f;
    }

    // A block or a deflection: the ball leaves from where it is, as a flight that is not a shot. Anyone may take it,
    // the player who touched it too
    public void Deflect(NetballPlayer by, Vector3 landing) {
        Vector3 start = transform.position;
        float time = Mathf.Clamp(NetballRules.Flat(start, landing) / PassSpeed, 0.35f, 1.2f);
        Launch(start, landing, time, 0.8f, by, null, FlightKind.Deflection);
        Effect?.Invoke(NetballSfx.Pass);
        ShareLaunch();
    }

    // Whether an athlete can make an interception attempt on the ball right now
    public bool CanIntercept(NetballPlayer p) {
        if (p == null || !IsLive || Holder == p || p.outOfPlay || match.Now < p.nextCatchTime) return false;
        if (p == repossessionLock) return false;
        if (CurrentState == State.InFlight && (flightClock < MinCatchTime || (p == thrower && flightClock < ThrowerLockout))) return false;
        return NetballIntercept.Best(p, transform.position).type != InterceptType.None;
    }

    // CATCH: the best interception for this athlete. With the ball inside their clean reach they take it; at the edge of
    // their reach they miss (no dice: where they are and when they press decides it). A miss puts them on a short cooldown,
    // and they still go for it, so the reach or the jump shows
    public bool RequestCatch(NetballPlayer p) {
        if (!CanIntercept(p)) {
            if (p != null && p.isControlled && IsLive && match.Now >= p.nextCatchTime) {
                match.Notice(p == repossessionLock ? "SOMEONE ELSE MUST TOUCH IT FIRST" : "OUT OF REACH");
            }
            return false;
        }

        var plan = NetballIntercept.Best(p, transform.position);
        catchPresses++;
        p.LookAt(transform.position, 0.35f);
        if (plan.clean) {
            assistedCatches++;
            Caught(p, PoseFor(plan.type, p));
            if (p.isControlled) match.Notice(NetballIntercept.Name(plan.type));
            return true;
        }

        p.nextCatchTime = match.Now + CatchCooldown;
        p.ReachFor(PoseFor(plan.type, p));
        if (p.isControlled) match.Notice(NetballIntercept.Name(plan.type) + " MISSED");
        return false;
    }

    void Launch(Vector3 start, Vector3 end, float time, float arc, NetballPlayer from, NetballPlayer to, FlightKind flight) {
        ascentTried.Clear();
        descentTried.Clear();
        interceptTried.Clear();
        flightStart = start;
        flightEnd = end;
        flightTime = Mathf.Max(0.2f, time);
        arcHeight = arc;
        // The same flight as a throw under gravity: rising arcHeight above the straight line at the middle of the flight
        // takes a gravity of 8 arc / T^2, and a launch velocity of the straight line's plus 4 arc / T upward
        flightGravity = 8f * arc / (flightTime * flightTime);
        flightVelocity = (end - start) / flightTime + Vector3.up * (4f * arc / flightTime);
        flightClock = 0f;
        thrower = from;
        Receiver = to;
        kind = flight;
        shotScores = false;
        hasRebound = false;
        if (flight != FlightKind.Rebound) FlightId = NextFlightId();
        catchPrepared = false;
        dropping = false;
        // Rule 11.6: the passer may not play the ball again until someone else has touched it. A shot's rebound off the
        // post, and a deflection, are anyone's
        repossessionLock = flight == FlightKind.Pass && match.Rule(MatchRule.Repossession) ? from : null;

        Holder = null;
        LastThrower = from;
        LastTouchSide = from.side;
        LandingPoint = new Vector3(end.x, 0f, end.z);
        CurrentState = State.InFlight;
        transform.position = start;
    }

    // Every device runs the ball the same way. Each one only decides catches and pickups for the athletes it moves itself, and
    // a throw only starts on the device that runs the thrower
    void Update() {
        if (match == null) return;
        if (pendingThrower != null) UpdatePendingThrow();
        switch (CurrentState) {
            case State.Held:
                // Just after a catch the ball eases from where it was touched into the hand, instead of jumping there. The
                // ball itself is put in the hand in LateUpdate, once this frame's pose has played
                if (settleLeft > 0f) settleLeft = Mathf.Max(0f, settleLeft - match.Dt);
                if (pendingThrower == null) holdElapsed += match.Dt;

                // The pivot spot is where the athlete comes to a stop with the ball, so their run-in doesn't count against them
                if (!anchorLocked) {
                    HoldAnchor = Holder.Position;
                    if (Holder.Velocity.sqrMagnitude < 0.25f) anchorLocked = true;
                }
                break;
            case State.InFlight:
                UpdateFlight();
                break;
            case State.Loose:
                UpdateLoose();
                break;
            case State.Dead:
                UpdateDrop();
                break;
        }
    }

    // A held ball sits in the holder's palm. This runs after the animation and the hand IK, so the ball is where the hand is
    // this frame, not where it was last frame
    void LateUpdate() {
        if (match == null || CurrentState != State.Held || Holder == null) return;
        Vector3 hand = HandOf(Holder);
        transform.position = settleLeft > 0f ? Vector3.Lerp(hand, settleFrom, settleLeft / SettleSeconds) : hand;
    }

    // A goal falls through the net to the floor, with a small bounce
    void UpdateDrop() {
        if (!dropping) return;
        dropSpeed += Gravity * match.Dt;
        Vector3 p = transform.position;
        p.y -= dropSpeed * match.Dt;
        if (p.y <= NetballRules.BallRadius) {
            p.y = NetballRules.BallRadius;
            dropSpeed = -dropSpeed * 0.35f;
            if (Mathf.Abs(dropSpeed) < 0.6f) dropping = false;
        }
        transform.position = p;
    }

    void UpdateFlight() {
        flightClock += match.Dt;
        float t = Mathf.Clamp01(flightClock / flightTime);

        Vector3 p = FlightPoint(flightClock);
        transform.position = p;

        if (kind != FlightKind.Shot) {
            WatchBall(p, Receiver);
            PrepareReceiver();
            if (TryCatch(p)) return;
            if (TryAIIntercepts(p)) return;
        }
        if (t >= 1f) Land();
    }

    // The receiver gets ready for the catch a moment before the ball arrives, in the pose for the height it will arrive at
    // Each pose starts its own lead time ahead, so a jump catch leaves the floor early enough to be up there with the ball
    void PrepareReceiver() {
        if (catchPrepared || Receiver == null || kind != FlightKind.Pass) return;
        string pose = Receiver.CatchPoseFor(flightEnd.y);
        float arriveIn = flightTime - flightClock;
        if (arriveIn > Mathf.Max(CatchAheadSeconds, NetballPlayer.CatchLeadSeconds(pose))) return;
        catchPrepared = true;
        if (NetballRules.Flat(Receiver.Position, LandingPoint) > Receiver.Reach + 1.2f) return;   // too far away to make it
        Receiver.PrepareCatch(pose, arriveIn);
    }

    // Automatic catches: the intended receiver if they can reach the ball (with a jump if they need it), otherwise the
    // nearest athlete who can reach it standing. A rebound or a deflection is anyone's, and can be taken with a jump
    bool TryCatch(Vector3 p) {
        if (flightClock < MinCatchTime) return false;

        // Only athletes this device moves are decided here. The other device decides for its own, and sends the catch
        // The catch clears Receiver (HoldBy), so the jump that follows it uses this copy
        var receiver = Receiver;
        bool receiverCanCatch = receiver != null && receiver != repossessionLock && !receiver.outOfPlay && !receiver.DrivenRemotely;
        if (receiverCanCatch && CanReach(receiver, p, ReceiverReachBonus, true)) {
            string pose = receiver.CatchPoseFor(p.y);
            Caught(receiver, pose);
            if (pose == NetballPlayer.JumpCatchPose) CarryJump(receiver, p, 0f);
            return true;
        }
        // A receiver running forward onto the pass can dive out for it: a ring of extra flat reach just past the catch
        // range, taken with a jump catch that carries them on toward the ball. Running back for it, they get no extra
        float runIn;
        if (receiverCanCatch && RunningOntoBall(receiver, p, out runIn)
            && CanReach(receiver, p, ReceiverReachBonus + JumpCatchExtraReach, true)) {
            float gap = NetballRules.Flat(receiver.Position, p) - (receiver.Reach + ReceiverReachBonus);
            Caught(receiver, NetballPlayer.JumpCatchPose);
            CarryJump(receiver, p, gap);
            return true;
        }

        bool freeBall = kind == FlightKind.Rebound || kind == FlightKind.Deflection;
        NetballPlayer best = null;
        float bestDist = float.MaxValue;
        foreach (var candidate in match.Players) {
            if (candidate == repossessionLock || candidate.outOfPlay || candidate.DrivenRemotely) continue;
            if (candidate == thrower && flightClock < ThrowerLockout) continue;
            float bonus = freeBall ? 0f : -candidate.Reach * (1f - InterceptReachShare);
            if (!CanReach(candidate, p, bonus, freeBall)) continue;

            float d = NetballRules.Flat(candidate.Position, p);
            if (d >= bestDist) continue;
            best = candidate;
            bestDist = d;
        }

        if (best == null) return false;
        Caught(best, best.CatchPoseFor(p.y));
        return true;
    }

    // Whether an athlete can take the ball at this point: arm's reach plus a bonus, and a height they can reach standing, or
    // with a jump when they may jump for it
    static bool CanReach(NetballPlayer q, Vector3 at, float bonus, bool jump) {
        float top = jump ? q.JumpReach : q.StandReach;
        return at.y >= 0.3f && at.y <= top && NetballRules.Flat(q.Position, at) <= q.Reach + bonus;
    }

    // Running forward onto the ball: moving toward it, and the way they face (not backpedalling). runIn: metres a second
    // toward the ball
    static bool RunningOntoBall(NetballPlayer q, Vector3 ball, out float runIn) {
        runIn = 0f;
        Vector3 v = q.Velocity;
        v.y = 0f;
        float speed = v.magnitude;
        if (speed < JumpCatchMinSpeed) return false;
        Vector3 toBall = ball - q.Position;
        toBall.y = 0f;
        if (toBall.sqrMagnitude < 0.0001f) return false;
        Vector3 ahead = q.transform.forward;
        ahead.y = 0f;
        if (ahead.sqrMagnitude < 0.0001f || Vector3.Dot(v / speed, ahead.normalized) < 0.5f) return false;
        runIn = Vector3.Dot(v, toBall.normalized);
        return runIn >= JumpCatchMinSpeed;
    }

    // A jump catch on the run keeps going: the athlete flies on along the ground the way they were running, fast enough to
    // cover the gap to where they met the ball, until they land. Flat movement only; the height is the animation's
    void CarryJump(NetballPlayer q, Vector3 ball, float gap) {
        float runIn;
        if (!RunningOntoBall(q, ball, out runIn)) return;
        Vector3 v = q.Velocity;
        v.y = 0f;
        float air = NetballPlayer.CatchSeconds(NetballPlayer.JumpCatchPose);
        float speed = Mathf.Min(Mathf.Max(v.magnitude, gap / air), q.maxSpeed * 1.2f);
        q.Leap(v.normalized * speed, air);
    }

    // Defenders the AI runs go for a pass that comes past them, just out of arm's reach (a stretch, a jump or a dive). Each
    // gets one go at each pass, and how well they read it depends on the difficulty
    bool TryAIIntercepts(Vector3 p) {
        if (kind != FlightKind.Pass || thrower == null || flightClock < MinCatchTime) return false;
        foreach (var q in match.Players) {
            if (q.side == thrower.side || q.isControlled || q.outOfPlay || q.DrivenRemotely || match.Now < q.nextCatchTime) continue;
            if (interceptTried.Contains(q)) continue;

            var plan = NetballIntercept.Best(q, p);
            if (plan.type == InterceptType.None) continue;
            // Go when the ball is as close as it will come (or already clean), not at the first touch of the reach
            if (!plan.clean && NetballRules.Flat(q.Position, FlightPoint(flightClock + match.Dt)) < NetballRules.Flat(q.Position, p)) continue;
            interceptTried.Add(q);

            string pose = PoseFor(plan.type, q);
            q.LookAt(p, 0.35f);
            if (match.RandomValue() < plan.chance * match.BrainOf(q.side).InterceptSkill) {
                Caught(q, pose);
                return true;
            }
            q.nextCatchTime = match.Now + CatchCooldown;
            q.ReachFor(pose);
        }
        return false;
    }

    // The catch pose for an interception: low and jump intercepts have their own animations, a stretch is taken by height
    string PoseFor(InterceptType type, NetballPlayer p) {
        switch (type) {
            case InterceptType.Low: return NetballPlayer.LowCatchPose;
            case InterceptType.Jump: return NetballPlayer.JumpCatchPose;
        }
        return p.CatchPoseFor(transform.position.y);
    }

    void Caught(NetballPlayer player, string pose) {
        catches++;
        if (CurrentState == State.InFlight && kind == FlightKind.Pass && thrower != null && player.side != thrower.side) {
            interceptions++;
            Debug.Log($"[Netball] {player.side} {player.role} intercepts {thrower.side} {thrower.role}'s pass to "
                + $"{(Receiver != null ? Receiver.role.ToString() : "a spot")}, {flightClock:0.00}s into {flightTime:0.00}s, at {transform.position.y:0.0} m");
        }
        player.LookAt(transform.position, 0.35f);   // turn to the ball before the catch, while it is still where they catch it
        HoldBy(player, true);
        player.Catch(pose);
        Effect?.Invoke(NetballSfx.Catch);
    }

    void Land() {
        Vector3 spot = flightEnd;

        if (kind == FlightKind.Shot) {
            if (shotScores) {
                CurrentState = State.Dead;
                transform.position = flightEnd;
                shotsScored++;
                dropping = true;
                dropSpeed = 0f;
                GoalScored?.Invoke(LastTouchSide);
                return;
            }
            Rebound();
            return;
        }

        if (!NetballRules.InsideCourt(spot)) {
            CurrentState = State.Dead;
            transform.position = new Vector3(spot.x, NetballRules.BallRadius, spot.z);
            outs++;
            WentOutOfCourt?.Invoke(spot, LastTouchSide);
            return;
        }

        drops++;

        lastDropper = thrower;
        looseSince = match.Now;
        CurrentState = State.Loose;
        transform.position = new Vector3(spot.x, NetballRules.BallRadius, spot.z);
    }

    // A missed shot hits the ring and comes back out into the circle, where both sides go for it. Its path was rolled when the
    // shot left the hands, so every device sends the rebound the same way
    void Rebound() {
        if (!hasRebound) RollRebound();
        int id = FlightId | ReboundBit;
        Launch(flightEnd, reboundEnd, reboundTime, reboundArc, thrower, null, FlightKind.Rebound);
        FlightId = id;
    }

    // Where a missed shot goes off the ring, from where it hit: no dice. A shot that hits the far side of the ring by a long
    // way goes over the goal line, and the defending side takes a throw-in. Otherwise it comes back out toward the court,
    // further for a worse miss, and to the side it missed on
    void RollRebound() {
        Vector3 hit = flightEnd;
        float hoopX = Mathf.Sign(hit.x) * NetballRules.HoopDistance;
        float towardCourt = -Mathf.Sign(hoopX);
        Vector3 hoop = new Vector3(hoopX, NetballRules.HoopHeight, 0f);
        Vector3 off = hit - hoop;
        off.y = 0f;
        float miss = off.magnitude;
        Vector3 dir = miss > 0.01f ? off / miss : new Vector3(towardCourt, 0f, 0f);
        bool farSide = dir.x * towardCourt < -0.3f;

        Vector3 land;
        if (farSide && miss > WideReboundMiss) {
            float over = Mathf.Clamp01((miss - WideReboundMiss) / 0.5f);
            land = new Vector3(hoopX - towardCourt * Mathf.Lerp(1.0f, 2.2f, over), 0.4f, Mathf.Clamp(dir.z * 2.5f, -2.5f, 2.5f));
        } else {
            Vector3 outward = new Vector3(towardCourt * (0.6f + 0.4f * Mathf.Abs(dir.x)), 0f, dir.z * 1.4f).normalized;
            float reach = Mathf.Lerp(1.0f, 3.2f, Mathf.Clamp01((miss - 0.2f) / 0.4f));
            // Somewhere the shooters and keepers can stand, so someone can get to it
            land = NetballRules.NearestLegal(PlayerRole.GS, thrower.side, hoop + outward * reach);
            land.y = 0.4f;
        }

        reboundEnd = land;
        reboundTime = Mathf.Clamp(NetballRules.Flat(hit, land) / 5f, 0.5f, 0.9f);
        reboundArc = Mathf.Lerp(0.5f, 0.9f, Mathf.Clamp01(miss / 0.6f));
        hasRebound = true;
    }

    // A loose ball is picked up by the nearest athlete within reach, with a scoop. The passer of a ball nobody touched may
    // not pick it up (rule 11.6), and the last player to drop it waits a moment
    void UpdateLoose() {
        WatchBall(transform.position, null);

        NetballPlayer best = null;
        float bestDist = float.MaxValue;
        foreach (var p in match.Players) {
            if (p == repossessionLock || p.outOfPlay || p.DrivenRemotely) continue;
            if (p == lastDropper && match.Now - looseSince < DropLockout) continue;
            float d = NetballRules.Flat(p.Position, transform.position);
            if (d > PickupReach || d >= bestDist) continue;
            best = p;
            bestDist = d;
        }

        if (best != null) {
            catches++;
            best.LookAt(transform.position, 0.35f);
            HoldBy(best, true);
            best.Catch(NetballPlayer.LowCatchPose);
        }
    }

    // Athletes close to the ball turn to watch it, so they catch facing it. The receiver always watches the ball in flight.
    // The controlled athlete keeps their own turns (steering still moves them), unless they are the receiver.
    void WatchBall(Vector3 at, NetballPlayer receiver) {
        foreach (var p in match.Players) {
            if (p == receiver || (!p.isControlled && NetballRules.Flat(p.Position, at) <= WatchRange)) p.LookAt(at, WatchTime);
        }
    }

    // =========================================================
    //  NETWORK STATE. The ball itself moves by its events (see NETWORK above). The host's snapshots only carry whether a
    //  throw it runs has started, and the running totals for the results card.
    // =========================================================

    static int IdOf(NetballPlayer p) {
        return p != null ? p.id : -1;
    }

    public void WriteState(BinaryWriter w) {
        w.Write(pendingThrower != null);
        w.Write(passes);
        w.Write(catches);
        w.Write(interceptions);
        w.Write(shots);
        w.Write(shotsScored);
        w.Write(drops);
        w.Write(outs);
        w.Write(catchPresses);
        w.Write(assistedCatches);
        w.Write(blocks);
    }

    public void ReadState(BinaryReader r, NetballMatch m) {
        replicatedThrowPending = r.ReadBoolean();
        passes = r.ReadInt32();
        catches = r.ReadInt32();
        interceptions = r.ReadInt32();
        shots = r.ReadInt32();
        shotsScored = r.ReadInt32();
        drops = r.ReadInt32();
        outs = r.ReadInt32();
        catchPresses = r.ReadInt32();
        assistedCatches = r.ReadInt32();
        blocks = r.ReadInt32();
    }

    public static Vector3 HandOf(NetballPlayer player) {
        return player.HandPoint();
    }
}
