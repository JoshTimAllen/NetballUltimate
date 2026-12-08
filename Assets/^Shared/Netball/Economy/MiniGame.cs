using System;

public enum Direction { Left, Right, Up, Down }

// The four training mini-games. Each round has a fixed time, set by a seed, and the player's presses are judged against it.
// The score is 0 to 1 and turns into training points through Training.PointsForScore. The rules don't touch the screen or the
// clock: the Unity side moves time forward with Update and passes the player's input in, so the rules can be tested.
//   Speed:     tap on the beat. 24 beats. Presses off the beat or a second press on one beat count as misses.
//   Agility:   answer each prompt with its direction. 20 prompts. A wrong direction or a press with no prompt is a miss.
//   Accuracy:  aim at each target and fire inside its window. 12 targets. Score is how close the aim was.
//   Jump:      press at the top of the swing. 8 attempts. Score is how close the press was to the top.
public class MiniGame {
    const float Lead = 1f;                       // seconds before the first round

    const int SpeedRounds = 24;
    const float SpeedInterval = 0.75f;
    const float SpeedWindow = 0.12f;             // either side of the beat

    const int AgilityRounds = 20;
    const float AgilityInterval = 1.3f;
    const float AgilityWindow = 1.1f;

    const int AccuracyRounds = 12;
    const float AccuracyInterval = 1.5f;
    const float AccuracyWindow = 1.2f;
    const float AccuracyRadius = 0.35f;          // aim this far (in field units) from the target scores nothing

    const int JumpRounds = 8;
    const float JumpInterval = 1.6f;
    const float JumpWindow = 1.5f;
    public const float JumpPeriod = 1.2f;        // seconds for one swing of the bar

    public TrainableStat Stat { get; private set; }
    public int Rounds { get; private set; }
    public float Elapsed { get; private set; }
    public float Duration { get; private set; }
    public bool Finished { get; private set; }
    public float Score { get; private set; }     // valid once Finished
    public int Hits { get; private set; }
    public int Misses { get; private set; }
    public float AimX { get; private set; }      // field units, -1 to 1
    public float AimY { get; private set; }

    readonly Direction[] prompts;
    readonly float[] targetX;
    readonly float[] targetY;
    readonly bool[] judged;
    readonly float[] roundScore;

    public MiniGame(TrainableStat stat, int seed) {
        Stat = stat;
        Rounds = RoundsFor(stat);
        var rng = new Random(seed);
        prompts = new Direction[Rounds];
        targetX = new float[Rounds];
        targetY = new float[Rounds];
        judged = new bool[Rounds];
        roundScore = new float[Rounds];
        for (int i = 0; i < Rounds; i++) {
            prompts[i] = (Direction)rng.Next(4);
            targetX[i] = (float)(rng.NextDouble() * 1.6 - 0.8);
            targetY[i] = (float)(rng.NextDouble() * 1.6 - 0.8);
        }
        Duration = Lead + (Rounds - 1) * Interval(stat) + WindowLength(stat) + 0.5f;
    }

    public static int RoundsFor(TrainableStat stat) {
        switch (stat) {
            case TrainableStat.Speed: return SpeedRounds;
            case TrainableStat.Agility: return AgilityRounds;
            case TrainableStat.Accuracy: return AccuracyRounds;
            default: return JumpRounds;
        }
    }

    static float Interval(TrainableStat stat) {
        switch (stat) {
            case TrainableStat.Speed: return SpeedInterval;
            case TrainableStat.Agility: return AgilityInterval;
            case TrainableStat.Accuracy: return AccuracyInterval;
            default: return JumpInterval;
        }
    }

    static float WindowLength(TrainableStat stat) {
        switch (stat) {
            case TrainableStat.Speed: return 2f * SpeedWindow;
            case TrainableStat.Agility: return AgilityWindow;
            case TrainableStat.Accuracy: return AccuracyWindow;
            default: return JumpWindow;
        }
    }

    // When round i is due: the beat, the prompt, the target appearing, or the jump attempt starting
    public float RoundTime(int i) {
        return Lead + i * Interval(Stat);
    }

    // The window in which a press counts for round i
    public float WindowOpen(int i) {
        return RoundTime(i) - (Stat == TrainableStat.Speed ? SpeedWindow : 0f);
    }

    public float WindowClose(int i) {
        return WindowOpen(i) + WindowLength(Stat);
    }

    public Direction PromptFor(int i) {
        return prompts[i];
    }

    public float TargetX(int i) {
        return targetX[i];
    }

    public float TargetY(int i) {
        return targetY[i];
    }

    // Moves the round on by dt seconds. The round is scored once the time runs out.
    public void Update(float dt) {
        if (Finished) return;
        Elapsed += dt;
        if (Elapsed >= Duration) {
            Elapsed = Duration;
            Finished = true;
            Score = Compute();
        }
    }

    // The round whose window is open right now, or -1
    public int ActiveRound() {
        if (Finished) return -1;
        for (int i = 0; i < Rounds; i++) {
            if (Elapsed < WindowOpen(i)) break;
            if (Elapsed < WindowClose(i)) return i;
        }
        return -1;
    }

    // Share of the current window that has gone by, 0 to 1, or 0 when no window is open
    public float WindowProgress() {
        int i = ActiveRound();
        if (i < 0) return 0f;
        return (Elapsed - WindowOpen(i)) / WindowLength(Stat);
    }

    // Speed and jump: a tap
    public void Press() {
        if (Stat != TrainableStat.Speed && Stat != TrainableStat.Jump) return;
        int i = ActiveRound();
        if (i < 0 || judged[i]) {
            Misses++;
            return;
        }
        judged[i] = true;
        if (Stat == TrainableStat.Speed) {
            Hits++;
            roundScore[i] = 1f;
            return;
        }
        // Jump: the bar swings once per JumpPeriod, and the top is halfway through the swing
        float phase = ((Elapsed - WindowOpen(i)) / JumpPeriod) % 1f;
        float error = Math.Abs(phase - 0.5f);
        roundScore[i] = Clamp01(1f - error * 4f);
        Hits++;
    }

    // Agility: the direction the player pressed
    public void Answer(Direction direction) {
        if (Stat != TrainableStat.Agility) return;
        int i = ActiveRound();
        if (i < 0 || judged[i]) {
            Misses++;
            return;
        }
        judged[i] = true;
        if (direction == prompts[i]) {
            Hits++;
            roundScore[i] = 1f;
        }
        else {
            Misses++;
        }
    }

    // Accuracy: where the aim is now
    public void Aim(float x, float y) {
        AimX = Math.Max(-1f, Math.Min(1f, x));
        AimY = Math.Max(-1f, Math.Min(1f, y));
    }

    // Accuracy: fire at the current target
    public void Fire() {
        if (Stat != TrainableStat.Accuracy) return;
        int i = ActiveRound();
        if (i < 0 || judged[i]) {
            Misses++;
            return;
        }
        judged[i] = true;
        float dx = AimX - targetX[i];
        float dy = AimY - targetY[i];
        float distance = (float)Math.Sqrt(dx * dx + dy * dy);
        roundScore[i] = Clamp01(1f - distance / AccuracyRadius);
        Hits++;
    }

    float Compute() {
        if (Stat == TrainableStat.Speed || Stat == TrainableStat.Agility) {
            return Clamp01((Hits - 0.5f * Misses) / Rounds);
        }
        float total = 0f;
        for (int i = 0; i < Rounds; i++) total += roundScore[i];
        return Clamp01(total / Rounds);
    }

    static float Clamp01(float v) {
        return Math.Max(0f, Math.Min(1f, v));
    }
}
