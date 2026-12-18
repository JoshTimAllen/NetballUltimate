using UnityEngine;

// Netball footwork for the legs of whoever has the ball. The rules let them keep one foot grounded and step the other as
// often as they like, so with the ball:
// - One foot is the pivot. The ball of that foot stays on its spot on the court until the ball is gone; it only twists there,
//   with the heel up while it turns.
// - The other foot comes up as they start to turn or step, travels round with the body, and goes down once when they stop.
// - The body turns about the pivot foot, not about its own middle, and leans out over a step with the knees bent.
// The pivot is picked by the first turn or step: the foot on the side they turn to, or the one they step away from.
// Once the ball has gone (thrown, shot, lost, a whistle) the legs and the body go straight back to the clips, so a throw's
// follow-through plays as it is. A foot that is out of place lifts on the way instead of sliding.
//
// It is only a look. The athlete's own position, facing and the footwork rule are NetballPlayer's and NetballMatch's, and
// nothing here changes them. Added to the body model's Animator (its layer needs IK Pass on), by NetballPlayerBody for a
// match and by TrainingGround for training.
[RequireComponent(typeof(Animator))]
public class NetballFootIK : MonoBehaviour {
    // Whether this athlete has the ball and has landed with it. Asked once a frame
    public System.Func<bool> Planted;
    // A jump, or a run: the feet are the clip's at once
    public System.Func<bool> Free;

    public float turnSpeed = 560f;       // degrees a second the body turns over its feet (the athlete's own facing is quicker)
    public float liftSeconds = 0.09f;    // the free foot coming up, and going down again
    public float stepLift = 0.11f;       // metres it clears the floor by
    public float releaseSeconds = 0.18f; // back to the clips once the ball has gone
    public float footSpeed = 17f;        // how closely it follows the body round while it is up
    public float stepAt = 0.17f;         // metres the free foot may be from where it belongs before it steps
    public float stepAtAngle = 32f;      // and degrees
    public float heelUp = 28f;           // degrees the pivot foot's heel comes up in a quick turn
    public float follow = 0.7f;          // share of the athlete's one step that the body makes; the rest is lean and reach

    // The stance for a body of human scale 1: where the ball of each foot is and how far the foot is turned out, left then
    // right, and the way from the ankle down to the ball of the foot. Measured from the Hold Ball clip, but narrower: that
    // stands 0.57 m wide, and a pivot from there would carry the body well away from where the athlete is
    static readonly Vector3[] RestToe = { new Vector3(-0.2f, 0f, 0.07f), new Vector3(0.2f, 0f, 0.07f) };
    static readonly float[] RestYaw = { -4f, 10f };
    static readonly Vector3 AnkleToToe = new Vector3(0f, -0.063f, 0.108f);
    const float ToeHeight = 0.02f;

    class Foot {
        public Vector3 at;               // the ball of the foot on the floor, or over it
        public float yaw;
        public float up;                 // 0 on the floor, 1 lifted
        public bool stepping, landing;
        public float downSince;
        public Vector3 hip;              // the leg's top, from the body's centre
        public float leg = 0.8f;
    }

    // Marks on the floor under the athlete (the team marker, the control ring): they stay under the body as it pivots
    public readonly System.Collections.Generic.List<Transform> Under = new System.Collections.Generic.List<Transform>();
    bool marksMoved;

    Animator animator;
    readonly Foot[] feet = { new Foot(), new Foot() };
    float weight;
    bool active, letGo, moving;
    Vector3 lastRoot;
    int pivot = -1;
    float bodyYaw, yawSpeed, heel, drop, startClock;
    Vector3 startRoot, shift;            // where the athlete landed, and how far the body is from its usual place
    int solvedFrame = -1;
    Vector3 bodyAt, clipAt;              // the body's centre this frame, and the clip's before it was moved
    Quaternion clipTurn = Quaternion.identity;
    Quaternion bodyTurn = Quaternion.identity;

    static readonly AvatarIKGoal[] Goals = { AvatarIKGoal.LeftFoot, AvatarIKGoal.RightFoot };
    static readonly AvatarIKHint[] Knees = { AvatarIKHint.LeftKnee, AvatarIKHint.RightKnee };

    public bool Working { get { return weight > 0f; } }

    void OnAnimatorIK(int layer) {
        Solve();
    }

    // A point the clip puts in the athlete's space, moved along with the body (the hands' goals, for NetballHandIK)
    public Vector3 Carry(Vector3 point) {
        if (weight <= 0f) return point;
        return bodyAt + bodyTurn * Quaternion.Inverse(clipTurn) * (point - clipAt);
    }

    float RootYaw { get { return transform.eulerAngles.y; } }
    float TurnOffset { get { return Mathf.DeltaAngle(RootYaw, bodyYaw) * weight; } }
    float Scale { get { return animator.humanScale * transform.lossyScale.y; } }

    public void Solve() {
        if (solvedFrame == Time.frameCount) return;
        solvedFrame = Time.frameCount;
        if (animator == null) animator = GetComponent<Animator>();
        float dt = Time.deltaTime;
        bool planted = Planted != null && Planted();
        bool free = Free != null && Free();
        float size = Scale;

        if (planted && !free && !active) Begin(size);
        if (active && Flat(transform.position - startRoot).magnitude > 1.6f) Stop();   // put somewhere else (a restart)
        if (active && !planted) letGo = true;
        if (active && planted && letGo) Begin(size);   // has it again

        if (!active) {
            weight = 0f;
            for (int i = 0; i < 2; i++) SetWeights(i, 0f);
            return;
        }
        startClock += dt;
        float want = free || letGo ? 0f : 1f;
        weight = Mathf.MoveTowards(weight, want, dt / (free ? 0.12f : letGo ? releaseSeconds : 0.1f));
        if (weight <= 0f && want <= 0f) {
            Stop();
            for (int i = 0; i < 2; i++) SetWeights(i, 0f);
            return;
        }

        // The body turns after the athlete's facing, and eases as it gets there
        float turnLeft = Mathf.DeltaAngle(bodyYaw, RootYaw);
        float turn = Mathf.Sign(turnLeft) * Mathf.Min(Mathf.Abs(turnLeft), Mathf.Min(turnSpeed, 120f + Mathf.Abs(turnLeft) * 14f) * dt);
        bodyYaw += turn;
        yawSpeed = Mathf.Lerp(yawSpeed, dt > 0f ? turn / dt : 0f, 1f - Mathf.Exp(-18f * dt));

        moving = Mathf.Abs(turnLeft) > 5f || dt > 0f && Flat(transform.position - lastRoot).magnitude / dt > 0.25f;
        lastRoot = transform.position;

        Vector3 step = letGo ? Vector3.zero : Vector3.ClampMagnitude(Flat(transform.position - startRoot), 0.6f);
        if (pivot < 0 && !letGo) PickPivot(turnLeft, step, size);

        // Where the body belongs: turned about the pivot foot, and part of the way along the step
        Vector3 wantShift = letGo ? Vector3.zero : BodyOver(bodyYaw, step, size) - Flat(transform.position);
        shift = Vector3.Lerp(shift, Vector3.ClampMagnitude(wantShift, 0.75f), 1f - Mathf.Exp(-(letGo ? 9f : 20f) * dt));

        // The feet. With the ball gone they stay where they were while the clip takes them over
        for (int i = 0; i < 2 && !letGo; i++) {
            if (i == pivot) TwistPivot(feet[i], i, dt);
            else MoveFoot(i, step, size, dt);
        }

        // The body: the clip's, moved over the feet, and low enough for both legs to reach
        Vector3 root = transform.position;
        Quaternion turned = Quaternion.Euler(0f, TurnOffset, 0f);
        clipAt = animator.bodyPosition;
        clipTurn = animator.bodyRotation;
        // Some clips (the catches, the shot) wander off to a side. The body stands over its feet, with only a little of that
        Vector3 wander = Wander(size);
        Vector3 centre = root + shift * weight + turned * (clipAt - root - wander * weight + Vector3.ClampMagnitude(wander, 0.06f) * weight);
        Quaternion lean = Lean(step);
        Quaternion rotation = lean * turned * animator.bodyRotation;
        float need = 0f;
        var goals = new Vector3[2];
        var turns = new Quaternion[2];
        for (int i = 0; i < 2; i++) {
            FootGoal(i, size, out goals[i], out turns[i]);
            Vector3 hip = centre + rotation * feet[i].hip;
            float across = Flat(goals[i] - hip).magnitude, length = feet[i].leg * 0.985f;
            float tall = Mathf.Sqrt(Mathf.Max(0.04f, length * length - across * across));
            need = Mathf.Max(need, hip.y - goals[i].y - tall);
        }
        bool busy = feet[0].stepping || feet[1].stepping;
        need = Mathf.Clamp(need + (busy ? 0.02f : 0f), 0f, 0.3f) * weight;
        drop = Mathf.Lerp(drop, need, 1f - Mathf.Exp(-22f * dt));
        centre.y -= drop;
        animator.bodyPosition = centre;
        animator.bodyRotation = rotation;
        bodyAt = centre;
        bodyTurn = rotation;

        for (int i = 0; i < 2; i++) {
            SetWeights(i, weight);
            animator.SetIKPosition(Goals[i], goals[i]);
            animator.SetIKRotation(Goals[i], turns[i]);
            // The knee goes over the foot
            Vector3 hip = centre + rotation * feet[i].hip;
            Vector3 ahead = Quaternion.Euler(0f, Mathf.LerpAngle(bodyYaw, feet[i].yaw, 0.6f), 0f) * Vector3.forward;
            animator.SetIKHintPosition(Knees[i], (hip + goals[i]) * 0.5f + ahead * 0.5f * size);
            animator.SetIKHintPositionWeight(Knees[i], weight * 0.7f);
        }
    }

    // How far the clip has the body's centre from where the holding stance has it
    Vector3 Wander(float size) {
        return Flat(animator.bodyPosition - transform.position) - Flat(transform.forward).normalized * 0.09f * size;
    }

    void SetWeights(int i, float w) {
        animator.SetIKPositionWeight(Goals[i], w);
        animator.SetIKRotationWeight(Goals[i], w);
        if (w <= 0f) animator.SetIKHintPositionWeight(Knees[i], 0f);
    }

    // Landed with the ball: both feet stay where the clip has them now
    void Begin(float size) {
        active = true;
        letGo = false;
        pivot = -1;
        startClock = 0f;
        startRoot = lastRoot = transform.position;
        bool fresh = weight <= 0f;
        if (fresh) {
            bodyYaw = RootYaw;
            shift = Wander(size);
            drop = heel = yawSpeed = 0f;
            for (int i = 0; i < 2; i++) {
                Quaternion turn = animator.GetIKRotation(Goals[i]);
                Vector3 ahead = Flat(turn * Vector3.forward);
                ahead = ahead.sqrMagnitude > 0.01f ? ahead.normalized : Flat(transform.forward).normalized;
                var f = feet[i];
                f.at = Flat(animator.GetIKPosition(Goals[i])) + ahead * AnkleToToe.z * size;
                f.yaw = Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg;
                f.stepping = false;
                f.up = f.downSince = 0f;
            }
        }
    }

    void Stop() {
        active = letGo = false;
        weight = 0f;
        shift = Vector3.zero;
        drop = heel = 0f;
        pivot = -1;
    }

    // The first turn or step picks the pivot. A turn goes about the foot on that side, so the other comes round the front; a
    // step pushes off the foot furthest from where it goes. Landed with the feet well out of place, the one nearer its place
    // was down first
    void PickPivot(float turnLeft, Vector3 step, float size) {
        if (step.magnitude > 0.06f) {
            float left = Vector3.Dot(feet[0].at - Flat(transform.position), step), right = Vector3.Dot(feet[1].at - Flat(transform.position), step);
            pivot = left < right ? 0 : 1;
        }
        else if (Mathf.Abs(turnLeft) > 14f) pivot = turnLeft < 0f ? 0 : 1;
        else if (startClock > 0.1f) {
            float l = Vector3.Distance(feet[0].at, Rest(0, bodyYaw, Vector3.zero, size)), r = Vector3.Distance(feet[1].at, Rest(1, bodyYaw, Vector3.zero, size));
            if (Mathf.Max(l, r) > stepAt) pivot = l < r ? 0 : 1;
        }
        // A foot in the middle of a step can't be it
        if (pivot >= 0 && feet[pivot].stepping) pivot = 1 - pivot;
        if (pivot >= 0) feet[pivot].stepping = false;
    }

    // Where the athlete's middle is when the body stands over the pivot foot, turned this way, with this much of a step made
    Vector3 BodyOver(float yaw, Vector3 step, float size) {
        if (pivot < 0) return Flat(startRoot) + step * follow;
        return feet[pivot].at - Quaternion.Euler(0f, yaw, 0f) * RestToe[pivot] * size + step * follow;
    }

    // Where a foot belongs for the body turned this way. In a step the free foot goes out beyond the body, so the weight is
    // between the two
    Vector3 Rest(int i, float yaw, Vector3 step, float size) {
        Vector3 middle = BodyOver(yaw, step, size);
        return middle + Quaternion.Euler(0f, yaw, 0f) * RestToe[i] * size + step * 0.5f;
    }

    // The pivot foot twists on the ball of the foot, a little behind the body, with the heel up while it does
    void TwistPivot(Foot f, int i, float dt) {
        f.up = Mathf.MoveTowards(f.up, 0f, dt / liftSeconds);
        float want = bodyYaw + RestYaw[i];
        float behind = Mathf.DeltaAngle(f.yaw, want);
        const float slack = 16f;
        if (Mathf.Abs(behind) > slack) f.yaw += behind - Mathf.Sign(behind) * slack;
        else if (Mathf.Abs(yawSpeed) > 30f || Mathf.Abs(behind) > 10f) f.yaw += behind * (1f - Mathf.Exp(-6f * dt));
        float up = heelUp * Mathf.Clamp01(Mathf.Abs(yawSpeed) / 260f);
        heel = Mathf.Lerp(heel, up, 1f - Mathf.Exp(-(up > heel ? 30f : 10f) * dt));
    }

    // The free foot. It stays up for as long as the body is turning or stepping, so one movement is one step however far it goes
    void MoveFoot(int i, Vector3 step, float size, float dt) {
        var f = feet[i];
        var other = feet[1 - i];
        Vector3 place = Rest(i, bodyYaw, step, size);
        float placeYaw = bodyYaw + RestYaw[i];
        float off = Vector3.Distance(f.at, place), twist = Mathf.Abs(Mathf.DeltaAngle(f.yaw, placeYaw));
        if (!f.stepping) {
            f.downSince += dt;
            bool due = moving ? off > 0.09f || twist > 14f : off > stepAt || twist > stepAtAngle;
            // One foot at a time, and nothing until there is a pivot to stand on
            if (!due || other.stepping || pivot < 0 || f.downSince < 0.03f) return;
            f.stepping = true;
            f.landing = false;
        }
        if (moving) f.landing = false;
        if (f.landing) {
            f.up = Mathf.MoveTowards(f.up, 0f, dt / liftSeconds);
            if (f.up > 0f) return;
            f.stepping = false;
            f.downSince = 0f;
            return;
        }
        f.up = Mathf.MoveTowards(f.up, 1f, dt / liftSeconds);
        float k = (1f - Mathf.Exp(-footSpeed * dt)) * f.up;
        f.at = Swing(f.at, place, other.at, k);
        f.yaw = Mathf.LerpAngle(f.yaw, placeYaw, k);
        if (f.up >= 1f && !moving && off < 0.05f && twist < 12f) f.landing = true;
    }

    // The way a foot goes: round the other leg at an even distance, not straight through it
    static Vector3 Swing(Vector3 from, Vector3 to, Vector3 round, float s) {
        Vector3 a = from - round, b = to - round;
        if (a.magnitude < 0.12f || b.magnitude < 0.12f) return Vector3.Lerp(from, to, s);
        float turn = Vector3.SignedAngle(a, b, Vector3.up);
        return round + Quaternion.Euler(0f, turn * s, 0f) * a.normalized * Mathf.Lerp(a.magnitude, b.magnitude, s);
    }

    // The foot goal (the ankle) that puts the ball of the foot on its spot: turned, with the heel up by so much, and lifted
    // through a step
    void FootGoal(int i, float size, out Vector3 at, out Quaternion turn) {
        var f = feet[i];
        float pitch = 0f, lift = 0f;
        if (f.up > 0f) {
            float u = f.up * f.up * (3f - 2f * f.up);
            lift = u * stepLift * size;
            pitch = u * 18f;
        }
        else if (i == pivot) {
            // Stretched out behind a step the heel comes up as well
            float stretch = Flat(transform.position + shift - f.at).magnitude / size;
            pitch = Mathf.Max(heel, Mathf.InverseLerp(0.55f, 0.95f, stretch) * 30f);
        }
        if (letGo) {
            // Over the floor between its spot and the clip's, higher the further apart they are
            float apart = Flat(animator.GetIKPosition(Goals[i]) - f.at).magnitude;
            lift += Mathf.Sin(weight * Mathf.PI) * Mathf.Clamp01(apart / 0.3f - 0.3f) * stepLift * size;
        }
        turn = Quaternion.Euler(0f, f.yaw, 0f) * Quaternion.Euler(pitch, 0f, 0f);
        Vector3 toe = f.at + Vector3.up * (transform.position.y + lift + ToeHeight * size);
        at = toe - turn * AnkleToToe * size;
    }

    // The body tips a little towards a step
    Quaternion Lean(Vector3 step) {
        if (step.sqrMagnitude < 0.0004f) return Quaternion.identity;
        Vector3 axis = Vector3.Cross(Vector3.up, step.normalized);
        return Quaternion.AngleAxis(step.magnitude * 12f * weight, axis);
    }

    // After the pose: how long the legs are and where they start, for next frame's knees
    void LateUpdate() {
        if (weight > 0f || marksMoved) {
            Vector3 middle = transform.position + shift * (0.8f * weight);
            foreach (var mark in Under) if (mark != null) mark.position = new Vector3(middle.x, mark.position.y, middle.z);
            marksMoved = weight > 0f;
        }
        if (weight <= 0f || animator == null) return;
        for (int i = 0; i < 2; i++) {
            Transform upper = animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
            Transform lower = animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
            Transform foot = animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
            if (upper == null || lower == null || foot == null) continue;
            feet[i].leg = Vector3.Distance(upper.position, lower.position) + Vector3.Distance(lower.position, foot.position);
            feet[i].hip = Quaternion.Inverse(bodyTurn) * (upper.position - bodyAt);
        }
    }

    static Vector3 Flat(Vector3 v) {
        v.y = 0f;
        return v;
    }
}
