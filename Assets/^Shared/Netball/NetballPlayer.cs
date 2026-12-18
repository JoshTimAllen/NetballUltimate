using System.IO;
using UnityEngine;

// One netball player. Moves toward a target (AI) or follows input from whichever seat controls them.
// Every step is checked against the zone rules for the role, so nobody wanders into an area they are not allowed in.
public class NetballPlayer : MonoBehaviour {
    public int id;                        // stable id (0-13). Commands refer to players by id, so a network can too
    public TeamSide side;
    public PlayerRole role;
    public bool isControlled;             // a local seat is driving this player right now
    [HideInInspector] public float nextCatchTime;
    public bool outOfPlay;                // standing out of play beside a penalty pass (rule 6.4): no moving, no playing the ball
    public string athleteName = "";       // a roster athlete's name, for captions. Empty for athletes rolled for the match

    // The animator's states used for gestures, from the Animations folder: "Pass" for passes, "Shoot Ball" for shots,
    // "Throw Ball" (goalkeeper catch) for ordinary catches, "Lowe Catch" for low intercepts and "Jump Catch" for jump intercepts
    public const string PassPose = "Pass";
    public const string ShotPose = "Shoot Ball";
    public const string CatchPose = "Throw Ball";
    public const string LowCatchPose = "Lowe Catch";
    public const string JumpCatchPose = "Jump Catch";
    const float GestureSpeed = 1.6f;   // gestures play faster so they feel snappy
    const float JogAnimSpeed = 4.4f;   // metres per second the jog clip looks right at. Slower walks play it slower

    // Running: the "Move F" / "Move M" blend trees in the controller, set by NetballPlayerBody from the body. Each is a 2D blend
    // of walks, runs, side-steps, backpedals and sprints, placed at the speed each clip covers ground, and fed with the
    // velocity in the athlete's own frame (MoveX to the right, MoveZ ahead), so the feet keep up with the ground and step the
    // way the athlete is going. A controller without the state plays the old jog clip
    string moveState = "Move F";
    bool? hasMoveState;
    public string MoveState {
        get { return moveState; }
        set {
            moveState = value;
            hasMoveState = null;
        }
    }
    static readonly int MoveXParam = Animator.StringToHash("MoveX");
    static readonly int MoveZParam = Animator.StringToHash("MoveZ");
    // The blend's fastest clips: the sprints ahead (up to 45 degrees off), the runs to the side and back. Faster than this,
    // the blend stays at its edge and plays faster instead
    const float BlendTopAhead = 5.8f;
    const float BlendTopSide = 3.85f;
    // An athlete the AI moves keeps their eyes on the ball while shuffling, walking or jogging (side-stepping and backpedalling),
    // and turns to run only when going faster than this, or jogging away from the ball
    const float WatchBallBelow = 3.3f;
    const float BackpedalBelow = 2.2f;

    string MoveAnim() {
        if (hasMoveState == null) hasMoveState = animator.HasState(0, Animator.StringToHash(moveState));
        return hasMoveState.Value ? moveState : "Jog";
    }
    const float ThrowSpeed = 0.8f;     // throws play slower than other gestures, so the release can be seen
    public const float ThrowReleaseFraction = 0.5f; // how far through the throw the ball leaves the hand (0 is the start, 1 the end)

    // Each player's own style, rolled when the match starts, so a team is not all the same
    public float Risk = 1f;                  // higher: happier with long passes
    public float ShootWillingness = 0.85f;   // chance of shooting when in the goal circle
    public float Hurry = 1f;                 // lower: decides with the ball more quickly
    public float LateralOffset;              // metres off the formation spot, towards one sideline or the other

    // Physical attributes, rolled when the match starts
    public float Speed = 1f;          // scales top speed
    public float Agility = 1f;        // scales acceleration
    public float Accuracy = 1f;       // lower drifts passes off target and lowers the shot chance
    public float Height = 1.78f;      // metres
    public float Jump = 0.4f;         // metres of extra reach when jumping
    public float Reach = 0.9f;        // metres of arm's reach

    // The highest a standing athlete can take a ball, fingertips up
    public float StandReach { get { return Height + 0.45f; } }

    // The highest an athlete can take a ball with a jump
    public float JumpReach { get { return StandReach + Jump * 1.2f; } }

    // The catch for a ball at this height: a jump catch above the head, a low catch near the floor, the regular catch between
    public string CatchPoseFor(float ballHeight) {
        if (ballHeight > Height + 0.25f) return JumpCatchPose;
        if (ballHeight < 0.8f) return LowCatchPose;
        return CatchPose;
    }

    // How long each catch plays after the hands meet the ball: a jump needs time to come down and land
    public static float CatchSeconds(string pose) {
        if (pose == JumpCatchPose) return 0.45f;
        if (pose == LowCatchPose) return 0.4f;
        return 0.3f;
    }

    // Each catch clip, as imported (30 frames a second, played at GestureSpeed): its length, and how far through it the hands
    // meet the ball. Measured from the clips: the jump's hands top out at frame 26 of 50, the catch's at 14 of 21.2, and the
    // low catch's hands are lowest at frame 23 of 64
    static float ClipFrames(string pose) {
        if (pose == JumpCatchPose) return 50f;
        if (pose == LowCatchPose) return 64f;
        return 21.2f;
    }

    static float ContactFrame(string pose) {
        if (pose == JumpCatchPose) return 26f;
        if (pose == LowCatchPose) return 23f;
        return 14f;
    }

    // The first frame worth playing: the jump's deep crouch is cut short, so the jump goes up quickly
    static float FirstFrame(string pose) {
        return pose == JumpCatchPose ? 7f : 0f;
    }

    static float FramesToSeconds(float frames) { return frames / 30f / GestureSpeed; }

    // How long before the ball arrives a catch must start, so the hands get there with it
    public static float CatchLeadSeconds(string pose) {
        return FramesToSeconds(ContactFrame(pose) - FirstFrame(pose));
    }

    // A block: the defender jumps with both arms up to get a hand to a shot as it leaves the shooter's hands. The jump is
    // highest about a third of a second in, so the timing matters (see NetballMatch.OnShotReleased)
    public const float BlockSeconds = 0.9f;
    const float BlockRecovery = 0.5f;   // after landing, a moment before the next jump
    float blockStartedAt = -100f;

    public bool IsBlocking { get { return Match != null && Match.Now - blockStartedAt < BlockSeconds; } }

    // A one-off pose is playing (a throw, a catch, a block's jump, a celebration). The arm poses in NetballHandIK wait for it
    public bool Gesturing { get { return Match != null && Match.Now < gestureUntil; } }

    // Guarding the player with the ball, close enough to put the arms up over it (NetballHandIK). Set in UpdateAnimation, so
    // only a body that shows the match works it out. On inside 1.8 m and off past 2.2 m, so an athlete easing along the edge
    // doesn't flick in and out of it
    public bool MarkingBall { get; private set; }
    const float MarkOnRange = 1.8f;
    const float MarkOffRange = 2.2f;

    // A pass is on its way to this athlete: the hands come up for it (NetballHandIK) until the catch takes over
    public bool AwaitingPass {
        get {
            var ball = Match != null ? Match.Ball : null;
            return ball != null && !outOfPlay && ball.Receiver == this && ball.CurrentState == NetballBall.State.InFlight
                && ball.Kind == NetballBall.FlightKind.Pass;
        }
    }

    void UpdateMarking() {
        var ball = Match.Ball;
        var holder = ball != null && ball.CurrentState == NetballBall.State.Held ? ball.Holder : null;
        if (holder == null || holder.side == side || outOfPlay) {
            MarkingBall = false;
            return;
        }
        MarkingBall = NetballRules.Flat(Position, holder.Position) < (MarkingBall ? MarkOffRange : MarkOnRange);
    }
    public float BlockTime { get { return Match != null ? Match.Now - blockStartedAt : 99f; } }
    // How high the hands are this far into a block jump, with the arms stretched up and forward over the shooter. They rise
    // to the top BlockPeakSeconds in, then come back down, so a jump that is early or late has the hands lower
    public const float BlockPeakSeconds = 0.4f;
    public float BlockHandHeight(float secondsIntoJump) {
        float lift = 0f;
        if (secondsIntoJump >= 0f && secondsIntoJump < BlockSeconds) {
            lift = secondsIntoJump < BlockPeakSeconds
                ? Mathf.Sin(0.5f * Mathf.PI * secondsIntoJump / BlockPeakSeconds)
                : Mathf.Cos(0.5f * Mathf.PI * (secondsIntoJump - BlockPeakSeconds) / (BlockSeconds - BlockPeakSeconds));
        }
        return StandReach + 0.25f + (Reach - 0.9f) * 0.5f + Jump * 1.5f * lift;
    }

    // How far to the side of a shot's path the hands can get to it: a longer reach covers more
    public float BlockHandSpan { get { return 0.6f * Reach / 0.9f; } }

    // How far in front of the body the hands meet a shot: a longer reach meets it sooner, while it is lower
    public float BlockArmForward { get { return 0.45f * Reach / 0.9f; } }

    public bool StartBlock() {
        if (Match.Now - blockStartedAt < BlockSeconds + BlockRecovery) return false;
        blockStartedAt = Match.Now;
        hasTarget = false;
        // The jump with the crouch cut short, so the hands are at their highest about 0.4 s in, inside the timing window
        RecordGesture(JumpCatchPose, BlockSeconds);
        Play(JumpCatchPose, BlockSeconds, FirstFrame(JumpCatchPose) / ClipFrames(JumpCatchPose));
        // A LAN guest's athlete: the host is the referee for blocks, so it is told about the jump
        if (OwnedHere && Match.Net != null) Match.Net.SendBlock(id);
        return true;
    }

    // A pose the other device's athlete is playing (the host showing a LAN guest's athlete)
    public void PlayRemoteGesture(byte index, float seconds) {
        Play(GesturePoses[Mathf.Min(index, GesturePoses.Length - 1)], seconds);
    }

    // A catch the athlete gets ready for just before the ball arrives, so the hands are there when it does
    string preparedPose;
    float preparedUntil;

    // arriveIn: seconds until the ball gets to them. The clip starts so the hands meet the ball as it arrives: a jump catch
    // is in the air when the ball comes, not jumping with it after
    public void PrepareCatch(string pose, float arriveIn) {
        if (preparedPose == pose && Match.Now < preparedUntil) return;
        preparedPose = pose;
        preparedUntil = Match.Now + arriveIn + 0.25f;
        float contact = ContactFrame(pose);
        float start = Mathf.Max(FirstFrame(pose), contact - arriveIn * 30f * GestureSpeed);
        RecordGesture(pose, arriveIn + CatchSeconds(pose));
        Play(pose, FramesToSeconds(contact - start) + CatchSeconds(pose), start / ClipFrames(pose));
    }

    // A reach for the ball that misses it: the whole move, from the start to the follow-through
    public void ReachFor(string pose) {
        float first = FirstFrame(pose);
        RecordGesture(pose, FramesToSeconds(ContactFrame(pose) - first) + CatchSeconds(pose));
        Play(pose, FramesToSeconds(ContactFrame(pose) - first) + CatchSeconds(pose), first / ClipFrames(pose));
    }

    // The catch itself: the pose the athlete got ready for carries on. Otherwise the clip joins at the moment the hands meet
    // the ball, so a catch never plays its reach after the ball is already in the hands
    public void Catch(string pose) {
        if (preparedPose == pose && Match.Now < preparedUntil) {
            gestureUntil = Mathf.Max(gestureUntil, Match.Now + CatchSeconds(pose));
        } else {
            RecordGesture(pose, CatchSeconds(pose));
            Play(pose, CatchSeconds(pose), ContactFrame(pose) / ClipFrames(pose));
        }
        preparedPose = null;
    }

    // Hides or shows the athlete's body, so an athlete can be kept out of a camera view. Their logic keeps running
    bool visible = true;
    Renderer[] renderers;

    public void SetVisible(bool on) {
        if (on == visible) return;
        visible = on;
        if (renderers == null) renderers = GetComponentsInChildren<Renderer>(true);
        foreach (var r in renderers) r.enabled = on;
    }

    // Top speed for a Speed stat of 1, a touch quicker than real netballers so play feels lively. Each athlete's top speed is
    // this times their Speed stat (about 0.92 untrained to 1.43 fully trained with items), and their acceleration follows Agility
    public const float BaseTopSpeed = 6.4f;
    public float maxSpeed = BaseTopSpeed;
    public float acceleration = 30f;      // quick starts, stops and reversals

    public NetballMatch Match { get; private set; }
    public Vector3 Position { get { return transform.position; } }
    public Vector3 Velocity { get; private set; }

    // Networking. Usually the host moves every athlete and a guest's device follows. On a trusted LAN the guest's device
    // moves the athlete it controls, and the host follows that one (see NetballNet)
    StarNetworkTransform sync;
    bool syncLooked;

    StarNetworkTransform Sync {
        get {
            if (!syncLooked) {
                sync = GetComponent<StarNetworkTransform>();
                syncLooked = true;
            }
            return sync;
        }
    }

    // This device shows the athlete where the network says, instead of moving it
    public bool DrivenRemotely {
        get { return Sync != null && StarNet.Instance != null ? Sync.FollowsNetwork : Match.IsClientView; }
    }

    // This guest's device moves the athlete, although the host runs the match
    public bool OwnedHere {
        get { return Sync != null && Sync.OwnedHere; }
    }


    Vector3 target;
    bool hasTarget;
    float pace = 1f;   // share of top speed for an AI walk: under half is a walk, the rest a jog or a sprint
    Vector3 inputDirection;
    bool hasInput;
    Vector3 facing = Vector3.forward;
    GameObject controlRing;
    GameObject targetRing;
    TextMesh label;
    Animator animator;
    string playingState;
    string gestureState;
    float gestureUntil;
    float gestureStart;   // how far into its clip the gesture starts, 0 to 1
    bool throwing;
    float throwFallbackAt;
    Vector3 lookAt;
    float lookUntil;

    // Networking. Each gesture is numbered, so a client plays each one once. A client's athlete also measures its own speed
    static readonly string[] GesturePoses = { PassPose, ShotPose, CatchPose, LowCatchPose, JumpCatchPose };
    byte gestureSerial;
    byte gestureIndex;
    float gestureSeconds;
    byte seenGestureSerial;

    public void Init(NetballMatch match, int playerId, TeamSide teamSide, PlayerRole playerRole) {
        Match = match;
        id = playerId;
        side = teamSide;
        role = playerRole;
    }

    // The parts of the body this athlete drives. NetballPlayerBody builds them on a device that shows the match. A server's
    // athletes have none, and run the same way without them
    public void AttachBody(GameObject control, GameObject target, TextMesh roleLabel, Animator bodyAnimator) {
        controlRing = control;
        targetRing = target;
        label = roleLabel;
        animator = bodyAnimator;
        renderers = null;   // a new body: the old one's are gone
        visible = true;
    }

    // Physical attributes for this athlete: a little random, nudged by position. Keepers and defence are taller,
    // wings are quicker, and goal shooters and goal attack jump higher. Rolled from the match's seeded numbers.
    public void RollAttributes(AthleteSnapshot[] lineup) {
        // A roster athlete: the player who owns them worked out the stats, so nothing is rolled here
        if (lineup != null && lineup[(int)role].present) {
            float[] v = lineup[(int)role].stats;
            SetAttributes(v[0], v[1], v[2], v[3], v[4], v[5]);
            return;
        }

        float rollHeight = 1.78f, rollJump = 0.4f, rollReach = 0.9f, rollSpeed = 1f, rollAgility = 1f, rollAccuracy = 1f;
        switch (role) {
            case PlayerRole.GS: rollHeight += 0.03f; rollJump += 0.03f; break;
            case PlayerRole.GA: rollHeight += 0.02f; rollJump += 0.02f; break;
            case PlayerRole.WA: rollSpeed += 0.05f; rollAgility += 0.05f; break;
            case PlayerRole.WD: rollSpeed += 0.03f; break;
            case PlayerRole.GD: rollHeight += 0.03f; rollJump += 0.02f; break;
            case PlayerRole.GK: rollHeight += 0.06f; rollJump += 0.04f; rollReach += 0.05f; break;
        }

        SetAttributes(
            rollSpeed + Match.RandomRange(-0.08f, 0.08f),
            rollAgility + Match.RandomRange(-0.08f, 0.08f),
            rollAccuracy + Match.RandomRange(-0.08f, 0.08f),
            rollHeight + Match.RandomRange(-0.06f, 0.06f),
            rollJump + Match.RandomRange(-0.12f, 0.12f),
            rollReach + Match.RandomRange(-0.08f, 0.08f));
    }

    public void SetAttributes(float speed, float agility, float accuracy, float height, float jump, float reach) {
        Speed = speed;
        Agility = agility;
        Accuracy = accuracy;
        Height = height;
        Jump = jump;
        Reach = reach;
        maxSpeed = BaseTopSpeed * speed;
        acceleration = 30f * agility;
    }

    public void SetStyle(float risk, float shootWillingness, float hurry, float lateralOffset) {
        Risk = risk;
        ShootWillingness = shootWillingness;
        Hurry = hurry;
        LateralOffset = lateralOffset;
    }

    // Shows or hides the gold ring that marks the player as the pass target
    public void SetTargeted(bool on) {
        if (targetRing != null) targetRing.SetActive(on);
    }

    // Taking or giving up control clears any walk the AI had set, so the player doesn't run off to an old target
    public void SetControlled(bool on) {
        isControlled = on;
        if (controlRing != null) controlRing.SetActive(on);
        hasInput = false;
        hasTarget = false;
    }

    // AI: walk toward a point. pace is the share of top speed: 0.4 a walk, 0.7 a jog, 1 a sprint
    public void MoveTo(Vector3 point, float pace = 1f) {
        target = point;
        target.y = 0f;
        hasTarget = true;
        this.pace = Mathf.Clamp(pace, 0.2f, 1f);
    }

    // The point the AI is walking to, if any
    public bool HasTarget { get { return hasTarget; } }
    public Vector3 Target { get { return target; } }

    // Puts the athlete straight on a spot, standing still and facing a point (a skipped cut-scene, the line-up)
    public void SnapTo(Vector3 point, Vector3 face) {
        point.y = 0f;
        transform.position = point;
        Velocity = Vector3.zero;
        hasTarget = false;
        hasInput = false;
        FaceTowards(face);
        if (facing.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(facing, Vector3.up);
    }

    public void StopMoving() {
        hasTarget = false;
    }

    // Takes the athlete off the court, or puts them back on (the tutorial's drills use only the players each one needs). Off
    // it they are hidden, out of play and far away, so nothing that looks for a near player finds them
    public bool OnCourt { get { return gameObject.activeSelf; } }

    public void SetOnCourt(bool on) {
        outOfPlay = !on;
        hasTarget = false;
        hasInput = false;
        throwing = false;
        gestureUntil = 0f;
        leapUntil = -100f;
        blockStartedAt = -100f;
        nextCatchTime = 0f;
        preparedPose = null;
        playingState = null;    // an animator starts again from its first state when it is switched back on
        Velocity = Vector3.zero;
        if (!on) transform.position = new Vector3(0f, 0f, 200f);
        if (gameObject.activeSelf != on) gameObject.SetActive(on);
    }

    // In the air on a jump catch taken on the run: the athlete carries on along the ground at this velocity, with no
    // steering, until they land, then slows as usual. Flat only
    Vector3 leapVelocity;
    float leapUntil = -100f;
    public bool Leaping { get { return Match != null && Match.Now < leapUntil; } }

    public void Leap(Vector3 velocity, float seconds) {
        velocity.y = 0f;
        leapVelocity = velocity;
        leapUntil = Match.Now + seconds;
        hasTarget = false;
        Velocity = velocity;
    }

    // Input from a seat: direction and strength (0..1)
    public void SetInput(Vector3 direction) {
        inputDirection = direction;
        hasInput = direction.sqrMagnitude > 0.0001f;
    }

    public void FaceTowards(Vector3 point) {
        Vector3 d = point - Position;
        d.y = 0f;
        if (d.sqrMagnitude > 0.01f) facing = d.normalized;
    }

    // Turns the athlete to face a point for a moment (the ball, while it is coming to them or they are catching it)
    public void LookAt(Vector3 point, float seconds) {
        lookAt = point;
        lookUntil = Match.Now + seconds;
    }

    // Where the ball is held: against the palm of the body model's right hand, so it sits in the hand through the animation.
    // A body without finger bones holds it at the wrist
    public Vector3 HandPoint() {
        if (animator != null) {
            Vector3 centre, normal;
            if (Palm(animator, true, out centre, out normal)) return centre + normal * (NetballRules.BallRadius + PalmThickness);
            Transform hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (hand != null) return hand.position;
        }
        return Position + Vector3.up * 1.15f + transform.forward * 0.25f;
    }

    public const float PalmThickness = 0.015f;   // metres from the palm's bones to its skin

    // The middle of a hand's palm and the way the palm faces, from the finger bones. False when the body has no finger bones
    public static bool Palm(Animator animator, bool right, out Vector3 centre, out Vector3 normal) {
        centre = Vector3.zero;
        normal = Vector3.zero;
        if (animator == null || !animator.isHuman) return false;
        Transform hand = animator.GetBoneTransform(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
        Transform middle = animator.GetBoneTransform(right ? HumanBodyBones.RightMiddleProximal : HumanBodyBones.LeftMiddleProximal);
        Transform index = animator.GetBoneTransform(right ? HumanBodyBones.RightIndexProximal : HumanBodyBones.LeftIndexProximal);
        Transform little = animator.GetBoneTransform(right ? HumanBodyBones.RightLittleProximal : HumanBodyBones.LeftLittleProximal);
        if (little == null) little = animator.GetBoneTransform(right ? HumanBodyBones.RightRingProximal : HumanBodyBones.LeftRingProximal);
        if (hand == null || middle == null || index == null || little == null) return false;

        Vector3 fingers = middle.position - hand.position;
        Vector3 across = little.position - index.position;
        normal = right ? Vector3.Cross(across, fingers) : Vector3.Cross(fingers, across);
        if (normal.sqrMagnitude < 1e-10f) return false;
        normal.Normalize();
        centre = Vector3.Lerp(hand.position, middle.position, 0.6f);
        return true;
    }

    // A pass or shot: the pose plays. The ball leaves when ThrowReleaseReached, or after fallbackSeconds without an animator
    public void StartThrow(string state, float fallbackSeconds) {
        RecordGesture(state, fallbackSeconds);
        throwing = true;
        throwFallbackAt = Match.Now + fallbackSeconds;
        gestureState = state;
        gestureUntil = Match.Now + 3f;   // long enough to reach the release; EndThrow shortens it
        playingState = null;
    }

    // The ball has left the hand: the pose finishes with a short follow-through
    public void EndThrow() {
        throwing = false;
        gestureUntil = Match.Now + 0.3f;
    }

    // Whether the throw's animation has reached the point where the ball leaves the hand
    public bool ThrowReleaseReached {
        get {
            if (!throwing) return true;
            if (animator == null || animator.IsInTransition(0)) return Match.Now >= throwFallbackAt;
            var info = animator.GetCurrentAnimatorStateInfo(0);
            if (!info.IsName(gestureState)) return Match.Now >= throwFallbackAt;
            return info.normalizedTime >= ThrowReleaseFraction;
        }
    }

    // Seconds until the throw under way lets go of the ball. 0 when there is no throw. Before the pose has started (it is
    // still blending in) it is a guess, which the bots time their blocks by. inBlend: read it from the pose that is blending
    // in instead, for the light on CATCH and BLOCK
    public float ThrowReleaseIn(bool inBlend = false) {
        if (!throwing) return 0f;
        if (animator == null) return Mathf.Max(0f, throwFallbackAt - Match.Now);
        bool blending = animator.IsInTransition(0);
        if (blending && !inBlend) return 0.6f;
        var info = blending ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
        if (!info.IsName(gestureState)) return inBlend ? 9f : 0.6f;   // not started yet
        float remaining = Mathf.Max(0f, ThrowReleaseFraction - info.normalizedTime);
        return remaining * info.length / Mathf.Max(0.05f, animator.speed);
    }

    // Plays a one-off pose (a throw or a shot) for a moment. Holding the ball and moving take over again after it.
    public void PlayGesture(string state, float seconds) {
        RecordGesture(state, seconds);
        Play(state, seconds);
    }

    void Play(string state, float seconds, float startFraction = 0f) {
        gestureState = state;
        gestureUntil = Match.Now + seconds;
        gestureStart = startFraction;
        playingState = null;   // so the same gesture plays again from the start
        lookGesture = false;
    }

    // A pose that is only a look (a celebration or applause in a cut-scene): played on this device only and never sent,
    // since every device plays its own cut-scenes. It plays at the clip's own speed. A server's athletes have no animator,
    // and a state the controller doesn't have is skipped, so neither does anything
    public void PlayLook(string state, float seconds) {
        if (animator == null || !animator.HasState(0, Animator.StringToHash(state))) return;
        Play(state, seconds);
        lookGesture = true;
    }

    // Ends a look early (the athlete has to walk on), so it doesn't slide along in the pose
    public void StopLook() {
        if (!lookGesture) return;
        lookGesture = false;
        gestureUntil = 0f;
    }

    bool lookGesture;   // the gesture playing is a look (PlayLook), at the clip's own speed

    void RecordGesture(string state, float seconds) {
        gestureSerial++;
        gestureIndex = (byte)System.Math.Max(0, System.Array.IndexOf(GesturePoses, state));
        gestureSeconds = seconds;
        // A LAN guest's athlete: the host shows the same pose (a throw winding up, a catch, a block)
        if (OwnedHere && Match.Net != null) Match.Net.SendGesture(id, gestureIndex, seconds);
    }

    // Whether the athlete reads as moving, for the jog and the hand on the ball. It starts above 0.8 m/s and stops under
    // 0.45 m/s, so an athlete easing around one speed doesn't flick between the jog and standing every frame
    public bool Moving { get; private set; }

    // Blend times in seconds (fixed, so a long or a sped-up clip blends the same): into a gesture, back to running or
    // standing, and between running and standing
    const float GestureBlend = 0.12f;
    const float RecoverBlend = 0.25f;
    const float LocomotionBlend = 0.2f;

    // Picks the pose from what the player is doing: a gesture, holding the ball, moving or standing still. The controller
    // has no transitions of its own: every change of pose is a cross-fade from here
    void UpdateAnimation() {
        if (animator == null) return;

        float speed = new Vector3(Velocity.x, 0f, Velocity.z).magnitude;
        // The one step with the ball isn't running: the holding pose stays, and NetballFootIK steps the free foot
        Moving = !InStep && speed > (Moving ? 0.45f : 0.8f);
        UpdateMarking();
        string want;
        bool gesturing = Match.Now < gestureUntil;
        if (gesturing) want = gestureState;
        else if (Match != null && Match.BallHolder == this && !Moving) want = "Hold Ball";
        // Marking the ball, or waiting on a pass: the legs take the holding pose's ready stance, and NetballHandIK puts the
        // arms up, so nobody stands about at the moments that matter
        else if (!Moving && (MarkingBall || AwaitingPass)) want = "Hold Ball";
        else want = Moving ? MoveAnim() : "Idle";

        float animSpeed = gesturing ? (throwing ? ThrowSpeed : lookGesture ? 1f : GestureSpeed)
            : want == "Jog" ? Mathf.Clamp(speed / JogAnimSpeed, 0.6f, 1.35f) : 1f;
        if (!gesturing && want == moveState) animSpeed = FeedMoveBlend(speed, want != playingState);
        // The jog's pace follows the running speed smoothly; a gesture takes its speed at once so its timing holds
        animator.speed = gesturing ? animSpeed : Mathf.MoveTowards(animator.speed, animSpeed, 4f * Time.deltaTime);
        if (want == playingState) return;
        bool fromGesture = playingState != null && System.Array.IndexOf(GesturePoses, playingState) >= 0;
        playingState = want;
        // A gesture can start part way into its clip (a catch joining where the hands meet the ball)
        // Only the catches (and the block's jump) start part way in, and their clip lengths are known (ClipFrames)
        if (gesturing) animator.CrossFadeInFixedTime(want, GestureBlend, 0, gestureStart * ClipFrames(want) / 30f);
        else animator.CrossFadeInFixedTime(want, fromGesture ? RecoverBlend : LocomotionBlend);
        gestureStart = 0f;
    }

    // Sets the movement blend from the velocity in the athlete's own frame, and returns the speed to play it at. snap: the
    // blend is just starting, so it takes the velocity at once instead of easing towards it from wherever it was left
    float FeedMoveBlend(float speed, bool snap) {
        // The clips are placed at the speeds they cover for a body of human scale 1. A humanoid clip strides in proportion
        // to the body (the avatar's own scale and the model's), so the velocity is measured in that body's strides
        float body = animator.humanScale * animator.transform.lossyScale.y;
        if (body > 0.2f) speed /= body;
        else body = 1f;
        Vector3 local = transform.InverseTransformDirection(new Vector3(Velocity.x, 0f, Velocity.z)) / body;
        float ahead = speed > 0.01f ? local.z / speed : 1f;
        float top = Mathf.Lerp(BlendTopSide, BlendTopAhead, Mathf.InverseLerp(0f, 0.707f, ahead));
        float over = speed > top ? speed / top : 1f;
        float x = local.x / over, z = local.z / over;
        if (snap) {
            animator.SetFloat(MoveXParam, x);
            animator.SetFloat(MoveZParam, z);
        } else {
            animator.SetFloat(MoveXParam, x, 0.08f, Time.deltaTime);
            animator.SetFloat(MoveZParam, z, 0.08f, Time.deltaTime);
        }
        // A fast athlete's stride speeds up with them (up to 1.6x), so trained speed shows in the legs, not as sliding feet
        return Mathf.Min(over, 1.6f);
    }

    // Moving under the AI's control and not too fast: keep facing the ball and step sideways or back, as netballers do,
    // rather than turning to run every time. Jogging straight away from the ball, they turn and run
    bool WatchesBallOnTheMove(Vector3 flat) {
        if (Match.Ball == null || Match.Ball.Holder == this || Match.CurrentPhase != NetballMatch.Phase.Playing) return false;
        float speed = flat.magnitude;
        if (speed >= WatchBallBelow) return false;
        if (speed < BackpedalBelow) return true;
        Vector3 toBall = Match.Ball.Position - Position;
        toBall.y = 0f;
        return toBall.sqrMagnitude < 0.01f || Vector3.Angle(flat, toBall) < 110f;
    }

    // Shows or hides the role label, in a colour that says whether this is the target, the ball carrier or a teammate
    public void SetLabel(bool on, Color colour) {
        if (label == null) return;
        label.gameObject.SetActive(on);
        label.color = colour;
    }

    // The label lies flat on the court, just in front of the feet on the camera's side, and turns with the camera so it
    // always reads the right way up
    public const float LabelLift = 0.03f;     // metres above the floor, so the court doesn't cover it
    const float LabelAhead = 0.42f;    // metres from the feet toward the camera

    void LateUpdate() {
        if (label == null || !label.gameObject.activeSelf || Camera.main == null) return;
        Vector3 forward = Camera.main.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f) {
            forward = Camera.main.transform.up;
            forward.y = 0f;
        }
        forward.Normalize();
        label.transform.position = new Vector3(Position.x, LabelLift, Position.z) - forward * LabelAhead;
        label.transform.rotation = Quaternion.LookRotation(Vector3.down, forward);
    }

    // The input sent with the athlete's position (StarNetworkTransform.Input): nothing, a stick (direction and strength), or a
    // walk (the spot, and the pace as the scale)
    const byte InputNone = 0;
    const byte InputStick = 1;
    const byte InputWalk = 2;

    // An athlete another device moves runs here too, from the input that device sends, at this share of its normal speed.
    // The sync then nudges it toward where that device says it is, at a smaller share of its speed (Athletic Games' way)
    const float RemoteMoveShare = 0.9f;
    const float RemoteCorrectShare = 0.3f;

    void Update() {
        float dt = Match.Dt;
        bool remote = DrivenRemotely;
        if (remote) TakeRemoteInput();

        Vector3 desired = Vector3.zero;
        if (outOfPlay || IsBlocking) {
            // Standing out of play, or in the air on a block: no running
        }
        else if (hasInput) {
            desired = inputDirection * maxSpeed;
        }
        else if (hasTarget) {
            Vector3 toTarget = target - Position;
            toTarget.y = 0f;
            float dist = toTarget.magnitude;
            if (dist > 0.15f) desired = toTarget.normalized * Mathf.Min(maxSpeed * pace, dist * 2.5f);
        }

        // Players push apart rather than stacking on top of each other
        // No shove from other athletes: walking into a teammate or an opponent just walks through them, and the AI keeps
        // its spacing through where it sends each player
        desired = Vector3.ClampMagnitude(desired, maxSpeed * 1.2f);
        bool footwork = FootworkCentre(out Vector3 stepCentre);
        if (footwork) desired = Vector3.ClampMagnitude(desired, StepSpeed);
        if (remote) desired *= RemoteMoveShare;

        if (Leaping) Velocity = leapVelocity;
        else Velocity = Vector3.MoveTowards(Velocity, desired, acceleration * dt);
        Velocity = KeepClearOfBall(Velocity);
        if (footwork) Velocity = KeepInStep(Velocity, stepCentre);
        Step(Velocity * dt);
        StepOutOfBallSpace(dt);

        if (remote) {
            if (Sync != null) Sync.Correct(RemoteCorrectShare);
        }
        else {
            ShareInput();
        }
        if (footwork) HoldInStep(stepCentre);

        UpdateAnimation();

        Vector3 flat = new Vector3(Velocity.x, 0f, Velocity.z);
        // Face the way you are steering, or the way you are moving when nothing is steering, so turns follow the stick.
        // While watching the ball, face the ball instead. Standing still, an athlete keeps an eye on the ball, turning slowly
        Vector3 aim = hasInput ? inputDirection : flat;
        float turnSpeed = 900f;   // 180 degrees in 0.2 s
        if (Match.Now < lookUntil) {
            aim = lookAt - Position;
        }
        else if (!hasInput && flat.sqrMagnitude < 0.36f && Match.Ball != null && Match.Ball.Holder != this && !Match.HoldPoses) {
            aim = Match.Ball.Position - Position;
            turnSpeed = 240f;
        }
        else if (!hasInput && animator != null && hasMoveState == true && WatchesBallOnTheMove(flat)) {
            aim = Match.Ball.Position - Position;
            turnSpeed = 360f;
        }
        Vector3 aimFlat = new Vector3(aim.x, 0f, aim.z);
        if (aimFlat.sqrMagnitude > 0.04f) facing = aimFlat.normalized;
        if (facing.sqrMagnitude > 0.001f) {
            Quaternion look = Quaternion.LookRotation(facing, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, look, turnSpeed * dt);
        }
        TrackFootwork(dt);
    }


    // =========================================================
    //  NETWORK STATE. The host writes each athlete's cooldown and gesture. A client reads them and plays new gestures.
    // =========================================================

    public void WriteState(BinaryWriter w) {
        w.Write(outOfPlay);
        w.Write(Mathf.Max(0f, nextCatchTime - Match.Now));
        w.Write(gestureSerial);
        w.Write(gestureIndex);
        w.Write(gestureSeconds);
    }

    public void ReadState(BinaryReader r) {
        outOfPlay = r.ReadBoolean();
        float catchWait = r.ReadSingle();
        byte serial = r.ReadByte();
        byte index = r.ReadByte();
        float seconds = r.ReadSingle();
        // An athlete this device moves keeps its own catch cooldown and poses
        if (OwnedHere) return;
        nextCatchTime = Match.Now + catchWait;
        if (serial == seenGestureSerial) return;
        seenGestureSerial = serial;
        Play(GesturePoses[Mathf.Min(index, GesturePoses.Length - 1)], seconds);
    }

    // An athlete another device moves: take the input it sent, so the athlete runs here the same way
    void TakeRemoteInput() {
        if (Sync == null) return;
        switch (Sync.RemoteInputKind) {
            case InputStick:
                inputDirection = Sync.RemoteInput;
                hasInput = inputDirection.sqrMagnitude > 0.0001f;
                hasTarget = false;
                break;
            case InputWalk:
                hasInput = false;
                target = new Vector3(Sync.RemoteInput.x, 0f, Sync.RemoteInput.z);
                hasTarget = true;
                pace = Mathf.Clamp(Sync.RemoteInputScale, 0.2f, 1f);
                break;
            default:
                hasInput = false;
                hasTarget = false;
                break;
        }
    }

    // An athlete this device moves: what moves it goes with its position, so the other device can run it the same way
    void ShareInput() {
        if (Sync == null) return;
        if (hasInput) {
            Sync.InputKind = InputStick;
            Sync.Input = inputDirection;
            Sync.InputScale = 1f;
        }
        else if (hasTarget) {
            Sync.InputKind = InputWalk;
            Sync.Input = target;
            Sync.InputScale = pace;
        }
        else {
            Sync.InputKind = InputNone;
            Sync.Input = Vector3.zero;
            Sync.InputScale = 0f;
        }
    }

    // Ball space (rules 16.1 and 12.1, built in): nobody else comes within 0.9 m of the player with the ball, so obstruction
    // and a too-short pass can't happen. Running at the holder stops at the ring and slides round it instead of going in.
    // It works on everyone, the athlete in control too, so the player never has to think about it
    public const float BallSpace = 0.95f;   // a little over the 0.9 m, so nobody sits right on the line

    bool BallSpaceCentre(out Vector3 centre) {
        centre = Vector3.zero;
        var ball = Match.Ball;
        if (ball == null || outOfPlay || Match.CurrentPhase != NetballMatch.Phase.Playing) return false;
        var holder = ball.Holder;
        if (holder == null || holder == this) return false;
        if (!Match.Rule(MatchRule.Obstruction) && !Match.Rule(MatchRule.ShortPass)) return false;
        centre = ball.AnchorLocked ? ball.HoldAnchor : holder.Position;
        centre.y = 0f;
        return true;
    }

    // Takes out the part of a run that goes into the ball space
    Vector3 KeepClearOfBall(Vector3 velocity) {
        if (!BallSpaceCentre(out Vector3 centre)) return velocity;
        Vector3 away = Position - centre;
        away.y = 0f;
        float d = away.magnitude;
        if (d > BallSpace + 0.4f || d < 0.0001f) return velocity;
        away /= d;
        float inward = -Vector3.Dot(velocity, away);
        if (inward <= 0f) return velocity;
        // Eased in over the last 0.4 m so the stop isn't a jolt, full at the ring
        float share = Mathf.InverseLerp(BallSpace + 0.4f, BallSpace, d);
        return velocity + away * inward * share;
    }

    // Already inside (the holder caught it right beside them, or ran up to them): step out to the ring
    void StepOutOfBallSpace(float dt) {
        if (!BallSpaceCentre(out Vector3 centre)) return;
        Vector3 away = Position - centre;
        away.y = 0f;
        float d = away.magnitude;
        if (d >= BallSpace) return;
        if (d < 0.0001f) {
            away = -transform.forward;
            away.y = 0f;
            if (away.sqrMagnitude < 0.0001f) away = Vector3.back;
        }
        Vector3 v = Velocity;
        Step(away.normalized * Mathf.Min(BallSpace - d, 4f * dt));
        Velocity = v;
    }

    // Footwork (rule 13): the player with the ball gets one movement from the spot they stopped on, a turn or a step or both
    // together. When it stops their foot is down, and turning or stepping again is a free pass to the other side
    // (FootworkStep; NetballMatch makes the call). The step itself stops at an edge, so holding the stick can't walk them off
    // the spot. The edge is a little inside NetballMatch.PivotRadius, so a guest's athlete, a touch off on the host, is still
    // inside it there
    public const float StepLimit = NetballMatch.PivotRadius - 0.1f;
    const float StepSpeed = 3f;      // a step with the ball, not a run
    const float StepEase = 0.25f;    // metres before the edge over which the step slows to a stop

    // Has landed with the ball, with one foot grounded until it is thrown
    public bool InStep { get { return FootworkCentre(out _); } }

    public readonly FootworkStep OneStep = new FootworkStep();

    // Passing and shooting turn the body too: that is the throw, not another movement
    void TrackFootwork(float dt) {
        if (!InStep) OneStep.Reset();
        else if (!Match.Ball.ThrowPending) {
            OneStep.Track(Position, transform.forward, Velocity.magnitude, hasInput ? inputDirection : Vector3.zero, dt);
        }
    }

    bool FootworkCentre(out Vector3 centre) {
        centre = Vector3.zero;
        var ball = Match.Ball;
        if (ball == null || ball.Holder != this || !ball.AnchorLocked || outOfPlay) return false;
        if (Match.CurrentPhase != NetballMatch.Phase.Playing || !Match.Rule(MatchRule.Footwork)) return false;
        centre = ball.HoldAnchor;
        centre.y = 0f;
        return true;
    }

    // Takes out the part of a move that goes past the step, eased in so the stop isn't a jolt
    Vector3 KeepInStep(Vector3 velocity, Vector3 centre) {
        Vector3 away = Position - centre;
        away.y = 0f;
        float d = away.magnitude;
        if (d < StepLimit - StepEase || d < 0.0001f) return velocity;
        away /= d;
        float outward = Vector3.Dot(velocity, away);
        if (outward <= 0f) return velocity;
        float share = Mathf.InverseLerp(StepLimit - StepEase, StepLimit, d);
        return velocity - away * outward * share;
    }

    // Never past the edge, whatever moved them this frame (the step, or a guest's position correction)
    void HoldInStep(Vector3 centre) {
        Vector3 away = Position - centre;
        away.y = 0f;
        float d = away.magnitude;
        if (d <= StepLimit) return;
        Vector3 p = centre + away / d * StepLimit;
        transform.position = new Vector3(p.x, transform.position.y, p.z);
    }

    // The stick is pushing this ball holder against the edge of their step: they can't go further that way
    public bool PushingStepEdge(Vector3 direction) {
        if (direction.sqrMagnitude < 0.01f || !FootworkCentre(out Vector3 centre)) return false;
        Vector3 away = Position - centre;
        away.y = 0f;
        float d = away.magnitude;
        if (d < StepLimit - 0.05f) return false;
        return Vector3.Dot(direction.normalized, away / d) > 0.5f;
    }

    // Moves by delta, but never into a zone the role does not allow.
    // A blocked move slides along the zone line instead of sticking to it.
    void Step(Vector3 delta) {
        delta.y = 0f;
        if (delta.sqrMagnitude < 1e-8f) return;

        Vector3 p = Position;
        Vector3 next = p + delta;

        // Already outside the zone (e.g. after a restart): let them move so they can get back in
        if (!NetballRules.IsAllowed(role, side, p) || NetballRules.IsAllowed(role, side, next)) {
            transform.position = next;
            return;
        }

        Vector3 xOnly = p + new Vector3(delta.x, 0f, 0f);
        if (NetballRules.IsAllowed(role, side, xOnly)) {
            transform.position = xOnly;
            Velocity = new Vector3(Velocity.x, 0f, 0f);
            return;
        }

        Vector3 zOnly = p + new Vector3(0f, 0f, delta.z);
        if (NetballRules.IsAllowed(role, side, zOnly)) {
            transform.position = zOnly;
            Velocity = new Vector3(0f, 0f, Velocity.z);
            return;
        }

        Velocity = Vector3.zero;
    }
}
