using UnityEngine;

public enum TeamSide { Red, Green }

// The seven netball positions.
// GS goal shooter, GA goal attack, WA wing attack, C centre, WD wing defence, GD goal defence, GK goal keeper.
public enum PlayerRole { GS, GA, WA, C, WD, GD, GK }

// Court geometry and zone rules. Units are metres, origin at the centre spot.
// In the first quarter Red attacks toward -X (the Green hoop) and Green attacks toward +X (the Red hoop). The teams change
// ends after every quarter (rulebook rule 2.2), so in the second and fourth quarters it is the other way round.
// When the Play scene has your court (CourtBounds), the rules read the court size, the zones and the goal circles from
// it. The numbers below are the fallback when there is no court in the scene. The hoops always use HoopDistance.
public static class NetballRules {
    public const float HalfLength = 15.25f;
    public const float HalfWidth = 7.625f;
    public const float ThirdLine = HalfLength / 3f;   // 5.08m: where the thirds start
    public const float CircleRadius = 4.9f;           // goal circle around each hoop
    public const float HoopDistance = 14.9f;          // ring centre from the centre spot (rulebook: ring sits just inside the goal line)
    public const float HoopHeight = 3.05f;            // rulebook: goalpost 3.05 m high
    public const float ChestHeight = 1.2f;
    public const float BallRadius = 0.11f;            // rulebook: 690-710 mm circumference
    public const float SidelineInset = 0.3f;          // throw-ins are taken just inside the line

    public const float ContactSpace = 1f;             // opponents stand this far from a throw-in or free pass
    public const float ObstructionDistance = 0.9f;    // rule 16.1: a defender stays this far from the player with the ball
    public const float MinPassDistance = 0.9f;        // rule 12.1: a pass needs room for a defender to intercept it

    // Your court, from the Play scene. Set when the match is built. Null = use the numbers above.
    public static CourtBounds Court { get; set; }

    // The teams have changed ends (the second and fourth quarters). Red then attacks +X and Green -X
    public static bool EndsSwapped { get; set; }

    // Half the length and width of the playable court
    static float EndLine { get { return Court != null ? Court.HalfLength : HalfLength; } }
    static float SideLine { get { return Court != null ? Court.HalfWidth : HalfWidth; } }

    // Where the sidelines are, along the z axis. A ball beyond this is out of court
    public static float SidelineZ { get { return SideLine; } }

    // Where the goal lines are, along the x axis
    public static float GoalLineX { get { return EndLine; } }

    public static Vector3 CentreSpot { get { return Vector3.zero; } }

    public static float AttackDir(TeamSide side) {
        float dir = side == TeamSide.Red ? -1f : 1f;
        return EndsSwapped ? -dir : dir;
    }

    public static TeamSide Opponent(TeamSide side) { return side == TeamSide.Red ? TeamSide.Green : TeamSide.Red; }

    // The hoop a side attacks
    public static Vector3 Hoop(TeamSide attacking) {
        return new Vector3(AttackDir(attacking) * HoopDistance, HoopHeight, 0f);
    }

    // Team-relative coordinates: x is metres toward the hoop the side attacks, y is lateral
    public static Vector2 ToTeam(TeamSide side, Vector3 p) { return new Vector2(AttackDir(side) * p.x, p.z); }
    public static Vector3 FromTeam(TeamSide side, Vector2 fw) { return new Vector3(AttackDir(side) * fw.x, 0f, fw.y); }

    public static float Flat(Vector3 a, Vector3 b) {
        float dx = a.x - b.x;
        float dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    // The transverse lines split the court into thirds. The centre third is the middle one, with the centre circle in it.
    public static bool InCentreThird(Vector3 p) {
        if (Court != null) return Court.IsInCentreThird(p);
        return Mathf.Abs(p.x) < ThirdLine;
    }

    // Which third a point is in, along the court: -1 the -X goal third, 0 the centre third, 1 the +X goal third
    public static int ThirdOf(Vector3 p) {
        if (InCentreThird(p)) return 0;
        return p.x < 0f ? -1 : 1;
    }

    // The same, for one side: -1 the third they defend, 0 the centre, 1 the third they attack
    public static int TeamThirdOf(TeamSide side, Vector3 p) {
        return ThirdOf(p) * (AttackDir(side) > 0f ? 1 : -1);
    }

    // A pass may not cross both transverse lines, so it can't go from one outer third straight into the other
    public static bool CrossesBothTransverseLines(Vector3 from, Vector3 to) {
        return !InCentreThird(from) && !InCentreThird(to) && Mathf.Sign(from.x) != Mathf.Sign(to.x);
    }

    // Within this many metres of a sideline (either one)
    public static bool NearSideline(Vector3 p, float margin) {
        return Mathf.Abs(p.z) > SideLine - margin;
    }

    public static bool InsideCourt(Vector3 p, float margin = 0f) {
        if (Court != null && margin <= 0f) return Court.IsOnCourt(p);
        return Mathf.Abs(p.x) <= EndLine - margin && Mathf.Abs(p.z) <= SideLine - margin;
    }

    public static Vector3 ClampToCourt(Vector3 p) {
        return new Vector3(
            Mathf.Clamp(p.x, -EndLine + SidelineInset, EndLine - SidelineInset),
            0f,
            Mathf.Clamp(p.z, -SideLine + SidelineInset, SideLine - SidelineInset));
    }

    // Shooting circle of the side's attacked hoop
    public static bool InAttackCircle(TeamSide side, Vector3 p) {
        if (Court != null) return Court.IsInShootingCircle(p, ToCourtSide(side));
        return Flat(p, Hoop(side)) <= CircleRadius;
    }

    // The circle around the hoop this side defends
    public static bool InDefenceCircle(TeamSide side, Vector3 p) {
        if (Court != null) return Court.IsInsideGoalCircle(ToCourtSide(side), p);
        return Flat(p, Hoop(Opponent(side))) <= CircleRadius;
    }

    // Zone rules for each position (standard netball areas). With a court in the scene, the zones are your court's.
    public static bool IsAllowed(PlayerRole role, TeamSide side, Vector3 p) {
        if (Court != null) return !Court.IsOffside(p, CourtPositionOf(role), ToCourtSide(side));

        if (!InsideCourt(p)) return false;

        float f = ToTeam(side, p).x;
        bool attackThird = f >= ThirdLine;
        bool defenceThird = f <= -ThirdLine;
        bool centre = !attackThird && !defenceThird;
        bool attackCircle = InAttackCircle(side, p);
        bool defenceCircle = InDefenceCircle(side, p);

        switch (role) {
            case PlayerRole.GS: return attackThird;
            case PlayerRole.GA: return attackThird || centre;
            case PlayerRole.WA: return (attackThird && !attackCircle) || centre;
            case PlayerRole.C: return !attackCircle && !defenceCircle;
            case PlayerRole.WD: return (defenceThird && !defenceCircle) || centre;
            case PlayerRole.GD: return defenceThird || centre;
            case PlayerRole.GK: return defenceThird;
        }
        return false;
    }

    // The thirds a position may play in, for its own side: -1 the defending third, 0 the centre, 1 the attacking third
    public static bool PlaysInThird(PlayerRole role, int teamThird) {
        switch (role) {
            case PlayerRole.GS: return teamThird == 1;
            case PlayerRole.GA:
            case PlayerRole.WA: return teamThird >= 0;
            case PlayerRole.C: return true;
            case PlayerRole.WD:
            case PlayerRole.GD: return teamThird <= 0;
            case PlayerRole.GK: return teamThird == -1;
        }
        return false;
    }

    // A general home for each position in open play, in team-relative coordinates. The AI moves its players around these
    // as the ball moves (see NetballTeamBrain).
    public static Vector2 Formation(PlayerRole role) {
        switch (role) {
            case PlayerRole.GS: return new Vector2(11.4f, -0.6f);
            case PlayerRole.GA: return new Vector2(7.6f, -2.6f);
            case PlayerRole.WA: return new Vector2(4.5f, 4.0f);
            case PlayerRole.C: return new Vector2(0.5f, 0.6f);
            case PlayerRole.WD: return new Vector2(-4.5f, -4.0f);
            case PlayerRole.GD: return new Vector2(-7.6f, 2.6f);
            case PlayerRole.GK: return new Vector2(-11.4f, 0.6f);
        }
        return Vector2.zero;
    }

    public static Vector3 HomeSpot(TeamSide side, PlayerRole role) {
        return FromTeam(side, Formation(role));
    }

    // Where each player stands for a centre pass ('taking' is the side with the ball). Only the two Centres may be in the
    // centre third before the whistle (rule 8.11), so everyone else waits in their own third and pairs up with the player
    // they mark: each team's goal attack and wing attack just behind the transverse line with their defenders beside them,
    // the shooter near the top of the circle with the keeper goal-side, and the opposing Centre next to the one with the
    // ball (rule 8.9 only asks that they are in the centre third).
    public static Vector3 CentrePassSpot(TeamSide side, PlayerRole role, TeamSide taking) {
        float line = ThirdLine + 0.55f;
        switch (role) {
            case PlayerRole.C:
                return side == taking ? CentreSpot : FromTeam(taking, new Vector2(0.75f, 0.85f));
            case PlayerRole.WA: return FromTeam(side, new Vector2(line, 2.9f));
            case PlayerRole.GA: return FromTeam(side, new Vector2(line, -2.3f));
            case PlayerRole.GS: return FromTeam(side, new Vector2(11.3f, -0.7f));
            // A defender's spot is set in the coordinates of the attacker they mark, a step deeper and to the inside
            case PlayerRole.WD: return FromTeam(Opponent(side), new Vector2(line + 0.2f, 2.9f - 0.95f));
            case PlayerRole.GD: return FromTeam(Opponent(side), new Vector2(line + 0.2f, -2.3f + 0.95f));
            case PlayerRole.GK: return FromTeam(Opponent(side), new Vector2(12.2f, -0.3f));
        }
        return CentreSpot;
    }

    // The line-up before the first centre pass: each team stands in a row along the middle of the court, Red on one side
    // of the centre and Green on the other, facing the side of the court 'towardZ' points to (where the camera is)
    public static Vector3 LineUpSpot(TeamSide side, PlayerRole role, float towardZ) {
        float along = 1.3f + (int)role * 1.05f;
        float x = side == TeamSide.Red ? -along : along;
        return new Vector3(x, 0f, Mathf.Sign(towardZ == 0f ? -1f : towardZ) * 2.2f);
    }

    // The player on the other team who this role marks
    public static PlayerRole MarkingRole(PlayerRole role) {
        switch (role) {
            case PlayerRole.GS: return PlayerRole.GK;
            case PlayerRole.GA: return PlayerRole.GD;
            case PlayerRole.WA: return PlayerRole.WD;
            case PlayerRole.C: return PlayerRole.C;
            case PlayerRole.WD: return PlayerRole.WA;
            case PlayerRole.GD: return PlayerRole.GA;
            case PlayerRole.GK: return PlayerRole.GS;
        }
        return role;
    }

    // The full name of a position, for captions
    public static string RoleName(PlayerRole role) {
        switch (role) {
            case PlayerRole.GS: return "GOAL SHOOTER";
            case PlayerRole.GA: return "GOAL ATTACK";
            case PlayerRole.WA: return "WING ATTACK";
            case PlayerRole.C: return "CENTRE";
            case PlayerRole.WD: return "WING DEFENCE";
            case PlayerRole.GD: return "GOAL DEFENCE";
            case PlayerRole.GK: return "GOAL KEEPER";
        }
        return role.ToString();
    }

    // The target if it is legal for the role. Otherwise the furthest legal point on the way from 'from' to 'to'.
    public static Vector3 ClampToRole(PlayerRole role, TeamSide side, Vector3 from, Vector3 to) {
        to.y = 0f;
        from.y = 0f;
        if (IsAllowed(role, side, to)) return to;
        if (!IsAllowed(role, side, from)) return NearestLegal(role, side, to);

        float lo = 0f;
        float hi = 1f;
        for (int i = 0; i < 10; i++) {
            float mid = (lo + hi) * 0.5f;
            if (IsAllowed(role, side, Vector3.Lerp(from, to, mid))) lo = mid;
            else hi = mid;
        }
        return Vector3.Lerp(from, to, lo);
    }

    // The closest legal point to p for this role
    public static Vector3 NearestLegal(PlayerRole role, TeamSide side, Vector3 p) {
        p.y = 0f;
        if (IsAllowed(role, side, p)) return p;

        for (float r = 0.5f; r <= 12f; r += 0.5f) {
            for (int i = 0; i < 16; i++) {
                float a = i * Mathf.PI * 2f / 16f;
                Vector3 candidate = p + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                if (IsAllowed(role, side, candidate)) return candidate;
            }
        }
        return HomeSpot(side, role);
    }

    static CourtPosition CourtPositionOf(PlayerRole role) {
        switch (role) {
            case PlayerRole.GS: return CourtPosition.Goal_Shooter;
            case PlayerRole.GA: return CourtPosition.Goal_Attack;
            case PlayerRole.WA: return CourtPosition.Wing_Attack;
            case PlayerRole.C: return CourtPosition.Centre;
            case PlayerRole.WD: return CourtPosition.Wing_Defence;
            case PlayerRole.GD: return CourtPosition.Goal_Defence;
            case PlayerRole.GK: return CourtPosition.Goal_Keeper;
        }
        return CourtPosition.None;
    }

    // Your court names its ends by the team that attacks them in the first quarter. After the teams change ends, each
    // team plays the other end's zones
    static CourtSide ToCourtSide(TeamSide side) {
        bool red = (side == TeamSide.Red) != EndsSwapped;
        return red ? CourtSide.Red : CourtSide.Green;
    }
}
