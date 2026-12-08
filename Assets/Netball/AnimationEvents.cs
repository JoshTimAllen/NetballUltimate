using UnityEngine;

// Somewhere for the athlete clips' events to land on a body that has no NetballHandIK (the training ground's athletes). The
// pass clip fires "Thrown" and the shot clip "BallShot"; nothing needs them, but without a receiver Unity logs an error for
// every throw.
[RequireComponent(typeof(Animator))]
public class AnimationEvents : MonoBehaviour {
    void Thrown() { }
    void BallShot() { }
}
