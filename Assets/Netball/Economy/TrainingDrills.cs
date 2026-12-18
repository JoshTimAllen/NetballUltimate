using System;
using System.Collections.Generic;

// The netball drills in the Training scene, one for each trainable stat (see Docs/Training.md). These are the rules and the
// scoring only. The Training scene moves the athlete and the ball and reports each rep's result here.
// Speed and agility each have two drills; the athlete's last choice for a stat is remembered (TrainingGround).
public enum DrillKind { Shooting, Footwork, DriveAndLead, HighBall, Triangle, ReadThePass }

public static class Drills {
    public const float RingRadius = 0.2f;          // a shot that lands this close to the ring's centre goes in
    public const float HoldLimit = 3f;             // the three-second rule
    public const float QuickPass = 1.4f;           // a pass away this soon after the catch scores full marks
    public const float JumpWindow = 0.35f;         // seconds either side of the ball's peak that still give a catch
    public const float JumpPerfect = 0.08f;        // and this close to it is a perfect take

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
            case DrillKind.Shooting: return "PUSH THE STICK LEFT OR RIGHT TO LINE UP THE SHOT. THE AIM SWAYS: PRESS SHOOT WHEN IT POINTS AT THE RING.";
            case DrillKind.Footwork: return "MOVE TO THE RING TO CATCH. TURN ONCE TO THE TEAMMATE WITH THE ARROW, THEN PASS. MOVE AGAIN AND IT'S A FOUL.";
            case DrillKind.DriveAndLead: return "SPRINT TO THE RING BEFORE THE BALL GETS THERE. THE SOONER YOU ARRIVE, THE BETTER THE SCORE.";
            case DrillKind.Triangle: return "WHEN WA HAS THE BALL, SPRINT TO THE RING. CATCH, THEN PASS TO GS STRAIGHT AWAY.";
            case DrillKind.ReadThePass: return "STAY STILL UNTIL THE PASS IS REALLY ON: THEY SOMETIMES FAKE IT. THEN CUT IT OFF AND PRESS CATCH.";
            default: return "GET UNDER THE BALL, THEN PRESS CATCH AS THE RINGS MEET TO TAKE IT AT THE TOP OF YOUR JUMP.";
        }
    }

    // Shooting: how far the aim sways either side of where it is set, in metres. Longer shots sway more, and a more accurate
    // athlete sways less. As in a match, there are no dice: the shot goes where the line points when SHOOT is pressed
    public static float ShotSway(float distance, float accuracy) {
        return (0.16f + 0.05f * Math.Max(0f, distance)) / Math.Max(0.5f, accuracy);
    }

    public static bool ShotScores(float error) {
        return Math.Abs(error) <= RingRadius;
    }

    // How good a pass after a catch is, by how long the ball was held: full marks when it's quick, 0.6 at the three-second
    // limit, and 0.2 for a held ball
    public static float PassRep(float holdSeconds) {
        if (holdSeconds > HoldLimit) return 0.2f;
        float late = Math.Max(0f, holdSeconds - QuickPass) / (HoldLimit - QuickPass);
        return 1f - 0.4f * late;
    }

    // Footwork: the pass on to the right teammate, by how quick it was. The wrong one is worth a little
    public static float FootworkRep(float holdSeconds, bool onTarget) {
        return onTarget ? PassRep(holdSeconds) : 0.2f;
    }

    // Drive and lead: margin is the seconds between arriving at the ring and the ball landing there. Arriving 0.4 seconds
    // early scores 1. Arriving as it lands scores 0.6. Late is a dropped ball.
    public static float DriveRep(float margin) {
        if (margin < 0f) return 0f;
        return Math.Min(1f, 0.6f + margin);
    }

    // How long the ball gives the athlete to reach a spot: the run at an untrained athlete's top speed, plus a moment to see
    // it and get going, which shrinks as the session goes on. A faster athlete arrives with more to spare
    public static float DriveTime(float metres, float topSpeed, int rep, int reps) {
        float through = reps > 1 ? Math.Min(1f, rep / (float)(reps - 1)) : 0f;
        return metres / topSpeed + 1f - 0.45f * through;
    }

    // Triangle: half for the lead (as drive and lead), half for the pass on to the shooter. A dropped lead scores 0
    public static float TriangleRep(float leadScore, float holdSeconds) {
        if (leadScore <= 0f) return 0f;
        return 0.5f * leadScore + 0.5f * PassRep(holdSeconds);
    }

    // Read the pass: how near the ball came to the defender's hands after CATCH was pressed. In reach is an interception,
    // a little further is a touch. Moving before the pass is on gets a lob over the top instead
    public const float TouchSlack = 0.5f;
    public static float InterceptRep(float handDistance, float reach) {
        if (handDistance <= reach) return 1f;
        if (handDistance <= reach + TouchSlack) return 0.5f;
        return 0f;
    }

    // High ball: how far the jump was from the ball's peak, in seconds. Any catch scores at least 0.3
    public static float HighBallRep(float timingError) {
        float off = Math.Max(0f, Math.Abs(timingError) - JumpPerfect) / (JumpWindow - JumpPerfect);
        return off > 1f ? 0f : 1f - 0.7f * off;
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

    // Good reps in a row: now, and the best of the session
    public const float GoodRep = 0.6f;
    public int Streak { get; private set; }
    public int BestStreak { get; private set; }

    public int Done { get { return results.Count; } }
    public bool Finished { get { return results.Count >= Reps; } }

    public void Record(float repScore) {
        if (Finished) return;
        results.Add(Math.Max(0f, Math.Min(1f, repScore)));
        Streak = repScore >= GoodRep ? Streak + 1 : 0;
        BestStreak = Math.Max(BestStreak, Streak);
    }

    // The average of the reps done so far, for the HUD
    public float SoFar { get { return results.Count > 0 ? Score * Reps / results.Count : 0f; } }

    // The session score, 0 to 1. Reps not done count as 0.
    public float Score {
        get {
            float total = 0f;
            foreach (float r in results) total += r;
            return total / Reps;
        }
    }
}
