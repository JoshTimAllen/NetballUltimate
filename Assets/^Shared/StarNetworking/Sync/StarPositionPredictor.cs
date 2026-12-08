using UnityEngine;

// Position sync ported from Athletic Games (MultiplayerAthleteSyncHandler and GameRoom). The object is meant to move itself
// on this device too, from the input the other device sends, and this only nudges it toward where it should be.
// Each update holds a position, the sender's interval since its last update, and the local time it arrived. The speed comes
// from the last two positions (moved / interval), and the predicted position is the latest one carried on along the same
// heading for one more gap between updates. The nudges are SmoothDamps capped at a share of that speed, as in Athletic:
// the full share toward the prediction, then back toward the latest position at the full share (if the object is ahead of
// the prediction or off from it), a third of it otherwise, and a sixth once updates have been missing for a whole gap.
public class StarPositionPredictor {
    struct Sample {
        public Vector3 position;
        public float interval;
        public float arrivedAt;
    }

    Sample latest;
    Sample previous;
    int sampleCount;
    Vector3 smoothVelocity;

    public bool HasData => sampleCount > 0;
    public Vector3 Latest => latest.position;

    // Metres per second, from the last two updates
    public float Speed {
        get {
            if (sampleCount < 2) return 0f;
            return Vector3.Distance(previous.position, latest.position) / Mathf.Clamp(latest.interval, 0.01f, 5f);
        }
    }

    public void Receive(Vector3 position, float interval, float arrivedAt) {
        previous = sampleCount > 0 ? latest : new Sample { position = position, interval = interval, arrivedAt = arrivedAt };
        latest = new Sample { position = position, interval = interval, arrivedAt = arrivedAt };
        if (sampleCount < 2) {
            sampleCount++;
        }
    }

    // Forgets every sample, so the next one starts fresh (after the object changes owner, say)
    public void Reset() {
        sampleCount = 0;
        smoothVelocity = Vector3.zero;
    }

    // The latest position carried on along its heading for one more gap between updates
    public Vector3 Predicted {
        get {
            if (sampleCount < 2) return latest.position;
            Vector3 moved = latest.position - previous.position;
            float gap = Mathf.Max(latest.arrivedAt - previous.arrivedAt, 0.01f);
            return latest.position + (moved.sqrMagnitude > 1e-8f ? moved.normalized : Vector3.zero) * (gap * Speed);
        }
    }

    // Nudges the target toward where it should be. share is the part of its speed the nudge may use: about 0.3 when the
    // object also moves itself from the sent input, 1 when the nudge is all that moves it. Without prediction it just
    // follows the latest position.
    public void Apply(Transform target, bool predict, float share, float snapDistance) {
        if (sampleCount == 0) {
            return;
        }
        if (sampleCount == 1) {
            target.position = latest.position;
            smoothVelocity = Vector3.zero;
            return;
        }

        Vector3 current = latest.position;
        float moved = Vector3.Distance(previous.position, current);
        float gap = Mathf.Max(latest.arrivedAt - previous.arrivedAt, 0.01f);
        float smoothTime = Mathf.Max(gap * 0.5f, 0.005f);
        float speed = Speed;
        Vector3 predicted = predict ? Predicted : current;

        if (Vector3.Distance(target.position, predicted) > snapDistance) {
            target.position = current;
            smoothVelocity = Vector3.zero;
            return;
        }

        Vector3 p = Vector3.SmoothDamp(target.position, predicted, ref smoothVelocity, smoothTime, CapFor(speed, share));
        if (predict) {
            Vector3 local = target.InverseTransformPoint(predicted);
            bool infront = local.z > 0f && local.x < 0.5f;
            float age = Time.realtimeSinceStartup - latest.arrivedAt;
            float pull;
            if (age >= gap) pull = infront ? share : share / 6f;
            else if (infront || Vector3.Distance(p, predicted) > moved) pull = share;
            else pull = share / 3f;
            p = Vector3.SmoothDamp(p, current, ref smoothVelocity, smoothTime, CapFor(speed, pull));
        }
        target.position = p;
    }

    // A stopped object has no speed to take a share of, so it settles on its last position without a cap
    static float CapFor(float speed, float share) {
        return speed > 0.01f ? speed * share : Mathf.Infinity;
    }
}
