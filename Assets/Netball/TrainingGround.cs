using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// The Training scene: one athlete, the people who train with them, and one netball drill (see Docs/Training.md). The practice
// hall it takes place in is in the scene (its goal line is at z = 0 and the court runs toward +z). The people, the goal and the ball
// are built here. The HUD is the scene's "Training Canvas", found by name, with the match's stick and round buttons in the
// places the player set in the controls editor. The drill rules and the scoring are in TrainingDrills. When the drill ends,
// the score goes back to the menu through GameSession.FinishTraining.
public class TrainingGround : MonoBehaviour {
    public GameObject maleModel;      // PlayerModelMale prefab
    public GameObject femaleModel;    // PlayerModelFemale prefab
    public GameObject maleShirt;      // MaleOutfit_1.fbx
    public GameObject femaleShirt;    // FemaleOutfit_1.fbx

    static readonly Vector3 Ring = new Vector3(0f, NetballRules.HoopHeight, 0.37f);
    const float CatchReach = 1.1f;     // how close the ball must come to the athlete's hands to be intercepted
    const float SpotReach = 1.2f;      // how close to the landing spot counts as there
    const float PauseSeconds = 1.2f;
    const float FirstRepWait = 1.6f;   // longer before the first rep, to read the hint
    const float PressBuffer = 0.5f;    // an early CATCH press on a pass still counts for this long, as in a match
    const float JumpRise = 0.35f;      // from the press to the top of the jump

    enum Phase { Ready, BallIncoming, Holding, BallOutgoing, Pause, Done }

    // Everyone on court. Each plays their own run, idle, hold, catch and pass animations
    class Person {
        public Transform t, model;
        public Animator a;
        public float scale = 1f;         // the body's size against a 1.78 m athlete
        public string move = "Move F";
        public string state = "";
        public bool moving, female;
        public float gestureUntil;
        public Vector3 velocity;
        public Vector3? lookAt;          // turns to face this
        public Transform leftHand, rightHand;
    }

    GameSession session;
    Athlete athlete;
    float[] stats;                     // AthleteStats order: speed, agility, accuracy, height, jump, reach
    DrillKind kind;
    DrillRun run;
    int movedAgain;                    // reps lost to the footwork rule
    Phase phase;
    float phaseClock;

    readonly List<Person> people = new List<Person>();
    Person player, coach, mate, shooter, attacker;      // mate and shooter: WA and GS in the triangle drill
    readonly List<Person> mates = new List<Person>();   // footwork: the teammates to pass to
    Person picked;                                      // the one PASS goes to now
    Person target;                                      // and the one it should go to
    TeamDress ours, theirs;

    // The ball: who has it, who catches it when the throw lands, and the throw (wound up, then flying)
    Transform ball, ballModel;
    Person ballHolder, catcher, thrower;
    bool catcherReady;                 // the catcher has their hands up for it
    float windUp;                      // seconds until a throw leaves the hands
    bool throwing, ballFlying;
    Vector3 flightFrom, flightTo;
    float flightArc, flightTime, flightClock;
    float holdBlend = 1f;              // the ball easing into a catcher's hands
    Vector3 caughtAt;

    bool BallBusy { get { return throwing || ballFlying; } }

    // The drills this stat offers, and the switch between them (shown until the first rep is scored)
    DrillKind[] drills;
    GameObject drillButton;

    // Drill state
    int step, lastCone = -1;
    float stepClock, leadScore, leadFlight, releaseAt, fakeAt, holdClock;
    float arrivalLeft, arrivedWith;    // seconds until the ball lands (or tops out), and how many were left on arriving
    bool faked, movedEarly, tried, arrived, jumped;
    Vector3 startSpot, landingSpot, landingFoot;
    float buffer = -1f, nearest;       // an intercept press that still counts, and how near the ball has come during it
    float jumpScore, jumpError, jumpClock = -1f;
    readonly FootworkStep oneStep = new FootworkStep();   // the one turn or step with the ball, as in a match
    Vector2 carriedStick;              // the stick as it was held at the catch: it isn't that movement (see NetballController)
    float aim, aimClock, aimSeed, shotError;

    readonly List<Transform> cones = new List<Transform>();
    Material coneMaterial, litMaterial;
    HoopNet hoopNet;
    NetballAudio sound;

    // Marks on the court: where the ball is coming down with a ring that closes on it, the ring under the picked teammate,
    // the arrow over the one to pass to, and the line of the shot
    Transform spotMark, closingMark, pickMark, controlMark, arrow;
    Material spotMaterial, closingMaterial;
    LineRenderer shotLine;

    // HUD
    Transform hud;
    Text hint, progress, scoreText, feedback, detail, holdText, resultScore;
    GameObject hintPlate, holdGroup, resultPanel;
    Image hintImage, holdFillImage, sayPlate;
    RectTransform holdFill;
    float holdFillWidth;
    Image[] pips;
    Button passButton, shootButton, catchButton;
    Joystick joystick;
    bool passPressed, shootPressed, catchPressed, leavePressed, donePressed, drillPressed;
    float saidAt = -10f;

    static readonly Color Good = new Color(0.49f, 0.97f, 0.63f), Perfect = new Color(1f, 0.8f, 0.2f), Poor = new Color(1f, 0.6f, 0.25f),
        Bad = new Color(1f, 0.42f, 0.36f), PipOff = new Color(1f, 1f, 1f, 0.16f);
    static readonly Color MarkGold = new Color(1f, 0.82f, 0.15f, 0.95f), MarkGreen = new Color(0.3f, 1f, 0.45f, 0.95f);

    void Start() {
        session = GameSession.Ensure();
        athlete = session.Economy.FindAthlete(session.TrainingAthleteId);
        if (athlete == null) {
            // Opened without an athlete (straight from the editor): use the first one, or a stand-in
            var list = session.Economy.State.athletes;
            athlete = list.Count > 0 ? list[0] : new Athlete { name = "TRAINEE", position = 0 };
        }
        stats = AthleteStats.Compute(athlete);
        drills = Drills.Options(session.TrainingStat);
        kind = drills[Mathf.Clamp(PlayerPrefs.GetInt(ChoiceKey, 0), 0, drills.Length - 1)];
        run = new DrillRun(kind);
        sound = GetComponent<NetballAudio>();

        ours = session.Economy.Dress(session.Team);
        theirs = TeamDress.Country(string.Equals(ours.country, "Australia", System.StringComparison.OrdinalIgnoreCase) ? "Jamaica" : "Australia");
        BuildGoal();
        BuildCones();
        BuildPeople();
        BuildBall();
        BuildMarks();
        BindHud();
        StartRep();
        PlaceCamera(0f);
    }

    // The drill last picked for this stat, and the best score at this drill
    string ChoiceKey { get { return "nb_drill_" + (int)session.TrainingStat; } }
    string BestKey { get { return "nb_drill_best_" + (int)kind; } }

    // =========================================================
    //  BUILDING
    // =========================================================

    // The same goal as a match's: a padded pole behind the ring, the arm, and the ring with its net (HoopNet)
    void BuildGoal() {
        const float ringRadius = 0.23f, poleBack = 0.7f;
        var material = NetballGame.MakeMaterial(new Color(0.1f, 0.2f, 0.5f));
        Vector3 foot = new Vector3(Ring.x, 0f, Ring.z - poleBack);
        Primitive(PrimitiveType.Cylinder, "Pole", foot + Vector3.up * 1.6f, new Vector3(0.1f, 1.6f, 0.1f), material);
        float arm = poleBack - ringRadius + 0.005f;
        Primitive(PrimitiveType.Cube, "Arm", new Vector3(Ring.x, Ring.y, foot.z + arm * 0.5f), new Vector3(0.05f, 0.05f, arm), material);
        NetballGame.PolePadding(transform, foot);
        hoopNet = NetballGame.RingAndNet(transform, Ring, ringRadius);
    }

    void Primitive(PrimitiveType type, string name, Vector3 at, Vector3 size, Material material) {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(transform, true);
        go.transform.position = at;
        go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = material;
        Destroy(go.GetComponent<Collider>());
    }

    void BuildCones() {
        coneMaterial = NetballGame.MakeMaterial(new Color(1f, 0.32f, 0.05f));
        litMaterial = NetballGame.MakeMaterial(new Color(1f, 0.9f, 0.2f));
        var mesh = ConeMesh();
        foreach (Vector3 spot in ConeSpots()) {
            var cone = new GameObject("Cone");
            cone.transform.position = spot + Vector3.up * 0.15f;
            cone.AddComponent<MeshFilter>().sharedMesh = mesh;
            cone.AddComponent<MeshRenderer>().sharedMaterial = coneMaterial;
            cones.Add(cone.transform);
        }
    }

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

    // The camera looks down the court toward the post, so +x is the screen's left.
    // Triangle: GA's start, WA's spot, then the spaces in the circle to lead into
    const int TriangleFirstLead = 2;
    static readonly Vector3 TriangleCoach = new Vector3(-0.6f, 0f, 9.8f), TriangleGS = new Vector3(-1.2f, 0f, 1.4f);
    // Read the pass: the feeder, the attacker, then the defender's two starting spots
    const int ReadFirstStart = 2;

    List<Vector3> ConeSpots() {
        switch (kind) {
            case DrillKind.Triangle: return new List<Vector3> {
                new Vector3(-4.8f, 0f, 8.4f), new Vector3(3f, 0f, 7.2f),
                new Vector3(-2.6f, 0f, 3.6f), new Vector3(0.6f, 0f, 3.8f), new Vector3(-3.9f, 0f, 1.9f),
            };
            case DrillKind.ReadThePass: return new List<Vector3> {
                new Vector3(0f, 0f, 9.7f), new Vector3(0f, 0f, 3.7f), new Vector3(2.4f, 0f, 7f), new Vector3(-2.4f, 0f, 7f),
            };
            case DrillKind.DriveAndLead: return new List<Vector3> {
                new Vector3(-4.4f, 0f, 6f), new Vector3(4.4f, 0f, 6f), new Vector3(-3f, 0f, 2.8f), new Vector3(3f, 0f, 2.8f), new Vector3(0f, 0f, 3.6f),
            };
            default: return new List<Vector3>();
        }
    }

    static PlayerRole RoleFor(DrillKind drill) {
        switch (drill) {
            case DrillKind.Shooting: return PlayerRole.GS;
            case DrillKind.Footwork: return PlayerRole.C;
            case DrillKind.DriveAndLead: return PlayerRole.WA;
            case DrillKind.Triangle: return PlayerRole.GA;
            case DrillKind.ReadThePass: return PlayerRole.GD;
            default: return PlayerRole.GK;
        }
    }

    void BuildPeople() {
        bool women = athlete.body == 1;
        player = Build("Athlete", AthleteSnapshot.From(athlete, ours), ours, RoleFor(kind), stats[3] / 1.78f);

        // Read the pass is against the other side: their feeder and their attacker
        if (kind == DrillKind.ReadThePass) {
            coach = Build("Feeder", theirs.Dress(StandIn(women, 2)), theirs, PlayerRole.C, 1f);
            attacker = Build("Attacker", theirs.Dress(StandIn(women, 3)), theirs, PlayerRole.GA, 1f);
            return;
        }
        coach = Build("Coach", StandIn(!women, 1), TeamDress.Plain("COACH", 0.06f, 0.11f, 0.28f), null, 1f);
        if (kind == DrillKind.Triangle) {
            mate = Build("WA", ours.Dress(StandIn(women, 4)), ours, PlayerRole.WA, 1f);
            shooter = Build("GS", ours.Dress(StandIn(women, 5)), ours, PlayerRole.GS, 1.03f);
        }
        if (kind == DrillKind.Footwork) {
            mates.Add(Build("WA", ours.Dress(StandIn(women, 4)), ours, PlayerRole.WA, 1f));
            mates.Add(Build("GS", ours.Dress(StandIn(women, 5)), ours, PlayerRole.GS, 1.03f));
            mates.Add(Build("GA", ours.Dress(StandIn(women, 6)), ours, PlayerRole.GA, 1f));
        }
    }

    // Someone who isn't on the roster: always the same person for the same number
    static AthleteSnapshot StandIn(bool female, int number) {
        int body = female ? 1 : 0;
        var rng = new System.Random(number * 7919 + body);
        var look = AthleteSnapshot.Empty();
        look.body = body;
        look.skinTone = rng.Next(AthleteAppearance.SkinTones);
        look.hairStyle = rng.Next(AthleteAppearance.HairPresets(body));
        look.hairColour = rng.Next(AthleteAppearance.HairColours);
        return look;
    }

    Person Build(string name, AthleteSnapshot look, TeamDress dress, PlayerRole? bib, float scale) {
        var p = new Person { t = new GameObject(name).transform, female = look.body == 1, scale = scale };
        p.move = p.female ? "Move F" : "Move M";
        ItemDef item;
        Color top = look.kit != Cosmetics.DefaultKit && Cosmetics.TryFind(look.kit, out item)
            ? new Color(item.r, item.g, item.b) : new Color(dress.topR, dress.topG, dress.topB);
        Material kit = NetballGame.MakeToonMaterial(top);
        Material skin = NetballGame.MakeMaterial(new Color(AthleteAppearance.SkinR(look.skinTone), AthleteAppearance.SkinG(look.skinTone), AthleteAppearance.SkinB(look.skinTone)));
        p.model = AthleteLook.Build(p.t, p.female ? femaleModel : maleModel, p.female ? femaleShirt : maleShirt, look, kit, skin, name + " Model").transform;
        p.model.localScale = Vector3.one * scale;
        AthleteLook.Style(p.t, null, look, top, new Color(dress.bottomR, dress.bottomG, dress.bottomB), true);
        p.a = p.model.GetComponentInChildren<Animator>();
        if (p.a != null) {
            // The pass and shot clips fire events: they need a receiver, or each throw logs an error
            if (p.a.GetComponent<AnimationEvents>() == null) p.a.gameObject.AddComponent<AnimationEvents>();
            // With the ball, one foot is grounded and the other steps, as in a match
            var feet = p.a.gameObject.AddComponent<NetballFootIK>();
            feet.Planted = () => ballHolder == p && phase != Phase.Done;
            // Not p.moving alone: the catch pose holds that where it was, and the feet skated round under the turn that came with it
            feet.Free = () => (p == player && phase == Phase.Holding ? p.velocity.magnitude > StepSpeed + 0.2f : p.moving) || p == player && jumpClock >= 0f;
            if (p.a.isHuman) {
                p.leftHand = HandBone(p.a, HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftHand);
                p.rightHand = HandBone(p.a, HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightHand);
            }
            if (bib.HasValue) PositionBib.Wear(p.t, p.a, bib.Value, p.female, scale);
            if (!p.a.HasState(0, Animator.StringToHash(p.move))) p.move = "Jog";
        }
        // A soft shadow under the feet, as in a match, for phones, which have no real shadows
        var shadow = Mark("Foot Shadow", 1.05f, MarkMaterial(Blob(false), new Color(0f, 0f, 0f, 0.5f), 2985), 0.008f);
        shadow.SetParent(p.t, false);
        if (p.a != null) p.a.GetComponent<NetballFootIK>().Under.Add(shadow);
        people.Add(p);
        return p;
    }

    static Transform HandBone(Animator a, HumanBodyBones first, HumanBodyBones second) {
        var bone = a.GetBoneTransform(first);
        return bone != null ? bone : a.GetBoneTransform(second);
    }

    // The match's ball (the volleyball model) with its shadow, and the net watches it go through
    void BuildBall() {
        var go = new GameObject("Ball");
        ballModel = NetballGame.BallModel(go.transform).transform;
        go.AddComponent<BallShadow>();
        ball = go.transform;
        hoopNet.Watch(ball);
    }

    void BuildMarks() {
        spotMaterial = MarkMaterial(Blob(true), MarkGold, 2986);
        closingMaterial = MarkMaterial(Blob(true), MarkGold, 2987);
        spotMark = Mark("Landing Spot", SpotSize, spotMaterial, 0.014f);
        closingMark = Mark("Closing Ring", SpotSize, closingMaterial, 0.016f);
        pickMark = Mark("Picked", 1.7f, MarkMaterial(Blob(true), MarkGold, 2986), 0.014f);
        controlMark = Mark("Control Ring", 1.3f, MarkMaterial(Blob(true), new Color(1f, 1f, 1f, 0.9f), 2986), 0.012f);
        controlMark.SetParent(player.t, false);
        if (player.a != null) player.a.GetComponent<NetballFootIK>().Under.Add(controlMark);

        // The arrow is the cone, upside down
        var go = new GameObject("Target Arrow");
        go.AddComponent<MeshFilter>().sharedMesh = ConeMesh();
        var view = go.AddComponent<MeshRenderer>();
        view.sharedMaterial = litMaterial;
        view.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        arrow = go.transform;
        arrow.rotation = Quaternion.Euler(180f, 0f, 0f);
        arrow.localScale = Vector3.one * 1.9f;

        shotLine = new GameObject("Shot Line").AddComponent<LineRenderer>();
        shotLine.positionCount = 26;
        shotLine.startWidth = shotLine.endWidth = 0.07f;
        shotLine.numCapVertices = 4;
        shotLine.sharedMaterial = new Material(Shader.Find("Sprites/Default"));
        shotLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        HideMarks();
    }

    const float SpotSize = 1.7f;

    void HideMarks() {
        spotMark.gameObject.SetActive(false);
        closingMark.gameObject.SetActive(false);
        pickMark.gameObject.SetActive(false);
        arrow.gameObject.SetActive(false);
        shotLine.gameObject.SetActive(false);
    }

    static Transform Mark(string name, float size, Material material, float height) {
        var go = new GameObject(name);
        go.transform.position = Vector3.up * height;
        go.transform.localScale = Vector3.one * size;
        go.AddComponent<MeshFilter>().sharedMesh = Quad();
        var view = go.AddComponent<MeshRenderer>();
        view.sharedMaterial = material;
        view.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        view.receiveShadows = false;
        return go.transform;
    }

    static Material MarkMaterial(Texture2D texture, Color colour, int queue) {
        // Sprites/Default is always in the build and blends, unlit (as the ball's shadow)
        return new Material(Shader.Find("Sprites/Default")) { mainTexture = texture, color = colour, renderQueue = queue };
    }

    static Mesh quad;
    static Texture2D disc, hoop;

    // Flat on the floor, facing up, one metre across
    static Mesh Quad() {
        if (quad != null) return quad;
        quad = new Mesh { name = "Court Mark" };
        quad.vertices = new[] { new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f) };
        quad.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
        quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        quad.RecalculateBounds();
        return quad;
    }

    // A soft disc, or a ring with soft edges and a faint fill
    static Texture2D Blob(bool ring) {
        var made = ring ? hoop : disc;
        if (made != null) return made;
        const int n = 128;
        var texture = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = ring ? "Court Ring" : "Court Disc", wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[n * n];
        for (int y = 0; y < n; y++) {
            for (int x = 0; x < n; x++) {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha;
                if (ring) {
                    float band = Mathf.Clamp01((0.095f - Mathf.Abs(r - 0.86f)) / 0.04f);
                    alpha = Mathf.Max(band, r < 0.86f ? 0.13f : 0f);
                }
                else {
                    alpha = Mathf.Clamp01(1f - r);
                    alpha = alpha * alpha * (3f - 2f * alpha);
                }
                pixels[y * n + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        if (ring) hoop = texture;
        else disc = texture;
        return texture;
    }

    // =========================================================
    //  HUD
    // =========================================================

    void BindHud() {
        hud = GameObject.Find("Training Canvas").transform.Find("Training HUD");
        var actions = hud.Find("Action Buttons");
        scoreText = TextAt(hud, "Rep Bar/Drill Score");
        progress = TextAt(hud, "Rep Bar/Drill Progress");
        feedback = TextAt(hud, "Drill Feedback");
        detail = TextAt(hud, "Drill Detail");
        sayPlate = hud.Find("Call Out Plate").GetComponent<Image>();
        hintPlate = hud.Find("Hint Plate").gameObject;
        hintImage = hintPlate.GetComponent<Image>();
        hint = TextAt(hud, "Hint Plate/Drill Hint");
        holdGroup = hud.Find("Three Second Meter").gameObject;
        holdText = TextAt(hud, "Three Second Meter/Hold Label");
        holdFill = (RectTransform)hud.Find("Three Second Meter/Fill");
        holdFillImage = holdFill.GetComponent<Image>();
        holdFillWidth = ((RectTransform)holdGroup.transform).rect.width - 18f;
        resultPanel = hud.Find("Result Panel").gameObject;
        resultScore = TextAt(hud, "Result Panel/Result Score");
        joystick = hud.parent.GetComponentInChildren<Joystick>(true);

        // Only as many pips as the drill has reps
        pips = new Image[run.Reps];
        for (int i = 0; i < 10; i++) {
            var pip = hud.Find("Rep Bar/Pip " + i).GetComponent<Image>();
            pip.gameObject.SetActive(i < pips.Length);
            pip.color = PipOff;
            if (i < pips.Length) pips[i] = pip;
        }

        passButton = Wire(actions, "PASS Button", () => passPressed = true);
        shootButton = Wire(actions, "SHOOT Button", () => shootPressed = true);
        catchButton = Wire(actions, "CATCH Button", () => catchPressed = true);
        Wire(hud, "LEAVE Button", () => leavePressed = true);
        Wire(resultPanel.transform, "DONE Button", () => donePressed = true);

        // The other drill for this stat. It reloads the scene with that drill, until the first rep is scored
        drillButton = Wire(hud, "DRILL Button", () => drillPressed = true).gameObject;
        if (drills.Length > 1) TextAt(drillButton.transform, "Label").text = Drills.Name(NextDrill);
        drillButton.SetActive(drills.Length > 1);

        // The controls sit where they do in a match, in the places set in the controls editor
        ControlsLayout.Apply((RectTransform)joystick.transform, ControlsLayout.Stick);
        ControlsLayout.Apply((RectTransform)passButton.transform, ControlsLayout.Pass);
        ControlsLayout.Apply((RectTransform)shootButton.transform, ControlsLayout.Shoot);
        ControlsLayout.Apply((RectTransform)catchButton.transform, ControlsLayout.Catch);

        // Only the buttons this drill uses are shown
        passButton.gameObject.SetActive(kind == DrillKind.Triangle || kind == DrillKind.Footwork);
        shootButton.gameObject.SetActive(kind == DrillKind.Shooting);
        catchButton.gameObject.SetActive(kind == DrillKind.HighBall || kind == DrillKind.ReadThePass);
        holdGroup.SetActive(false);
        resultPanel.SetActive(false);

        TextAt(hud, "Drill Plate/Drill Kicker").text = Training.Names[(int)Drills.StatFor(kind)] + " TRAINING  -  " + athlete.name;
        TextAt(hud, "Drill Plate/Drill Title").text = Drills.Name(kind);
        hint.text = Drills.HowTo(kind);
        ShowScore();
    }

    DrillKind NextDrill { get { return drills[(System.Array.IndexOf(drills, kind) + 1) % drills.Length]; } }

    static Text TextAt(Transform parent, string path) {
        return parent.Find(path).GetComponent<Text>();
    }

    static Button Wire(Transform parent, string name, UnityEngine.Events.UnityAction action) {
        var button = parent.Find(name).GetComponent<Button>();
        button.onClick.AddListener(action);
        return button;
    }

    // The call-out over the court, with a line under it that says why
    void Say(string words, Color colour, string why = "") {
        feedback.text = words;
        feedback.color = colour;
        detail.text = why;
        saidAt = Time.time;
    }

    void ShowScore() {
        progress.text = run.Finished ? "ALL DONE" : "REP " + (run.Done + 1) + " OF " + run.Reps;
        scoreText.text = run.Done > 0 ? Mathf.RoundToInt(run.SoFar * 100f) + "%" : "-";
    }

    void Record(float score) {
        int rep = run.Done;
        run.Record(score);
        if (rep < pips.Length) pips[rep].color = score >= 0.95f ? Perfect : score >= DrillRun.GoodRep ? Good : score > 0f ? Poor : Bad;
        if (run.Streak >= 3) detail.text = run.Streak + " IN A ROW";
        ShowScore();
        // The hint stays up until a rep goes well
        if (score >= DrillRun.GoodRep) hintPlate.SetActive(false);
    }

    // The button to press lights up with NOW! while a press would do it, as in a match
    static void PressNow(Button button, bool now) {
        var glow = button.transform.Find("Press Now");
        if (glow != null && glow.gameObject.activeSelf != now) glow.gameObject.SetActive(now);
        float scale = now ? 1.06f + 0.06f * Mathf.Sin(Time.unscaledTime * 16f) : 1f;
        if (button.transform.localScale.x != scale) button.transform.localScale = new Vector3(scale, scale, 1f);
    }

    void UpdateHud() {
        // The call-out pops in
        float pop = Mathf.Clamp01(1f - (Time.time - saidAt) / 0.22f);
        sayPlate.enabled = feedback.text != "";
        feedback.transform.localScale = Vector3.one * (1f + 0.35f * pop * pop);

        // The three-second meter takes the hint's place while the ball is held
        bool holding = phase == Phase.Holding;
        if (holdGroup.activeSelf != holding) {
            holdGroup.SetActive(holding);
            hintImage.enabled = hint.enabled = !holding;
        }
        if (holding) {
            float left = Mathf.Max(0f, Drills.HoldLimit - holdClock);
            holdText.text = left > 0f ? left.ToString("0.0") + " S TO PASS" : "HELD TOO LONG - PASS";
            holdFill.sizeDelta = new Vector2(holdFillWidth * left / Drills.HoldLimit, holdFill.sizeDelta.y);
            holdFillImage.color = left > 1f ? new Color(0.18f, 0.75f, 0.36f) : Bad;
        }

        if (passButton.gameObject.activeSelf) {
            passButton.interactable = holding;
            PressNow(passButton, holding && picked != null && picked == target);
        }
        if (shootButton.gameObject.activeSelf) {
            bool aiming = phase == Phase.Ready;
            shootButton.interactable = aiming;
        }
        if (catchButton.gameObject.activeSelf) {
            bool now = false;
            if (phase == Phase.BallIncoming && kind == DrillKind.HighBall) now = !jumped && There && Mathf.Abs(JumpError()) <= 0.16f;
            if (phase == Phase.BallIncoming && kind == DrillKind.ReadThePass) now = !tried && ballFlying && Vector3.Distance(Hands(player), ball.position) <= CatchReach + 0.5f;
            PressNow(catchButton, now);
        }
    }

    // =========================================================
    //  THE DRILL
    // =========================================================

    void Update() {
        float dt = Time.deltaTime;
        ReadKeys();
        // Nothing counts until the loading screen has gone
        bool loading = LoadingScreen.Showing;
        if (loading) leavePressed = drillPressed = shootPressed = false;
        if (leavePressed && phase != Phase.Done) {
            enabled = false;
            session.FinishTraining(-1f, kind.ToString(), movedAgain);
            return;
        }
        if (drillButton.activeSelf && run.Done > 0) drillButton.SetActive(false);
        if (drillPressed && run.Done == 0 && drills.Length > 1) {
            PlayerPrefs.SetInt(ChoiceKey, System.Array.IndexOf(drills, NextDrill));
            PlayerPrefs.Save();
            enabled = false;
            LoadingScreen.Load(GameSession.TrainingScene, false);
            return;
        }

        UpdateBall(dt);
        if (!loading) phaseClock += dt;
        switch (phase) {
            case Phase.Ready: UpdateReady(dt); break;
            case Phase.BallIncoming: UpdateIncoming(dt); break;
            case Phase.Holding: UpdateHolding(dt); break;
            case Phase.BallOutgoing:
                if (!BallBusy) SetPhase(Phase.Pause);
                break;
            case Phase.Pause:
                if (phaseClock >= PauseSeconds) {
                    if (run.Finished) ShowResult();
                    else StartRep();
                }
                break;
            case Phase.Done:
                UpdateResult();
                if (donePressed) {
                    enabled = false;
                    AdService.AfterTraining(() => session.FinishTraining(run.Score, kind.ToString(), movedAgain));
                    return;
                }
                break;
        }

        // The stick moves the athlete in every drill but shooting, where it moves the aim. In the triangle they wait at the
        // cone until WA has the ball
        bool canMove = kind != DrillKind.Shooting && phase != Phase.Done && !jumped && !(kind == DrillKind.Triangle && phase == Phase.Ready && step < 2);
        Move(canMove ? Stick() : Vector2.zero, dt);
        UpdateJump(dt);
        UpdateMarks();
        foreach (var p in people) Animate(p, dt);
        UpdateHud();

        passPressed = shootPressed = catchPressed = donePressed = drillPressed = leavePressed = false;
    }

    void LateUpdate() {
        // A held ball sits in the hands of the pose, which is only known now
        if (ballHolder != null) {
            holdBlend = Mathf.MoveTowards(holdBlend, 1f, Time.deltaTime / 0.12f);
            ball.position = Vector3.Lerp(caughtAt, BallInHands(ballHolder), holdBlend);
        }
        PlaceCamera(Time.deltaTime);
        if (ballFlying) ballModel.RotateAround(ball.position, Camera.main.transform.right, 620f * Time.deltaTime);
    }

    void ReadKeys() {
        var k = Keyboard.current;
        if (k == null) return;
        bool space = k.spaceKey.wasPressedThisFrame;
        if (space || k.enterKey.wasPressedThisFrame) donePressed = true;
        if (space) passPressed = true;
        if (k.uKey.wasPressedThisFrame || space) shootPressed = true;
        if (k.cKey.wasPressedThisFrame || space) catchPressed = true;
        if (k.escapeKey.wasPressedThisFrame) leavePressed = true;
        if (kind != DrillKind.Footwork) return;
        if (k.digit1Key.wasPressedThisFrame) Pick(mates[0]);
        if (k.digit2Key.wasPressedThisFrame) Pick(mates[1]);
        if (k.digit3Key.wasPressedThisFrame) Pick(mates[2]);
    }

    // Each rep puts everyone and the ball where the drill starts them
    void StartRep() {
        SetPhase(Phase.Ready);
        if (run.Done == 0) phaseClock = -FirstRepWait;
        Say("", Color.white);
        LightCone(-1);
        HideMarks();
        player.velocity = Vector3.zero;
        jumpClock = -1f;
        player.model.localPosition = Vector3.zero;
        jumped = arrived = faked = movedEarly = tried = false;
        step = 0;
        stepClock = 0f;
        buffer = -1f;
        picked = target = null;
        switch (kind) {
            case DrillKind.Triangle:
                // The feeder on the sideline, WA at the top cone, GS by the post, and the athlete (GA) at the bottom cone
                Place(coach, TriangleCoach, cones[1].position);
                Place(mate, Flat(cones[1].position) + new Vector3(0f, 0f, -0.6f), coach.t.position);
                Place(shooter, TriangleGS, cones[1].position);
                Place(player, Flat(cones[0].position) + new Vector3(0.6f, 0f, -0.3f), cones[1].position);
                GiveBall(coach);
                break;
            case DrillKind.ReadThePass:
                // Feeder and attacker face each other, the defender to one side watching both. The feeder sometimes fakes the
                // pass first, so moving before it is really on gets punished
                Place(coach, Flat(cones[0].position) + Vector3.forward * 0.5f, cones[1].position);
                Place(attacker, Flat(cones[1].position) - Vector3.forward * 0.5f, coach.t.position);
                startSpot = Flat(cones[ReadFirstStart + Random.Range(0, 2)].position);
                startSpot.x *= 0.82f;
                Place(player, startSpot, coach.t.position);
                GiveBall(coach);
                releaseAt = Random.Range(1.1f, 2.3f);
                fakeAt = Random.value < 0.4f ? releaseAt - 0.75f : -1f;
                break;
            case DrillKind.Shooting:
                Place(player, ShootingSpot(run.Done / 2), Ring);
                Place(coach, new Vector3(player.t.position.x > 0f ? -3.6f : 3.6f, 0f, 1.6f), player.t.position);
                GiveBall(player);
                // The aim starts well off the ring, on one side and then the other
                aim = run.Done % 2 == 0 ? 0.55f : -0.55f;
                aimClock = 0f;
                aimSeed = run.Done * 1.7f;
                break;
            case DrillKind.Footwork:
                Place(player, new Vector3(0f, 0f, 6f), new Vector3(0f, 0f, 11f));
                Place(coach, new Vector3(0f, 0f, 10f), player.t.position);
                Place(mates[0], new Vector3(4.3f, 0f, 5.2f), player.t.position);
                Place(mates[1], new Vector3(0f, 0f, 1.9f), player.t.position);
                Place(mates[2], new Vector3(-4.3f, 0f, 5.2f), player.t.position);
                GiveBall(coach);
                break;
            case DrillKind.DriveAndLead:
                Place(player, new Vector3(0f, 0f, 9f), Vector3.zero);
                Place(coach, new Vector3(-3f, 0f, 9.8f), new Vector3(0f, 0f, 5f));
                GiveBall(coach);
                break;
            default:
                Place(player, new Vector3(0f, 0f, 4.8f), new Vector3(0f, 0f, 11f));
                Place(coach, new Vector3(0f, 0f, 9.8f), player.t.position);
                GiveBall(coach);
                break;
        }
    }

    void UpdateReady(float dt) {
        switch (kind) {
            case DrillKind.Triangle:
                UpdateTriangleFeed(dt);
                break;
            case DrillKind.ReadThePass:
                // Off the start before the pass is on: the feeder sees it and lobs over the top
                if (Vector3.Distance(Flat(player.t.position), startSpot) > 0.6f) movedEarly = true;
                if (fakeAt > 0f && !faked && phaseClock >= fakeAt) {
                    faked = true;
                    Gesture(coach, NetballPlayer.PassPose, 0.26f, 0f, 1f);
                }
                if (phaseClock < releaseAt) break;
                if (movedEarly) Throw(coach, Hands(attacker), 2.6f, 1.3f);
                else Throw(coach, Hands(attacker), 0.25f, Random.Range(0.95f, 1.1f));
                catcher = attacker;
                SetPhase(Phase.BallIncoming);
                break;
            case DrillKind.Shooting:
                aimClock += dt;
                aim = Mathf.Clamp(aim + MoveInput().x * 0.8f * dt + DragAcross() * 1.5f, -0.9f, 0.9f);
                DrawShot();
                if (shootPressed && aimClock > 0.25f) Shoot();
                break;
            case DrillKind.Footwork: {
                if (phaseClock < 0.5f) break;
                // The coach passes a step or two to one side, so there is a move to make before the catch
                float across = Random.Range(1.3f, 2.2f) * (Random.value < 0.5f ? -1f : 1f);
                ThrowToSpot(coach, new Vector3(across, 0f, 6f + Random.Range(-0.8f, 0.6f)), 0.5f, 1.05f);
                break;
            }
            case DrillKind.DriveAndLead: {
                if (phaseClock < 0.5f) break;
                // A cone lights up, and the coach throws into the space beside it straight away
                int next = Random.Range(0, cones.Count);
                if (next == lastCone) next = (next + 1) % cones.Count;
                lastCone = next;
                LightCone(next);
                Vector3 spot = Beside(next);
                float time = Drills.DriveTime(FlatDistance(player.t.position, spot), NetballPlayer.BaseTopSpeed, run.Done, run.Reps);
                ThrowToSpot(coach, spot, 1.5f, time - PassWindUp);
                Say("GO!", Color.white);
                break;
            }
            default: {
                if (phaseClock < 0.7f) break;
                // A high lob whose top is at full stretch over a spot a few steps from the athlete, a different way each time
                float way = Random.Range(0f, Mathf.PI * 2f), steps = Random.Range(1.5f, 2.2f);
                Vector3 under = Flat(player.t.position) + new Vector3(Mathf.Cos(way), 0f, Mathf.Sin(way)) * steps;
                float peak = stats[3] + 0.5f + stats[4];
                Vector3 from = Hands(coach);
                Vector3 to = new Vector3(2f * under.x - from.x, 0.3f, 2f * under.z - from.z);
                float time = Random.Range(1.9f, 2.5f);
                Throw(coach, to, peak - (from.y + to.y) * 0.5f, time);
                landingSpot = under;
                arrivalLeft = time * 0.5f + PassWindUp;
                SetPhase(Phase.BallIncoming);
                break;
            }
        }
    }

    // The space a cone marks: just on the athlete's side of it, so nobody runs into the cone
    Vector3 Beside(int cone) {
        Vector3 at = Flat(cones[cone].position);
        return at + Flat(player.t.position - at).normalized * 0.75f;
    }

    // Triangle, before the lead: the coach feeds WA. When WA has it a space in the circle lights up, and WA passes into it a
    // moment later, so the athlete drives as soon as they see it
    void UpdateTriangleFeed(float dt) {
        stepClock += dt;
        if (step == 0) {
            if (phaseClock < 0.4f) return;
            Throw(coach, Hands(mate), 0.5f, 0.8f);
            catcher = mate;
            step = 1;
        }
        else if (step == 1) {
            if (BallBusy) return;
            int next = TriangleFirstLead + Random.Range(0, cones.Count - TriangleFirstLead);
            LightCone(next);
            landingSpot = Beside(next);
            mate.lookAt = landingSpot;
            float all = Drills.DriveTime(FlatDistance(player.t.position, landingSpot), NetballPlayer.BaseTopSpeed, run.Done, run.Reps);
            leadFlight = Mathf.Clamp(FlatDistance(mate.t.position, landingSpot) / 8.5f, 0.55f, 0.95f);
            releaseAt = Mathf.Max(0.35f, all - leadFlight - PassWindUp);
            arrivalLeft = releaseAt + PassWindUp + leadFlight;
            Say("DRIVE!", Color.white);
            step = 2;
            stepClock = 0f;
        }
        else {
            TrackArrival(dt);
            if (stepClock >= releaseAt) ThrowToSpot(mate, landingSpot, 0.6f, leadFlight);
        }
    }

    bool There { get { return FlatDistance(player.t.position, landingSpot) <= SpotReach; } }

    // Counts down to the ball landing, and notes how much time was left when the athlete got to the spot
    void TrackArrival(float dt) {
        arrivalLeft -= dt;
        if (arrived || !There) return;
        arrived = true;
        arrivedWith = Mathf.Max(0f, arrivalLeft);
    }

    void UpdateIncoming(float dt) {
        switch (kind) {
            case DrillKind.ReadThePass: UpdateReadThePass(dt); break;
            case DrillKind.HighBall: UpdateHighBall(dt); break;
            default: UpdateLead(dt); break;
        }
    }

    // A pass into space is on its way: drive and lead, the triangle's lead, and footwork's first catch
    void UpdateLead(float dt) {
        TrackArrival(dt);
        // Hands up for the catch as the ball comes in
        if (arrived && !catcherReady && ballFlying && flightTime - flightClock <= NetballPlayer.CatchLeadSeconds(NetballPlayer.CatchPose)) {
            catcherReady = true;
            Gesture(player, NetballPlayer.CatchPose, 0.5f, 0f, 1.6f);
        }
        if (BallBusy) return;
        if (!arrived) {
            Say("TOO LATE", Bad, (FlatDistance(player.t.position, landingSpot) - SpotReach).ToString("0.0") + " M SHORT");
            Loose(Flat(flightTo - flightFrom).normalized * 2f);
            Finish(0f);
            return;
        }
        Catch(player);
        LightCone(-1);
        leadScore = Drills.DriveRep(arrivedWith);
        if (kind == DrillKind.DriveAndLead) {
            Say(leadScore >= 0.95f ? "PERFECT LEAD" : leadScore >= 0.75f ? "GREAT LEAD" : "JUST IN TIME", leadScore >= 0.95f ? Perfect : Good,
                "THERE " + arrivedWith.ToString("0.0") + " S EARLY");
            Finish(leadScore);
            return;
        }
        // Caught: the landing foot is set and the three-second clock starts
        landingFoot = Flat(player.t.position);
        oneStep.Reset();
        carriedStick = MoveInput();
        holdClock = 0f;
        if (kind == DrillKind.Footwork) target = mates[Random.Range(0, mates.Count)];
        else {
            target = picked = shooter;
            player.lookAt = shooter.t.position;
        }
        Say("PASS!", Color.white);
        SetPhase(Phase.Holding);
    }

    void UpdateReadThePass(float dt) {
        // A press counts for a moment after it, and runs the defender at the ball, as CATCH does in a match
        if (catchPressed && !tried && ballFlying) {
            tried = true;
            buffer = PressBuffer;
            nearest = 99f;
        }
        if (buffer >= 0f && ballFlying) {
            buffer -= dt;
            nearest = Mathf.Min(nearest, Vector3.Distance(Hands(player), ball.position));
            if (nearest <= CatchReach) {
                Gesture(player, NetballPlayer.CatchPose, 0.4f, 8f, 1.6f);
                Catch(player);
                buffer = -1f;
                Say("INTERCEPTED", Perfect);
                Finish(1f);
                return;
            }
            if (buffer < 0f) {
                float score = Drills.InterceptRep(nearest, CatchReach);
                Gesture(player, NetballPlayer.CatchPose, 0.4f, 8f, 1.6f);
                if (score > 0f) {
                    // A touch: the ball is knocked down short of the attacker
                    Loose(Flat(player.t.forward) * 1.5f);
                    Say("GOT A TOUCH", Good, "A BIT CLOSER TO THE BALL");
                    Finish(score);
                    return;
                }
                Say("OUT OF REACH", Bad, "GET INTO THE BALL'S PATH FIRST");
            }
        }
        if (BallBusy) return;
        buffer = -1f;
        if (movedEarly) Say("LOBBED OVER YOU", Bad, "YOU MOVED BEFORE THE PASS WAS ON");
        else if (!tried) Say("THEY CAUGHT IT", Bad, "CUT IN AND PRESS CATCH");
        Finish(0f);
    }

    // How far from perfect a jump started now would be, in seconds: early is negative. A better jumper has a little longer
    float JumpError() {
        return (JumpRise - arrivalLeft) * 0.4f / Mathf.Max(0.2f, stats[4]);
    }

    void UpdateHighBall(float dt) {
        arrivalLeft -= dt;
        if (catchPressed && !jumped) {
            bool under = There;
            jumpError = JumpError();
            jumpScore = under ? Drills.HighBallRep(jumpError) : 0f;
            jumped = true;
            jumpClock = 0f;
            Gesture(player, NetballPlayer.JumpCatchPose, 0.85f, 7f, 1.8f);
            if (!under) Say("NOT UNDER IT", Bad, "GET TO THE RING FIRST");
            else if (jumpScore <= 0f) Say(jumpError < 0f ? "TOO EARLY" : "TOO LATE", Bad, "PRESS CATCH AS THE RINGS MEET");
        }
        // The hands meet the ball at the top of its flight
        if (jumped && jumpScore > 0f && arrivalLeft <= 0f) {
            Catch(player);
            bool perfect = jumpScore >= 0.95f;
            Say(perfect ? "PERFECT TAKE" : jumpScore >= DrillRun.GoodRep ? "CLEAN TAKE" : "JUST GOT IT", perfect ? Perfect : Good,
                perfect ? "" : jumpError < 0f ? "A LITTLE EARLY" : "A LITTLE LATE");
            Finish(jumpScore);
            return;
        }
        if (BallBusy) return;
        if (!jumped) Say("MISSED IT", Bad, "PRESS CATCH AS THE RINGS MEET");
        Loose(Flat(flightTo - flightFrom).normalized * 2f);
        Finish(0f);
    }

    void UpdateHolding(float dt) {
        holdClock += dt;
        if (kind == DrillKind.Footwork) {
            if (Tap(out Vector2 at)) PickAt(at);
            // The stick turns the athlete, and the pick is whoever they point at
            Vector2 input = Stick();
            if (input.sqrMagnitude > 0.2f && !oneStep.FootDown) {
                Vector3 way = OnCourt(input).normalized;
                Person best = null;
                float bestDot = 0.3f;
                foreach (var p in mates) {
                    float dot = Vector3.Dot(way, Flat(p.t.position - player.t.position).normalized);
                    if (dot <= bestDot) continue;
                    best = p;
                    bestDot = dot;
                }
                if (best != null) Pick(best);
            }
        }
        if (oneStep.Again) {
            movedAgain++;
            Say("MOVED AGAIN", Bad, "ONE TURN OR STEP, THEN PASS");
            Finish(0f);
            return;
        }
        if (passPressed && picked == null) Say("PICK A TEAMMATE", Color.white, "TURN WITH THE STICK, OR TAP ONE");
        bool gaveUp = holdClock > 5f;
        if (!gaveUp && (!passPressed || picked == null)) return;

        var to = picked ?? target;
        float score = gaveUp ? 0f : kind == DrillKind.Triangle ? Drills.TriangleRep(leadScore, holdClock) : Drills.FootworkRep(holdClock, to == target);
        player.lookAt = to.t.position;
        Throw(player, Hands(to), 0.4f, Mathf.Clamp(FlatDistance(player.t.position, to.t.position) / 9f, 0.4f, 0.75f));
        catcher = to;
        string time = "AWAY IN " + holdClock.ToString("0.0") + " S";
        if (holdClock > Drills.HoldLimit) Say("HELD TOO LONG", Bad, "PASS WITHIN 3 SECONDS");
        else if (to != target) Say("WRONG TEAMMATE", Bad, "LOOK FOR THE ARROW");
        else if (score >= 0.95f) Say(kind == DrillKind.Triangle ? "PERFECT TRIANGLE" : "PERFECT PASS", Perfect, time);
        else Say("GOOD PASS", Good, time);
        Record(score);
        SetPhase(Phase.BallOutgoing);
    }

    void Pick(Person who) {
        if (phase != Phase.Holding || picked == who) return;
        picked = who;
        if (!oneStep.FootDown) player.lookAt = who.t.position;   // once the foot is down, only the pass turns them
    }

    void PickAt(Vector2 screen) {
        Person best = null;
        float nearestTap = Screen.height * 0.16f;
        foreach (var p in mates) {
            float d = Vector2.Distance(screen, Camera.main.WorldToScreenPoint(p.t.position + Vector3.up));
            if (d >= nearestTap) continue;
            best = p;
            nearestTap = d;
        }
        if (best != null) Pick(best);
    }

    // =========================================================
    //  SHOOTING: the stick or a swipe lines it up, and it goes where the line points when SHOOT is pressed
    // =========================================================

    float ShotDistance { get { return FlatDistance(player.t.position, Ring); } }
    Vector3 ShotAcross { get { return Vector3.Cross(Vector3.up, Flat(Ring - player.t.position).normalized); } }
    static float ShotArc { get { return NetballBall.ArcForLoft(0.45f); } }

    // Metres off the middle of the ring, to the screen's right
    float AimNow() {
        float sway = Drills.ShotSway(ShotDistance, stats[2]);
        return aim + sway * (0.75f * Mathf.Sin(aimClock * 2.9f + aimSeed) + 0.25f * Mathf.Sin(aimClock * 4.7f + aimSeed * 2f));
    }

    void DrawShot() {
        float off = AimNow();
        Vector3 from = ball.position, to = Ring + ShotAcross * off;
        shotLine.gameObject.SetActive(true);
        for (int i = 0; i < shotLine.positionCount; i++) {
            float u = i / (float)(shotLine.positionCount - 1);
            shotLine.SetPosition(i, Vector3.Lerp(from, to, u) + Vector3.up * (4f * ShotArc * u * (1f - u)));
        }
        // One colour throughout: seeing when the line is on the ring is the skill being trained
        var colour = new Color(1f, 0.85f, 0.2f);
        shotLine.endColor = colour;
        colour.a = 0.3f;
        shotLine.startColor = colour;
    }

    void Shoot() {
        shotError = AimNow();
        shotScores = Drills.ShotScores(shotError);
        // Anywhere the rules call a goal has to look like one: the ball drops inside the ring
        Vector3 to = Ring + ShotAcross * (shotScores ? shotError * 0.5f : shotError);
        Throw(player, to, ShotArc, 0.95f + ShotDistance * 0.05f, true);
        shotLine.gameObject.SetActive(false);
        SetPhase(Phase.BallOutgoing);
    }

    void ShotLanded() {
        bool swish = shotScores && Mathf.Abs(shotError) < 0.08f;
        if (shotScores) Play(NetballSfx.Goal);
        Say(swish ? "SWISH!" : shotScores ? "GOAL" : "MISS", swish ? Perfect : shotScores ? Good : Bad,
            shotScores ? "" : "OFF TO THE " + (shotError > 0f ? "RIGHT" : "LEFT"));
        Record(shotScores ? 1f : 0f);
    }

    // =========================================================
    //  ENDS OF REPS
    // =========================================================

    // The rep is scored: wait a moment, then the next one
    void Finish(float score) {
        Record(score);
        SetPhase(Phase.Pause);
    }

    void ShowResult() {
        SetPhase(Phase.Done);
        HideMarks();
        LightCone(-1);
        Say("", Color.white);
        controlMark.gameObject.SetActive(false);
        foreach (string name in new[] { "Action Buttons", "Rep Bar", "Drill Plate", "LEAVE Button", "Hint Plate" }) hud.Find(name).gameObject.SetActive(false);
        joystick.gameObject.SetActive(false);
        ballHolder = null;
        ball.gameObject.SetActive(false);

        int percent = Mathf.RoundToInt(run.Score * 100f), best = PlayerPrefs.GetInt(BestKey, 0);
        if (percent > best) {
            PlayerPrefs.SetInt(BestKey, percent);
            PlayerPrefs.Save();
        }
        resultPanel.SetActive(true);
        var panel = resultPanel.transform;
        TextAt(panel, "Result Title").text = Drills.Name(kind);
        TextAt(panel, "Result Points").text = "+" + Training.PointsForScore(run.Score) + " " + Training.Names[(int)Drills.StatFor(kind)] + " POINTS";
        string streak = run.BestStreak > 1 ? run.BestStreak + " GOOD REPS IN A ROW   " : "";
        TextAt(panel, "Result Detail").text = streak + (percent > best && best > 0 ? "NEW BEST" : "BEST " + Mathf.Max(best, percent) + "%");
        for (int i = 0; i < StarsAt.Length; i++) panel.Find("Star " + i + "/On").gameObject.SetActive(false);

        // The athlete cheers a good session
        player.velocity = Vector3.zero;
        if (run.Score < StarsAt[0] || player.a == null) return;
        bool cheers = run.Score >= StarsAt[1];
        string pose = (cheers ? "Cheer " : "Clap ") + (player.female ? "F" : "M");
        if (player.a.HasState(0, Animator.StringToHash(pose))) Gesture(player, pose, cheers ? 1.3f : 2.3f, 0f, 1f);
        if (cheers) Play(NetballSfx.Goal);
    }

    static readonly float[] StarsAt = { 0.3f, 0.6f, 0.85f };

    // The score counts up, and each star pops in as it passes
    void UpdateResult() {
        float u = Mathf.Clamp01(phaseClock);
        float shown = run.Score * (1f - (1f - u) * (1f - u));
        resultScore.text = Mathf.RoundToInt(shown * 100f) + "%";
        for (int i = 0; i < StarsAt.Length; i++) {
            var star = resultPanel.transform.Find("Star " + i + "/On");
            if (shown >= StarsAt[i] && !star.gameObject.activeSelf) {
                star.gameObject.SetActive(true);
                star.localScale = Vector3.one * 1.8f;
                Play(NetballSfx.Click);
            }
            if (star.gameObject.activeSelf) star.localScale = Vector3.one * Mathf.MoveTowards(star.localScale.x, 1f, Time.deltaTime * 5f);
        }
        player.lookAt = Camera.main.transform.position;
    }

    // =========================================================
    //  INPUT
    // =========================================================

    Vector2 Stick() {
        Vector2 input = MoveInput();
        if (phase != Phase.Holding || carriedStick.sqrMagnitude < 0.01f) return input;
        if (input.sqrMagnitude > 0.01f && Vector2.Angle(input, carriedStick) < 40f) return Vector2.zero;
        carriedStick = Vector2.zero;
        return input;
    }

    Vector2 MoveInput() {
        Vector2 input = Vector2.zero;
        var k = Keyboard.current;
        if (k != null) {
            if (k.aKey.isPressed || k.leftArrowKey.isPressed) input.x -= 1f;
            if (k.dKey.isPressed || k.rightArrowKey.isPressed) input.x += 1f;
            if (k.wKey.isPressed || k.upArrowKey.isPressed) input.y += 1f;
            if (k.sKey.isPressed || k.downArrowKey.isPressed) input.y -= 1f;
        }
        if (joystick.Direction.sqrMagnitude > input.sqrMagnitude) input = joystick.Direction;
        return Vector2.ClampMagnitude(input, 1f);
    }

    // The stick's way on the court, as the screen shows it
    static Vector3 OnCourt(Vector2 input) {
        var cam = Camera.main.transform;
        return Flat(cam.right).normalized * input.x + Flat(cam.forward).normalized * input.y;
    }

    readonly HashSet<int> offUi = new HashSet<int>();      // fingers (and the mouse, 0) that went down on the court
    readonly List<RaycastResult> hits = new List<RaycastResult>();

    bool OverUi(Vector2 at) {
        if (EventSystem.current == null) return false;
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = at }, hits);
        return hits.Count > 0;
    }

    // A finger or click that has just gone down on the court, not on a button or the stick
    bool Tap(out Vector2 at) {
        at = Vector2.zero;
        var screen = Touchscreen.current;
        if (screen != null) {
            foreach (var touch in screen.touches) {
                if (!touch.press.wasPressedThisFrame) continue;
                at = touch.position.ReadValue();
                if (!OverUi(at)) return true;
            }
        }
        var mouse = Mouse.current;
        if (mouse == null || !mouse.leftButton.wasPressedThisFrame) return false;
        at = mouse.position.ReadValue();
        return !OverUi(at);
    }

    // How far fingers that went down on the court have dragged across this frame, as a share of the screen's width
    float DragAcross() {
        float across = 0f;
        var screen = Touchscreen.current;
        if (screen != null) {
            foreach (var touch in screen.touches) {
                int id = touch.touchId.ReadValue();
                if (touch.press.wasPressedThisFrame && !OverUi(touch.position.ReadValue())) offUi.Add(id);
                if (touch.press.isPressed && offUi.Contains(id)) across += touch.delta.ReadValue().x;
                if (touch.press.wasReleasedThisFrame) offUi.Remove(id);
            }
        }
        var mouse = Mouse.current;
        if (mouse != null) {
            if (mouse.leftButton.wasPressedThisFrame && !OverUi(mouse.position.ReadValue())) offUi.Add(0);
            if (!mouse.leftButton.isPressed) offUi.Remove(0);
            if (offUi.Contains(0)) across += mouse.delta.ReadValue().x;
        }
        return across / Mathf.Max(1, Screen.width);
    }

    // =========================================================
    //  MOVEMENT
    // =========================================================

    const float StepSpeed = 3f;        // a step with the ball, not a run

    // The match's running: the same top speed, acceleration and turning. With the ball it is one step and a pivot, and no
    // further, so a stick still held from the run can't give away the rep
    void Move(Vector2 input, float dt) {
        var p = player;
        float top = NetballPlayer.BaseTopSpeed * stats[0];
        bool holding = phase == Phase.Holding;
        Vector3 desired = OnCourt(input) * top;
        if (buffer >= 0f && ballFlying && phase == Phase.BallIncoming) {
            // CATCH was pressed: run at where the ball is about to be
            desired = Vector3.ClampMagnitude(Flat(BallAt(flightClock + 0.2f) - p.t.position) * 6f, top);
        }
        if (phase == Phase.Pause || phase == Phase.BallOutgoing) desired = Vector3.zero;
        if (holding) desired = Vector3.ClampMagnitude(desired, StepSpeed);
        p.velocity = Vector3.MoveTowards(p.velocity, desired, 30f * stats[1] * dt);
        if (holding) p.velocity = KeepWithin(p.velocity, landingFoot, NetballPlayer.StepLimit);
        // There in time for the ball: the athlete stays in the space until it comes
        else if (arrived && BallBusy) p.velocity = KeepWithin(p.velocity, landingSpot, SpotReach * 0.8f);
        Vector3 at = p.t.position + p.velocity * dt;
        at.x = Mathf.Clamp(at.x, -7f, 7f);
        at.z = Mathf.Clamp(at.z, 0.6f, 12f);
        p.t.position = at;

        // Facing: the way they run, the ball when they stand still, the picked teammate when they have it
        if (kind == DrillKind.Shooting && phase != Phase.Done) p.lookAt = Ring;
        else if (holding) {
            if ((picked == null || oneStep.FootDown) && input.sqrMagnitude > 0.2f) p.lookAt = p.t.position + OnCourt(input);
        }
        else if (phase != Phase.BallOutgoing && phase != Phase.Done) {
            if (p.velocity.sqrMagnitude > 0.3f) p.lookAt = p.t.position + p.velocity;
            else if (ballHolder != p) p.lookAt = ball.position;
        }

        foreach (var who in people) {
            // Everyone else watches the ball, unless they have it or are throwing it
            if (who != p && ballHolder != who && !(thrower == who && BallBusy)) who.lookAt = ball.position;
            if (who.lookAt.HasValue) Turn(who, who.lookAt.Value, who == p ? 900f : 360f, dt);
        }
        if (holding) {
            // A tap on a teammate turns them as well: that is the one turn too
            Vector3 asked = OnCourt(input);
            if (asked.sqrMagnitude < 0.04f && picked != null && kind == DrillKind.Footwork && !oneStep.FootDown) asked = Flat(picked.t.position - p.t.position).normalized;
            oneStep.Track(p.t.position, p.t.forward, p.velocity.magnitude, asked, dt);
        }
    }

    // Takes out the part of a move that goes past this far from a spot, eased in so the stop isn't a jolt
    Vector3 KeepWithin(Vector3 velocity, Vector3 centre, float limit) {
        Vector3 away = Flat(player.t.position - centre);
        float d = away.magnitude;
        if (d < limit - 0.25f || d < 0.0001f) return velocity;
        away /= d;
        float outward = Vector3.Dot(velocity, away);
        return outward > 0f ? velocity - away * outward * Mathf.InverseLerp(limit - 0.25f, limit, d) : velocity;
    }

    static void Turn(Person who, Vector3 at, float speed, float dt) {
        Vector3 d = Flat(at - who.t.position);
        if (d.sqrMagnitude > 0.04f) who.t.rotation = Quaternion.RotateTowards(who.t.rotation, Quaternion.LookRotation(d), speed * dt);
    }

    // The jump: up for JumpRise, then down. The clip brings the arms up
    void UpdateJump(float dt) {
        if (jumpClock < 0f) return;
        jumpClock += dt;
        float u = jumpClock / (JumpRise * 2f);
        player.model.localPosition = Vector3.up * (u < 1f ? 4f * stats[4] * 0.8f * u * (1f - u) : 0f);
        if (u >= 1f) jumpClock = -1f;
    }

    // =========================================================
    //  THE BALL
    // =========================================================

    const float PassWindUp = 0.22f, ShotWindUp = 0.34f;

    // The thrower winds up, then the ball flies. The wind-up is the clip up to where it lets go
    void Throw(Person from, Vector3 to, float arc, float time, bool shot = false) {
        thrower = from;
        catcher = null;
        catcherReady = false;
        throwing = true;
        ballFlying = ballDropping = false;
        shotFlight = shot;
        windUp = shot ? ShotWindUp : PassWindUp;
        flightTo = to;
        flightArc = arc;
        flightTime = Mathf.Max(0.05f, time);
        flightClock = 0f;
        Gesture(from, shot ? NetballPlayer.ShotPose : NetballPlayer.PassPose, shot ? 0.9f : 0.45f, shot ? 18f : 0f, 1.5f);
    }

    // A pass into space for the athlete to run on to
    void ThrowToSpot(Person from, Vector3 spot, float arc, float time) {
        landingSpot = Flat(spot);
        from.lookAt = landingSpot;
        Throw(from, landingSpot + Vector3.up * 1.3f, arc, time);
        arrivalLeft = windUp + flightTime;
        SetPhase(Phase.BallIncoming);
    }

    Vector3 BallAt(float clock) {
        float u = Mathf.Clamp01(clock / flightTime);
        return Vector3.Lerp(flightFrom, flightTo, u) + Vector3.up * (4f * flightArc * u * (1f - u));
    }

    void UpdateBall(float dt) {
        if (throwing) {
            windUp -= dt;
            if (windUp > 0f) return;
            throwing = false;
            ballFlying = true;
            flightFrom = ball.position;
            ballHolder = null;
            Play(shotFlight ? NetballSfx.Shoot : NetballSfx.Pass);
            return;
        }
        if (ballDropping) {
            Fall(dt);
            return;
        }
        if (!ballFlying) return;
        flightClock += dt;
        ball.position = BallAt(flightClock);
        if (catcher != null && !catcherReady && flightTime - flightClock <= NetballPlayer.CatchLeadSeconds(NetballPlayer.CatchPose)) {
            catcherReady = true;
            Gesture(catcher, NetballPlayer.CatchPose, 0.5f, 0f, 1.6f);
        }
        if (flightClock < flightTime) return;
        ballFlying = false;
        if (shotFlight) {
            shotFlight = false;
            Vector3 away = Flat(ball.position - Ring);
            if (shotScores) StartFall(new Vector3(0f, -1.2f, 0f));
            else StartFall((away.sqrMagnitude > 0.0001f ? away.normalized : Vector3.forward) * 1.8f + Vector3.up * 1.4f);
            ShotLanded();
        }
        else if (catcher != null) Catch(catcher);
    }

    // A loose ball drops and bounces to rest. Only a look: the rep is scored by then
    bool shotFlight, shotScores, ballDropping;
    Vector3 dropVelocity;

    void StartFall(Vector3 velocity) {
        ballHolder = null;
        throwing = ballFlying = false;
        ballDropping = true;
        dropVelocity = velocity;
    }

    void Loose(Vector3 along) {
        StartFall(along + Vector3.down * 0.5f);
    }

    void Fall(float dt) {
        dropVelocity.y -= 9.8f * dt;
        Vector3 p = ball.position + dropVelocity * dt;
        if (p.y <= NetballRules.BallRadius) {
            p.y = NetballRules.BallRadius;
            dropVelocity = new Vector3(dropVelocity.x * 0.7f, -dropVelocity.y * 0.55f, dropVelocity.z * 0.7f);
            if (dropVelocity.y < 0.5f) ballDropping = false;
        }
        ball.position = p;
    }

    void Catch(Person who) {
        caughtAt = ball.position;
        GiveBall(who);
        holdBlend = 0f;
        Play(NetballSfx.Catch);
    }

    void GiveBall(Person who) {
        throwing = ballFlying = ballDropping = shotFlight = false;
        catcher = null;
        ballHolder = who;
        holdBlend = 1f;
    }

    void Play(NetballSfx sfx) {
        if (sound != null) sound.Play(sfx);
    }

    // =========================================================
    //  MARKS AND CAMERA
    // =========================================================

    void UpdateMarks() {
        bool coming = (phase == Phase.BallIncoming && kind != DrillKind.ReadThePass) || (kind == DrillKind.Triangle && phase == Phase.Ready && step == 2);
        if (spotMark.gameObject.activeSelf != coming) {
            spotMark.gameObject.SetActive(coming);
            closingMark.gameObject.SetActive(coming);
        }
        if (coming) {
            // The outer ring closes on the spot as the ball comes down. For a high ball the rings meet when it is time to jump
            float left = kind == DrillKind.HighBall ? arrivalLeft - JumpRise : arrivalLeft;
            Color colour = There ? MarkGreen : MarkGold;
            spotMaterial.color = colour;
            colour.a *= left > -0.1f ? 0.75f : 0f;
            closingMaterial.color = colour;
            spotMark.position = landingSpot + Vector3.up * 0.014f;
            closingMark.position = landingSpot + Vector3.up * 0.016f;
            closingMark.localScale = Vector3.one * SpotSize * (1f + 1.5f * Mathf.Max(0f, left));
        }

        bool choosing = phase == Phase.Holding, showPick = choosing && picked != null;
        if (pickMark.gameObject.activeSelf != showPick) pickMark.gameObject.SetActive(showPick);
        if (showPick) pickMark.position = Flat(picked.t.position) + Vector3.up * 0.014f;
        if (arrow.gameObject.activeSelf != choosing) arrow.gameObject.SetActive(choosing);
        if (choosing) arrow.position = target.t.position + Vector3.up * (2.45f + 0.12f * Mathf.Sin(Time.time * 7f));
    }

    void LightCone(int index) {
        for (int i = 0; i < cones.Count; i++) cones[i].GetComponent<Renderer>().sharedMaterial = i == index ? litMaterial : coneMaterial;
    }

    Vector3 cameraFocus;

    // Down the court toward the post, following the athlete a little. Shooting is from over the shooter's shoulder, as in a
    // match, and the results are close on the athlete. A step of 0 seconds cuts straight there
    void PlaceCamera(float dt) {
        var lens = Camera.main;
        var cam = lens.transform;
        float view = 50f;
        Vector3 at = Flat(player.t.position), position;
        Quaternion rotation;
        if (phase == Phase.Done) {
            float turn = 0.35f + phaseClock * 0.06f;
            Vector3 front = new Vector3(Mathf.Sin(turn), 0f, Mathf.Cos(turn));
            position = at + front * 3.4f + Vector3.up * 1.5f;
            // The card covers the left, so the athlete stands right of the middle
            Vector3 right = Vector3.Cross(Vector3.up, -front);
            rotation = Quaternion.LookRotation(at + Vector3.up * 1.05f - right * 0.95f - position);
        }
        else if (kind == DrillKind.Shooting) {
            Vector3 forward = Flat(Ring - at).normalized, right = Vector3.Cross(Vector3.up, forward);
            position = at - forward * 4f + right * 1.25f + Vector3.up * 2.6f;
            rotation = Quaternion.LookRotation(Vector3.Lerp(at + Vector3.up * 1.5f, Ring, 0.55f) - position);
        }
        else {
            cameraFocus = dt <= 0f ? at : Vector3.Lerp(cameraFocus, at, 1f - Mathf.Exp(-2.5f * dt));
            position = new Vector3(cameraFocus.x * 0.25f, 6.6f, 15.6f + (cameraFocus.z - 6f) * 0.2f);
            rotation = Quaternion.Euler(29f, 180f, 0f);
            view = 45f;
        }
        float k = dt <= 0f ? 1f : 1f - Mathf.Exp(-5f * dt);
        lens.fieldOfView = Mathf.Lerp(lens.fieldOfView, view, k);
        cam.SetPositionAndRotation(Vector3.Lerp(cam.position, position, k), Quaternion.Slerp(cam.rotation, rotation, k));
    }

    // =========================================================
    //  ANIMATION
    // =========================================================

    static readonly int MoveX = Animator.StringToHash("MoveX"), MoveZ = Animator.StringToHash("MoveZ");

    // A gesture, holding the ball, running or standing: the match's poses and blends
    void Animate(Person p, float dt) {
        if (p.a == null || Time.time < p.gestureUntil) return;
        float speed = p.velocity.magnitude;
        // The one step with the ball isn't running: NetballFootIK steps the free foot
        p.moving = !(p == player && phase == Phase.Holding) && speed > (p.moving ? 0.45f : 0.8f);
        bool ready = p == player && phase == Phase.BallIncoming;
        string want = p.moving ? p.move : ballHolder == p || ready ? "Hold Ball" : "Idle";
        float pace = 1f;
        if (p.moving && p.move != "Jog") {
            // The blend is placed at the speeds its clips cover for a body of scale 1, so it takes the velocity in strides
            float body = Mathf.Max(0.2f, p.a.humanScale * p.a.transform.lossyScale.y);
            Vector3 local = p.t.InverseTransformDirection(p.velocity) / body;
            float strides = speed / body, top = Mathf.Lerp(3.85f, 5.8f, Mathf.InverseLerp(0f, 0.707f, local.z / strides));
            float over = Mathf.Max(1f, strides / top), damp = p.state == want ? 0.08f : 0f;
            p.a.SetFloat(MoveX, local.x / over, damp, dt);
            p.a.SetFloat(MoveZ, local.z / over, damp, dt);
            pace = Mathf.Min(over, 1.6f);
        }
        p.a.speed = Mathf.MoveTowards(p.a.speed, pace, 4f * dt);
        if (want == p.state) return;
        p.state = want;
        p.a.CrossFadeInFixedTime(want, 0.2f);
    }

    // Plays a one-off pose. frame is where in the clip (30 a second) to start
    static void Gesture(Person p, string state, float seconds, float frame, float speed) {
        if (p.a == null) return;
        p.a.speed = speed;
        p.a.CrossFadeInFixedTime(state, 0.1f, 0, frame / 30f);
        p.state = state;
        p.gestureUntil = Time.time + seconds;
    }

    // =========================================================
    //  HELPERS
    // =========================================================

    void SetPhase(Phase next) {
        phase = next;
        phaseClock = 0f;
    }

    // Five spots around the goal circle, from close in to the edge
    static Vector3 ShootingSpot(int index) {
        float[] angles = { -50f, -25f, 0f, 25f, 50f };
        float[] distances = { 2f, 3f, 4.4f, 3.5f, 2.5f };
        int i = Mathf.Clamp(index, 0, angles.Length - 1);
        float a = angles[i] * Mathf.Deg2Rad;
        return new Vector3(Mathf.Sin(a) * distances[i], 0f, Ring.z + Mathf.Cos(a) * distances[i]);
    }

    static void Place(Person who, Vector3 at, Vector3 lookAt) {
        who.t.position = at;
        Vector3 d = Flat(lookAt - at);
        if (d.sqrMagnitude > 0.001f) who.t.rotation = Quaternion.LookRotation(d);
        who.lookAt = lookAt;
        who.gestureUntil = 0f;
    }

    // Where someone's hands are for the rules: in front of the chest, whatever the pose
    static Vector3 Hands(Person who) {
        return who.t.position + who.t.forward * 0.35f + Vector3.up * 1.35f * who.scale;
    }

    // Where the ball sits in the pose: between the hands
    static Vector3 BallInHands(Person who) {
        return who.leftHand != null && who.rightHand != null ? (who.leftHand.position + who.rightHand.position) * 0.5f : Hands(who);
    }

    static Vector3 Flat(Vector3 v) {
        return new Vector3(v.x, 0f, v.z);
    }

    static float FlatDistance(Vector3 a, Vector3 b) {
        return Vector3.Distance(Flat(a), Flat(b));
    }
}
