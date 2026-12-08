using System;

// The stats a person can train with mini-games: speed, agility, accuracy and jump. Height and reach are biological.
// They are set by dice (see Athletes.cs) and can't be trained.
public enum TrainableStat { Speed, Agility, Accuracy, Jump }

// Training rules: what a level costs, how many training points (TP) it needs, and what a level adds. Pure rules, so the
// simulation can use them too. Coins and TP both gate a level: TP come from mini-game sessions, coins pay for the level.
public static class Training {
    public const int StatCount = 4;

    public static readonly string[] Names = { "SPEED", "AGILITY", "ACCURACY", "JUMP" };

    // Coins to go from `level` to level + 1. Each level costs TrainingCostGrowth times the last one, and every season
    // raises all prices by TrainingPriceRisePerSeason, so coins that pile up always have something to buy.
    public static int CoinCost(int level, int season = 0) {
        double price = EconomyTuning.TrainingBaseCost * Math.Pow(EconomyTuning.TrainingCostGrowth, level)
            * (1.0 + EconomyTuning.TrainingPriceRisePerSeason * season);
        return (int)Math.Round(price);
    }

    // Gems to buy the same level. Gems convert to coins at CoinsPerGem, with a premium on top, so coins are always the cheaper way.
    public static int GemCost(int level, int season = 0) {
        return (int)Math.Ceiling(CoinCost(level, season) * EconomyTuning.GemPriceOverCoins / EconomyTuning.CoinsPerGem);
    }

    // Training points needed to reach level + 1. Points carry over, so none are wasted when a level is bought.
    public static int PointsToNext(int level) {
        return (int)Math.Round(EconomyTuning.TrainingPointsBase * Math.Pow(EconomyTuning.TrainingPointsGrowth, level));
    }

    // Points for a mini-game session. The score is 0 to 1; a poor run still pays the minimum.
    public static int PointsForScore(float score) {
        float s = Math.Max(0f, Math.Min(1f, score));
        return (int)Math.Round(EconomyTuning.TrainingPointsMin
            + (EconomyTuning.TrainingPointsMax - EconomyTuning.TrainingPointsMin) * s);
    }

    // The attribute after training: its base value, scaled up by a percentage for each level
    public static float Apply(float baseValue, int level) {
        return baseValue * (1f + EconomyTuning.TrainingPercentPerLevel * level);
    }

    // The effect of a level for the menu, e.g. "+9%"
    public static string EffectText(int level) {
        return "+" + Math.Round(EconomyTuning.TrainingPercentPerLevel * level * 100f) + "%";
    }
}
