using UnityEngine;

// The hands, on top of the clips. Added to the body model's Animator in NetballPlayerBody.Build. The Animator layer needs IK
// Pass on for OnAnimatorIK to run.
//
// Keeps the held ball looking held. The ball sits against the right palm (NetballPlayer.HandPoint, placed in
// NetballBall.LateUpdate after the pose), and this puts the left hand on the far side of the ball with its palm turned to
// face it, so both hands are on the ball. The left hand lets go once the athlete moves or the ball leaves them, and the pass
// and shot clips play as they are once the ball is away.
//
// Puts the arms to work at the moments an athlete shouldn't just stand there, since there are no clips for these:
// - Marking the player with the ball (NetballPlayer.MarkingBall): both arms go up over the ball, wide and a little forward,
//   palms to the thrower, following the ball from side to side.
// - A pass on its way to them (NetballPlayer.AwaitingPass): both hands come up and out towards the ball, palms to it, ready
//   to take it.
// - An opponent's pass about to come down close by: the same reach, going for the interception.
// - A shot in the air and the athlete near the post: arms straight up, ready for the rebound.
// Everyone without the ball also turns their head a little to follow it.
// Standing, the legs play the holding pose's ready stance (NetballPlayer.UpdateAnimation). On the move the arms come up part
// of the way over the jog. The catch and block clips play as they are: the arms go back to the clip as soon as one starts.
[RequireComponent(typeof(Animator))]
public class NetballHandIK : MonoBehaviour {
    public float blendSpeed = 8f;      // how fast the hand moves on to and off the ball (weight per second)
    public float sideOffset = 0.12f;   // metres from the ball's centre to the left wrist, for bodies with no finger bones
    public float leftLean = 0.5f;      // how far round the ball towards the athlete's left the left hand sits (0 = opposite the right palm)

    public float armsInSpeed = 5f;       // how fast the arms come up (weight per second)
    public float armsOutSpeed = 10f;     // and go back to the clip: quicker, so a catch or a block's jump isn't held back
    public float markReach = 0.95f;      // marking: share of the arm's length from shoulder to wrist (nearly straight up)
    public float callReach = 0.8f;       // a pass coming: share of the arm's length out in front of the chest (elbows soft)
    public float markOnTheMove = 0.55f;  // how far up the arms stay while a marker shuffles along
    public float callOnTheMove = 0.45f;  // and a receiver running on to the pass, until the ball is nearly there
    public float fingersOpen = 0.75f;    // how far the fingers straighten in an arms pose (the jog clip makes fists): 1 is dead straight

    NetballPlayer owner;
    Animator animator;
    NetballFootIK feet;   // the footwork moves the body, and the hands with it
    float weight;

    // Where the ball was at the end of last frame, and the right hand's IK goal then. OnAnimatorIK runs before the ball is
    // placed for this frame, so it moves last frame's ball by how far the right hand has moved since
    Vector3 lastBall, lastRightGoal, lastRightNormal;
    bool haveLast;

    enum Arms { None, Mark, Call, Rebound, Contest }
    public float reboundRange = 3.2f;    // metres from the post: players this close put their arms up while a shot is in the air
    public float contestRange = 3f;      // metres from where an opponent's pass comes down: a defender this close reaches for it
    public float watchLook = 0.5f;       // how far everyone without the ball turns their head to follow it
    public float reboundOnTheMove = 0.85f;
    float watchWeight;
    Arms arms;            // the pose the arms are in, or going back to the clip from
    float armsWeight;
    // Last frame's shoulder joints in the body model's own space, so this frame's turn and run carry them along, and the
    // length of the arm from shoulder to wrist
    Vector3 leftShoulder, rightShoulder;
    float armLength;
    bool haveShoulders;
    // The wrists' goals and the way the palms face, in the body model's own space, eased towards the pose each frame so the
    // hands glide from one pose to the next and follow the ball smoothly
    Vector3 leftAim, rightAim, palmAim;

    public void Setup(NetballPlayer player) {
        owner = player;
        animator = GetComponent<Animator>();
        feet = GetComponent<NetballFootIK>();
        if (feet == null) return;
        feet.Planted = () => {
            var ball = player.Match != null ? player.Match.Ball : null;
            if (ball == null || ball.Holder != player || ball.CurrentState != NetballBall.State.Held) return false;
            return player.InStep || !player.Moving && player.Velocity.sqrMagnitude < 0.25f;
        };
        feet.Free = () => player.Leaping || player.IsBlocking || player.Moving && !player.InStep;
    }

    // Opens a hand by amount: each finger joint turns towards carrying on in the line of the bone before it (the model's rest
    // pose has curled fingers too, so it is no use here). Five fingers of three bones, thumb first
    void OpenFingers(bool right, float amount) {
        Transform hand = animator.GetBoneTransform(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
        if (hand == null || amount <= 0f) return;
        HumanBodyBones first = right ? HumanBodyBones.RightThumbProximal : HumanBodyBones.LeftThumbProximal;
        for (int f = 0; f < 5; f++) {
            Transform proximal = animator.GetBoneTransform(first + f * 3);
            Transform middle = animator.GetBoneTransform(first + f * 3 + 1);
            Transform distal = animator.GetBoneTransform(first + f * 3 + 2);
            if (proximal == null || middle == null) continue;
            Straighten(proximal, middle.position - proximal.position, proximal.position - hand.position, amount);
            if (distal == null) continue;
            Straighten(middle, distal.position - middle.position, middle.position - proximal.position, amount);
            // The last bone has no joint after it to measure: it lies along the bone before it, in that bone's own axis
            Vector3 along = middle.InverseTransformDirection(distal.position - middle.position);
            Straighten(distal, distal.TransformDirection(along), distal.position - middle.position, amount);
        }
    }

    // Turns a joint so the bone it carries points along want instead of now, by amount
    static void Straighten(Transform joint, Vector3 now, Vector3 want, float amount) {
        if (now.sqrMagnitude < 1e-10f || want.sqrMagnitude < 1e-10f) return;
        joint.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(now, want), amount) * joint.rotation;
    }

    // The pass clip marks its release with a "Thrown" event, and the shot clip with "BallShot". The release is timed from the
    // clip (ThrowReleaseReached), so the events only need somewhere to land, or Unity reports an error for each throw
    void Thrown() { }
    void BallShot() { }

    bool OnBall() {
        if (owner == null || owner.Match == null || owner.Match.Ball == null) return false;
        var ball = owner.Match.Ball;
        return ball.Holder == owner && ball.CurrentState == NetballBall.State.Held && !owner.Moving;   // the same test as the holding pose
    }

    void OnAnimatorIK(int layerIndex) {
        if (owner == null || animator == null) return;
        if (feet != null) feet.Solve();
        BallHand();
        ArmsPose();
    }

    // The left hand on the held ball
    void BallHand() {
        weight = Mathf.MoveTowards(weight, OnBall() ? 1f : 0f, blendSpeed * Time.deltaTime);

        Vector3 rightGoal = animator.GetIKPosition(AvatarIKGoal.RightHand);
        if (feet != null) rightGoal = feet.Carry(rightGoal);
        Vector3 ball = haveLast ? lastBall + (rightGoal - lastRightGoal) : owner.HandPoint();
        lastRightGoal = rightGoal;

        animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, weight);
        animator.SetIKRotationWeight(AvatarIKGoal.LeftHand, 0f);   // the palm is turned to the ball in LateUpdate
        if (weight <= 0f || !haveLast) return;

        Vector3 side = LeftSide();
        Vector3 wrist;
        Vector3 centre, normal;
        Transform leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        if (leftHand != null && NetballPlayer.Palm(animator, false, out centre, out normal)) {
            // The left palm touches the ball on its far side; the wrist is back from there along the fingers
            Vector3 contact = ball + side * (NetballRules.BallRadius + NetballPlayer.PalmThickness);
            Vector3 fingers = Vector3.ProjectOnPlane(centre - leftHand.position, side);
            float palmLength = (centre - leftHand.position).magnitude;
            wrist = contact - (fingers.sqrMagnitude > 1e-8f ? fingers.normalized * palmLength : Vector3.zero);
        }
        else wrist = ball + side * sideOffset;

        animator.SetIKPosition(AvatarIKGoal.LeftHand, wrist);
    }

    // The arms up over the ball, or out for a pass. Runs after BallHand: the held ball keeps the left hand whenever it has it
    void ArmsPose() {
        var ball = owner.Match != null ? owner.Match.Ball : null;
        Arms want = Arms.None;
        if (ball != null && haveShoulders && !owner.Gesturing) {
            if (owner.AwaitingPass) want = Arms.Call;
            else if (Contesting(ball)) want = Arms.Contest;
            else if (owner.MarkingBall) want = Arms.Mark;
            else if (Rebounding(ball)) want = Arms.Rebound;
        }

        float goal = 0f;
        if (want == Arms.Mark) goal = owner.Moving ? markOnTheMove : 1f;
        else if (want == Arms.Rebound) goal = owner.Moving ? reboundOnTheMove : 1f;   // jostling for the spot, arms stay up
        // Running on to a pass, the hands come right up in the last half second or so
        else if (want == Arms.Call || want == Arms.Contest) goal = owner.Moving ? Mathf.Lerp(callOnTheMove, 1f, Mathf.InverseLerp(0.9f, 0.4f, ball.FlightTimeLeft)) : 1f;
        bool fresh = armsWeight <= 0f;
        armsWeight = Mathf.MoveTowards(armsWeight, goal, (goal > armsWeight ? armsInSpeed : armsOutSpeed) * Time.deltaTime);

        Transform body = animator.transform;
        if (want != Arms.None) {
            Vector3 left, right, palm;
            if (want == Arms.Mark) MarkPose(ball, 0.4f, out left, out right, out palm);
            else if (want == Arms.Rebound) MarkPose(ball, 0.15f, out left, out right, out palm);   // straighter up, for the ball off the ring
            else CallPose(ball, out left, out right, out palm);
            // Coming up from the clip the goals start on the pose (the weight does the blending); after that they ease
            float ease = fresh ? 1f : 1f - Mathf.Exp(-14f * Time.deltaTime);
            leftAim = Vector3.Lerp(leftAim, body.InverseTransformPoint(left), ease);
            rightAim = Vector3.Lerp(rightAim, body.InverseTransformPoint(right), ease);
            palmAim = Vector3.Slerp(palmAim, body.InverseTransformDirection(palm), ease);
            arms = want;
        }

        float w = armsWeight;
        bool leftFree = weight <= 0f;
        animator.SetIKPositionWeight(AvatarIKGoal.RightHand, w);
        animator.SetIKRotationWeight(AvatarIKGoal.RightHand, 0f);   // the palms are turned in LateUpdate
        animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow, w * 0.6f);
        if (leftFree) {
            animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, w);
            animator.SetIKHintPositionWeight(AvatarIKHint.LeftElbow, w * 0.6f);
        }
        // Eyes on the ball: firmly in an arms pose, and a little for everyone without it, so heads follow the play
        bool watch = ball != null && ball.Holder != owner && ball.CurrentState != NetballBall.State.Dead && !owner.Gesturing;
        watchWeight = Mathf.MoveTowards(watchWeight, watch ? watchLook : 0f, 2f * Time.deltaTime);
        float look = Mathf.Max(w * 0.8f, watchWeight);
        animator.SetLookAtWeight(look, 0.05f, 0.6f, 0f, 0.5f);
        if (look > 0f && ball != null) animator.SetLookAtPosition(ball.Position);
        if (w <= 0f || ball == null) return;

        Vector3 rightWrist = body.TransformPoint(rightAim);
        Vector3 leftWrist = body.TransformPoint(leftAim);
        animator.SetIKPosition(AvatarIKGoal.RightHand, rightWrist);
        animator.SetIKHintPosition(AvatarIKHint.RightElbow, ElbowHint(body.TransformPoint(rightShoulder), rightWrist, 1f));
        if (leftFree) {
            animator.SetIKPosition(AvatarIKGoal.LeftHand, leftWrist);
            animator.SetIKHintPosition(AvatarIKHint.LeftElbow, ElbowHint(body.TransformPoint(leftShoulder), leftWrist, -1f));
        }
    }

    // A shot in the air and this athlete near the post (not the shooter): arms up, ready for the ball coming off the ring
    bool Rebounding(NetballBall ball) {
        if (!ball.ShotInFlight) return false;
        var shooter = ball.ShotShooter;
        if (shooter == null || shooter == owner) return false;
        return NetballRules.Flat(owner.Position, NetballRules.Hoop(shooter.side)) < reboundRange;
    }

    // An opponent's pass about to come down near this athlete: reach for it as it arrives
    bool Contesting(NetballBall ball) {
        if (ball.CurrentState != NetballBall.State.InFlight || ball.Kind != NetballBall.FlightKind.Pass) return false;
        var receiver = ball.Receiver;
        if (receiver == null || receiver.side == owner.side || owner.outOfPlay || ball.FlightTimeLeft > 0.8f) return false;
        return NetballRules.Flat(owner.Position, ball.LandingPoint) < contestRange;
    }

    // Marking: from each shoulder, up, a little forward and out to the side, so the hands are wide over the ball. Both hands
    // lean towards the side the ball is held on, and rise and fall a touch in turn, so the marker is never frozen
    void MarkPose(NetballBall ball, float lean, out Vector3 left, out Vector3 right, out Vector3 palm) {
        Transform body = animator.transform;
        Vector3 ls = body.TransformPoint(leftShoulder), rs = body.TransformPoint(rightShoulder);
        Vector3 forward = Flat(body.forward, Vector3.forward), side = Flat(body.right, Vector3.right);
        Vector3 mid = (ls + rs) * 0.5f;
        Vector3 ballAt = ball.Position;
        Vector3 follow = side * Mathf.Clamp(Vector3.Dot(ballAt - mid, side), -0.35f, 0.35f) * 0.6f;
        float bob = Mathf.Sin(Time.time * 2.6f + owner.id * 1.3f) * 0.03f;
        float reach = armLength * markReach;
        right = rs + (Vector3.up * 0.8f + forward * lean + side * 0.38f).normalized * reach + follow + Vector3.up * bob;
        left = ls + (Vector3.up * 0.8f + forward * lean - side * 0.38f).normalized * reach + follow - Vector3.up * bob;
        palm = Flat(ballAt - mid, forward);   // palms to the thrower
    }

    // A pass coming: both hands out in front of the chest towards the ball, a ball's width apart, fingers open, turned to
    // it. The aim stays in front of the body (the receiver is turning to the ball as well), and between a little below
    // level and well above, so the hands go up for a lob and out for a flat pass. The hands give small eager pumps towards it
    void CallPose(NetballBall ball, out Vector3 left, out Vector3 right, out Vector3 palm) {
        Transform body = animator.transform;
        Vector3 ls = body.TransformPoint(leftShoulder), rs = body.TransformPoint(rightShoulder);
        Vector3 forward = Flat(body.forward, Vector3.forward);
        Vector3 chest = (ls + rs) * 0.5f - Vector3.up * 0.1f;
        Vector3 to = ball.Position - chest;
        Vector3 flat = new Vector3(to.x, 0f, to.z);
        Vector3 dir = Flat(to, forward);
        if (Vector3.Angle(forward, dir) > 50f) dir = Vector3.RotateTowards(forward, dir, 50f * Mathf.Deg2Rad, 0f);
        float rise = Mathf.Clamp(Mathf.Atan2(to.y, Mathf.Max(0.01f, flat.magnitude)), -0.2f, 0.9f);   // radians
        Vector3 aim = dir * Mathf.Cos(rise) + Vector3.up * Mathf.Sin(rise);
        Vector3 across = Vector3.Cross(Vector3.up, dir).normalized;   // to the athlete's right of the aim
        float pump = Mathf.Sin(Time.time * 7f + owner.id) * 0.025f;
        Vector3 hands = chest + aim * (armLength * callReach + pump);
        right = hands + across * 0.14f;
        left = hands - across * 0.14f;
        palm = aim;   // palms to the ball
    }

    // The arms are up over the head (marking, a rebound), not out in front (a pass coming, reaching for one)
    bool ArmsUp { get { return arms == Arms.Mark || arms == Arms.Rebound; } }

    // Where the elbow points: out to the side with the arms up, down and out with the hands in front
    Vector3 ElbowHint(Vector3 shoulder, Vector3 wrist, float sideSign) {
        Transform body = animator.transform;
        Vector3 side = Flat(body.right, Vector3.right) * sideSign;
        Vector3 mid = (shoulder + wrist) * 0.5f;
        return ArmsUp ? mid + side * 0.35f : mid + side * 0.25f - Vector3.up * 0.25f;
    }

    // After the pose and the IK: note where the ball and the shoulders are for next frame, and turn the palms
    void LateUpdate() {
        if (owner == null || animator == null) return;

        Vector3 rightCentre, rightNormal;
        lastRightNormal = NetballPlayer.Palm(animator, true, out rightCentre, out rightNormal) ? rightNormal : Vector3.zero;
        lastBall = owner.HandPoint();
        haveLast = true;
        NoteShoulders();

        if (armsWeight > 0f) {
            // Palms to the thrower or the ball, fingers up and turned a little out
            Vector3 palm = animator.transform.TransformDirection(palmAim);
            Vector3 side = Flat(animator.transform.right, Vector3.right);
            float spread = ArmsUp ? 0.2f : 0.35f;
            // The fingers open fully by the time the arms are two thirds of the way up, so a half-raised arm on the run
            // isn't a clenched fist
            float open = Mathf.Clamp01(armsWeight * 1.6f) * fingersOpen;
            TurnHand(true, palm, Vector3.up + side * spread, armsWeight);
            OpenFingers(true, open);
            if (weight <= 0f) {
                TurnHand(false, palm, Vector3.up - side * spread, armsWeight);
                OpenFingers(false, open);
            }
        }

        if (weight <= 0f) return;
        Transform leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        Vector3 centre, normal;
        if (leftHand == null || !NetballPlayer.Palm(animator, false, out centre, out normal)) return;
        Vector3 toBall = lastBall - centre;
        if (toBall.sqrMagnitude < 1e-8f) return;
        Quaternion turn = Quaternion.FromToRotation(normal, toBall.normalized);
        leftHand.rotation = Quaternion.Slerp(Quaternion.identity, turn, weight) * leftHand.rotation;
    }

    void NoteShoulders() {
        Transform leftUpper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        Transform rightUpper = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        Transform leftLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        Transform leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        if (leftUpper == null || rightUpper == null || leftLower == null || leftHand == null) return;
        Transform body = animator.transform;
        leftShoulder = body.InverseTransformPoint(leftUpper.position);
        rightShoulder = body.InverseTransformPoint(rightUpper.position);
        armLength = Vector3.Distance(leftUpper.position, leftLower.position) + Vector3.Distance(leftLower.position, leftHand.position);
        haveShoulders = armLength > 0.05f;
    }

    // Turns a hand about the wrist so its palm faces palmTo with the fingers towards fingersTo, by amount (0 leaves the clip's
    // hand as it is). Needs finger bones to know which way the palm faces
    void TurnHand(bool right, Vector3 palmTo, Vector3 fingersTo, float amount) {
        Transform hand = animator.GetBoneTransform(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
        Transform middle = animator.GetBoneTransform(right ? HumanBodyBones.RightMiddleProximal : HumanBodyBones.LeftMiddleProximal);
        Vector3 centre, normal;
        if (hand == null || middle == null || !NetballPlayer.Palm(animator, right, out centre, out normal)) return;
        Vector3 fingers = middle.position - hand.position;
        Vector3 wantFingers = Vector3.ProjectOnPlane(fingersTo, palmTo);
        if (fingers.sqrMagnitude < 1e-8f || wantFingers.sqrMagnitude < 1e-4f || palmTo.sqrMagnitude < 1e-4f) return;
        Quaternion now = Quaternion.LookRotation(fingers, normal);
        Quaternion want = Quaternion.LookRotation(wantFingers, palmTo);
        hand.rotation = Quaternion.Slerp(Quaternion.identity, want * Quaternion.Inverse(now), amount) * hand.rotation;
    }

    // A direction along the floor, or the fallback when it has none
    static Vector3 Flat(Vector3 v, Vector3 fallback) {
        v.y = 0f;
        return v.sqrMagnitude > 1e-4f ? v.normalized : fallback;
    }

    // Points from the ball's centre to where the left palm goes: opposite the right palm, leaning to the athlete's left
    Vector3 LeftSide() {
        Vector3 bodyLeft = -animator.transform.right;
        Vector3 side = lastRightNormal.sqrMagnitude > 0.5f ? lastRightNormal + bodyLeft * leftLean : AcrossBall();
        return side.sqrMagnitude > 1e-8f ? side.normalized : bodyLeft;
    }

    // Points from the ball towards the athlete's left hand, along the floor, measured from their own hands
    Vector3 AcrossBall() {
        Transform right = animator.GetBoneTransform(HumanBodyBones.RightHand);
        Transform left = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        Vector3 across = right != null && left != null ? left.position - right.position : -animator.transform.right;
        across.y = 0f;
        return across.sqrMagnitude > 0.0001f ? across.normalized : Vector3.zero;
    }
}
