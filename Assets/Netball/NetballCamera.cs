using UnityEngine;

// Keeps the player you control and the ball in frame. The camera keeps its existing angle and only moves.
// While a shot is being aimed, it swings round behind the shooter to look at the net. It goes back to the play as soon as
// your side has the ball again.
// During the match's cut-scenes it directs its own shots, like a TV broadcast: along the rows at the line-up, close on the
// scorer after a goal, high and wide while the players walk back, and round the court at a quarter break and at full time.
public class NetballCamera : MonoBehaviour {
    public float distance = 20f;

    // CAMERA ZOOM in Settings: the top view's distance is scaled by one of these. Closer in, the view follows the play
    // further toward the ends and sidelines, so the action stays in frame. Only the top view: not the shot view or cut-scenes
    public static readonly float[] ZoomScales = { 1f, 0.85f, 0.72f, 0.6f };
    public static readonly string[] ZoomNames = { "NORMAL", "CLOSE", "CLOSER", "CLOSEST" };
    public float followSpeed = 3.5f;
    public float shotBehind = 1.5f;   // metres behind the shooter
    public float shotSide = 4f;      // metres to the side of the shooter, on the middle-of-the-court side, so the arc is seen in profile
    public float shotHeight = 1.8f;   // metres above the floor
    public float shotSpeed = 4f;      // how fast the view swings round (blend per second)
    public float interceptHoldSeconds = 1.5f;   // after the other side takes the ball from a shot, the view stays this long
    public float pvpInterceptHoldSeconds = 2.5f;// longer when a person plays the other side
    public bool pvp;                   // set when a person plays the other side

    NetballController controller;
    NetballBall ball;
    NetballMatch match;
    Vector3 shotGoal;
    Vector3 focus;
    bool hasFocus;
    Quaternion baseRotation;
    Vector3 baseForward;
    bool shotView;
    float shotBlend;                  // 0 is the normal view, 1 is the shot view
    Vector3 shotPosition;
    Quaternion shotRotation;
    bool shotHeld;                    // a shot is on screen: from the set-up until the shot is over
    NetballPlayer shotShooter;        // who took it
    float interceptViewEndsAt;        // when the view ends after someone catches the shot (0 until they do)
    bool shotReleased;                // the ball has left the shooter's hands on this shot

    // Cut-scenes
    float cinemaBlend;                // 1 while a cut-scene is on screen, easing back to 0 after it
    Vector3 cinemaPosition;
    Quaternion cinemaRotation;
    bool skippedHere;                 // a client skipped the cut-scene on this device (the host runs the restart)
    float fullTimeSince = -1f;

    // Athletes within this distance of the goal stay visible during a shot. Everyone else is hidden
    const float ShotCircleMargin = 7.5f;

    // The shot camera stays this far on the court side of the hoop, so the hoop and net are never between it and the shot
    const float ShotCameraHoopMargin = 0.5f;

    // The athlete a cut-scene shot is on, for the captions (null for a wide shot)
    public NetballPlayer CutsceneFocus { get; private set; }

    // This device's CAMERA ZOOM setting, as a share of the top view's distance
    static float ZoomScale {
        get {
            var session = GameSession.Instance;
            int i = session != null && session.Settings != null ? session.Settings.cameraZoomIndex : 0;
            return ZoomScales[Mathf.Clamp(i, 0, ZoomScales.Length - 1)];
        }
    }

    // A cut-scene is on screen now (the HUD shows the letterbox and the captions)
    public bool ShowingCutscene {
        get { return match != null && match.CurrentCutscene != NetballMatch.Cutscene.None && !skippedHere; }
    }

    public void Setup(NetballController controller, NetballBall ball, NetballMatch match) {
        this.controller = controller;
        this.ball = ball;
        this.match = match;
        baseRotation = transform.rotation;
        baseForward = transform.forward;
        // The scene may still hold the longer holds from before
        interceptHoldSeconds = Mathf.Min(interceptHoldSeconds, 1.5f);
        pvpInterceptHoldSeconds = Mathf.Min(pvpInterceptHoldSeconds, 2.5f);
    }

    // The practice tool's set-up view: the whole court from high up, still, fitted into the part of the screen its panel
    // leaves free (viewport shares: left to right and bottom to top)
    bool setUpView;

    public void ShowSetUp(float left, float right, float bottom, float top) {
        var cam = GetComponent<Camera>();
        if (!setUpView) playNearClip = cam.nearClipPlane;
        setUpView = true;
        cam.nearClipPlane = playNearClip;
        transform.rotation = Quaternion.Euler(68f, baseRotation.eulerAngles.y, 0f);

        // The middle of the picture moves to the middle of the free part, so the court is seen straight on
        ShiftPicture(cam, left + right - 1f, bottom + top - 1f);
        float far = 15f;
        for (; far < 90f; far += 0.5f) {
            transform.position = -transform.forward * far;
            if (Fits(cam, left, right, bottom, top)) break;
        }

        // The lights and the screens hang between this view and the court: everything well above the players is cut away
        cam.nearClipPlane = Mathf.Max(playNearClip, far - 6.5f);
        ShiftPicture(cam, left + right - 1f, bottom + top - 1f);
        ShowPlayersForShot(false);
    }

    float playNearClip;

    static void ShiftPicture(Camera cam, float x, float y) {
        cam.ResetProjectionMatrix();
        Matrix4x4 m = cam.projectionMatrix;
        m.m02 = -x;
        m.m12 = -y;
        cam.projectionMatrix = m;
    }

    static bool Fits(Camera cam, float left, float right, float bottom, float top) {
        for (int i = 0; i < 4; i++) {
            Vector3 at = cam.WorldToViewportPoint(new Vector3(NetballRules.GoalLineX * (i < 2 ? 1f : -1f), 0f, NetballRules.SidelineZ * (i % 2 == 0 ? 1f : -1f)));
            if (at.z <= 0f || at.x < left || at.x > right || at.y < bottom || at.y > top) return false;
        }
        return true;
    }

    // Straight back to the play, with any shot on screen forgotten (the practice tool has put everyone back)
    public void CutToPlay() {
        if (setUpView) {
            var cam = GetComponent<Camera>();
            cam.nearClipPlane = playNearClip;
            cam.ResetProjectionMatrix();
        }
        setUpView = false;
        EndShotHold();
        shotBlend = 0f;
        cinemaBlend = 0f;
        hasFocus = false;
    }

    // Skips the cut-scene on this device only: the camera goes back to the play until the restart is over
    public void SkipCutsceneHere() {
        skippedHere = true;
    }

    // The shot view: behind the shooter, looking at the goal they are shooting at
    public void SetShotView(bool on, Vector3 shooter, Vector3 goal) {
        shotView = on;
        shotGoal = goal;
        shotHeld = false;    // the aim, when it is set or cleared, takes over from a shot being held
        if (!on) return;

        Vector3 towards = goal - shooter;
        towards.y = 0f;
        if (towards.sqrMagnitude < 0.01f) towards = Vector3.forward;
        towards.Normalize();

        // To the side of the shooter, on the middle-of-the-court side, so the net is seen across the court
        Vector3 lateral = new Vector3(-towards.z, 0f, towards.x);
        if (Vector3.Dot(lateral, new Vector3(0f, 0f, -shooter.z)) < 0f) lateral = -lateral;

        shotPosition = KeepOnCourtSide(shooter - towards * shotBehind + lateral * shotSide + Vector3.up * shotHeight, goal.x);

        // Right under the post there is no room behind the shooter, and the camera would end up at their head. It stands back
        // out on the court instead, so the shooter, the defender in front of them and the ring are all in view
        Vector3 fromShooter = shotPosition - shooter;
        fromShooter.y = 0f;
        if (fromShooter.magnitude < 3f) {
            Vector3 courtward = new Vector3(-Mathf.Sign(goal.x), 0f, 0f);
            shotPosition = KeepOnCourtSide(shooter + courtward * 2.5f + lateral * 3.5f + Vector3.up * (shotHeight + 0.4f), goal.x);
        }
        // Look between the shooter and the net, up at the height the arc travels, so both are in frame
        Vector3 middle = Vector3.Lerp(shooter, goal, 0.6f);
        Vector3 lookAt = new Vector3(middle.x, 1.9f, middle.z);
        shotRotation = Quaternion.LookRotation((lookAt - shotPosition).normalized, Vector3.up);
    }

    // Which way across the goal (along z) is to the right on screen in the shot view: 1 or -1
    public float ShotRightAlongZ {
        get { return (shotRotation * Vector3.right).z < 0f ? -1f : 1f; }
    }

    // Moves a camera position back to the court side of the goal if it has gone past it. The middle of the court is at x = 0
    static Vector3 KeepOnCourtSide(Vector3 position, float goalX) {
        float courtSide = -Mathf.Sign(goalX);
        if (courtSide * (position.x - goalX) < ShotCameraHoopMargin) position.x = goalX + courtSide * ShotCameraHoopMargin;
        return position;
    }

    // A bot has taken a shot: the view of it from the side, from the set-up on. Not while the human is aiming
    public void ShowAIShot(NetballPlayer shooter, Vector3 goal) {
        if (controller != null && controller.ShotFocus) return;

        SetShotView(true, shooter.Position, goal);
        HoldShot(shooter);
    }

    // Keeps the shot on screen from now until the shot is over
    public void HoldShot(NetballPlayer shooter) {
        shotHeld = true;
        shotShooter = shooter;
        shotReleased = false;
        interceptViewEndsAt = 0f;
    }

    // Whether the person on this device plays the side that has the ball
    bool OurBall() {
        return controller != null && controller.enabled && ball.Holder != null && ball.Holder.side == controller.humanSide;
    }

    // A shot is over once it has been released and then the ball falls, or someone catches it. Before release the shooter
    // keeps the ball through the set-up and the throw, and if the ball goes anywhere else first the shot was dropped, so the
    // view goes back at once. If your side wins the ball (an interception in the set-up, a rebound, a block), the view goes
    // straight back to the play so you can get on with it. An opponent's catch stays on screen a moment so it can be seen
    void UpdateShotHold() {
        if (ball == null) return;

        if (!shotReleased) {
            if (ball.CurrentState == NetballBall.State.InFlight) {
                shotReleased = true;
            }
            else if (ball.CurrentState == NetballBall.State.Held && ball.Holder == shotShooter && match != null && match.IsPlaying) {
                return;
            }
            else {
                EndShotHold();
                return;
            }
        }

        switch (ball.CurrentState) {
            case NetballBall.State.InFlight:
                return;
            case NetballBall.State.Held:
                if (OurBall()) break;
                if (interceptViewEndsAt == 0f) interceptViewEndsAt = Time.time + (pvp ? pvpInterceptHoldSeconds : interceptHoldSeconds);
                if (Time.time < interceptViewEndsAt) return;
                break;
        }

        EndShotHold();
    }

    void EndShotHold() {
        shotHeld = false;
        shotView = false;
        shotReleased = false;
        interceptViewEndsAt = 0f;
    }

    // During a shot, athletes away from the goal are hidden so they don't block the view. The athlete the human controls
    // and anyone near the goal stay visible
    void ShowPlayersForShot(bool hide) {
        if (match == null) return;
        foreach (var p in match.Players) {
            bool show = !hide || p.isControlled || NetballRules.Flat(p.Position, shotGoal) <= ShotCircleMargin;
            p.SetVisible(show);
        }
    }

    void LateUpdate() {
        if (setUpView) return;
        if (shotHeld) UpdateShotHold();

        if (ball == null) return;

        // While your side has the ball, the shot view of the other side's shot is over
        if (shotView && !(controller != null && controller.ShotFocus) && OurBall()) EndShotHold();

        Vector3 ballPos = ball.transform.position;
        Vector3 playerPos = controller != null && controller.Current != null ? controller.Current.Position : ballPos;

        // Between the controlled player and the ball. At normal zoom the view stays wide so the whole court is in frame;
        // zoomed in, it follows further toward the ends and sidelines
        float zoom = ZoomScale;
        Vector3 desired = Vector3.Lerp(playerPos, ballPos, 0.35f);
        float reachX = 4f + (1f - zoom) * 25f, reachZ = 2f + (1f - zoom) * 12f;
        desired.x = Mathf.Clamp(desired.x, -reachX, reachX);
        desired.z = Mathf.Clamp(desired.z, -reachZ, reachZ);
        desired.y = 0f;

        if (!hasFocus) {
            focus = desired;
            hasFocus = true;
        }
        focus = Vector3.Lerp(focus, desired, 1f - Mathf.Exp(-followSpeed * Time.deltaTime));

        // Swing towards the shot view while aiming, and back when it is over
        shotBlend = Mathf.MoveTowards(shotBlend, shotView ? 1f : 0f, shotSpeed * Time.deltaTime);
        float k = Mathf.SmoothStep(0f, 1f, shotBlend);

        Vector3 normalPos = focus - baseForward * distance * zoom;
        Vector3 position = Vector3.Lerp(normalPos, shotPosition, k);
        if (k > 0f) position = KeepOnCourtSide(position, shotGoal.x);
        Quaternion rotation = Quaternion.Slerp(baseRotation, shotRotation, k);

        // Cut-scenes cut straight in, and ease back out to the play when they end
        if (match != null && match.CurrentPhase != NetballMatch.Phase.Restart) skippedHere = false;
        bool fullTime = match != null && match.CurrentPhase == NetballMatch.Phase.FullTime;
        if (fullTime && fullTimeSince < 0f) fullTimeSince = Time.time;
        bool cinema = ShowingCutscene || fullTime;
        if (cinema) {
            DirectCutscene();
            if (shotView || shotHeld) EndShotHold();
            cinemaBlend = 1f;
        } else {
            CutsceneFocus = null;
            cinemaBlend = Mathf.MoveTowards(cinemaBlend, 0f, 1.5f * Time.deltaTime);
        }
        if (cinemaBlend > 0f) {
            float c = Mathf.SmoothStep(0f, 1f, cinemaBlend);
            position = Vector3.Lerp(position, cinemaPosition, c);
            rotation = Quaternion.Slerp(rotation, cinemaRotation, c);
        }

        transform.position = position;
        transform.rotation = rotation;

        ShowPlayersForShot(!cinema && (shotView || shotBlend > 0.01f));
    }

    // =========================================================
    //  CUT-SCENE SHOTS
    // =========================================================

    void DirectCutscene() {
        Vector3 position;
        Vector3 lookAt;
        CutsceneFocus = null;
        float t = match.CutsceneTime;

        if (match.CurrentPhase == NetballMatch.Phase.FullTime) {
            Orbit(Time.time - fullTimeSince, 24f, 12f, 6f, out position, out lookAt);
        } else {
            switch (match.CurrentCutscene) {
                case NetballMatch.Cutscene.LineUp: LineUpShot(t, out position, out lookAt); break;
                case NetballMatch.Cutscene.Goal: GoalShot(t, out position, out lookAt); break;
                case NetballMatch.Cutscene.QuarterBreak: Orbit(t, 21f, 13f, 9f, out position, out lookAt); break;
                default: ReturnShot(t, out position, out lookAt); break;
            }
        }

        cinemaPosition = position;
        Vector3 look = lookAt - position;
        cinemaRotation = look.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(look.normalized, Vector3.up) : baseRotation;
    }

    // The side of the court the camera sits on (-1 or 1 along z): the side opposite where it looks
    float ViewSide { get { return baseForward.z > 0f ? -1f : 1f; } }

    // The line-up: a high wide view of both teams, then along the Red row and along the Green row, a player at a time
    void LineUpShot(float t, out Vector3 position, out Vector3 lookAt) {
        float side = ViewSide;
        float rowZ = NetballRules.LineUpSpot(TeamSide.Red, PlayerRole.GS, match.lineUpTowardZ).z;

        if (t < 2f || t >= 10f) {
            float u = t < 2f ? Mathf.SmoothStep(0f, 1f, t / 2f) : 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 10f) / 0.5f));
            position = new Vector3(0f, Mathf.Lerp(10f, 6f, u), rowZ + side * Mathf.Lerp(19f, 13f, u));
            lookAt = new Vector3(0f, 1.1f, rowZ);
            return;
        }

        TeamSide team = t < 6f ? TeamSide.Red : TeamSide.Green;
        float along = Mathf.SmoothStep(0f, 1f, (t - (team == TeamSide.Red ? 2f : 6f)) / 4f);
        Vector3 first = NetballRules.LineUpSpot(team, PlayerRole.GS, match.lineUpTowardZ);
        Vector3 last = NetballRules.LineUpSpot(team, PlayerRole.GK, match.lineUpTowardZ);
        Vector3 at = Vector3.Lerp(first, last, along);

        position = at + new Vector3(0f, 1.65f, side * 3.3f);
        lookAt = at + Vector3.up * 1.35f;
        CutsceneFocus = NearestOf(team, at);
    }

    // A goal: low and close on the scorer, slowly circling them, with the post behind
    void GoalShot(float t, out Vector3 position, out Vector3 lookAt) {
        var scorer = match.CutsceneSubject;
        Vector3 ballPos = ball.Position;
        Vector3 post = new Vector3(Mathf.Sign(ballPos.x == 0f ? 1f : ballPos.x) * NetballRules.HoopDistance, 0f, 0f);
        Vector3 subject = scorer != null ? scorer.Position : post;
        Vector3 courtward = new Vector3(-Mathf.Sign(post.x), 0f, 0f);

        float swing = (ViewSide > 0f ? 1f : -1f) * (40f + t * 9f);
        Vector3 dir = Quaternion.Euler(0f, swing, 0f) * courtward;
        position = subject + dir * 3.6f + Vector3.up * 1.5f;
        lookAt = Vector3.Lerp(subject + Vector3.up * 1.3f, post + Vector3.up * 2.2f, 0.25f);
        CutsceneFocus = scorer;
    }

    // The walk back: a broadcast view a little higher and wider than the play, panning from the players to the middle
    void ReturnShot(float t, out Vector3 position, out Vector3 lookAt) {
        Vector3 centroid = Vector3.zero;
        foreach (var p in match.Players) centroid += p.Position;
        centroid /= Mathf.Max(1, match.Players.Count);
        centroid.y = 0f;

        float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 3f));
        lookAt = Vector3.Lerp(centroid, Vector3.zero, 0.3f + 0.4f * u);
        lookAt.z = Mathf.Clamp(lookAt.z, -2f, 2f);
        position = lookAt - baseForward * distance * 1.15f + Vector3.up * 2.5f;
    }

    // Round the court, high up, starting from the side the play is watched from
    void Orbit(float t, float radius, float height, float degreesPerSecond, out Vector3 position, out Vector3 lookAt) {
        Vector3 back = -baseForward;
        float start = Mathf.Atan2(back.x, back.z) * Mathf.Rad2Deg;
        float angle = (start + t * degreesPerSecond) * Mathf.Deg2Rad;
        position = new Vector3(Mathf.Sin(angle) * radius, height, Mathf.Cos(angle) * radius);
        lookAt = Vector3.zero;
    }

    NetballPlayer NearestOf(TeamSide team, Vector3 at) {
        NetballPlayer best = null;
        float bestDist = float.MaxValue;
        foreach (var p in match.BrainOf(team).players) {
            float d = NetballRules.Flat(p.Position, at);
            if (d < bestDist) {
                bestDist = d;
                best = p;
            }
        }
        return best;
    }
}
