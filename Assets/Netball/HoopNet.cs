using System.Collections.Generic;
using UnityEngine;

// A goal's ring and the net that hangs from it: white cord knotted in diamonds, open at the bottom, like a real netball net.
// The net watches the ball itself: a ball dropping through the ring swishes it, and a ball off the ring shakes it. It is only
// a look, so the match never reads it, and every device (host, guest or AI match) animates its own net from the ball it shows.
// The cords and the ring keep about a pixel's width however far the camera is, so the net reads from the wide view without
// looking like rope in the close-ups (the project has no anti-aliasing to smooth thinner lines).
public class HoopNet : MonoBehaviour {
    const int Around = 12;              // loops tied round the ring
    const int Rows = 4;                 // rows of knots below the ring
    const float Length = 0.42f;         // how far the net hangs below the ring
    const float BottomRadius = 0.15f;   // the net narrows to this at the bottom: still wide enough for the ball
    const int CordSides = 3;            // each cord is a thin three-sided tube
    const int RingSegments = 40;
    const int RingSides = 8;
    const float SwishSeconds = 2.2f;    // how long a swish takes to die away
    const float ShakeSeconds = 1.2f;

    float ringRadius;
    Transform ball;
    Vector3 lastBall;                   // the ball last frame, relative to the ring centre
    bool hasLastBall;
    Vector3 ballDrift;                  // the ball's recent movement along the floor, per second

    Mesh netMesh, ringMesh;
    Vector3[] restKnots;                // where each knot hangs at rest, relative to the ring centre
    Vector3[] knots;                    // where each knot is this frame
    int[] cordFrom, cordTo;             // the cords, as pairs of knots
    Vector3[] netVertices, netNormals;
    Vector3[] ringVertices, ringNormals;
    float cordRadius = -1f, ringTube = -1f;
    bool moving;                        // the net was out of place last frame, so it is drawn again until it settles

    // The swish and the shake: when each started, how strong it is and which way it pushes
    float swishAt = -100f, swishStrength;
    Vector3 swishDirection = Vector3.right;
    float shakeAt = -100f, shakeStrength;
    Vector3 shakeDirection = Vector3.forward;
    float nextShake;

    // Builds the ring and net at a goal. centre is the middle of the ring, in world space
    public static HoopNet Create(Transform parent, Vector3 centre, float ringRadius, Material ringMaterial, Material netMaterial) {
        var go = new GameObject("Ring and Net");
        go.transform.SetParent(parent, true);
        go.transform.position = centre;
        go.transform.rotation = Quaternion.identity;
        var hoop = go.AddComponent<HoopNet>();
        hoop.Build(ringRadius, ringMaterial, netMaterial);
        return hoop;
    }

    // The ball the net watches
    public void Watch(Transform ballTransform) {
        ball = ballTransform;
        hasLastBall = false;
    }

    void Build(float radius, Material ringMaterial, Material netMaterial) {
        ringRadius = radius;

        var ring = new GameObject("Ring");
        ring.transform.SetParent(transform, false);
        ringMesh = new Mesh { name = "Hoop Ring" };
        ringMesh.MarkDynamic();
        ring.AddComponent<MeshFilter>().sharedMesh = ringMesh;
        var ringRenderer = ring.AddComponent<MeshRenderer>();
        ringRenderer.sharedMaterial = ringMaterial;
        ringRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        BuildRing();

        var net = new GameObject("Net");
        net.transform.SetParent(transform, false);
        netMesh = new Mesh { name = "Hoop Net" };
        netMesh.MarkDynamic();
        net.AddComponent<MeshFilter>().sharedMesh = netMesh;
        var netRenderer = net.AddComponent<MeshRenderer>();
        netRenderer.sharedMaterial = netMaterial;
        netRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        netRenderer.receiveShadows = false;
        BuildNet();

        Draw(Time.time, true);
    }

    static int Knot(int row, int around) {
        return row * Around + ((around % Around) + Around) % Around;
    }

    // The knots and cords: each knot ties to the two below it, half a loop either side, which makes the diamonds. The bottom
    // row is tied round in a hem
    void BuildNet() {
        restKnots = new Vector3[(Rows + 1) * Around];
        knots = new Vector3[restKnots.Length];
        for (int row = 0; row <= Rows; row++) {
            float t = row / (float)Rows;
            float r = Mathf.Lerp(ringRadius, BottomRadius, Mathf.Pow(t, 0.85f));
            for (int i = 0; i < Around; i++) {
                float a = (i + row * 0.5f) * Mathf.PI * 2f / Around;
                restKnots[Knot(row, i)] = new Vector3(Mathf.Cos(a) * r, -Length * t, Mathf.Sin(a) * r);
            }
        }

        var from = new List<int>();
        var to = new List<int>();
        for (int row = 0; row < Rows; row++) {
            for (int i = 0; i < Around; i++) {
                from.Add(Knot(row, i)); to.Add(Knot(row + 1, i));
                from.Add(Knot(row, i)); to.Add(Knot(row + 1, i - 1));
            }
        }
        for (int i = 0; i < Around; i++) {
            from.Add(Knot(Rows, i)); to.Add(Knot(Rows, i + 1));
        }
        cordFrom = from.ToArray();
        cordTo = to.ToArray();

        int cords = cordFrom.Length;
        netVertices = new Vector3[cords * CordSides * 2];
        netNormals = new Vector3[netVertices.Length];
        var triangles = new int[cords * CordSides * 6];
        int n = 0;
        for (int c = 0; c < cords; c++) {
            int v = c * CordSides * 2;
            for (int k = 0; k < CordSides; k++) {
                int a = v + k, b = v + (k + 1) % CordSides, d = v + CordSides + k, e = v + CordSides + (k + 1) % CordSides;
                triangles[n++] = a; triangles[n++] = d; triangles[n++] = b;
                triangles[n++] = b; triangles[n++] = d; triangles[n++] = e;
            }
        }
        netMesh.vertices = netVertices;
        netMesh.normals = netNormals;
        netMesh.triangles = triangles;
        // Room for the swish, so the net is never culled while it moves
        netMesh.bounds = new Bounds(new Vector3(0f, -Length * 0.5f, 0f), new Vector3(1.4f, Length + 0.8f, 1.4f));
    }

    void BuildRing() {
        ringVertices = new Vector3[RingSegments * RingSides];
        ringNormals = new Vector3[ringVertices.Length];
        var triangles = new int[RingSegments * RingSides * 6];
        int n = 0;
        for (int i = 0; i < RingSegments; i++) {
            for (int j = 0; j < RingSides; j++) {
                int a = i * RingSides + j;
                int b = ((i + 1) % RingSegments) * RingSides + j;
                int c = i * RingSides + (j + 1) % RingSides;
                int d = ((i + 1) % RingSegments) * RingSides + (j + 1) % RingSides;
                triangles[n++] = a; triangles[n++] = c; triangles[n++] = b;
                triangles[n++] = b; triangles[n++] = c; triangles[n++] = d;
            }
        }
        ringMesh.vertices = ringVertices;
        ringMesh.normals = ringNormals;
        ringMesh.triangles = triangles;
        ringMesh.bounds = new Bounds(Vector3.zero, new Vector3(ringRadius * 2f + 0.1f, 0.1f, ringRadius * 2f + 0.1f));
    }

    void LateUpdate() {
        float now = Time.time;
        bool ballNear = WatchBall(now);
        Draw(now, ballNear);
    }

    // Whether the ball is in or right by the net. A ball dropping through the ring swishes the net; a ball that comes within
    // touching distance of the ring shakes it
    bool WatchBall(float now) {
        if (ball == null) return false;
        Vector3 local = ball.position - transform.position;
        float flat = new Vector2(local.x, local.z).magnitude;

        if (hasLastBall) {
            Vector3 moved = local - lastBall;
            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            if (moved.sqrMagnitude > 4f) {
                // The ball was put somewhere else (a restart): nothing went through the net
                ballDrift = Vector3.zero;
            } else {
                Vector3 drift = new Vector3(moved.x, 0f, moved.z) / dt;
                if (drift.sqrMagnitude > 0.25f) ballDrift = Vector3.Lerp(ballDrift, drift, 0.6f);

                if (lastBall.y >= 0f && local.y < 0f && flat < ringRadius) Swish(now);

                float fromRod = new Vector2(flat - ringRadius, local.y).magnitude;
                if (fromRod < NetballRules.BallRadius + 0.05f && now >= nextShake) {
                    float speed = moved.magnitude / dt;
                    Shake(now, moved, Mathf.Clamp(speed / 8f, 0.35f, 1f));
                }
            }
        }
        lastBall = local;
        hasLastBall = true;

        return local.y < 0.3f && local.y > -Length - 0.3f && flat < ringRadius + 0.3f;
    }

    void Swish(float now) {
        swishAt = now;
        swishStrength = 1f;
        // The ball carries the net on the way it was going. A ball dropping straight down pushes it away from the court
        Vector3 away = new Vector3(Mathf.Sign(transform.position.x == 0f ? 1f : transform.position.x), 0f, 0f);
        swishDirection = ballDrift.sqrMagnitude > 0.25f ? ballDrift.normalized : away;
    }

    void Shake(float now, Vector3 moved, float strength) {
        shakeAt = now;
        shakeStrength = strength;
        nextShake = now + 0.35f;
        moved.y = 0f;
        shakeDirection = moved.sqrMagnitude > 0.000001f ? moved.normalized : Vector3.forward;
    }

    // Moves the knots for the swish and the shake, keeps them out of the ball, and redraws the net (and the ring, when the
    // camera's distance changes how thick they need to be)
    void Draw(float now, bool ballNear) {
        float cord = PixelRadius(0.6f, 0.004f, 0.02f);
        float tube = PixelRadius(0.8f, 0.011f, 0.03f);

        if (ringTube < 0f || Mathf.Abs(tube - ringTube) > ringTube * 0.06f) {
            ringTube = tube;
            DrawRing();
        }

        bool active = now - swishAt < SwishSeconds || now - shakeAt < ShakeSeconds || ballNear;
        bool thicker = cordRadius < 0f || Mathf.Abs(cord - cordRadius) > cordRadius * 0.06f;
        if (!active && !moving && !thicker) return;
        cordRadius = cord;

        Vector3 ballLocal = ball != null ? ball.position - transform.position : new Vector3(0f, 100f, 0f);
        bool outOfPlace = false;
        for (int row = 0; row <= Rows; row++) {
            for (int i = 0; i < Around; i++) {
                int k = Knot(row, i);
                Vector3 p = row == 0 ? restKnots[k] : Displace(row, restKnots[k], now);
                if (row > 0 && ballNear) p = KeepOutOfBall(p, ballLocal);
                if (!outOfPlace && (p - restKnots[k]).sqrMagnitude > 0.0000001f) outOfPlace = true;
                knots[k] = p;
            }
        }
        moving = outOfPlace;
        DrawCords();
    }

    // How far the swish and the shake move a knot. The ring holds the top row; lower rows move more, and the movement runs
    // down the net a moment behind
    Vector3 Displace(int row, Vector3 rest, float now) {
        float depth = row / (float)Rows;
        float weight = Mathf.Pow(depth, 1.2f);
        Vector3 p = rest;

        float ts = now - swishAt;
        if (ts >= 0f && ts < SwishSeconds) {
            float t = Mathf.Max(0f, ts - row * 0.045f);
            float k = swishStrength * weight;
            float stretch = -0.09f * k * Mathf.Exp(-3.6f * t) * Mathf.Sin(9.5f * t);   // dragged down by the ball, then springs back
            float flare = 0.045f * k * Mathf.Exp(-4.5f * t) * Mathf.Sin(12f * t);       // opened out round the ball
            float sway = 0.07f * k * Mathf.Exp(-2.4f * t) * Mathf.Sin(7.5f * t);        // carried the way the ball was going
            float twist = 0.12f * k * Mathf.Exp(-2.6f * t) * Mathf.Sin(6f * t);
            float c = Mathf.Cos(twist), s = Mathf.Sin(twist);
            p = new Vector3(p.x * c - p.z * s, p.y, p.x * s + p.z * c);
            Vector3 outward = new Vector3(p.x, 0f, p.z);
            if (outward.sqrMagnitude > 0.000001f) outward.Normalize();
            p += outward * flare + Vector3.up * stretch + swishDirection * sway;
        }

        float tk = now - shakeAt;
        if (tk >= 0f && tk < ShakeSeconds) {
            float t = Mathf.Max(0f, tk - row * 0.03f);
            float k = shakeStrength * weight;
            p += shakeDirection * (0.035f * k * Mathf.Exp(-4f * t) * Mathf.Sin(16f * t));
            p.y -= 0.015f * k * Mathf.Exp(-5f * t) * Mathf.Sin(20f * t);
        }
        return p;
    }

    // A knot inside the ball is pushed out round it, so the ball looks to go through the net, not the net through the ball
    static Vector3 KeepOutOfBall(Vector3 p, Vector3 ballLocal) {
        float radius = NetballRules.BallRadius + 0.012f;
        Vector3 d = p - ballLocal;
        if (Mathf.Abs(d.y) >= radius) return p;
        float need = Mathf.Sqrt(radius * radius - d.y * d.y);
        var flat = new Vector2(d.x, d.z);
        float m = flat.magnitude;
        if (m >= need) return p;
        flat = m > 0.0001f ? flat / m * need : new Vector2(p.x, p.z).normalized * need;
        return new Vector3(ballLocal.x + flat.x, p.y, ballLocal.z + flat.y);
    }

    void DrawCords() {
        for (int c = 0; c < cordFrom.Length; c++) {
            Vector3 p0 = knots[cordFrom[c]], p1 = knots[cordTo[c]];
            Vector3 along = p1 - p0;
            along = along.sqrMagnitude > 0.00000001f ? along.normalized : Vector3.down;
            Vector3 middle = (p0 + p1) * 0.5f;
            Vector3 outward = new Vector3(middle.x, 0f, middle.z);
            Vector3 side = Vector3.Cross(along, outward.sqrMagnitude > 0.000001f ? outward : Vector3.right);
            if (side.sqrMagnitude < 0.00000001f) side = Vector3.Cross(along, Vector3.forward);
            side.Normalize();
            Vector3 up = Vector3.Cross(side, along);

            int v = c * CordSides * 2;
            for (int k = 0; k < CordSides; k++) {
                float a = k * Mathf.PI * 2f / CordSides;
                Vector3 normal = side * Mathf.Cos(a) + up * Mathf.Sin(a);
                netVertices[v + k] = p0 + normal * cordRadius;
                netVertices[v + CordSides + k] = p1 + normal * cordRadius;
                netNormals[v + k] = normal;
                netNormals[v + CordSides + k] = normal;
            }
        }
        netMesh.SetVertices(netVertices, 0, netVertices.Length, Quiet);
        netMesh.SetNormals(netNormals, 0, netNormals.Length, Quiet);
    }

    // Redraws touch only the positions and normals: the triangles never change, and the bounds were set with room to spare
    const UnityEngine.Rendering.MeshUpdateFlags Quiet = UnityEngine.Rendering.MeshUpdateFlags.DontRecalculateBounds
        | UnityEngine.Rendering.MeshUpdateFlags.DontValidateIndices | UnityEngine.Rendering.MeshUpdateFlags.DontNotifyMeshUsers;

    void DrawRing() {
        for (int i = 0; i < RingSegments; i++) {
            float u = i * Mathf.PI * 2f / RingSegments;
            var round = new Vector3(Mathf.Cos(u), 0f, Mathf.Sin(u));
            for (int j = 0; j < RingSides; j++) {
                float w = j * Mathf.PI * 2f / RingSides;
                Vector3 normal = round * Mathf.Cos(w) + Vector3.up * Mathf.Sin(w);
                ringVertices[i * RingSides + j] = round * ringRadius + normal * ringTube;
                ringNormals[i * RingSides + j] = normal;
            }
        }
        ringMesh.SetVertices(ringVertices, 0, ringVertices.Length, Quiet);
        ringMesh.SetNormals(ringNormals, 0, ringNormals.Length, Quiet);
    }

    // A radius that is this many pixels on screen at the ring's distance from the main camera, kept between min and max metres
    float PixelRadius(float pixels, float min, float max) {
        var cam = Camera.main;
        if (cam == null || Screen.height <= 0) return min;
        float distance = Vector3.Distance(cam.transform.position, transform.position);
        float metresPerPixel = cam.orthographic
            ? cam.orthographicSize * 2f / Screen.height
            : 2f * distance * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Screen.height;
        return Mathf.Clamp(pixels * metresPerPixel, min, max);
    }
}
