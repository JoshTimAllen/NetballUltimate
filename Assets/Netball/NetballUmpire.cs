using UnityEngine;

// One of the match's two umpires (rulebook rule 3.2): each umpire takes half the court, from their own sideline, and moves
// up and down it with the play, watching the ball. They are an APS2 body in black and white, a man or a woman picked from the
// match seed, so both devices see the same pair. They only watch: the rules are called by NetballMatch.
//
// They move like a real umpire: small moves are a side-step along the line with the body square to the court, and a long
// chase turns the body to run along the line, the head still on the ball. The legs come from the Human Animation Kit's
// eight-way walk and run, blended by the umpire's own sideways and forward speed (Resources/Umpire/Umpire<Male|Female>)
public class NetballUmpire : MonoBehaviour {
    const float WalkSpeed = 1.6f;       // metres per second for small moves along the line
    const float RunSpeed = 3.6f;        // metres per second chasing a long ball
    const float RunFrom = 6f;           // metres behind the ball before they run instead of walk
    const float Accel = 4.5f;
    const float StartFrom = 1.4f;       // metres off the spot before they set off, so they don't shuffle with every pass
    const float StopAt = 0.3f;          // metres off the spot where they settle
    const float OffCourt = 0.9f;        // how far outside the sideline they stand
    const float PastCentre = 2.5f;      // how far into the other half they follow the ball
    const float MaxTurnFromCourt = 55f; // degrees the body turns from square-on to the court, toward the ball
    const float MaxRunTurn = 70f;       // degrees the body turns toward the way they run on a long chase
    const float ParamDamp = 0.12f;      // seconds to blend the legs between directions

    static readonly int MoveX = Animator.StringToHash("MoveX");
    static readonly int MoveZ = Animator.StringToHash("MoveZ");

    NetballBall ball;
    float side;      // +1: the +Z sideline and the +X half. -1: the -Z sideline and the -X half
    Vector3 velocity;
    bool moving;
    Animator animator;

    // Builds an umpire on the sideline for one half. female picks the body; rng gives their skin and hair
    public static NetballUmpire Spawn(Transform parent, GameObject bodyPrefab, bool female, float side, NetballBall ball, System.Random rng) {
        var go = new GameObject(side > 0f ? "Umpire +X" : "Umpire -X");
        go.transform.SetParent(parent, false);
        var umpire = go.AddComponent<NetballUmpire>();
        umpire.ball = ball;
        umpire.side = side;
        go.transform.position = umpire.Spot(Vector3.zero);
        go.transform.rotation = Quaternion.LookRotation(umpire.CourtFacing, Vector3.up);

        if (bodyPrefab != null) {
            var model = Instantiate(bodyPrefab, go.transform);
            model.name = "Body Model";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            umpire.animator = model.GetComponentInChildren<Animator>();
            if (umpire.animator != null) {
                // Their own controller: the athletes' one only has a forward jog, which slid sideways along the line
                var legs = Resources.Load<RuntimeAnimatorController>(female ? "Umpire/UmpireFemale" : "Umpire/UmpireMale");
                if (legs != null) umpire.animator.runtimeAnimatorController = legs;
                else Debug.LogWarning("NetballUmpire: no umpire animator controller in Resources/Umpire");
                umpire.animator.applyRootMotion = false;
                umpire.animator.gameObject.AddComponent<UmpireLook>().ball = ball;
            }
            var body = model.GetComponentInChildren<AdvancedPeopleSystem.CharacterCustomization>();
            if (body != null) AthleteLook.DressUmpire(body, female ? 1 : 0, rng, true);
        }
        return umpire;
    }

    // Square-on to the court, from their sideline
    Vector3 CourtFacing { get { return new Vector3(0f, 0f, -side); } }

    // Where the umpire wants to be: level with the ball, kept to their half and a little past the centre, off the sideline
    Vector3 Spot(Vector3 ballAt) {
        float half = NetballRules.GoalLineX;
        float x = side > 0f ? Mathf.Clamp(ballAt.x, -PastCentre, half) : Mathf.Clamp(ballAt.x, -half, PastCentre);
        return new Vector3(x, 0f, side * (NetballRules.SidelineZ + OffCourt));
    }

    void Update() {
        if (ball == null) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        Vector3 to = Spot(ball.Position) - transform.position;
        to.y = 0f;
        float gap = to.magnitude;
        // Set off once the ball has got away from them, and settle when level with it again
        moving = gap > (moving ? StopAt : StartFrom);
        Vector3 desired = Vector3.zero;
        if (moving) {
            float top = gap > RunFrom || (velocity.magnitude > WalkSpeed + 0.5f && gap > 2f) ? RunSpeed : WalkSpeed;
            desired = Vector3.ClampMagnitude(to * 1.6f, top);
        }
        velocity = Vector3.MoveTowards(velocity, desired, Accel * dt);
        transform.position += velocity * dt;

        // Body: square to the court, turned toward the ball as far as the hips allow. On a run they turn into the run
        Vector3 toBall = ball.Position - transform.position;
        toBall.y = 0f;
        Vector3 face = CourtFacing;
        if (toBall.sqrMagnitude > 0.01f) face = Vector3.RotateTowards(CourtFacing, toBall.normalized, MaxTurnFromCourt * Mathf.Deg2Rad, 0f);
        float run = Mathf.InverseLerp(WalkSpeed + 0.4f, RunSpeed, velocity.magnitude);
        if (run > 0f) {
            Vector3 runFace = Vector3.RotateTowards(CourtFacing, velocity.normalized, MaxRunTurn * Mathf.Deg2Rad, 0f);
            face = Vector3.Slerp(face, runFace, run);
        }
        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(face, Vector3.up), 1f - Mathf.Exp(-5f * dt));

        UpdateAnimation(dt);
    }

    // The legs follow the umpire's speed in their own frame: sideways is a side-step, forward a walk or run
    void UpdateAnimation(float dt) {
        if (animator == null) return;
        Vector3 local = transform.InverseTransformDirection(velocity);
        animator.SetFloat(MoveX, local.x, ParamDamp, dt);
        animator.SetFloat(MoveZ, local.z, ParamDamp, dt);
    }
}

// Sits on the umpire's animated body: turns the head and shoulders to follow the ball (the controller's layer has IK on)
public class UmpireLook : MonoBehaviour {
    public NetballBall ball;
    Animator animator;
    Vector3 lookAt;
    bool started;

    void Awake() { animator = GetComponent<Animator>(); }

    void OnAnimatorIK(int layer) {
        if (animator == null || ball == null) return;
        Vector3 target = ball.Position + Vector3.up * 0.2f;
        // The eyes follow a fast pass smoothly instead of snapping to it
        lookAt = started ? Vector3.Lerp(lookAt, target, 1f - Mathf.Exp(-8f * Time.deltaTime)) : target;
        started = true;
        animator.SetLookAtWeight(1f, 0.25f, 0.85f, 1f, 0.6f);
        animator.SetLookAtPosition(lookAt);
    }

    // The athletes' clips carry a "Thrown" event. The umpire's don't, but keep a receiver in case a body's controller does
    void Thrown() { }
    void BallShot() { }
}
