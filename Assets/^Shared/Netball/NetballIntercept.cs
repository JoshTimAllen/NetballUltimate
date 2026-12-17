using UnityEngine;

// The kinds of interception an athlete can attempt with the CATCH button.
public enum InterceptType { None, Regular, Low, Jump, Stretch }

// Works out the best interception an athlete can make for a ball at a given point. The best one is the kind with the
// highest chance, which depends on where the ball is, how close it is, and the athlete's attributes.
//   Regular: the ball is within arm's reach at a height the athlete can take standing.
//   Low: the ball is near the floor, taken by diving or scooping.
//   Jump: the ball is above standing reach but within reach once the athlete jumps.
//   Stretch: the ball is just beyond arm's reach, and the athlete reaches out for it.
public static class NetballIntercept {
    public struct Plan {
        public InterceptType type;
        public float chance;   // how good the chance looks, for the AI's read of a pass and for choosing who goes
        public bool clean;     // the ball is inside this athlete's clean reach: a person's CATCH takes it, no dice
    }

    // How far into a reach a ball can be and still be taken cleanly: the reach factor (closer is better) times the stat
    // has to be at least this. A good stat stretches the clean reach to the whole range, a poor one shrinks it.
    // Dec 2026: 0.5, down from 0.62, so a person's CATCH takes almost any ball within reach (Josh: make defending easier)
    const float CleanAt = 0.5f;

    public static Plan Best(NetballPlayer p, Vector3 ball) {
        var best = new Plan { type = InterceptType.None, chance = 0f };
        float d = NetballRules.Flat(p.Position, ball);
        float h = ball.y;
        float standReach = p.StandReach;
        float jumpReach = standReach + p.Jump * 1.5f;   // a jump reaches as high as a shot can be blocked

        if (h >= 0.4f && h <= standReach && d <= p.Reach) {
            Offer(ref best, InterceptType.Regular, 0.9f, DistanceFactor(d, p.Reach) * Scale(p.Height, 1.78f));
        }

        if (h < 0.45f && d <= p.Reach + 0.3f) {
            Offer(ref best, InterceptType.Low, 0.7f, DistanceFactor(d, p.Reach + 0.3f) * Scale(p.Speed, 1f));
        }

        if (h > standReach && h <= jumpReach && d <= p.Reach + 0.5f) {
            Offer(ref best, InterceptType.Jump, 0.7f, DistanceFactor(d, p.Reach + 0.5f) * Scale(p.Jump, 0.4f));
        }

        if (h >= 0.4f && h <= standReach && d > p.Reach && d <= p.Reach + 0.6f) {
            Offer(ref best, InterceptType.Stretch, 0.45f, DistanceFactor(d, p.Reach + 0.6f) * Scale(p.Reach, 0.9f));
        }

        return best;
    }

    // A clean take beats any that isn't; between two the same, the better chance
    static void Offer(ref Plan best, InterceptType type, float baseChance, float factor) {
        float chance = Mathf.Clamp01(baseChance * factor);
        bool clean = factor >= CleanAt;
        if ((clean && !best.clean) || (clean == best.clean && chance > best.chance)) {
            best.type = type;
            best.chance = chance;
            best.clean = clean;
        }
    }

    // Closer is easier: the full chance at the athlete's side, lower at the edge of the range
    static float DistanceFactor(float d, float max) {
        return Mathf.Lerp(1f, 0.6f, Mathf.Clamp01(d / max));
    }

    // An attribute above its typical value helps, and below it hurts. Kept between 0.8 and 1.2.
    static float Scale(float value, float typical) {
        return Mathf.Clamp(value / typical, 0.8f, 1.2f);
    }

    public static string Name(InterceptType type) {
        switch (type) {
            case InterceptType.Regular: return "REGULAR INTERCEPT";
            case InterceptType.Low: return "LOW INTERCEPT";
            case InterceptType.Jump: return "JUMP INTERCEPT";
            case InterceptType.Stretch: return "STRETCH INTERCEPT";
        }
        return "INTERCEPT";
    }
}
