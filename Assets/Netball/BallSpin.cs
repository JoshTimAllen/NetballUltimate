using UnityEngine;

// Spins the ball's model: backspin through the air (passes and shots, faster the harder it's thrown), winding down as it
// drops through the net or comes to rest, and still in a player's hands. It turns the model round the ball's centre and
// never the ball itself, so nothing the match reads changes. Looks only.
[RequireComponent(typeof(NetballBall))]
public class BallSpin : MonoBehaviour {
    const float AirSpin = 540f;       // degrees a second of backspin for a gentle throw
    const float SpinPerSpeed = 45f;   // more for every metre a second it travels
    const float SpinUp = 4000f;       // how fast it reaches its spin (degrees a second, each second)
    const float SpinDown = 900f;      // how fast it winds down

    NetballBall ball;
    Transform model;
    Vector3 last;
    Vector3 axis = Vector3.right;
    float rate;

    void Start() {
        ball = GetComponent<NetballBall>();
        model = transform.childCount > 0 ? transform.GetChild(0) : null;
        last = transform.position;
    }

    void LateUpdate() {
        float dt = Time.deltaTime;
        if (model == null || dt <= 0f) return;
        Vector3 position = transform.position;
        Vector3 moved = position - last;
        last = position;
        // A jump of more than 20 m/s is the ball being put somewhere (a restart), not a throw
        if (moved.sqrMagnitude > 400f * dt * dt) return;

        var state = ball.CurrentState;
        Vector3 flat = new Vector3(moved.x, 0f, moved.z) / dt;
        float target = 0f;
        if (state == NetballBall.State.InFlight && flat.sqrMagnitude > 0.04f) {
            // Backspin: the top of the ball turns back towards the thrower
            axis = -Vector3.Cross(Vector3.up, flat.normalized);
            target = AirSpin + flat.magnitude * SpinPerSpeed;
        }
        if (state == NetballBall.State.Held) rate = 0f;
        else rate = Mathf.MoveTowards(rate, target, (target > rate ? SpinUp : SpinDown) * dt);
        if (rate > 0.01f) model.RotateAround(position, axis, rate * dt);
    }
}
