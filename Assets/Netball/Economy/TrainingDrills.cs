using System;
using System.Collections.Generic;

// The netball drills in the Training scene, one for each trainable stat (see Docs/Training.md). These are the rules and the
// scoring only. The Training scene moves the athlete and the ball and reports each rep's result here.
// Speed and agility each have two drills; the athlete's last choice for a stat is remembered (TrainingGround).
public enum DrillKind { Shooting, Footwork, DriveAndLead, HighBall, Triangle, ReadThePass }

public static class Drills {
    public const float RingRadius = 0.2f;          // a shot that lands this close to the ring's centre goes in
    public const float HoldLimit = 3f;             // the three-second rule
    public const float FootworkSlack = 0.25f;      // metres the landing foot may shift before it's a footwork fault
    public const float JumpWindow = 0.35f;         // seconds either side of the ball's peak that still give a catch

    public static DrillKind For(TrainableStat stat) {
        switch (stat) {
            case TrainableStat.Accuracy: return DrillKind.Shooting;
            case TrainableStat.Agility: return DrillKind.Footwork;
            case TrainableStat.Speed: return DrillKind.DriveAndLead;
            default: return DrillKind.HighBall;
        }
    }

    // Every drill that trains a stat, the default first
    public static DrillKind[] Options(TrainableStat stat) {
        switch (stat) {
            case TrainableStat.Speed: return new[] { DrillKind.DriveAndLead, DrillKind.Triangle };
            case TrainableStat.Agility: return new[] { DrillKind.Footwork, DrillKind.ReadThePass };
            default: return new[] { For(stat) };
        }
    }

    public static TrainableStat StatFor(DrillKind kind) {
        switch (kind) {
            case DrillKind.Shooting: return TrainableStat.Accuracy;
            case DrillKind.Footwork:
            case DrillKind.ReadThePass: return TrainableStat.Agility;
            case DrillKind.DriveAndLead:
            case DrillKind.Triangle: return TrainableStat.Speed;
            default: return TrainableStat.Jump;
        }
    }

    public static int Reps(DrillKind kind) {
        return kind == DrillKind.Shooting ? 10 : 8;
    }

    public static string Name(DrillKind kind) {
        switch (kind) {
            case DrillKind.Shooting: return "SHOOTING PRACTICE";
            case DrillKind.Footwork: return "CATCH, LAND, PIVOT, PASS";
            case DrillKind.DriveAndLead: return "DRIVE AND LEAD";
            case DrillKind.Triangle: return "TRIANGLE DRILL";
            case DrillKind.ReadThePass: return "READ THE PASS";
            default: return "HIGH BALL";
        }
    }

    public static string HowTo(DrillKind kind) {
        switch (kind) {
            case DrillKind.Shooting: return "SHOOT WHEN THE MARKER IS IN THE MIDDLE. 2 SHOTS FROM EACH SPOT.";
            case DrillKind.Footwork: return "CATCH, KEEP YOUR LANDING FOOT, AND PASS TO THE LIT CONE WITHIN 3 SECONDS.";
            case DrillKind.DriveAndLead: return "SPRINT TO THE LIT CONE AND TAKE THE PASS BEFORE IT LANDS.";
            case DrillKind.Triangle: return "WHEN WA HAS THE BALL, DRIVE TO THE LIT CONE. CATCH, THEN PASS TO GS WITHIN 3 SECONDS.";
            case DrillKind.ReadThePass: return "WATCH THE BALL. MOVE AS IT LEAVES THE FEEDER'S HANDS, THEN INTERCEPT IN ITS PATH.";
            default: return "PRESS CATCH TO JUMP AT THE TOP OF THE BALL'S FLIGHT.";
        }
    }

    // Shooting: how far from the ring's centre the ball lands. meter is the release timing, -1 to 1 (0 is perfect). Longer
    // shots spread more, and a more accurate athlete spreads less.
    public static float ShotError(float meter, float distance, float accuracy) {
        float spread = 0.15f + 0.12f * Math.Max(0f, distance);
        return Math.Abs(meter) * spread / Math.Max(0.5f, accuracy);
    }

    public static bool ShotScores(float error) {
        return error <= RingRadius;
    }

    // Footwork: a clean rep keeps the landing foot, passes inside 3 seconds and finds the lit cone
    public static float FootworkRep(float footMoved, float holdSeconds, bool onTarget) {
        if (footMoved > FootworkSlack) return 0f;
        bool inTime = holdSeconds <= HoldLimit;
        if (inTime && onTarget) return 1f;
        if (inTime || onTarget) return 0.5f;
        return 0f;
    }

    // Drive and lead: margin is the seconds between arriving at the cone and the ball landing there. Arriving half a second
    // early scores 1. Arriving as it lands scores 0.5. Late is a dropped ball.
    public static float DriveRep(float margin) {
        if (margin < 0f) return 0f;
        return Math.Min(1f, 0.5f + margin);
    }

    // Triangle: half for the lead (as drive and lead), half for a clean pass on to the shooter (landing foot kept, inside
    // 3 seconds). A dropped lead scores 0
    public static float TriangleRep(float leadScore, float footMoved, float holdSeconds) {
        if (leadScore <= 0f) return 0f;
        bool clean = footMoved <= FootworkSlack && holdSeconds <= HoldLimit;
        return 0.5f * leadScore + (clean ? 0.5f : 0f);
    }

    // Read the pass: how far the ball was from the defender's hands when CATCH was pressed. In reach is an interception,
    // a little further is a touch. Moving before the ball leaves the feeder's hands gets a lob over the top instead
    public const float TouchSlack = 0.5f;
    public static float InterceptRep(float handDistance, float reach) {
        if (handDistance <= reach) return 1f;
        if (handDistance <= reach + TouchSlack) return 0.5f;
        return 0f;
    }

    // High ball: how far the jump was from the ball's peak, in seconds
    public static float HighBallRep(float timingError) {
        return Math.Max(0f, 1f - Math.Abs(timingError) / JumpWindow);
    }
}

// One run of a drill: the rep results so far, and the session score at the end
public class DrillRun {
    public DrillKind Kind { get; private set; }
    public int Reps { get; private set; }
    readonly List<float> results = new List<float>();

    public DrillRun(DrillKind kind) {
        Kind = kind;
        Reps = Drills.Reps(kind);
    }

    public int Done { get { return results.Count; } }
    public bool Finished { get { return results.Count >= Reps; } }

    public void Record(float repScore) {
        if (Finished) return;
        results.Add(Math.Max(0f, Math.Min(1f, repScore)));
    }

    // The session score, 0 to 1. Reps not done count as 0.
    public float Score {
        get {
            float total = 0f;
            foreach (float r in results) total += r;
            return total / Reps;
        }
    }
}
