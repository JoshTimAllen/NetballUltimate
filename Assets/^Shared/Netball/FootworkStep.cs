using UnityEngine;

// The one movement an athlete may make with the ball: a turn, a step, or both at once. The stepping foot is up while they
// move and comes down when they stop. From then on, turning or stepping again is a footwork infringement ("Again").
// A match runs one for each athlete (NetballPlayer) and the umpire reads the holder's (NetballMatch); training runs its own.
public class FootworkStep {
    // The first movement begins when the player asks for a turn of this much, or has stepped this far. A body still turning to
    // the ball or slowing down as it lands hasn't used it up
    const float StartTurn = 12f;        // degrees
    const float StartMetres = 0.08f;
    const float LandSeconds = 0.2f;     // standing still this long after it puts the foot down
    const float StillTurn = 40f;        // turning slower than this, in degrees a second, is standing still
    // After that, this much more is moving again. Enough that a thumb resting on the stick doesn't give away the ball
    public static float AgainTurn = 35f;    // Remote Config can change it (RemoteSettings)
    const float AgainMetres = 0.2f;
    const float AgainSeconds = 0.1f;    // a stick springing back through the middle points the other way for an instant
    const float StickMin = 0.3f;        // a stick pushed less than this isn't asking for anything

    bool begun;
    Vector3 from, way;                  // where they were and which way they faced before moving, then as the foot came down
    Vector3 lastFacing;
    float stillFor, againFor;

    public bool Moving { get; private set; }     // the first movement is being made
    public bool FootDown { get; private set; }   // it is over: the stepping foot is on the floor
    public bool Again { get; private set; }      // and they have moved again

    public void Reset() {
        begun = Moving = FootDown = Again = false;
    }

    // One frame with the ball. facing: the way the body is turned now. stick: what the player asks for, so a body turned by
    // the throw itself never counts
    public void Track(Vector3 at, Vector3 facing, float speed, Vector3 stick, float dt) {
        at.y = facing.y = stick.y = 0f;
        if (!begun) {
            begun = true;
            from = at;
            way = lastFacing = facing;
            stillFor = againFor = 0f;
        }
        bool still = speed < 0.2f && Vector3.Angle(lastFacing, facing) <= StillTurn * dt;
        lastFacing = facing;
        bool pushed = stick.magnitude > StickMin;
        if (!FootDown) {
            if (!Moving) {
                if (!pushed) {
                    from = at;
                    way = facing;
                    return;
                }
                Moving = Vector3.Angle(way, stick) > StartTurn || Vector3.Distance(from, at) > StartMetres;
                if (!Moving) return;
            }
            stillFor = still ? stillFor + dt : 0f;
            if (stillFor < LandSeconds) return;
            Moving = false;
            FootDown = true;
            from = at;
            way = facing;
            return;
        }
        bool asks = pushed && (Vector3.Angle(way, stick) > AgainTurn || Vector3.Distance(from, at) > AgainMetres);
        againFor = asks ? againFor + dt : 0f;
        if (againFor >= AgainSeconds) Again = true;
    }
}
