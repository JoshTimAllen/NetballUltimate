using System;

// Every number the economy uses, in one place. Change a number here, then run Netball > Economy > Simulate to see what
// it does to inflation and to how long each kind of player takes. The reasoning behind each value is in Docs/Economy.md.
//
// Income is planned around time on court. Coins per minute are the steady part of pay; wins, draws and goals only add a
// little, so a change in how many goals the match gives out doesn't move the economy much.
public static class EconomyTuning {
    // ----- Starting balance: a new save begins with this many coins, enough for a first few levels and a second athlete -----
    public const int StartingCoins = 6000;

    // ----- Test balance: in the Unity editor the save is topped up to at least this much on load, for trying things out -----
    public const int DefaultCoins = 6000;                 // the starting balance, as before the test top-up
    public const int DefaultGems = 0;                     // gems start at zero

    // ----- Coins from matches (a human seat; AI-only matches pay nothing) -----
    public const int CoinsPerMinute = 25;                 // at NORMAL difficulty
    public const int WinBonus = 60;
    public const int DrawBonus = 25;
    public const int GoalBonus = 5;                       // per goal your team scores...
    public const int GoalBonusCap = 10;                   // ...counting at most this many in one match
    public static readonly float[] DifficultyMultiplier = { 0.8f, 1f, 1.25f };   // EASY, NORMAL, HARD
    public const float FriendMatchMultiplier = 0.5f;      // LAN and direct matches pay half, so two friends can't farm each other
    public const int NewPlayerMatches = 5;                // the first few completed matches pay a little more
    public const float NewPlayerMultiplier = 1.5f;

    // ----- Diminishing returns on time played today -----
    // Minute 0-29 of play each day pays 100%, minute 30-59 pays 60%, 60-119 pays 30%, and anything after pays 10%.
    // The result and goal bonuses use the rate at the start of the match.
    public static readonly int[] PlaytimeTierEnds = { 30, 60, 120 };
    public static readonly float[] PlaytimeTierMultiplier = { 1f, 0.6f, 0.3f, 0.1f };

    // ----- Daily cap: coins from matches and ads together, per local day -----
    public const int DailyCoinCap = 3000;

    // ----- Rewarded ads: optional, offered after a match -----
    public const int AdsPerDay = 3;
    public const float AdMultiplier = 1.0f;               // an ad adds this share of the match's coins again (1.0 = +100%)
    public const int AdSessionsPerDay = 2;                // training: extra sessions for an ad, once the day's sessions are used
    public const int AdRerollsPerDay = 2;                 // new athlete: free rerolls of the waiting roll for an ad
    public const int AdGiftsPerDay = 1;                   // coin ads panel: a daily coin gift for an ad
    public const int AdGiftCoins = 2000;                  // the gift (about 80 minutes of normal play). Outside the daily cap

    // ----- Coin ads: the + by the coins opens a panel where an ad pays coins, any time, up to a few a day -----
    // These two have their own allowance and don't count towards DailyCoinCap, so watching ads never cuts what matches pay.
    // 500 coins is about twenty minutes of normal play. The cap is high enough that most players never meet it; it is there
    // so one player can't farm the whole training ladder in a day, and because AdMob pays less for many views from one user.
    public const int AdCoins = 500;                       // coins for each ad watched in the coin ads panel
    public const int AdCoinsPerDay = 20;

    // ----- Athletes: the roster -----
    public const int LineupSize = 7;                      // one per position on court
    public const int AthleteCreateCost = 4000;            // coins for each athlete after the first (the first is free)

    // ----- Dice: height and reach, rolled on the new athlete screen and fixed once the athlete is made -----
    public const int DiceRollCost = 1000;                 // coins for a reroll of the waiting roll (the first roll is free)
    public const int DiceLockCost = 800;                  // coins to lock one stat of the waiting roll, so a reroll leaves it alone
    public const float DiceBand = 0.04f;                  // metres either side of the position's ideal, for height and reach
    // Chance of each tier, Poor to Elite. A tier is the share of the band the roll lands in (see Dice)
    public static readonly float[] DiceTierChance = { 0.20f, 0.50f, 0.20f, 0.10f };

    // ----- Training: the coin sink and the time gate. Each trainable stat goes from level 0 to TrainingMaxLevel -----
    public const int TrainingMaxLevel = 10;
    public const int TrainingBaseCost = 80;               // coins for level 0 -> 1
    public const float TrainingCostGrowth = 1.3f;         // each level costs this much more than the one before
    public const float TrainingPriceRisePerSeason = 0.05f; // every level costs this much more each season: the main lever on coin inflation
    public const float TrainingPercentPerLevel = 0.03f;   // +3% a level (+30% at max)
    public const int TrainingPointsBase = 30;             // training points (TP) to go from level 0 -> 1
    public const float TrainingPointsGrowth = 1.25f;      // each level needs this much more TP than the one before
    public const int TrainingPointsMin = 20;              // a mini-game session pays between these, by score
    public const int TrainingPointsMax = 60;

    // ----- Training sessions: shared across the roster each day -----
    public const int FreeSessionsPerDay = 6;
    public const int ExtraSessionBaseCoins = 300;         // the first extra session of the day
    public const float ExtraSessionRise = 0.25f;          // each extra in the same day costs this much more
    public const int MaxExtraSessionsPerDay = 6;

    // ----- Cosmetics: kits and balls, bought with coins or gems. Seasonal kits are only on sale in their season -----
    public const int SeasonalKitCost = 8000;              // coins for a seasonal kit in season 1 (rising with the season)
    public const int SeasonalKitsPerSeason = 0;           // generated seasonal kits: 0 until real kits are designed

    // ----- Items: the inventory -----
    public const float ItemSellRefund = 0.4f;             // selling gives back this share of what the item and its upgrades cost
    public const float MaxItemBonus = 0.10f;              // worn items add at most +10% to any one stat
    public const int MaxInventory = 300;                  // items in the player's inventory

    // ----- Seasons: a fixed-length period. It moves prices, and nothing else resets -----
    // Seasons are switched off until they are asked for: the season stays the first one, so prices never rise and nothing
    // seasonal comes or goes. The menu keeps its season ribbon as art only
    public static readonly bool SeasonsEnabled = false;
    public const int SeasonDays = 28;
    public static readonly DateTime SeasonOneStart = new DateTime(2026, 11, 2);

    // ----- Gems: the premium currency. Only bought with real money (see EconomyCatalog) -----
    public const int CoinsPerGem = 20;                    // fixed rate for gems to coins. Coins can never be turned back into gems
    public const float GemPriceOverCoins = 1.15f;         // paying with gems costs this much more than the coin price in gems
}
