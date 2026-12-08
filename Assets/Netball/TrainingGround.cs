using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// The Training scene: one athlete, a coach who feeds the ball, and one netball drill (see Docs/Training.md). The court, the
// athletes and the ball are built here. The HUD is the scene's "Training Canvas", found by name. The drill rules and the
// scoring are in TrainingDrills. When the drill ends, the score goes back to the menu through GameSession.FinishTraining.
public class TrainingGround : MonoBehaviour {
    public GameObject maleModel;      // PlayerModelMale prefab
    public GameObject femaleModel;    // PlayerModelFemale prefab
    public GameObject maleShirt;      // MaleOutfit_1.fbx
    public GameObject femaleShirt;    // FemaleOutfit_1.fbx

    // The court: the goal line runs along x at z = 0, and the court runs toward +z. The ring hangs just in front of the post.
    static readonly Vector3 Ring = new Vector3(0f, 3.05f, 0.4f);
    const float CircleRadius = 4.9f;
    const float CatchReach = 1.1f;     // how close the ball must come to the athlete's hands to be caught
    const float PauseSeconds = 1.3f;

    enum Phase { Ready, BallIncoming, Holding, BallOutgoing, Pause, Done }

    GameSession session;
    Athlete athlete;
    float[] stats;                     // AthleteStats order: speed, agility, accuracy, height, jump, reach
    DrillKind kind;
    DrillRun run;
    Phase phase;
    float phaseClock;

    Transform player, coach, ball;
    Animator playerAnimator, coachAnimator;
    string playerState = "";

    // The other people on court: the coach, and the teammates or opponent some drills add. Each plays its own idle, hold
    // and pass animations
    class Npc { public Transform t; public Animator a; public string state = ""; public float gestureUntil; }
    readonly List<Npc> npcs = new List<Npc>();
    Transform mate, shooter, attacker;     // triangle: WA and GS. Read the pass: the attacker the feeder passes to

    // Who has the ball (the athlete, or someone else on court), and who catches it when the current throw lands
    Transform ballHolder, catchOnLand;

    // The drills this stat offers, and the switch between them (shown until the first rep is scored)
    DrillKind[] options;
    GameObject drillButton;
    bool drillPressed;

    // Triangle and read the pass
    int step;
    float stepClock, leadScore, releaseAt, fakeAt;
    bool faked, movedEarly, tried;
    Vector3 startSpot;
    Vector3 velocity;
    readonly List<Transform> cones = new List<Transform>();
    Material coneMaterial, litMaterial;
    int litCone = -1;

    // The ball's flight: from, to, height of the arc above the straight line, and time
    bool ballFlying;
    bool ballHeld { get { return ballHolder == player; } }
    Vector3 flightFrom, flightTo;
    float flightArc, flightTime, flightClock;

    // Drill state
    Vector3 landingFoot;
    float holdClock, arrivalTime, peakTime, jumpClock = -1f;
    bool arrived, jumped;

    // HUD
    Text title, hint, progress, feedback, holdText, resultScore, resultPoints;
    RectTransform meterBar, meterMarker;
    GameObject resultPanel, meterGroup;
    Joystick joystick;
    bool passPressed, shootPressed, catchPressed, leavePressed, donePressed;
    int conePressed = -1;

    void Start() {
        session = GameSession.Ensure();
        athlete = session.Economy.FindAthlete(session.TrainingAthleteId);
        if (athlete == null) {
            // Opened without an athlete (straight from the editor): use the first one, or a stand-in
            var list = session.Economy.State.athletes;
            athlete = list.Count > 0 ? list[0] : new Athlete { name = "TRAINEE", position = 0 };
        }
        stats = AthleteStats.Compute(athlete);
        options = Drills.Options(session.TrainingStat);
        kind = options[Mathf.Clamp(PlayerPrefs.GetInt(ChoiceKey, 0), 0, options.Length - 1)];
        run = new DrillRun(kind);

        BuildCourt();
        player = BuildAthlete(AthleteSnapshot.From(athlete), "Athlete", out playerAnimator);
        coach = BuildNpc(new Athlete { name = "COACH", position = 3, body = 1, skinTone = 2 }, "Coach", null);
        coachAnimator = npcs[0].a;
        if (kind == DrillKind.Triangle) {
            mate = BuildNpc(new Athlete { name = "WA", position = 2, body = 1, skinTone = 1, kit = athlete.kit }, "WA", null);
            shooter = BuildNpc(new Athlete { name = "GS", position = 0, body = 1, skinTone = 4, kit = athlete.kit }, "GS", null);
        }
        if (kind == DrillKind.ReadThePass) {
            attacker = BuildNpc(new Athlete { name = "ATTACKER", position = 1, body = 1, skinTone = 3 }, "Attacker", new Color(0.15f, 0.35f, 0.85f));
        }
        BuildBall();
        BindHud();
        StartRep();
    }

    // The drill last picked for this stat
    string ChoiceKey { get { return "nb_drill_" + (int)session.TrainingStat; } }

    // =========================================================
    //  BUILDING
    // =========================================================

    Transform BuildNpc(Athlete who, string name, Color? kitColour) {
        Animator animator;
        var t = BuildAthlete(AthleteSnapshot.From(who), name, out animator, kitColour);
        npcs.Add(new Npc { t = t, a = animator });
        return t;
    }

    void BuildCourt() {
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "Court";
        floor.transform.position = new Vector3(0f, -0.05f, 7f);
        floor.transform.localScale = new Vector3(15.25f, 0.1f, 15f);
        floor.GetComponent<Renderer>().sharedMaterial = NetballGame.MakeMaterial(new Color(0.16f, 0.42f, 0.32f));

        // Goal circle: a ring of thin white blocks around the ring's foot
        var lineMaterial = NetballGame.MakeMaterial(Color.white);
        for (int i = 0; i <= 36; i++) {
            float a = Mathf.Lerp(-90f, 90f, i / 36f) * Mathf.Deg2Rad;
            var dash = GameObject.CreatePrimitive(PrimitiveType.Cube);
            dash.name = "Circle Line";
            dash.transform.position = new Vector3(Mathf.Sin(a) * CircleRadius, 0.01f, Mathf.Cos(a) * CircleRadius);
            dash.transform.rotation = Quaternion.Euler(0f, a * Mathf.Rad2Deg + 90f, 0f);
            dash.transform.localScale = new Vector3(0.45f, 0.01f, 0.05f);
            dash.GetComponent<Renderer>().sharedMaterial = lineMaterial;
            Destroy(dash.GetComponent<Collider>());
        }

        // The post, padded at the foot, with an arm out to the ring and its net: the same goal as a match's (HoopNet), so a
        // shot that goes in swishes the net
        var postMaterial = NetballGame.MakeMaterial(new Color(0.9f, 0.9f, 0.9f));
        var post = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        post.name = "Post";
        post.transform.position = new Vector3(0f, 1.525f, 0f);
        post.transform.localScale = new Vector3(0.08f, 1.525f, 0.08f);
        post.GetComponent<Renderer>().sharedMaterial = postMaterial;
        Destroy(post.GetComponent<Collider>());
        NetballGame.PolePadding(transform, Vector3.zero);
        const float ringRadius = 0.23f;
        float armLength = Ring.z - ringRadius + 0.005f;
        var arm = GameObject.CreatePrimitive(PrimitiveType.Cube);
        arm.name = "Arm";
        arm.transform.position = new Vector3(0f, Ring.y, armLength * 0.5f);
        arm.transform.localScale = new Vector3(0.05f, 0.05f, armLength);
        arm.GetComponent<Renderer>().sharedMaterial = postMaterial;
        Destroy(arm.GetComponent<Collider>());
        hoopNet = NetballGame.RingAndNet(transform, Ring, ringRadius);

        // The cones: real cone shapes (one shared mesh), orange, and gold for the one that's lit
        coneMaterial = NetballGame.MakeMaterial(new Color(1f, 0.45f, 0.1f));
        litMaterial = NetballGame.MakeMaterial(new Color(1f, 0.9f, 0.2f));
        var coneMesh = ConeMesh();
        foreach (Vector3 spot in ConeSpots()) {
            var cone = new GameObject("Cone");
            // Its middle, where the old cylinder cones stood: the drills aim their throws from it
            cone.transform.position = spot + Vector3.up * 0.15f;
            cone.AddComponent<MeshFilter>().sharedMesh = coneMesh;
            cone.AddComponent<MeshRenderer>().sharedMaterial = coneMaterial;
            cones.Add(cone.transform);
        }
    }

    HoopNet hoopNet;

    // A training cone: 30 cm high, 34 cm across the base, with a little lip round the bottom. Built round its middle (15 cm
    // up), so it stands on the floor where the cone object is placed 15 cm up
    static Mesh ConeMesh() {
        const int sides = 20;
        const float radius = 0.17f, lip = 0.2f, height = 0.3f, lipHeight = 0.02f, floor = -0.15f;
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var triangles = new List<int>();
        float slope = radius / height;
        for (int i = 0; i <= sides; i++) {
            float a = i * Mathf.PI * 2f / sides;
            var round = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            var side = (round + Vector3.up * slope).normalized;
            // The cone's side: a ring at its foot and its tip, then the lip's top and edge
            vertices.Add(round * radius + Vector3.up * lipHeight); normals.Add(side);
            vertices.Add(Vector3.up * height); normals.Add(side);
            vertices.Add(round * lip + Vector3.up * lipHeight); normals.Add(Vector3.up);
            vertices.Add(round * radius + Vector3.up * lipHeight); normals.Add(Vector3.up);
            vertices.Add(round * lip); normals.Add(round);
            vertices.Add(round * lip + Vector3.up * lipHeight); normals.Add(round);
        }
        for (int i = 0; i < sides; i++) {
            int v = i * 6, n = (i + 1) * 6;
            triangles.AddRange(new[] { v, v + 1, n });                    // side
            triangles.AddRange(new[] { v + 2, v + 3, n + 3, v + 2, n + 3, n + 2 });   // lip top
            triangles.AddRange(new[] { v + 4, v + 5, n + 5, v + 4, n + 5, n + 4 });   // lip edge
        }
        for (int i = 0; i < vertices.Count; i++) vertices[i] += Vector3.up * floor;
        var mesh = new Mesh { name = "Training Cone" };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    // Triangle: the athlete's start, WA's spot, and the spaces in the circle to lead into
    const int TriangleStart = 0, TriangleWA = 1, TriangleFirstLead = 2;
    static readonly Vector3 TriangleCoach = new Vector3(6.5f, 0f, 9.5f);
    static readonly Vector3 TriangleGS = new Vector3(-1.2f, 0f, 1.4f);
    // Read the pass: the feeder, the attacker, and the defender's two starting spots
    const int ReadFeeder = 0, ReadAttacker = 1, ReadFirstStart = 2;

    // The cones for this drill: pass targets for footwork, spaces to lead into for drive and lead
    List<Vector3> ConeSpots() {
        if (kind == DrillKind.Triangle) {
            return new List<Vector3> {
                new Vector3(-5f, 0f, 8.5f), new Vector3(3f, 0f, 7.2f),
                new Vector3(-2.6f, 0f, 3.6f), new Vector3(0.6f, 0f, 3.8f), new Vector3(-3.9f, 0f, 1.9f),
            };
        }
        if (kind == DrillKind.ReadThePass) {
            return new List<Vector3> {
                new Vector3(0f, 0f, 10.5f), new Vector3(0f, 0f, 4f), new Vector3(2.5f, 0f, 7.3f), new Vector3(-2.5f, 0f, 7.3f),
            };
        }
        var spots = new List<Vector3>();
        // The camera looks down the court toward the post, so +x is the screen's left: cone 0 is left, 1 far, 2 right
        if (kind == DrillKind.Footwork) {
            spots.Add(new Vector3(4.5f, 0f, 6f));
            spots.Add(new Vector3(0f, 0f, 2.5f));
            spots.Add(new Vector3(-4.5f, 0f, 6f));
        }
        else if (kind == DrillKind.DriveAndLead) {
            spots.Add(new Vector3(-4f, 0f, 6f));
            spots.Add(new Vector3(4f, 0f, 6f));
            spots.Add(new Vector3(-3f, 0f, 3.5f));
            spots.Add(new Vector3(3f, 0f, 3.5f));
        }
        return spots;
    }

    Transform BuildAthlete(AthleteSnapshot look, string name, out Animator animator, Color? kitColour = null) {
        var root = new GameObject(name).transform;
        bool female = look.body == 1;
        Material kit = NetballGame.MakeMaterial(kitColour ?? (look.kit == Cosmetics.DefaultKit ? new Color(0.9f, 0.18f, 0.18f) : KitColour(look.kit)));
        Material skin = NetballGame.MakeMaterial(new Color(AthleteAppearance.SkinR(look.skinTone), AthleteAppearance.SkinG(look.skinTone), AthleteAppearance.SkinB(look.skinTone)));
        var model = AthleteLook.Build(root, female ? femaleModel : maleModel, female ? femaleShirt : maleShirt, look, kit, skin, name + " Model");
        AthleteLook.Style(model.transform, null, look, AthleteLook.ColourOf(kit));
        animator = model.GetComponentInChildren<Animator>();
        // The pass and shot clips fire events: they need a receiver, or each throw logs an error
        if (animator != null && animator.GetComponent<AnimationEvents>() == null) animator.gameObject.AddComponent<AnimationEvents>();
        return root;
    }

    // The match's ball (the volleyball model) with its shadow, and the net watches it go through
    void BuildBall() {
        var go = new GameObject("Ball");
        NetballGame.BallModel(go.transform);
        go.AddComponent<BallShadow>();
        ball = go.transform;
        if (hoopNet != null) hoopNet.Watch(ball);
    }

    void BindHud() {
        var canvas = GameObject.Find("Training Canvas").transform;
        title = canvas.Find("Drill Title").GetComponent<Text>();
        hint = canvas.Find("Drill Hint").GetComponent<Text>();
        progress = canvas.Find("Drill Progress").GetComponent<Text>();
        feedback = canvas.Find("Drill Feedback").GetComponent<Text>();
        holdText = canvas.Find("Hold Clock").GetComponent<Text>();
        meterGroup = canvas.Find("Release Meter").gameObject;
        meterBar = (RectTransform)meterGroup.transform;
        meterMarker = (RectTransform)meterGroup.transform.Find("Meter Marker");
        resultPanel = canvas.Find("Result Panel").gameObject;
        resultScore = resultPanel.transform.Find("Result Score").GetComponent<Text>();
        resultPoints = resultPanel.transform.Find("Result Points").GetComponent<Text>();
        joystick = canvas.GetComponentInChildren<Joystick>(true);

        Wire(canvas, "PASS Button", () => passPressed = true);
        Wire(canvas, "SHOOT Button", () => shootPressed = true);
        Wire(canvas, "CATCH Button", () => catchPressed = true);
        Wire(canvas, "LEAVE Button", () => leavePressed = true);
        Wire(resultPanel.transform, "DONE Button", () => donePressed = true);
        for (int i = 0; i < 3; i++) {
            int cone = i;
            Wire(canvas, "Cone " + i + " Button", () => conePressed = cone);
        }

        // The other drill for this stat. It reloads the scene with that drill, until the first rep is scored
        var drill = canvas.Find("DRILL Button");
        if (drill != null) {
            drillButton = drill.gameObject;
            drill.GetComponent<Button>().onClick.AddListener(() => drillPressed = true);
            var label = drill.GetComponentInChildren<Text>();
            if (label != null && options.Length > 1) label.text = "TRY " + Drills.Name(options[(System.Array.IndexOf(options, kind) + 1) % options.Length]);
            drillButton.SetActive(options.Length > 1);
        }

        // Only the buttons this drill uses are shown
        canvas.Find("SHOOT Button").gameObject.SetActive(kind == DrillKind.Shooting);
        canvas.Find("CATCH Button").gameObject.SetActive(kind == DrillKind.HighBall || kind == DrillKind.ReadThePass);
        if (kind == DrillKind.ReadThePass) {
            var catchLabel = canvas.Find("CATCH Button").GetComponentInChildren<Text>();
            if (catchLabel != null) catchLabel.text = "INTERCEPT";
        }
        canvas.Find("PASS Button").gameObject.SetActive(kind == DrillKind.Triangle);
        for (int i = 0; i < 3; i++) canvas.Find("Cone " + i + " Button").gameObject.SetActive(kind == DrillKind.Footwork);
        meterGroup.SetActive(kind == DrillKind.Shooting);
        if (joystick != null) joystick.gameObject.SetActive(kind != DrillKind.Shooting && kind != DrillKind.HighBall);
        resultPanel.SetActive(false);

        title.text = Drills.Name(kind) + "    " + athlete.name;
        hint.text = Drills.HowTo(kind);
        feedback.text = "";
        holdText.text = "";
    }

    static void Wire(Transform parent, string name, UnityEngine.Events.UnityAction action) {
        var found = parent.Find(name);
        if (found != null) found.GetComponent<Button>().onClick.AddListener(action);
    }

    // =========================================================
    //  THE DRILL
    // =========================================================

    void Update() {
        float dt = Time.deltaTime;
        ReadKeys();
        if (leavePressed && phase != Phase.Done) {
            session.FinishTraining(-1f);
            return;
        }
        if (drillButton != null && drillButton.activeSelf && run.Done > 0) drillButton.SetActive(false);
        if (drillPressed && run.Done == 0 && options.Length > 1) {
            int next = (System.Array.IndexOf(options, kind) + 1) % options.Length;
            PlayerPrefs.SetInt(ChoiceKey, next);
            PlayerPrefs.Save();
            UnityEngine.SceneManagement.SceneManager.LoadScene(gameObject.scene.buildIndex);
            return;
        }

        UpdateBall(dt);
        UpdateJump(dt);
        phaseClock += dt;
        switch (phase) {
            case Phase.Ready: UpdateReady(); break;
            case Phase.BallIncoming: UpdateIncoming(); break;
            case Phase.Holding: UpdateHolding(dt); break;
            case Phase.BallOutgoing:
                if (!ballFlying) EndRep();
                break;
            case Phase.Pause:
                if (phaseClock >= PauseSeconds) {
                    if (run.Finished) ShowResult();
                    else StartRep();
                }
                break;
            case Phase.Done:
                if (donePressed) session.FinishTraining(run.Score);
                break;
        }

        // Moving: drive and lead always, footwork while waiting for the ball or holding it (moving then is a footwork fault)
        // Triangle: leading and holding (moving while holding is a footwork fault). Read the pass: from the start of the rep
        bool canMove = kind == DrillKind.DriveAndLead
            || (kind == DrillKind.Footwork && (phase == Phase.BallIncoming || phase == Phase.Holding))
            || (kind == DrillKind.Triangle && (phase == Phase.Ready || phase == Phase.BallIncoming || phase == Phase.Holding))
            || (kind == DrillKind.ReadThePass && (phase == Phase.Ready || phase == Phase.BallIncoming));
        Move(canMove ? MoveInput() : Vector2.zero, dt);
        Animate();
        progress.text = "REP " + Mathf.Min(run.Reps, run.Done + 1) + " OF " + run.Reps + "    SCORE " + Mathf.RoundToInt(run.Score * 100f) + "%";

        passPressed = shootPressed = catchPressed = donePressed = drillPressed = false;
        conePressed = -1;
    }

    void ReadKeys() {
        var k = Keyboard.current;
        if (k == null) return;
        if (k.spaceKey.wasPressedThisFrame) passPressed = true;
        if (k.uKey.wasPressedThisFrame) shootPressed = true;
        if (k.cKey.wasPressedThisFrame) catchPressed = true;
        if (k.escapeKey.wasPressedThisFrame) leavePressed = true;
        if (k.digit1Key.wasPressedThisFrame) conePressed = 0;
        if (k.digit2Key.wasPressedThisFrame) conePressed = 1;
        if (k.digit3Key.wasPressedThisFrame) conePressed = 2;
        if (kind == DrillKind.Shooting && k.spaceKey.wasPressedThisFrame) shootPressed = true;
        if ((kind == DrillKind.HighBall || kind == DrillKind.ReadThePass) && k.spaceKey.wasPressedThisFrame) catchPressed = true;
    }

    // Each rep puts the athlete, the coach and the ball where the drill starts them
    void StartRep() {
        SetPhase(Phase.Ready);
        feedback.text = "";
        holdText.text = "";
        LightCone(-1);
        velocity = Vector3.zero;
        jumped = false;
        arrived = false;
        step = 0;
        stepClock = 0f;
        faked = movedEarly = tried = false;
        ballFlying = false;
        ballHolder = null;
        if (coachAnimator != null) coachAnimator.CrossFade("Idle", 0.1f);
        switch (kind) {
            case DrillKind.Triangle:
                // The feeder on the sideline, WA at the top cone, GS by the post, and the athlete (GA) at the bottom cone
                Place(coach, TriangleCoach, cones[TriangleWA].position);
                Place(mate, Flat(cones[TriangleWA].position) + new Vector3(0f, 0f, -0.5f), coach.position);
                Place(shooter, TriangleGS, cones[TriangleWA].position);
                Place(player, Flat(cones[TriangleStart].position) + new Vector3(0.5f, 0f, -0.3f), cones[TriangleWA].position);
                HoldBallBy(coach);
                break;
            case DrillKind.ReadThePass: {
                // Feeder and attacker face each other. The defender starts to one side, watching both. The feeder sometimes
                // fakes the pass first, so moving before the ball is gone gets punished
                Place(coach, Flat(cones[ReadFeeder].position) + Vector3.forward * 0.5f, cones[ReadAttacker].position);
                Place(attacker, Flat(cones[ReadAttacker].position) - Vector3.forward * 0.5f, coach.position);
                Vector3 start = Flat(cones[ReadFirstStart + Random.Range(0, 2)].position);
                Place(player, start, new Vector3(0f, 0f, start.z));
                startSpot = start;
                HoldBallBy(coach);
                releaseAt = Random.Range(1.2f, 2.6f);
                fakeAt = Random.value < 0.4f ? releaseAt - Random.Range(0.5f, 0.8f) : -1f;
                break;
            }
            case DrillKind.Shooting: {
                Vector3 spot = ShootingSpot(run.Done / 2);
                Place(player, spot, Ring);
                Place(coach, new Vector3(-2.5f, 0f, 7f), player.position);
                HoldBall();
                break;
            }
            case DrillKind.Footwork:
                Place(player, new Vector3(0f, 0f, 6f), new Vector3(0f, 0f, 11f));
                Place(coach, new Vector3(0f, 0f, 11f), player.position);
                break;
            case DrillKind.DriveAndLead:
                Place(player, new Vector3(0f, 0f, 10.5f), new Vector3(0f, 0f, 0f));
                Place(coach, new Vector3(-6f, 0f, 12f), player.position);
                break;
            default:
                Place(player, new Vector3(0f, 0f, 5f), new Vector3(0f, 0f, 11f));
                Place(coach, new Vector3(0f, 0f, 11f), player.position);
                break;
        }
    }

    void UpdateReady() {
        switch (kind) {
            case DrillKind.Triangle:
                UpdateTriangleFeed();
                break;
            case DrillKind.ReadThePass: {
                // Moving off the start before the ball is released: the feeder sees it and lobs over the top
                if (Vector3.Distance(Flat(player.position), startSpot) > 0.6f) movedEarly = true;
                if (fakeAt > 0f && !faked && phaseClock >= fakeAt) {
                    faked = true;
                    NpcGesture(coach, NetballPlayer.PassPose);
                }
                if (phaseClock < releaseAt) break;
                Vector3 receiver = Hands(attacker);
                if (movedEarly) Throw(coach, receiver, 2.6f, 1.3f);
                else Throw(coach, receiver, 0.25f, Random.Range(0.85f, 1.05f));
                catchOnLand = attacker;
                SetPhase(Phase.BallIncoming);
                break;
            }
            case DrillKind.Shooting:
                // The release meter swings from the edge; shoot when the marker is in the middle
                float meter = Mathf.Cos(phaseClock * 2.4f);
                meterMarker.anchoredPosition = new Vector2(meter * meterBar.rect.width * 0.45f, 0f);
                if (shootPressed) Shoot(meter);
                break;
            case DrillKind.Footwork:
                if (phaseClock < 0.6f) break;
                // The coach passes to the athlete, a little to one side, and picks the cone to pass on to
                litCone = Random.Range(0, cones.Count);
                Vector3 target = Hands(player) + player.right * Random.Range(-0.8f, 0.8f);
                Throw(coach, target, 0.5f, 0.9f);
                SetPhase(Phase.BallIncoming);
                break;
            case DrillKind.DriveAndLead:
                if (phaseClock < 0.6f) break;
                // A cone lights up in space, and the coach throws to it straight away
                LightCone(Random.Range(0, cones.Count));
                Throw(coach, cones[litCone].position + Vector3.up * 1.2f, 1.6f, 1.5f);
                SetPhase(Phase.BallIncoming);
                break;
            default:
                if (phaseClock < 0.8f) break;
                // A high lob that peaks right over the athlete, at full stretch
                float peak = stats[3] + 0.45f + stats[4] + 0.05f;
                Vector3 from = Hands(coach);
                Vector3 to = new Vector3(player.position.x, 0.2f, 2f * player.position.z - coach.position.z);
                float middle = (from.y + to.y) * 0.5f;
                Throw(coach, to, peak - middle, 1.8f);
                peakTime = 0.9f;
                SetPhase(Phase.BallIncoming);
                break;
        }
    }

    // Triangle, before the lead: the coach feeds WA. When WA has it a space in the circle lights up, and WA passes into it a
    // moment later, so the athlete drives as soon as they see the cone
    void UpdateTriangleFeed() {
        stepClock += Time.deltaTime;
        if (step == 0) {
            if (phaseClock < 0.6f) return;
            Throw(coach, Hands(mate), 0.5f, 0.9f);
            catchOnLand = mate;
            step = 1;
        }
        else if (step == 1) {
            if (ballFlying) return;
            LightCone(TriangleFirstLead + Random.Range(0, cones.Count - TriangleFirstLead));
            Face(mate, cones[litCone].position);
            feedback.text = "DRIVE!";
            step = 2;
            stepClock = 0f;
        }
        else if (step == 2 && stepClock >= 0.7f) {
            Vector3 spot = cones[litCone].position + Vector3.up * 1.2f;
            Throw(mate, spot, 0.6f, Mathf.Clamp(Vector3.Distance(Hands(mate), spot) / 8f, 0.6f, 1.1f));
            feedback.text = "";
            SetPhase(Phase.BallIncoming);
        }
    }

    void UpdateIncoming() {
        switch (kind) {
            case DrillKind.Triangle: {
                if (!arrived && Vector3.Distance(Flat(player.position), Flat(cones[litCone].position)) <= 0.9f) {
                    arrived = true;
                    arrivalTime = flightClock;
                }
                if (ballFlying) return;
                float leadMargin = arrived && Vector3.Distance(Hands(player), ball.position) <= CatchReach + 0.4f ? flightTime - arrivalTime : -1f;
                leadScore = Drills.DriveRep(leadMargin);
                if (leadScore <= 0f) {
                    Drop("TOO LATE");
                    return;
                }
                // Caught: the landing foot is set and the 3 second clock starts. Now pass to GS
                HoldBall();
                Gesture(NetballPlayer.CatchPose);
                landingFoot = Flat(player.position);
                holdClock = 0f;
                LightCone(-1);
                feedback.text = leadScore >= 1f ? "GREAT LEAD - NOW PASS TO GS" : "CAUGHT - NOW PASS TO GS";
                SetPhase(Phase.Holding);
                break;
            }
            case DrillKind.ReadThePass: {
                if (catchPressed && !tried) {
                    tried = true;
                    float reach = Vector3.Distance(Hands(player), ball.position);
                    float readScore = Drills.InterceptRep(reach, CatchReach);
                    Gesture(NetballPlayer.CatchPose);
                    if (readScore >= 1f) {
                        HoldBall();
                        feedback.text = "INTERCEPTED";
                        Finish(readScore);
                        return;
                    }
                    if (readScore > 0f) {
                        // A touch: the ball is knocked down short of the attacker
                        Throw(null, Flat(ball.position) + Flat(player.forward) * 0.8f + Vector3.up * 0.11f, 0.3f, 0.4f);
                        feedback.text = "GOT A TOUCH";
                        Finish(readScore);
                        return;
                    }
                    feedback.text = "OUT OF REACH";
                }
                if (ballFlying) return;
                // The attacker has it
                if (movedEarly) feedback.text = "YOU MOVED EARLY - THEY LOBBED IT";
                else if (!tried) feedback.text = "THEY CAUGHT IT";
                Finish(0f);
                break;
            }
            case DrillKind.Footwork:
                if (ballFlying) return;
                if (Vector3.Distance(Hands(player), ball.position) <= CatchReach) {
                    // Caught: the landing foot is set, the three second clock starts, and the pass-on cone lights up
                    HoldBall();
                    landingFoot = Flat(player.position);
                    holdClock = 0f;
                    LightCone(litCone);
                    Gesture(NetballPlayer.CatchPose);
                    SetPhase(Phase.Holding);
                }
                else Drop("DROPPED");
                break;
            case DrillKind.DriveAndLead:
                if (!arrived && Vector3.Distance(Flat(player.position), Flat(cones[litCone].position)) <= 0.9f) {
                    arrived = true;
                    arrivalTime = flightClock;
                }
                if (ballFlying) return;
                float margin = arrived && Vector3.Distance(Hands(player), ball.position) <= CatchReach + 0.4f ? flightTime - arrivalTime : -1f;
                float score = Drills.DriveRep(margin);
                if (score > 0f) {
                    HoldBall();
                    Gesture(NetballPlayer.CatchPose);
                    feedback.text = score >= 1f ? "GREAT LEAD" : "CAUGHT";
                    Finish(score);
                }
                else Drop("TOO LATE");
                break;
            default:
                if (catchPressed && !jumped) {
                    jumped = true;
                    jumpClock = 0f;
                    // A better jumper has a little longer at the top
                    float error = (flightClock - peakTime) * 0.4f / Mathf.Max(0.2f, stats[4]);
                    float score2 = Drills.HighBallRep(error);
                    Gesture(NetballPlayer.JumpCatchPose);
                    if (score2 > 0f) {
                        ballFlying = false;
                        HoldBall();
                        feedback.text = score2 > 0.7f ? "CLEAN TAKE" : "JUST GOT IT";
                        Finish(score2);
                        return;
                    }
                    feedback.text = error < 0f ? "TOO EARLY" : "TOO LATE";
                }
                if (!ballFlying) Drop(jumped ? feedback.text : "NO JUMP");
                break;
        }
    }

    void UpdateHolding(float dt) {
        holdClock += dt;
        holdText.text = holdClock.ToString("0.0") + " s";
        float moved = Vector3.Distance(Flat(player.position), landingFoot);
        if (kind == DrillKind.Triangle) {
            if (!passPressed && holdClock <= 6f) return;
            float score = passPressed ? Drills.TriangleRep(leadScore, moved, holdClock) : 0f;
            Face(player, shooter.position);
            Throw(player, Hands(shooter), 0.4f, 0.6f);
            catchOnLand = shooter;
            Gesture(NetballPlayer.PassPose);
            if (moved > Drills.FootworkSlack) feedback.text = "FOOTWORK - YOU MOVED YOUR LANDING FOOT";
            else if (holdClock > Drills.HoldLimit) feedback.text = "OVER 3 SECONDS";
            else feedback.text = score >= 1f ? "PERFECT TRIANGLE" : "CLEAN PASS";
            run.Record(score);
            holdText.text = "";
            SetPhase(Phase.BallOutgoing);
            return;
        }
        if (conePressed >= 0 || holdClock > 6f) {
            int target = conePressed >= 0 ? conePressed : litCone;
            float score = conePressed >= 0 ? Drills.FootworkRep(moved, holdClock, target == litCone) : 0f;
            Face(player, cones[target].position);
            Throw(player, cones[target].position + Vector3.up * 0.9f, 0.4f, 0.6f);
            Gesture(NetballPlayer.PassPose);
            if (moved > Drills.FootworkSlack) feedback.text = "FOOTWORK - YOU MOVED YOUR LANDING FOOT";
            else if (holdClock > Drills.HoldLimit) feedback.text = target == litCone ? "OVER 3 SECONDS" : "OVER 3 SECONDS, WRONG CONE";
            else feedback.text = target == litCone ? "CLEAN" : "WRONG CONE";
            run.Record(score);
            holdText.text = "";
            SetPhase(Phase.BallOutgoing);
        }
    }

    void Shoot(float meter) {
        float distance = Vector3.Distance(Flat(player.position), Flat(Ring));
        float error = Drills.ShotError(meter, distance, stats[2]);
        bool scores = Drills.ShotScores(error);
        Vector2 dir = Random.insideUnitCircle.normalized;
        Vector3 landing = Ring + new Vector3(dir.x, 0f, dir.y) * error;
        Throw(player, landing, 1.5f + distance * 0.15f, 0.9f + distance * 0.06f);
        shotFlight = true;
        shotScores = scores;
        Gesture(NetballPlayer.ShotPose);
        feedback.text = scores ? "GOAL" : "MISS";
        run.Record(scores ? 1f : 0f);
        SetPhase(Phase.BallOutgoing);
    }

    // The rep is scored: wait a moment, then the next one
    void Finish(float score) {
        run.Record(score);
        SetPhase(Phase.Pause);
    }

    void Drop(string message) {
        ballHolder = null;
        feedback.text = message;
        Throw(null, Flat(ball.position) + Vector3.up * 0.11f, 0f, 0.35f);
        Finish(0f);
    }

    void EndRep() {
        // After a shot or a pass the ball drops to the floor
        if (ballHolder == null) Throw(null, Flat(ball.position) + Vector3.up * 0.11f, 0f, 0.4f);
        SetPhase(Phase.Pause);
    }

    void ShowResult() {
        SetPhase(Phase.Done);
        resultPanel.SetActive(true);
        int percent = Mathf.RoundToInt(run.Score * 100f);
        resultScore.text = Drills.Name(kind) + "    " + percent + "%";
        resultPoints.text = "+" + Training.PointsForScore(run.Score) + " TRAINING POINTS FOR " + Training.Names[(int)Drills.StatFor(kind)];
    }

    // =========================================================
    //  MOVEMENT, BALL AND ANIMATION
    // =========================================================

    Vector2 MoveInput() {
        Vector2 input = Vector2.zero;
        var k = Keyboard.current;
        if (k != null) {
            if (k.aKey.isPressed || k.leftArrowKey.isPressed) input.x -= 1f;
            if (k.dKey.isPressed || k.rightArrowKey.isPressed) input.x += 1f;
            if (k.wKey.isPressed || k.upArrowKey.isPressed) input.y += 1f;
            if (k.sKey.isPressed || k.downArrowKey.isPressed) input.y -= 1f;
        }
        if (joystick != null && joystick.Direction.sqrMagnitude > input.sqrMagnitude) input = joystick.Direction;
        return Vector2.ClampMagnitude(input, 1f);
    }

    // Screen-relative movement, at the athlete's own speed and acceleration
    void Move(Vector2 input, float dt) {
        var cam = Camera.main;
        Vector3 right = cam != null ? Flat(cam.transform.right).normalized : Vector3.right;
        Vector3 forward = cam != null ? Flat(cam.transform.forward).normalized : Vector3.forward;
        Vector3 desired = (right * input.x + forward * input.y) * NetballPlayer.BaseTopSpeed * stats[0];
        velocity = Vector3.MoveTowards(velocity, desired, 30f * stats[1] * dt);
        player.position += velocity * dt;
        if (velocity.sqrMagnitude > 0.05f && phase != Phase.Holding) player.rotation = Quaternion.LookRotation(velocity);
    }

    void UpdateJump(float dt) {
        if (jumpClock < 0f) return;
        jumpClock += dt;
        float t = jumpClock / 0.5f;
        var model = player.childCount > 0 ? player.GetChild(0) : null;
        if (model != null) model.localPosition = new Vector3(0f, t < 1f ? 4f * stats[4] * t * (1f - t) : 0f, 0f);
        if (t >= 1f) jumpClock = -1f;
    }

    void Throw(Transform thrower, Vector3 to, float arc, float time) {
        ballHolder = null;
        catchOnLand = null;
        ballFlying = true;
        ballDropping = false;
        shotFlight = false;
        flightFrom = thrower != null ? Hands(thrower) : ball.position;
        flightTo = to;
        flightArc = arc;
        flightTime = Mathf.Max(0.05f, time);
        flightClock = 0f;
        if (thrower != null && thrower != player) NpcGesture(thrower, NetballPlayer.PassPose);
    }

    void UpdateBall(float dt) {
        if (ballHolder != null) {
            ball.position = Hands(ballHolder);
            return;
        }
        if (ballDropping) {
            FallAfterShot(dt);
            return;
        }
        if (!ballFlying) return;
        flightClock += dt;
        float u = Mathf.Clamp01(flightClock / flightTime);
        ball.position = Vector3.Lerp(flightFrom, flightTo, u) + Vector3.up * (4f * flightArc * u * (1f - u));
        if (u >= 1f) {
            ballFlying = false;
            if (shotFlight) StartDrop();
            else if (catchOnLand != null) HoldBallBy(catchOnLand);
        }
    }

    // After a shot the ball doesn't hang at the ring through the pause: a goal drops through the net, a miss comes off the
    // rim, and either way it bounces to rest on the floor. Only a look: the rep was scored when the shot was taken
    bool shotFlight, shotScores, ballDropping;
    Vector3 dropVelocity;

    void StartDrop() {
        ballDropping = true;
        if (shotScores) {
            dropVelocity = new Vector3(0f, -1.2f, 0f);
            return;
        }
        Vector3 away = Flat(ball.position - Ring);
        away = away.sqrMagnitude > 0.0001f ? away.normalized : Vector3.forward;
        dropVelocity = away * 1.8f + Vector3.up * 1.4f;
    }

    void FallAfterShot(float dt) {
        dropVelocity.y -= 9.8f * dt;
        Vector3 p = ball.position + dropVelocity * dt;
        if (p.y <= NetballRules.BallRadius) {
            p.y = NetballRules.BallRadius;
            dropVelocity = new Vector3(dropVelocity.x * 0.7f, -dropVelocity.y * 0.45f, dropVelocity.z * 0.7f);
            if (dropVelocity.y < 0.6f) ballDropping = false;
        }
        ball.position = p;
    }

    void HoldBall() {
        HoldBallBy(player);
    }

    void HoldBallBy(Transform who) {
        ballFlying = false;
        ballDropping = false;
        catchOnLand = null;
        ballHolder = who;
        ball.position = Hands(who);
    }

    void Animate() {
        foreach (var npc in npcs) {
            if (npc.a == null || Time.time < npc.gestureUntil) continue;
            string pose = ballHolder == npc.t ? "Hold Ball" : "Idle";
            if (pose == npc.state) continue;
            npc.state = pose;
            npc.a.CrossFadeInFixedTime(pose, 0.2f);
        }

        string want = ballHeld ? "Hold Ball" : velocity.sqrMagnitude > 0.36f ? "Jog" : "Idle";
        if (Time.time < gestureUntil) return;
        if (want == playerState || playerAnimator == null) return;
        playerState = want;
        playerAnimator.CrossFadeInFixedTime(want, 0.2f);
    }

    void NpcGesture(Transform who, string state) {
        foreach (var npc in npcs) {
            if (npc.t != who || npc.a == null) continue;
            npc.a.CrossFadeInFixedTime(state, 0.05f);
            npc.state = state;
            npc.gestureUntil = Time.time + 0.5f;
        }
    }

    float gestureUntil;

    void Gesture(string state) {
        if (playerAnimator == null) return;
        playerAnimator.CrossFadeInFixedTime(state, 0.12f);
        playerState = state;
        gestureUntil = Time.time + 0.5f;
    }

    // =========================================================
    //  HELPERS
    // =========================================================

    void SetPhase(Phase next) {
        phase = next;
        phaseClock = 0f;
    }

    void LightCone(int index) {
        litCone = index;
        for (int i = 0; i < cones.Count; i++) {
            cones[i].GetComponent<Renderer>().sharedMaterial = i == index ? litMaterial : coneMaterial;
            // The cone mesh is full size: the lit one stands a little bigger
            cones[i].localScale = i == index ? new Vector3(1.25f, 1.4f, 1.25f) : Vector3.one;
        }
    }

    // Five spots around the goal circle, from close in to the edge
    static Vector3 ShootingSpot(int index) {
        float[] angles = { -50f, -25f, 0f, 25f, 50f };
        float[] distances = { 2f, 3f, 4.6f, 3.5f, 2.5f };
        int i = Mathf.Clamp(index, 0, angles.Length - 1);
        float a = angles[i] * Mathf.Deg2Rad;
        return new Vector3(Mathf.Sin(a) * distances[i], 0f, Ring.z + Mathf.Cos(a) * distances[i]);
    }

    static void Place(Transform who, Vector3 at, Vector3 lookAt) {
        who.position = at;
        Face(who, lookAt);
    }

    static void Face(Transform who, Vector3 at) {
        Vector3 d = Flat(at - who.position);
        if (d.sqrMagnitude > 0.001f) who.rotation = Quaternion.LookRotation(d);
    }

    static Vector3 Hands(Transform who) {
        return who.position + who.forward * 0.35f + Vector3.up * 1.35f;
    }

    static Vector3 Flat(Vector3 v) {
        return new Vector3(v.x, 0f, v.z);
    }

    static Color KitColour(int kit) {
        ItemDef item;
        return Cosmetics.TryFind(kit, out item) ? new Color(item.r, item.g, item.b) : new Color(0.9f, 0.18f, 0.18f);
    }
}
