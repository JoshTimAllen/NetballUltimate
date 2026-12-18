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
    public int timeCoins;       // minutes on court, after difficulty and the new-player boost
    public int resultCoins;     // win or draw bonus
    public int goalCoins;       // goal bonus
    public int total;           // what the match pays
}

public static class MatchRewards {
    // The payout. `matchesBefore` is the player's completed matches so far, for the new-player boost. Every match pays the same
    // however much has been played that day
    public static MatchPayout Calculate(MatchReport report, int matchesBefore) {
        int difficulty = Math.Max(0, Math.Min(report.difficulty, EconomyTuning.DifficultyMultiplier.Length - 1));
        float common = EconomyTuning.DifficultyMultiplier[difficulty] * EconomyTuning.MatchCoinsMultiplier;
        if (matchesBefore < EconomyTuning.NewPlayerMatches) common *= EconomyTuning.NewPlayerMultiplier;
        if (report.friendMatch) common *= EconomyTuning.FriendMatchMultiplier;

        var payout = new MatchPayout();
        payout.timeCoins = (int)Math.Round(EconomyTuning.CoinsPerMinute * report.minutes * common);

        int resultBase = report.goalsFor > report.goalsAgainst ? EconomyTuning.WinBonus
            : report.goalsFor == report.goalsAgainst ? EconomyTuning.DrawBonus
            : 0;
        int goals = Math.Max(report.goalsFor, 0) * EconomyTuning.GoalBonus;

        payout.resultCoins = (int)Math.Round(resultBase * common);
        payout.goalCoins = (int)Math.Round(goals * common);
        payout.total = payout.timeCoins + payout.resultCoins + payout.goalCoins;
        return payout;
    }
}
