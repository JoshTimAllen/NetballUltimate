using System;

// What a finished match is worth to the human player. Built from the final score and the settings, not from the
// simulation's stats, so retuning the match doesn't move the economy.
public struct MatchReport {
    public int goalsFor;
    public int goalsAgainst;
    public int minutes;         // quarters x minutes per quarter
    public int difficulty;      // 0 easy, 1 normal, 2 hard
    public bool friendMatch;    // LAN or direct: a human on each device
}

public struct MatchPayout {
    public int timeCoins;       // minutes on court, after difficulty, new-player and playtime tiers
    public int resultCoins;     // win or draw bonus
    public int goalCoins;       // goal bonus, up to the cap
    public int total;           // what the match is worth before the daily cap
    public int credited;        // what was actually paid, after the daily cap
    public bool capped;         // the daily cap cut the payout
}

public static class MatchRewards {
    // The rate for one minute of play, given how many minutes have been played today before it
    public static float MinuteRate(int minutesBefore) {
        int[] ends = EconomyTuning.PlaytimeTierEnds;
        for (int i = 0; i < ends.Length; i++) {
            if (minutesBefore < ends[i]) return EconomyTuning.PlaytimeTierMultiplier[i];
        }
        return EconomyTuning.PlaytimeTierMultiplier[ends.Length];
    }

    // The sum of minute rates over a match that starts after `minutesBefore` minutes of play today
    public static float TimeFactor(int minutesBefore, int minutes) {
        float sum = 0f;
        for (int m = 0; m < minutes; m++) sum += MinuteRate(minutesBefore + m);
        return sum;
    }

    // The payout before the daily cap. `matchesBefore` is the player's completed matches so far, for the new-player boost.
    public static MatchPayout Calculate(MatchReport report, int minutesPlayedToday, int matchesBefore) {
        int difficulty = Math.Max(0, Math.Min(report.difficulty, EconomyTuning.DifficultyMultiplier.Length - 1));
        float common = EconomyTuning.DifficultyMultiplier[difficulty];
        if (matchesBefore < EconomyTuning.NewPlayerMatches) common *= EconomyTuning.NewPlayerMultiplier;
        if (report.friendMatch) common *= EconomyTuning.FriendMatchMultiplier;

        var payout = new MatchPayout();
        payout.timeCoins = (int)Math.Round(EconomyTuning.CoinsPerMinute * TimeFactor(minutesPlayedToday, report.minutes) * common);

        int resultBase = report.goalsFor > report.goalsAgainst ? EconomyTuning.WinBonus
            : report.goalsFor == report.goalsAgainst ? EconomyTuning.DrawBonus
            : 0;
        int goals = Math.Min(Math.Max(report.goalsFor, 0), EconomyTuning.GoalBonusCap) * EconomyTuning.GoalBonus;

        float bonusRate = common * MinuteRate(minutesPlayedToday);
        payout.resultCoins = (int)Math.Round(resultBase * bonusRate);
        payout.goalCoins = (int)Math.Round(goals * bonusRate);
        payout.total = payout.timeCoins + payout.resultCoins + payout.goalCoins;
        return payout;
    }
}
