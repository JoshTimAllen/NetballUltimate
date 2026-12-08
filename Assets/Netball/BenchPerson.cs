using UnityEngine;

// Someone on a bench beside the court: a substitute, or the scorer or timekeeper. Looks only, the match never reads them.
// They sit with the bench controller (Assets/Netball/Bench/Bench.controller): Kevin Iglesias's sitting loop, Mixamo's seated
// claps and cheers, and Mixamo's stand-up cheers (each one stands, cheers and sits back down). An arms-and-head layer adds
// small gestures while seated (talking, nodding, a question, a wave), and their head follows the ball. TeamBenches tells
// them when to cheer. Lives on the body's Animator object, since the head turn needs OnAnimatorIK there.
public class BenchPerson : MonoBehaviour {
    public TeamSide side;
    public bool official;              // the scorer and timekeeper: no cheering, fewer gestures
    public bool female;

    Animator animator;
    System.Random rng;
    NetballMatch match;
    Vector3 restPosition;              // the body's own spot under the bench person, for the KI sitting clips

    // The Mixamo clips sit the hips 0.36 m further forward and 0.09 m higher than the Kevin Iglesias sit the bench was placed
    // for, so the body moves back and down while one plays, in step with the cross-fade, and the seat stays put
    static readonly Vector3 MixamoSeat = new Vector3(0f, -0.09f, -0.36f);
    const float Fade = 0.35f;

    string state;
    float stateUntil;                  // when a clip that plays once is over and they settle back to sitting
    float nextIdle;
    float gestureUntil;
    bool stayUp;                       // standing until the match ends (full time, their team won)
    float offsetFrom, offsetTo = 0f, offsetT = 1f;
    float look;                        // head weight towards the ball, eased

    Transform seat;                    // the bench place: faces the court

    public void Setup(NetballMatch m, Transform place, int seed) {
        match = m;
        seat = place;
        animator = GetComponent<Animator>();
        rng = new System.Random(seed);
        restPosition = transform.localPosition;
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.CullCompletely;
        Sit();
        // Not everyone in step: each starts at their own point of the loop, and gets their first idea at their own time
        animator.Play(SitState, 0, (float)rng.NextDouble());
        nextIdle = Time.time + 2f + (float)rng.NextDouble() * 6f;
    }

    string SitState { get { return female ? "Sit F" : "Sit M"; } }

    void Play(string name, float seconds) {
        if (animator == null) return;
        bool sit = name == "Sit F" || name == "Sit M";
        // Half of the cheers and claps lead with the other hand (the controller's " Mirror" copies)
        animator.CrossFadeInFixedTime(!sit && rng.NextDouble() < 0.5 ? name + " Mirror" : name, Fade, 0);
        state = name;
        stateUntil = seconds > 0f ? Time.time + seconds : float.MaxValue;
        float target = sit ? 0f : 1f;
        if (!Mathf.Approximately(target, offsetTo)) {
            offsetFrom = Mathf.Lerp(offsetFrom, offsetTo, offsetT);
            offsetTo = target;
            offsetT = 0f;
        }
    }

    void Sit() {
        stayUp = false;
        Play(SitState, 0f);
    }

    // ----- What TeamBenches asks for -----

    // Their team scored: up on their feet, a cheer or applause, and back down
    public void TeamScored() {
        if (official) return;
        string[] ups = { "Stand Cheer", "Stand Clap", "Stand Clap 2", "Fist Pump" };
        float[] lengths = { 3.42f, 4.42f, 4.96f, 3.5f };
        int pick = rng.Next(ups.Length);
        // A moment's delay, different for each of them, so the bench doesn't jump up as one
        pendingName = ups[pick];
        pendingSeconds = lengths[pick] - 0.2f;
        pendingAt = Time.time + (float)rng.NextDouble() * 0.4f;
    }

    // The other team scored: a shake of the head from some, nothing from the rest
    public void OtherScored() {
        if (official || rng.NextDouble() > 0.5) return;
        Gesture("HeadShake01");
    }

    // A smaller moment for their team (an interception, a block): a seated clap or cheer
    public void TeamMoment() {
        if (official || stayUp || rng.NextDouble() > 0.7) return;
        if (state != SitState && Time.time < stateUntil) return;
        string[] seated = { "Sit Clap", "Sit Clap 2", "Sit Cheer" };
        Play(seated[rng.Next(seated.Length)], 1.8f + (float)rng.NextDouble());
    }

    // The teams walking out: applause from the bench
    public void Applaud() {
        if (official || stayUp) return;
        Play(rng.NextDouble() < 0.5 ? "Sit Clap" : "Sit Clap 2", 2.5f + (float)rng.NextDouble());
    }

    // Full time: the winners' bench stands and celebrates until the match closes; the others applaud from their seats
    public void FullTime(bool won) {
        if (official) {
            Gesture("HeadNod01");
            return;
        }
        if (!won) {
            Applaud();
            return;
        }
        pendingName = rng.NextDouble() < 0.5 ? "Stand Cheer" : "Stand Clap 2";
        pendingSeconds = -1f;
        pendingAt = Time.time + (float)rng.NextDouble() * 0.5f;
    }

    string pendingName;
    float pendingSeconds, pendingAt;
    float standLoopAt;

    void Gesture(string name) {
        if (animator == null || Time.time < gestureUntil) return;
        animator.CrossFadeInFixedTime(name + (female ? " F" : " M") + (rng.NextDouble() < 0.5 ? " Mirror" : ""), 0.25f, 1);
        gestureUntil = Time.time + GestureLength(name);
    }

    static float GestureLength(string name) {
        switch (name) {
            case "HeadNod01": return 1.1f;
            case "HeadShake01": return 1.5f;
            case "Question01": return 2.1f;
            case "Talk01": return 2.3f;
            case "Talk02": return 2.4f;
            case "HandClap01": return 2.4f;
            default: return 2.5f;
        }
    }

    void Update() {
        if (animator == null) return;
        float now = Time.time;

        if (pendingName != null && now >= pendingAt) {
            if (pendingSeconds < 0f) {
                // Stand up with the full clip, then keep cheering on their feet
                Play(pendingName, 0f);
                stayUp = true;
                standLoopAt = now + 1.05f;
            } else Play(pendingName, pendingSeconds);
            pendingName = null;
        }
        if (stayUp && standLoopAt > 0f && now >= standLoopAt) {
            string[] loops = { "Up Cheer", "Up Clap", "Up Clap 2" };
            Play(loops[rng.Next(loops.Length)], 0f);
            standLoopAt = 0f;
        }
        if (!stayUp && state != SitState && now >= stateUntil) Play(SitState, 0f);

        // Idle life while seated: now and then a word with a neighbour, a nod, a question, a clap or a wave
        if (!stayUp && state == SitState && now >= nextIdle) {
            nextIdle = now + (official ? 7f : 4f) + (float)rng.NextDouble() * (official ? 10f : 8f);
            double r = rng.NextDouble();
            if (official) Gesture(r < 0.5 ? "Talk01" : "HeadNod01");
            else if (r < 0.28) Gesture("Talk01");
            else if (r < 0.46) Gesture("Talk02");
            else if (r < 0.6) Gesture("HeadNod01");
            else if (r < 0.7) Gesture("Question01");
            else if (r < 0.78) Gesture("HandWave01");
            else if (r < 0.9) Play(rng.NextDouble() < 0.5 ? "Sit Clap" : "Sit Clap 2", 2f + (float)rng.NextDouble() * 2f);
        }
        animator.SetLayerWeight(1, Mathf.MoveTowards(animator.GetLayerWeight(1), now < gestureUntil - 0.25f ? 1f : 0f, Time.deltaTime * 4f));

        // The seat offset follows the cross-fade
        if (offsetT < 1f) offsetT = Mathf.Min(1f, offsetT + Time.deltaTime / Fade);
        Vector3 offset = seat.rotation * MixamoSeat * Mathf.Lerp(offsetFrom, offsetTo, offsetT);
        transform.localPosition = restPosition + (transform.parent != null ? transform.parent.InverseTransformVector(offset) : offset);
    }

    // Eyes on the ball: mostly the head, a little of the body
    void OnAnimatorIK(int layer) {
        if (layer != 0 || animator == null) return;
        bool see = match != null && match.Ball != null && !stayUp;
        look = Mathf.MoveTowards(look, see ? (official ? 0.45f : 0.7f) : 0f, Time.deltaTime * 1.5f);
        if (look <= 0.001f) return;
        animator.SetLookAtWeight(look, 0.08f, 1f, 0f, 0.6f);
        animator.SetLookAtPosition(match.Ball.Position);
    }
}
