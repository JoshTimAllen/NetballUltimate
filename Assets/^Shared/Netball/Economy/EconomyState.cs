using System;
using System.Collections.Generic;

// The three teams the player keeps. Each has its own lineup: male athletes only, female only, or anyone. The number is the
// one GameSession saves as the body setting (0 male, 1 female, 2 mixed).
public enum TeamGender { Male, Female, Mixed }

// One local day's numbers. The ledger keeps the last few weeks of these, which is what the caps and the sessions read.
[Serializable]
public class DayRecord {
    public int day;                 // day number, from EconomyService.DayNumber
    public int minutesPlayed;       // minutes of completed matches, for the playtime tiers
    public int matches;
    public int coinsFromMatches;
    public int coinsFromAds;
    public int adsWatched;
    public int sessionsUsed;        // training sessions played today, free or extra
    public int extraSessionsBought; // extra sessions bought today
    public int adSessions;          // sessions earned by watching an ad today
    public int adRerolls;           // free rerolls taken for an ad today
    public int adGifts;             // daily gifts taken for an ad today
    public int coinAds;             // ads watched for coins in the coin ads panel today
    public int coinsFromRewards;    // coins from the daily gift and coin ads: outside the daily cap
    public int coinsSpent;          // everything coins bought: levels, athletes, dice, locks, extra sessions
    public int gemsSpent;
    public int gemsBought;
}

// Everything the economy saves. Plain data so JsonUtility can write it. Balances are ints; at this income nobody gets near the limit.
[Serializable]
public class EconomyState {
    public int version = 5;                                        // 2: athletes replace the team-wide training levels. 3: item inventory. 4: a lineup per team. 5: untouched teams play as Jamaica
    public int coins = EconomyTuning.StartingCoins;
    public int gems;
    public int season;                                            // the season the prices are at
    public int matches;                                           // completed matches, all time
    public bool starterPackGranted;
    public List<string> grants = new List<string>();              // store transaction IDs already granted, newest last
    public List<DayRecord> days = new List<DayRecord>();          // recent days, oldest first
    public List<Athlete> athletes = new List<Athlete>();          // the roster
    public int[] lineup = new int[EconomyTuning.LineupSize];      // the mixed team: athlete id per position, 0 for no athlete
    public int[] maleLineup = new int[EconomyTuning.LineupSize];  // the male team, the same way
    public int[] femaleLineup = new int[EconomyTuning.LineupSize];
    public int[] teamKits = new int[3];                           // the team kit each team wears, by TeamGender. 0 for none
    public TeamIdentity identity = new TeamIdentity();            // what the player's teams are called and play as
    public int nextAthleteId = 1;
    public List<int> ownedCosmetics = new List<int>();    // version 2 only: item ids bought. Moved into the inventory on load
    public List<ItemInstance> inventory = new List<ItemInstance>();   // the player's inventory: items not worn by an athlete
    public int nextItemUid = 1;
    public int ballSkin;                                  // the ball in use (0 = the cream default). Balls stay in the inventory
    public DraftRoll draftRoll = new DraftRoll();         // height and reach waiting for the next new athlete
    public List<int> boughtOffers = new List<int>();      // athlete offers bought, by offer id
}

// Who the player's teams play as: a country (its name and its basic kit), or a custom team with its own name and colours.
// The custom name is kept while a country is picked, so going back to custom brings it back.
[Serializable]
public class TeamIdentity {
    public string country = "JAMAICA";                  // "" for a custom team. New teams start as Jamaica (ItemCatalog.DefaultCountry)
    public string customName = "";                      // the name typed for a custom team
    public int customTop = TeamColours.DefaultTop;      // TeamColours index of a custom team's top, for both bodies
    public int customBottom = TeamColours.DefaultBottom;
    public bool IsCountry { get { return !string.IsNullOrEmpty(country); } }
}
