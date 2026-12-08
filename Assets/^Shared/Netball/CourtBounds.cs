using UnityEngine;

// Your court zones, from the v1 prototype, now used by the v2 rules. Each zone is a quad of four corner transforms
// in the Play scene (the "Court Bounds" object). The corners of every quad must be listed in order around it, each one
// next to the one before, or the zone tests have gaps. Awake warns about any quad that is out of order.
// NetballRules reads the court size, the zone rules and the goal circles from here.
public class CourtBounds : MonoBehaviour {
    [Header("Playable Court (4 corners in order around the court)")]
    public Transform[] courtBounds = new Transform[4];

    [Header("Centre Third")]
    public Transform[] centreThird = new Transform[4];

    [Header("Red Thirds (Defensive side for Red team)")]
    public Transform[] redGoalThird = new Transform[4];
    public Transform[] redWingThird = new Transform[4];
    public Transform redGoalCentre;

    [Header("Green Thirds (Defensive side for Green team)")]
    public Transform[] greenGoalThird = new Transform[4];
    public Transform[] greenWingThird = new Transform[4];
    public Transform greenGoalCentre;

    [Header("Goal Circle")]
    public float goalCircleRadius = 4.9f;

    // Half the length and width of the playable court, from its corners
    public float HalfLength { get; private set; }
    public float HalfWidth { get; private set; }

    void Awake() {
        CheckOrder("Playable court", courtBounds);
        CheckOrder("Centre third", centreThird);
        CheckOrder("Red goal third", redGoalThird);
        CheckOrder("Red wing third", redWingThird);
        CheckOrder("Green goal third", greenGoalThird);
        CheckOrder("Green wing third", greenWingThird);

        float maxX = 0f;
        float maxZ = 0f;
        foreach (var corner in courtBounds) {
            if (corner == null) continue;
            maxX = Mathf.Max(maxX, Mathf.Abs(corner.position.x));
            maxZ = Mathf.Max(maxZ, Mathf.Abs(corner.position.z));
        }
        HalfLength = maxX;
        HalfWidth = maxZ;
    }

    /* =====================================================
       PUBLIC API
       ===================================================== */

    // The centre third, between the two transverse lines (it holds the centre circle)
    public bool IsInCentreThird(Vector3 position) {
        return IsPointInQuad(position, centreThird);
    }

    public bool IsOnCourt(Vector3 position) {
        return IsPointInQuad(position, courtBounds);
    }

    // Returns true if the position is NOT allowed for this position/side
    public bool IsOffside(Vector3 position, CourtPosition courtPosition, CourtSide courtSide) {
        bool onCourt = IsOnCourt(position);
        if (!onCourt) {
            return true; // Off court = offside
        }

        // Wing players never stand in a goal circle (rulebook areas 2-3 and 3-4 only)
        if (courtPosition == CourtPosition.Wing_Attack || courtPosition == CourtPosition.Wing_Defence) {
            if (IsInsideGoalCircle(CourtSide.Red, position) || IsInsideGoalCircle(CourtSide.Green, position)) return true;
        }

        // No athlete can be within 1 unit of either goal centre
        bool tooCloseToGoal = IsTooCloseToGoalCentre(position);
        if (tooCloseToGoal) {
            return true;
        }

        switch (courtPosition) {
            // CENTRE: Can go in all thirds EXCEPT goal circles
            case CourtPosition.Centre:
                // Centre can be in any third but NOT in goal circles
                bool inRedCircle = IsInsideGoalCircle(CourtSide.Red, position);
                bool inGreenCircle = IsInsideGoalCircle(CourtSide.Green, position);
                return inRedCircle || inGreenCircle;

            // GOAL SHOOTER: Only in attacking goal third (must stay in goal circle for shooting)
            case CourtPosition.Goal_Shooter:
                if (courtSide == CourtSide.Red) {
                    bool inAttackZone = IsPointInQuad(position, greenGoalThird);
                    return !inAttackZone; // Red attacks green side
                }
                else {
                    bool inAttackZone = IsPointInQuad(position, redGoalThird);
                    return !inAttackZone; // Green attacks red side
                }

            // GOAL ATTACK: Attacking goal third + centre third
            case CourtPosition.Goal_Attack:
                if (courtSide == CourtSide.Red) {
                    return !(IsPointInQuad(position, centreThird) ||
                            IsPointInQuad(position, greenGoalThird));
                }
                else {
                    return !(IsPointInQuad(position, centreThird) ||
                            IsPointInQuad(position, redGoalThird));
                }

            // WING ATTACK: Centre third + attacking third (but NOT goal circle)
            case CourtPosition.Wing_Attack:
                if (courtSide == CourtSide.Red) {
                    bool inAllowedZone = IsPointInQuad(position, centreThird) ||
                                        IsPointInQuad(position, greenWingThird) ||
                                        (IsPointInQuad(position, greenGoalThird) &&
                                         !IsInsideGoalCircle(CourtSide.Green, position));
                    return !inAllowedZone;
                }
                else {
                    bool inAllowedZone = IsPointInQuad(position, centreThird) ||
                                        IsPointInQuad(position, redWingThird) ||
                                        (IsPointInQuad(position, redGoalThird) &&
                                         !IsInsideGoalCircle(CourtSide.Red, position));
                    return !inAllowedZone;
                }

            // WING DEFENCE: Centre third + defensive third (but NOT goal circle)
            case CourtPosition.Wing_Defence:
                if (courtSide == CourtSide.Red) {
                    bool inAllowedZone = IsPointInQuad(position, centreThird) ||
                                        IsPointInQuad(position, redWingThird) ||
                                        (IsPointInQuad(position, redGoalThird) &&
                                         !IsInsideGoalCircle(CourtSide.Red, position));
                    return !inAllowedZone;
                }
                else {
                    bool inAllowedZone = IsPointInQuad(position, centreThird) ||
                                        IsPointInQuad(position, greenWingThird) ||
                                        (IsPointInQuad(position, greenGoalThird) &&
                                         !IsInsideGoalCircle(CourtSide.Green, position));
                    return !inAllowedZone;
                }

            // GOAL DEFENCE: Defensive goal third + centre third
            case CourtPosition.Goal_Defence:
                if (courtSide == CourtSide.Red) {
                    return !(IsPointInQuad(position, centreThird) ||
                            IsPointInQuad(position, redGoalThird));
                }
                else {
                    return !(IsPointInQuad(position, centreThird) ||
                            IsPointInQuad(position, greenGoalThird));
                }

            // GOAL KEEPER: Only in defensive goal third
            case CourtPosition.Goal_Keeper:
                if (courtSide == CourtSide.Red) {
                    return !IsPointInQuad(position, redGoalThird);
                }
                else {
                    return !IsPointInQuad(position, greenGoalThird);
                }

            default:
                return false;
        }
    }

    // Get which court third a position is in
    public CourtThirds GetCurrentThird(Vector3 position) {
        if (IsPointInQuad(position, centreThird)) {
            return CourtThirds.Centre;
        }
        else if (IsPointInQuad(position, redGoalThird)) {
            // Check if it's in the goal circle area
            if (Vector3.Distance(position, redGoalCentre.position) <= goalCircleRadius) {
                return CourtThirds.RedGoalCentre;
            }
            return CourtThirds.RedGoalThird;
        }
        else if (IsPointInQuad(position, greenGoalThird)) {
            // Check if it's in the goal circle area
            if (Vector3.Distance(position, greenGoalCentre.position) <= goalCircleRadius) {
                return CourtThirds.GreenGoalCentre;
            }
            return CourtThirds.GreenGoalThird;
        }

        // Default to centre if not in any specific third
        return CourtThirds.Centre;
    }

    // Get a random valid position for a court position
    public Vector3 GetRandomValidPosition(CourtPosition courtPosition, CourtSide courtSide) {
        Transform[] validZone = null;

        switch (courtPosition) {
            case CourtPosition.Centre:
                validZone = centreThird;
                break;
            case CourtPosition.Goal_Shooter:
                validZone = courtSide == CourtSide.Red ? greenGoalThird : redGoalThird;
                break;
            case CourtPosition.Goal_Attack:
                validZone = courtSide == CourtSide.Red ? greenGoalThird : redGoalThird;
                break;
            case CourtPosition.Wing_Attack:
                validZone = courtSide == CourtSide.Red ? greenWingThird : redWingThird;
                break;
            case CourtPosition.Wing_Defence:
                validZone = courtSide == CourtSide.Red ? redWingThird : greenWingThird;
                break;
            case CourtPosition.Goal_Defence:
                validZone = courtSide == CourtSide.Red ? redGoalThird : greenGoalThird;
                break;
            case CourtPosition.Goal_Keeper:
                validZone = courtSide == CourtSide.Red ? redGoalThird : greenGoalThird;
                break;
        }

        if (validZone != null && validZone.Length == 4) {
            Vector3 p0 = validZone[0].position;
            Vector3 p2 = validZone[2].position;
            return new Vector3(
                Random.Range(Mathf.Min(p0.x, p2.x), Mathf.Max(p0.x, p2.x)),
                0f,
                Random.Range(Mathf.Min(p0.z, p2.z), Mathf.Max(p0.z, p2.z))
            );
        }

        return Vector3.zero;
    }

    /* =====================================================
       ZONE QUERIES
       ===================================================== */

    public bool IsTooCloseToGoalCentre(Vector3 position) {
        Vector3 p = Flatten(position);

        if (redGoalCentre != null) {
            if (Vector3.Distance(p, Flatten(redGoalCentre.position)) < 1f)
                return true;
        }
        if (greenGoalCentre != null) {
            if (Vector3.Distance(p, Flatten(greenGoalCentre.position)) < 1f)
                return true;
        }
        return false;
    }

    public bool IsInsideGoalCircle(CourtSide side, Vector3 position) {
        Transform centre = side == CourtSide.Red ? redGoalCentre : greenGoalCentre;
        if (centre == null) return false;

        Vector3 p = Flatten(position);
        Vector3 c = Flatten(centre.position);

        return Vector3.Distance(p, c) <= goalCircleRadius;
    }

    // Netball: a shot is only legal from inside the goal circle of the goal being attacked
    public bool IsInShootingCircle(Vector3 position, CourtSide shooterSide) {
        CourtSide attackedGoal = shooterSide == CourtSide.Red ? CourtSide.Green : CourtSide.Red;
        return IsInsideGoalCircle(attackedGoal, position);
    }

    /* =====================================================
       GEOMETRY
       ===================================================== */

    bool IsPointInQuad(Vector3 p, Transform[] q) {
        if (q == null || q.Length != 4) return false;

        // Check for null transforms
        for (int i = 0; i < 4; i++) {
            if (q[i] == null) return false;
        }

        Vector3 pF = Flatten(p);
        Vector3 a = Flatten(q[0].position);
        Vector3 b = Flatten(q[1].position);
        Vector3 c = Flatten(q[2].position);
        Vector3 d = Flatten(q[3].position);

        // Split quad into two triangles and check both
        return PointInTriangle(pF, a, b, c) || PointInTriangle(pF, a, c, d);
    }

    bool PointInTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c) {
        Vector3 v0 = c - a;
        Vector3 v1 = b - a;
        Vector3 v2 = p - a;

        float dot00 = Vector3.Dot(v0, v0);
        float dot01 = Vector3.Dot(v0, v1);
        float dot02 = Vector3.Dot(v0, v2);
        float dot11 = Vector3.Dot(v1, v1);
        float dot12 = Vector3.Dot(v1, v2);

        float denom = (dot00 * dot11 - dot01 * dot01);
        if (Mathf.Abs(denom) < 0.0001f) return false; // Degenerate triangle

        float invDenom = 1f / denom;
        float u = (dot11 * dot02 - dot01 * dot12) * invDenom;
        float v = (dot00 * dot12 - dot01 * dot02) * invDenom;

        return (u >= -0.01f) && (v >= -0.01f) && ((u + v) <= 1.01f); // Small tolerance for edge cases
    }

    static Vector3 Flatten(Vector3 v) {
        return new Vector3(v.x, 0f, v.z);
    }

    // Warns when the corners of a quad are not in order around it. A bow-tie turns both ways, and the zone tests then have gaps.
    static void CheckOrder(string label, Transform[] quad) {
        if (quad == null || quad.Length != 4) {
            Debug.LogWarning($"[CourtBounds] {label} needs four corners");
            return;
        }
        foreach (var corner in quad) {
            if (corner == null) {
                Debug.LogWarning($"[CourtBounds] {label} has an empty corner");
                return;
            }
        }

        float firstTurn = 0f;
        for (int i = 0; i < 4; i++) {
            Vector3 a = Flatten(quad[i].position);
            Vector3 b = Flatten(quad[(i + 1) % 4].position);
            Vector3 c = Flatten(quad[(i + 2) % 4].position);
            float turn = (b.x - a.x) * (c.z - b.z) - (b.z - a.z) * (c.x - b.x);
            if (Mathf.Abs(turn) < 0.0001f) continue;

            if (firstTurn == 0f) {
                firstTurn = Mathf.Sign(turn);
            }
            else if (Mathf.Sign(turn) != firstTurn) {
                Debug.LogWarning($"[CourtBounds] {label} corners are out of order (they cross over). List them around the quad, each one next to the one before.");
                return;
            }
        }
    }

    /* =====================================================
       GIZMOS
       ===================================================== */

    void OnDrawGizmos() {
        // Draw goal circles
        if (redGoalCentre) {
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(redGoalCentre.position, goalCircleRadius);
        }

        if (greenGoalCentre) {
            Gizmos.color = Color.green;
            Gizmos.DrawWireSphere(greenGoalCentre.position, goalCircleRadius);
        }

        // Draw thirds
        Gizmos.color = Color.yellow;
        DrawQuadGizmo(centreThird);

        Gizmos.color = new Color(1f, 0.5f, 0.5f);
        DrawQuadGizmo(redGoalThird);
        DrawQuadGizmo(redWingThird);

        Gizmos.color = new Color(0.5f, 1f, 0.5f);
        DrawQuadGizmo(greenGoalThird);
        DrawQuadGizmo(greenWingThird);
    }

    void DrawQuadGizmo(Transform[] quad) {
        if (quad == null || quad.Length != 4) return;
        for (int i = 0; i < 4; i++) {
            if (quad[i] != null && quad[(i + 1) % 4] != null) {
                Gizmos.DrawLine(quad[i].position, quad[(i + 1) % 4].position);
            }
        }
    }
}

// The zones the rules use. (Carried over from the v1 AthleteTeam.cs.)
public enum CourtPosition {
    None,
    Centre,
    Goal_Keeper,
    Goal_Defence,
    Wing_Defence,
    Wing_Attack,
    Goal_Attack,
    Goal_Shooter,
}

public enum CourtSide {
    None,
    Red,
    Green,
    Referee,
}

public enum CourtThirds {
    Centre,
    RedGoalThird,
    GreenGoalThird,
    RedGoalCentre,
    GreenGoalCentre,
}
