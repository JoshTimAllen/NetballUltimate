using System;
using System.Collections.Generic;

public enum PayWith { Coins, Gems }

public enum PurchaseResult { Granted, AlreadyGranted, UnknownProduct, NotAllowed }

public enum CreateResult { Created, NotEnough, BadPosition, NoName }

public enum RollResult { Rolled, NotFound, NotEnough, AllLocked }

public enum LockResult { Locked, Unlocked, Unchanged, NotFound, NotEnough }

public enum LineupResult { Set, NotFound, WrongPosition, BadPosition, WrongGender }

public enum SessionResult { Played, NoSessions, NotFound }

public enum ExtraSessionResult { Bought, MaxExtras, NotEnough }

public enum TrainingResult { Bought, MaxLevel, NotReady, NotEnough, NotFound }

public enum CosmeticResult { Bought, AlreadyOwned, NotForSale, NotEnough, Unknown }

public enum EquipResult { Equipped, NotFound, NotOwned, WrongKind, WrongTeam, WrongCountry }

public enum OfferResult { Bought, NotForSale, AlreadyBought, NotEnough, Unknown }

public enum ItemResult { Done, NotFound, WrongBody, NotWearable, IsWorn, MaxLevel, NotEnough }

// The economy's rules. Every coin and gem moves through one of these methods, so each change is recorded in the day's
// ledger and the caps hold. Times and random numbers are passed in, so the simulator and tests can run any date and roll.
// It doesn't touch Unity: saving is in EconomySave, and ads and store calls are made by the scene and handed in as results.
public class EconomyService {
    public const int KeptDays = 60;
    public const int KeptGrants = 200;
    public const int MaxNameLength = 16;

    public EconomyState State { get; private set; }

    // The last settled match's coins, while an ad can still double them. Not saved: a restart just forgoes that ad
    public int PendingAdCoins { get; private set; }

    public EconomyService(EconomyState state, DateTime now) {
        State = state ?? new EconomyState();
        if (State.grants == null) State.grants = new List<string>();
        if (State.days == null) State.days = new List<DayRecord>();
        if (State.athletes == null) State.athletes = new List<Athlete>();
        if (State.lineup == null || State.lineup.Length != EconomyTuning.LineupSize) State.lineup = new int[EconomyTuning.LineupSize];
        if (State.maleLineup == null || State.maleLineup.Length != EconomyTuning.LineupSize) State.maleLineup = new int[EconomyTuning.LineupSize];
        if (State.femaleLineup == null || State.femaleLineup.Length != EconomyTuning.LineupSize) State.femaleLineup = new int[EconomyTuning.LineupSize];
        if (State.teamKits == null || State.teamKits.Length != 3) State.teamKits = new int[3];
        if (State.inventory == null) State.inventory = new List<ItemInstance>();
        if (State.ownedCosmetics == null) State.ownedCosmetics = new List<int>();
        if (State.draftRoll == null) State.draftRoll = new DraftRoll();
        if (State.boughtOffers == null) State.boughtOffers = new List<int>();
        if (State.identity == null) State.identity = new TeamIdentity();
        if (State.identity.customName == null) State.identity.customName = "";
        if (State.identity.country == null) State.identity.country = "";
        State.identity.country = ItemCatalog.CurrentCountry(State.identity.country);
        RefundBasicKits();
        foreach (var a in State.athletes) {
            if (a.worn == null) a.worn = new List<ItemInstance>();
            if (string.IsNullOrEmpty(a.firstName) && string.IsNullOrEmpty(a.lastName)) a.firstName = a.name;
        }
        if (State.version < 3) MoveToInventory();
        if (State.version < 4) SplitLineup();
        // A custom team nobody named (the old default) becomes Jamaica, the new default
        if (State.version < 5 && !State.identity.IsCountry && string.IsNullOrEmpty(State.identity.customName)) SetCountry(ItemCatalog.DefaultCountry);
        State.version = 5;
        EnsureSeason(now);
    }

    // =========================================================
    //  CALENDAR
    // =========================================================

    public static int DayNumber(DateTime now) {
        return (now.Date - new DateTime(2026, 1, 1)).Days;
    }

    public static int SeasonNumber(DateTime now) {
        if (!EconomyTuning.SeasonsEnabled) return 0;
        double days = (now - EconomyTuning.SeasonOneStart).TotalDays;
        return days < 0 ? 0 : (int)(days / EconomyTuning.SeasonDays);
    }

    public static int DaysLeftInSeason(DateTime now) {
        double days = Math.Max(0.0, (now - EconomyTuning.SeasonOneStart).TotalDays);
        return (int)Math.Ceiling(EconomyTuning.SeasonDays - days % EconomyTuning.SeasonDays);
    }

    // Moves the season on when a new one has begun. Only prices depend on the season; training and the roster don't reset.
    // Returns true if the season changed.
    public bool EnsureSeason(DateTime now) {
        int target = SeasonNumber(now);
        if (State.season >= target) return false;
        State.season = target;
        return true;
    }

    // The day's record, created if it isn't there yet. Only the most recent KeptDays are kept.
    public DayRecord Today(DateTime now) {
        int day = DayNumber(now);
        for (int i = State.days.Count - 1; i >= 0; i--) {
            if (State.days[i].day == day) return State.days[i];
        }
        var record = new DayRecord { day = day };
        State.days.Add(record);
        while (State.days.Count > KeptDays) State.days.RemoveAt(0);
        return record;
    }

    // =========================================================
    //  FAUCET: MATCHES AND ADS
    // =========================================================

    // Pays for a finished match, once. Call it when the match reaches full time with a human seat. Quitting pays nothing.
    public MatchPayout SettleMatch(MatchReport report, DateTime now) {
        EnsureSeason(now);
        DayRecord today = Today(now);
        MatchPayout payout = MatchRewards.Calculate(report, today.minutesPlayed, State.matches);

        payout.credited = Math.Min(payout.total, DailyRoom(today));
        payout.capped = payout.credited < payout.total;

        today.minutesPlayed += report.minutes;
        today.matches++;
        today.coinsFromMatches += payout.credited;
        State.matches++;
        State.coins = Add(State.coins, payout.credited);
        PendingAdCoins = payout.credited;
        return payout;
    }

    // Whether the last match can be doubled now: an ad is left today, and the daily cap has room
    public bool CanDoubleLastMatch(DateTime now) {
        return PendingAdCoins > 0 && AdsLeftToday(now) > 0 && DailyRoom(Today(now)) > 0;
    }

    public int AdsLeftToday(DateTime now) {
        return Math.Max(0, EconomyTuning.AdsPerDay - Today(now).adsWatched);
    }

    // Call once the rewarded ad has finished. Returns the coins added (0 if none was due).
    public int DoubleLastMatch(DateTime now) {
        if (!CanDoubleLastMatch(now)) {
            PendingAdCoins = 0;
            return 0;
        }
        DayRecord today = Today(now);
        int bonus = Math.Min((int)Math.Round(PendingAdCoins * EconomyTuning.AdMultiplier), DailyRoom(today));
        PendingAdCoins = 0;
        today.adsWatched++;
        today.coinsFromAds += bonus;
        State.coins = Add(State.coins, bonus);
        return bonus;
    }

    // ----- The other rewarded ads. Each Can... decides whether the screen offers the ad; the reward method is called once
    //       the ad has finished, and checks again -----

    // Training: one more session, once the day's free and bought sessions are all used
    public bool CanAdSession(DateTime now) {
        return Today(now).adSessions < EconomyTuning.AdSessionsPerDay && SessionsLeft(now) <= 0;
    }

    public bool AdSession(DateTime now) {
        if (!CanAdSession(now)) return false;
        Today(now).adSessions++;
        return true;
    }

    // New athlete: a free reroll of the waiting roll, locked stats kept
    public bool CanAdReroll(DateTime now) {
        DraftRoll roll = State.draftRoll;
        return Today(now).adRerolls < EconomyTuning.AdRerollsPerDay && roll.rolled && !(roll.lockHeight && roll.lockReach);
    }

    public bool AdReroll(Random rng, DateTime now) {
        if (!CanAdReroll(now)) return false;
        DraftRoll roll = EnsureDraftRoll(rng);
        Today(now).adRerolls++;
        if (!roll.lockHeight) roll.heightRoll = Dice.Roll(rng, out roll.heightTier);
        if (!roll.lockReach) roll.reachRoll = Dice.Roll(rng, out roll.reachTier);
        roll.rerolls++;
        return true;
    }

    // Coin ads panel: a coin gift once a day for an ad. It has its own allowance, outside the daily cap
    public bool CanDailyGift(DateTime now) {
        return Today(now).adGifts < EconomyTuning.AdGiftsPerDay;
    }

    // Coin ads panel: coins for an ad, any time, up to EconomyTuning.AdCoinsPerDay a day, outside the daily cap
    public int CoinAdsLeftToday(DateTime now) {
        return Math.Max(0, EconomyTuning.AdCoinsPerDay - Today(now).coinAds);
    }

    public int CoinAd(DateTime now) {
        if (CoinAdsLeftToday(now) <= 0) return 0;
        DayRecord today = Today(now);
        today.coinAds++;
        today.coinsFromRewards += EconomyTuning.AdCoins;
        State.coins = Add(State.coins, EconomyTuning.AdCoins);
        return EconomyTuning.AdCoins;
    }

    // Coins that can still be earned today, under the daily cap. The ad buttons show their reward cut to this, so they
    // never promise more than they pay
    public int CoinsLeftToday(DateTime now) {
        return DailyRoom(Today(now));
    }

    public int DailyGift(DateTime now) {
        if (!CanDailyGift(now)) return 0;
        DayRecord today = Today(now);
        int coins = EconomyTuning.AdGiftCoins;
        today.adGifts++;
        today.coinsFromRewards += coins;
        State.coins = Add(State.coins, coins);
        return coins;
    }

    // Anyone who has bought anything with real money never sees a forced ad
    public bool HasPaid {
        get { return State.grants.Count > 0 || State.starterPackGranted; }
    }

    // Coins still allowed today, from matches and ads together
    static int DailyRoom(DayRecord today) {
        return Math.Max(0, EconomyTuning.DailyCoinCap - today.coinsFromMatches - today.coinsFromAds);
    }

    // =========================================================
    //  ROSTER
    // =========================================================

    public Athlete FindAthlete(int athleteId) {
        if (athleteId == 0) return null;
        foreach (var a in State.athletes) {
            if (a.id == athleteId) return a;
        }
        return null;
    }

    // The mixed team's lineup
    public Athlete[] Lineup() {
        return Lineup(TeamGender.Mixed);
    }

    // The athlete in each of a team's lineup slots, indexed by position. Null where a slot is empty.
    public Athlete[] Lineup(TeamGender team) {
        int[] ids = LineupIds(team);
        var slots = new Athlete[EconomyTuning.LineupSize];
        for (int position = 0; position < slots.Length; position++) {
            slots[position] = FindAthlete(ids[position]);
        }
        return slots;
    }

    // A team's lineup as it goes into a match. The match dresses it in the team's kit (Dress)
    public AthleteSnapshot[] LineupSnapshots(TeamGender team) {
        Athlete[] lineup = Lineup(team);
        var slots = new AthleteSnapshot[EconomyTuning.LineupSize];
        for (int p = 0; p < slots.Length; p++) {
            slots[p] = lineup[p] != null ? AthleteSnapshot.From(lineup[p]) : AthleteSnapshot.Empty();
        }
        return slots;
    }

    int[] LineupIds(TeamGender team) {
        return team == TeamGender.Male ? State.maleLineup : team == TeamGender.Female ? State.femaleLineup : State.lineup;
    }

    // Whether an athlete can play for a team. Anyone plays for the mixed team.
    public static bool CanPlayFor(Athlete a, TeamGender team) {
        return team == TeamGender.Mixed || a.body == (int)team;
    }

    // A new athlete takes their position in each of their teams where that slot is empty
    void FillEmptySlots(Athlete a) {
        foreach (TeamGender team in new[] { (TeamGender)a.body, TeamGender.Mixed }) {
            int[] ids = LineupIds(team);
            if (ids[a.position] == 0) ids[a.position] = a.id;
        }
    }

    // Version 3 saves had one lineup. It stays as the mixed team, and each athlete in it also goes into their own team.
    void SplitLineup() {
        foreach (int id in State.lineup) {
            Athlete a = FindAthlete(id);
            if (a == null) continue;
            int[] ids = LineupIds((TeamGender)AthleteAppearance.ClampBody(a.body));
            if (ids[a.position] == 0) ids[a.position] = a.id;
        }
    }

    // The team kit a team wears, or 0 for none
    public int TeamKit(TeamGender team) {
        return State.teamKits[(int)team];
    }

    public const string DefaultTeamName = "MY TEAM";

    // A team as it goes into a match: its name, and the kit and colours every athlete in it wears (TeamDress)
    public TeamDress Dress(TeamGender team) {
        var id = State.identity;
        TeamDress dress = id.IsCountry ? TeamDress.Country(id.country) : new TeamDress { name = TeamName, country = "" };
        if (!id.IsCountry) dress.SetColours(id.customTop, id.customBottom);
        ItemDef kit;
        int worn = TeamKit(team);
        if (worn != 0 && ItemCatalog.TryFind(worn, out kit) && kit.SuitsCountry(id.country)) dress.teamKit = worn;
        return dress;
    }

    // The name the team plays under: the country, or the custom name
    public string TeamName {
        get {
            var id = State.identity;
            if (id.IsCountry) return id.country;
            return string.IsNullOrEmpty(id.customName) ? DefaultTeamName : id.customName;
        }
    }

    // Plays as a country ("" for the custom team). The custom name and colours are kept for going back to custom
    public void SetCountry(string country) {
        State.identity.country = country != null && ItemCatalog.BasicKit(country) != 0 ? country : "";
    }

    public void SetCustomName(string name) {
        name = (name ?? "").Trim().ToUpperInvariant();
        State.identity.customName = name.Length > MaxNameLength ? name.Substring(0, MaxNameLength) : name;
    }

    public void SetCustomColours(int top, int bottom) {
        State.identity.customTop = TeamColours.Clamp(top);
        State.identity.customBottom = TeamColours.Clamp(bottom);
    }

    // Basic kits are free, so copies bought when they were sold go back as coins, and no team keeps one on
    void RefundBasicKits() {
        ItemDef def;
        for (int i = State.inventory.Count - 1; i >= 0; i--) {
            var inst = State.inventory[i];
            if (!ItemCatalog.TryFind(inst.itemId, out def) || !def.IsBasicKit) continue;
            State.coins = Add(State.coins, inst.coinsSpent);
            State.inventory.RemoveAt(i);
        }
        for (int team = 0; team < State.teamKits.Length; team++) {
            if (State.teamKits[team] != 0 && (!ItemCatalog.TryFind(State.teamKits[team], out def) || !def.IsTeamKit)) State.teamKits[team] = 0;
        }
    }

    // Puts a team kit from the inventory on a whole team. Pass 0 to take it off. The kit stays in the inventory.
    public EquipResult SetTeamKit(TeamGender team, int kit) {
        if (kit != 0) {
            ItemDef def;
            if (!ItemCatalog.TryFind(kit, out def) || !def.IsTeamKit) return EquipResult.WrongKind;
            if (CountInInventory(kit) == 0) return EquipResult.NotOwned;
            if (!def.SuitsTeam(team)) return EquipResult.WrongTeam;
            if (!def.SuitsCountry(State.identity.country)) return EquipResult.WrongCountry;
        }
        State.teamKits[(int)team] = kit;
        return EquipResult.Equipped;
    }

    // Creates an athlete at a position. The first is free; each after costs AthleteCreateCost coins. Height and reach come
    // from the waiting roll (DraftRoll), which this uses up. The athlete fills the position's lineup slot if that slot is empty.
    public CreateResult CreateAthlete(string name, int body, int kit, int position, Random rng, DateTime now, out Athlete created) {
        return CreateAthlete(name, "", body, 0, 0, 0, kit, position, rng, now, out created);
    }

    public CreateResult CreateAthlete(string name, int body, int skinTone, int kit, int position, Random rng, DateTime now, out Athlete created) {
        return CreateAthlete(name, "", body, skinTone, 0, 0, kit, position, rng, now, out created);
    }

    // Creates an athlete with a full name and look. The body is fixed from here on. The kit, if any, comes out of the inventory.
    public CreateResult CreateAthlete(string firstName, string lastName, int body, int skinTone, int hairStyle, int hairColour,
            int kit, int position, Random rng, DateTime now, out Athlete created) {
        return CreateAthlete(firstName, lastName, body, skinTone, hairStyle, hairColour, 0, kit, position, rng, now, out created);
    }

    public CreateResult CreateAthlete(string firstName, string lastName, int body, int skinTone, int hairStyle, int hairColour,
            int beard, int kit, int position, Random rng, DateTime now, out Athlete created) {
        created = null;
        EnsureSeason(now);
        if (position < 0 || position >= EconomyTuning.LineupSize) return CreateResult.BadPosition;
        if (!HasFullName(firstName, lastName)) return CreateResult.NoName;

        int price = State.athletes.Count == 0 ? 0 : EconomyTuning.AthleteCreateCost;
        if (State.coins < price) return CreateResult.NotEnough;
        DayRecord today = Today(now);
        State.coins -= price;
        today.coinsSpent += price;

        DraftRoll roll = EnsureDraftRoll(rng);
        int id = State.nextAthleteId++;
        var a = new Athlete {
            id = id,
            firstName = CleanPart(firstName),
            lastName = CleanPart(lastName),
            body = AthleteAppearance.ClampBody(body),
            skinTone = AthleteAppearance.ClampSkin(skinTone),
            hairStyle = AthleteAppearance.ClampHairStyle(body, hairStyle),
            hairColour = AthleteAppearance.ClampHairColour(hairColour),
            beard = AthleteAppearance.ClampBeard(body, beard),
            position = position,
            heightRoll = roll.heightRoll,
            reachRoll = roll.reachRoll,
            heightTier = roll.heightTier,
            reachTier = roll.reachTier,
        };
        a.name = FullName(a.firstName, a.lastName, id);
        State.athletes.Add(a);
        State.draftRoll = new DraftRoll();
        if (kit != Cosmetics.DefaultKit) EquipKit(a.id, kit);
        FillEmptySlots(a);
        created = a;
        return CreateResult.Created;
    }

    // Renames an athlete. Free. Both names are required, so a blank box leaves the name as it was.
    public bool Rename(int athleteId, string firstName, string lastName) {
        Athlete a = FindAthlete(athleteId);
        if (a == null || !HasFullName(firstName, lastName)) return false;
        a.firstName = CleanPart(firstName);
        a.lastName = CleanPart(lastName);
        a.name = FullName(a.firstName, a.lastName, a.id);
        return true;
    }

    // Puts an athlete in their position's slot in the mixed team
    public LineupResult SetLineup(int position, int athleteId) {
        return SetLineup(TeamGender.Mixed, position, athleteId);
    }

    // Puts an athlete in their position's slot in a team. Pass 0 to empty the slot. The athlete must play that position, and
    // the male and female teams take only their own athletes.
    public LineupResult SetLineup(TeamGender team, int position, int athleteId) {
        if (position < 0 || position >= EconomyTuning.LineupSize) return LineupResult.BadPosition;
        int[] ids = LineupIds(team);
        if (athleteId == 0) {
            ids[position] = 0;
            return LineupResult.Set;
        }
        Athlete a = FindAthlete(athleteId);
        if (a == null) return LineupResult.NotFound;
        if (a.position != position) return LineupResult.WrongPosition;
        if (!CanPlayFor(a, team)) return LineupResult.WrongGender;
        ids[position] = a.id;
        return LineupResult.Set;
    }

    // =========================================================
    //  DICE
    // =========================================================

    // The roll waiting for the next new athlete. The first roll is free; after that it only changes through RerollDraft.
    public DraftRoll EnsureDraftRoll(Random rng) {
        DraftRoll roll = State.draftRoll;
        if (!roll.rolled) {
            roll.heightRoll = Dice.Roll(rng, out roll.heightTier);
            roll.reachRoll = Dice.Roll(rng, out roll.reachTier);
            roll.rolled = true;
        }
        return roll;
    }

    // Rolls the waiting height and reach again, except locked stats. The price is paid and the new values are stored in one
    // step, so a result can't be taken without paying for it. Once an athlete is made from it, the roll is theirs for good.
    public RollResult RerollDraft(Random rng, DateTime now) {
        EnsureSeason(now);
        DraftRoll roll = EnsureDraftRoll(rng);
        if (roll.lockHeight && roll.lockReach) return RollResult.AllLocked;

        int price = EconomyTuning.DiceRollCost;
        if (State.coins < price) return RollResult.NotEnough;
        DayRecord today = Today(now);
        State.coins -= price;
        today.coinsSpent += price;

        if (!roll.lockHeight) roll.heightRoll = Dice.Roll(rng, out roll.heightTier);
        if (!roll.lockReach) roll.reachRoll = Dice.Roll(rng, out roll.reachTier);
        roll.rerolls++;
        return RollResult.Rolled;
    }

    // Locks or unlocks one stat of the waiting roll. A lock costs once, when it's set. Unlocking is free. Locks go with the roll.
    public LockResult SetDraftLock(BodyStat stat, bool locked, PayWith pay, Random rng, DateTime now) {
        DraftRoll roll = EnsureDraftRoll(rng);
        if (roll.Locked(stat) == locked) return LockResult.Unchanged;
        if (locked) {
            if (!Pay(pay, EconomyTuning.DiceLockCost, now)) return LockResult.NotEnough;
        }
        if (stat == BodyStat.Height) roll.lockHeight = locked;
        else roll.lockReach = locked;
        return locked ? LockResult.Locked : LockResult.Unlocked;
    }

    // =========================================================
    //  TRAINING: SESSIONS AND LEVELS
    // =========================================================

    // Free sessions plus any bought today, minus the ones played
    public int SessionsLeft(DateTime now) {
        DayRecord today = Today(now);
        return EconomyTuning.FreeSessionsPerDay + today.extraSessionsBought + today.adSessions - today.sessionsUsed;
    }

    // The price of the next extra session today. Each extra in the same day costs ExtraSessionRise more.
    public int NextExtraSessionCoins(DateTime now) {
        int bought = Today(now).extraSessionsBought;
        return (int)Math.Round(EconomyTuning.ExtraSessionBaseCoins * Math.Pow(1.0 + EconomyTuning.ExtraSessionRise, bought));
    }

    public ExtraSessionResult BuyExtraSession(PayWith pay, DateTime now) {
        DayRecord today = Today(now);
        if (today.extraSessionsBought >= EconomyTuning.MaxExtraSessionsPerDay) return ExtraSessionResult.MaxExtras;
        if (!Pay(pay, NextExtraSessionCoins(now), now)) return ExtraSessionResult.NotEnough;
        today.extraSessionsBought++;
        return ExtraSessionResult.Bought;
    }

    // Plays a training mini-game for one athlete and one stat. The score is 0 to 1 and sets the points earned.
    public SessionResult PlaySession(int athleteId, TrainableStat stat, float score, DateTime now, out int points) {
        points = 0;
        Athlete a = FindAthlete(athleteId);
        if (a == null) return SessionResult.NotFound;
        if (SessionsLeft(now) <= 0) return SessionResult.NoSessions;

        points = Training.PointsForScore(score);
        a.points[(int)stat] += points;
        Today(now).sessionsUsed++;
        return SessionResult.Played;
    }

    public int LevelOf(Athlete a, TrainableStat stat) {
        return a.level[(int)stat];
    }

    public bool IsMaxed(Athlete a, TrainableStat stat) {
        return LevelOf(a, stat) >= EconomyTuning.TrainingMaxLevel;
    }

    // The coin price of the next level, at this season's prices
    public int CoinPriceOf(Athlete a, TrainableStat stat) {
        return Training.CoinCost(LevelOf(a, stat), State.season);
    }

    public int GemPriceOf(Athlete a, TrainableStat stat) {
        return Training.GemCost(LevelOf(a, stat), State.season);
    }

    // Buys the next level of one stat. It needs the training points first, and then the coins (or gems). Points carry over.
    public TrainingResult BuyTrainingLevel(int athleteId, TrainableStat stat, PayWith pay, DateTime now) {
        EnsureSeason(now);
        Athlete a = FindAthlete(athleteId);
        if (a == null) return TrainingResult.NotFound;

        int index = (int)stat;
        int level = a.level[index];
        if (level >= EconomyTuning.TrainingMaxLevel) return TrainingResult.MaxLevel;
        int need = Training.PointsToNext(level);
        if (a.points[index] < need) return TrainingResult.NotReady;
        if (!Pay(pay, Training.CoinCost(level, State.season), now)) return TrainingResult.NotEnough;

        a.points[index] -= need;
        a.level[index] = level + 1;
        return TrainingResult.Bought;
    }

    // =========================================================
    //  FAUCET: REAL MONEY
    // =========================================================

    // Gives a store purchase what it is worth. The transaction ID makes this safe to call again for the same purchase
    // (a retry, or a restore after reinstalling); a second call changes nothing.
    public PurchaseResult GrantPurchase(string transactionId, string productId, DateTime now) {
        if (string.IsNullOrEmpty(transactionId)) return PurchaseResult.NotAllowed;
        GemPack pack;
        ItemDef itemProduct;
        if (!EconomyCatalog.TryFind(productId, out pack)) {
            if (!ItemCatalog.TryFindProduct(productId, out itemProduct)) return PurchaseResult.UnknownProduct;
            if (State.grants.Contains(transactionId)) return PurchaseResult.AlreadyGranted;
            EnsureSeason(now);
            AddToInventory(itemProduct.id, 0);
            RecordGrant(transactionId);
            return PurchaseResult.Granted;
        }
        if (State.grants.Contains(transactionId)) return PurchaseResult.AlreadyGranted;
        if (pack.oncePerPlayer && State.starterPackGranted) return PurchaseResult.NotAllowed;

        EnsureSeason(now);
        State.gems = Add(State.gems, pack.gems);
        State.coins = Add(State.coins, pack.coins);
        if (pack.oncePerPlayer) State.starterPackGranted = true;
        RecordGrant(transactionId);
        Today(now).gemsBought += pack.gems;
        return PurchaseResult.Granted;
    }

    void RecordGrant(string transactionId) {
        State.grants.Add(transactionId);
        while (State.grants.Count > KeptGrants) State.grants.RemoveAt(0);
    }

    // Every product ID the store should sell: the gem packs, then the real-money items
    public static List<string> StoreProductIds() {
        var ids = new List<string>();
        foreach (var p in EconomyCatalog.Packs) ids.Add(p.productId);
        foreach (var d in ItemCatalog.All) {
            if (d.priceType == PriceType.RealMoney && !string.IsNullOrEmpty(d.iapProductId)) ids.Add(d.iapProductId);
        }
        return ids;
    }

    // =========================================================
    //  ITEMS: THE PLAYER'S INVENTORY AND EACH ATHLETE'S
    //  Bought items land in the player's inventory. From there an item can be worn by one athlete (it moves into that
    //  athlete's own inventory, Athlete.worn), upgraded for stats, or sold. Balls stay in the player's inventory.
    // =========================================================

    // True if the account has at least one of an item, in the inventory or worn. The defaults (0) are always owned.
    public bool OwnsCosmetic(int id) {
        if (id == 0) return true;
        if (CountInInventory(id) > 0) return true;
        foreach (var a in State.athletes) {
            foreach (var w in a.worn) if (w.itemId == id) return true;
        }
        return false;
    }

    public int CountInInventory(int itemId) {
        int n = 0;
        foreach (var inst in State.inventory) if (inst.itemId == itemId) n++;
        return n;
    }

    // An owned item by uid, and the athlete wearing it (null while it is in the player's inventory)
    public ItemInstance FindItem(int uid, out Athlete wearer) {
        wearer = null;
        foreach (var inst in State.inventory) if (inst.uid == uid) return inst;
        foreach (var a in State.athletes) {
            foreach (var w in a.worn) {
                if (w.uid != uid) continue;
                wearer = a;
                return w;
            }
        }
        return null;
    }

    // The coin price shown in the shop for an item, and its gem price. RealMoney items have neither.
    public static int GemPriceOfItem(ItemDef item) {
        return item.priceType == PriceType.Gems ? item.gems : GemPriceFor(item.coins);
    }

    // Buys an item that is on sale now into the player's inventory. Coin items take coins, or gems at the same price; gem
    // items take gems only. Balls can be owned once; anything worn can be bought again so more athletes can wear it.
    // Real-money items go through the store and GrantPurchase instead.
    public CosmeticResult BuyCosmetic(int id, PayWith pay, DateTime now) {
        EnsureSeason(now);
        ItemDef item;
        if (!Cosmetics.TryFind(id, out item)) return CosmeticResult.Unknown;
        if (!item.Wearable && OwnsCosmetic(id)) return CosmeticResult.AlreadyOwned;
        if (!Cosmetics.IsForSale(id, State.season)) return CosmeticResult.NotForSale;
        // A card sold in colours is bought as one of its colours
        if (Cosmetics.ColoursFor(id, State.season).Count > 0) return CosmeticResult.NotForSale;
        if (item.priceType == PriceType.RealMoney || item.priceType == PriceType.NotSold) return CosmeticResult.NotForSale;
        if (State.inventory.Count >= EconomyTuning.MaxInventory) return CosmeticResult.NotEnough;

        int coinValue;
        if (item.priceType == PriceType.Gems) {
            if (State.gems < item.gems) return CosmeticResult.NotEnough;
            State.gems -= item.gems;
            Today(now).gemsSpent += item.gems;
            coinValue = item.gems * EconomyTuning.CoinsPerGem;
        }
        else {
            if (!Pay(pay, item.coins, now)) return CosmeticResult.NotEnough;
            coinValue = item.coins;
        }
        AddToInventory(id, coinValue);
        return CosmeticResult.Bought;
    }

    // Puts a new copy of an item in the player's inventory. For purchases, rewards and grants.
    public ItemInstance AddToInventory(int itemId, int coinValue) {
        var inst = new ItemInstance { uid = State.nextItemUid++, itemId = itemId, coinsSpent = coinValue };
        State.inventory.Add(inst);
        return inst;
    }

    // Moves an item from the player's inventory onto an athlete. Whatever they wore of the same kind goes back to the
    // inventory. Items made for one body can only go on that body.
    public ItemResult EquipItem(int athleteId, int uid) {
        Athlete a = FindAthlete(athleteId);
        if (a == null) return ItemResult.NotFound;
        Athlete wearer;
        ItemInstance inst = FindItem(uid, out wearer);
        if (inst == null) return ItemResult.NotFound;
        if (wearer == a) return ItemResult.Done;
        if (wearer != null) return ItemResult.IsWorn;
        ItemDef def;
        if (!ItemCatalog.TryFind(inst.itemId, out def) || !def.Wearable) return ItemResult.NotWearable;
        if (!def.Fits(a.body)) return ItemResult.WrongBody;

        UnequipItem(a.id, def.kind);
        State.inventory.Remove(inst);
        a.worn.Add(inst);
        SyncLook(a);
        return ItemResult.Done;
    }

    // Takes off an athlete's item of one kind and puts it back in the player's inventory
    public ItemResult UnequipItem(int athleteId, CosmeticKind kind) {
        Athlete a = FindAthlete(athleteId);
        if (a == null) return ItemResult.NotFound;
        ItemInstance inst = a.Worn(kind);
        if (inst == null) return ItemResult.NotFound;
        a.worn.Remove(inst);
        State.inventory.Add(inst);
        SyncLook(a);
        return ItemResult.Done;
    }

    // What selling an item gives back
    public static int SellPrice(ItemInstance inst) {
        return (int)Math.Floor(inst.coinsSpent * EconomyTuning.ItemSellRefund);
    }

    // Sells an item from the player's inventory for coins. A worn item has to be taken off first.
    public ItemResult SellItem(int uid, DateTime now, out int coins) {
        coins = 0;
        Athlete wearer;
        ItemInstance inst = FindItem(uid, out wearer);
        if (inst == null) return ItemResult.NotFound;
        if (wearer != null) return ItemResult.IsWorn;
        State.inventory.Remove(inst);
        coins = SellPrice(inst);
        State.coins = Add(State.coins, coins);
        if (State.ballSkin == inst.itemId && CountInInventory(inst.itemId) == 0) State.ballSkin = Cosmetics.DefaultBall;
        for (int team = 0; team < State.teamKits.Length; team++) {
            if (State.teamKits[team] == inst.itemId && CountInInventory(inst.itemId) == 0) State.teamKits[team] = 0;
        }
        return ItemResult.Done;
    }

    // The coin price of an item's next level, or -1 at max
    public static int UpgradePrice(ItemInstance inst) {
        ItemDef def;
        if (!ItemCatalog.TryFind(inst.itemId, out def) || inst.level >= def.maxLevel) return -1;
        return def.UpgradeCost(inst.level);
    }

    // Upgrades an item one level, worn or not, for more stats. Coins, or gems at the same price.
    public ItemResult UpgradeItem(int uid, PayWith pay, DateTime now) {
        Athlete wearer;
        ItemInstance inst = FindItem(uid, out wearer);
        if (inst == null) return ItemResult.NotFound;
        int price = UpgradePrice(inst);
        if (price < 0) return ItemResult.MaxLevel;
        if (!Pay(pay, price, now)) return ItemResult.NotEnough;
        inst.level++;
        inst.coinsSpent += price;
        return ItemResult.Done;
    }

    // The item ids an athlete can pick from for one kind: none (0), what they wear, then each item in the inventory that fits
    public List<int> WearableIds(Athlete a, CosmeticKind kind) {
        var ids = new List<int> { 0 };
        ItemInstance current = a != null ? a.Worn(kind) : null;
        if (current != null) ids.Add(current.itemId);
        foreach (var inst in State.inventory) {
            ItemDef def;
            if (ids.Contains(inst.itemId) || !ItemCatalog.TryFind(inst.itemId, out def) || def.kind != kind || def.IsTeamKit) continue;
            if (a != null && !def.Fits(a.body)) continue;
            ids.Add(inst.itemId);
        }
        return ids;
    }

    // The item ids of one kind in the player's inventory, after the default (0). For a new athlete with this body.
    public List<int> OwnedIdsOfKind(CosmeticKind kind, int body = -1) {
        var ids = new List<int> { 0 };
        foreach (var inst in State.inventory) {
            ItemDef def;
            if (ids.Contains(inst.itemId) || !ItemCatalog.TryFind(inst.itemId, out def) || def.kind != kind || def.IsTeamKit) continue;
            if (body >= 0 && !def.Fits(body)) continue;
            ids.Add(inst.itemId);
        }
        return ids;
    }

    public List<int> OwnedKitIds() {
        return OwnedIdsOfKind(CosmeticKind.Kit);
    }

    public List<int> OwnedBallIds() {
        return OwnedIdsOfKind(CosmeticKind.Ball);
    }

    // Puts an item on an athlete by item id: a copy from the inventory, or 0 to take that kind off
    public EquipResult EquipAccessory(int athleteId, CosmeticKind kind, int item) {
        Athlete a = FindAthlete(athleteId);
        if (a == null) return EquipResult.NotFound;
        if (item == 0) {
            UnequipItem(athleteId, kind);
            return EquipResult.Equipped;
        }
        ItemDef def;
        if (!Cosmetics.TryFind(item, out def) || def.kind != kind || !def.Wearable) return EquipResult.WrongKind;
        ItemInstance current = a.Worn(kind);
        if (current != null && current.itemId == item) return EquipResult.Equipped;
        foreach (var inst in State.inventory) {
            if (inst.itemId != item) continue;
            return EquipItem(athleteId, inst.uid) == ItemResult.Done ? EquipResult.Equipped : EquipResult.WrongKind;
        }
        return EquipResult.NotOwned;
    }

    public EquipResult EquipKit(int athleteId, int kit) {
        return EquipAccessory(athleteId, CosmeticKind.Kit, kit);
    }

    // The coins the dice chase must leave for the shop: the price of the cheapest seasonal kit on sale that isn't owned yet.
    // Zero once the season's kits are all owned.
    public int ShopReserve(DateTime now) {
        EnsureSeason(now);
        int reserve = 0;
        foreach (var item in Cosmetics.ForSale(State.season)) {
            if (item.Permanent || OwnsCosmetic(item.id)) continue;
            if (reserve == 0 || item.coins < reserve) reserve = item.coins;
        }
        return reserve;
    }

    // Changes an athlete's skin tone. Any tone from the palette is free. The body can't change after creation.
    public bool SetSkinTone(int athleteId, int tone) {
        Athlete a = FindAthlete(athleteId);
        if (a == null) return false;
        a.skinTone = AthleteAppearance.ClampSkin(tone);
        return true;
    }

    // Changes an athlete's hair. Free.
    public bool SetHair(int athleteId, int style, int colour) {
        Athlete a = FindAthlete(athleteId);
        if (a == null) return false;
        a.hairStyle = AthleteAppearance.ClampHairStyle(a.body, style);
        a.hairColour = AthleteAppearance.ClampHairColour(colour);
        return true;
    }

    // Changes an athlete's beard. Free. Only the male body has beards.
    public bool SetBeard(int athleteId, int beard) {
        Athlete a = FindAthlete(athleteId);
        if (a == null) return false;
        a.beard = AthleteAppearance.ClampBeard(a.body, beard);
        return true;
    }

    // Buys an athlete on offer this season, ready-made. Once per offer. Needs a roster place.
    public OfferResult BuyAthlete(int offerId, PayWith pay, DateTime now, out Athlete bought) {
        bought = null;
        EnsureSeason(now);
        AthleteOffer offer;
        if (!AthleteOffers.TryFind(offerId, out offer)) return OfferResult.Unknown;
        if (offer.season != State.season) return OfferResult.NotForSale;
        if (State.boughtOffers.Contains(offerId)) return OfferResult.AlreadyBought;
        if (!Pay(pay, offer.coins, now)) return OfferResult.NotEnough;

        int id = State.nextAthleteId++;
        var a = new Athlete {
            id = id,
            name = offer.name,
            firstName = offer.name,
            body = offer.body,
            position = offer.position,
            heightRoll = Dice.Offset(offer.heightTier, 0.5f),
            reachRoll = Dice.Offset(offer.reachTier, 0.5f),
            skinTone = (offer.season + offer.position) % AthleteAppearance.SkinTones,
            heightTier = offer.heightTier,
            reachTier = offer.reachTier,
        };
        for (int s = 0; s < Training.StatCount; s++) a.level[s] = offer.startLevel;
        State.athletes.Add(a);
        FillEmptySlots(a);
        State.boughtOffers.Add(offerId);
        bought = a;
        return OfferResult.Bought;
    }

    // Chooses the ball for matches. Pass the default for the cream ball.
    public EquipResult EquipBall(int ball) {
        if (ball != Cosmetics.DefaultBall) {
            ItemDef item;
            if (!Cosmetics.TryFind(ball, out item) || item.kind != CosmeticKind.Ball) return EquipResult.WrongKind;
            if (CountInInventory(ball) == 0) return EquipResult.NotOwned;
        }
        State.ballSkin = ball;
        return EquipResult.Equipped;
    }

    // The look fields (kit, headband, boots, name tag) follow what the athlete wears. Snapshots and the models read them.
    static void SyncLook(Athlete a) {
        ItemInstance w;
        a.kit = (w = a.Worn(CosmeticKind.Kit)) != null ? w.itemId : Cosmetics.DefaultKit;
        a.headband = (w = a.Worn(CosmeticKind.Headband)) != null ? w.itemId : 0;
        a.boots = (w = a.Worn(CosmeticKind.Boots)) != null ? w.itemId : 0;
        a.nameTag = (w = a.Worn(CosmeticKind.NameTag)) != null ? w.itemId : 0;
    }

    // Version 2 saves owned each item once for the whole roster. Each owned id becomes one item in the inventory, and each
    // athlete keeps what they wore as their own copy, so nobody loses a look.
    void MoveToInventory() {
        foreach (int id in State.ownedCosmetics) {
            ItemDef def;
            if (Cosmetics.TryFind(id, out def)) AddToInventory(id, def.coins);
        }
        State.ownedCosmetics.Clear();
        foreach (var a in State.athletes) {
            foreach (int id in new[] { a.kit, a.headband, a.boots, a.nameTag }) {
                ItemDef def;
                if (id == 0 || !Cosmetics.TryFind(id, out def)) continue;
                a.worn.Add(new ItemInstance { uid = State.nextItemUid++, itemId = id, coinsSpent = 0 });
            }
            SyncLook(a);
        }
    }

    // =========================================================
    //  PAYING
    // =========================================================

    // Takes a coin price from coins, or the same price in gems. Records the spend. False if there isn't enough.
    bool Pay(PayWith pay, int coinPrice, DateTime now) {
        DayRecord today = Today(now);
        if (pay == PayWith.Coins) {
            if (State.coins < coinPrice) return false;
            State.coins -= coinPrice;
            today.coinsSpent += coinPrice;
            return true;
        }
        int gemPrice = GemPriceFor(coinPrice);
        if (State.gems < gemPrice) return false;
        State.gems -= gemPrice;
        today.gemsSpent += gemPrice;
        return true;
    }

    // Gems for a coin price. Gems convert to coins at CoinsPerGem, with a premium on top, so coins are always the cheaper way.
    public static int GemPriceFor(int coinPrice) {
        return (int)Math.Ceiling(coinPrice * EconomyTuning.GemPriceOverCoins / EconomyTuning.CoinsPerGem);
    }

    static string CleanPart(string part) {
        string trimmed = (part ?? "").Trim();
        return trimmed.Length > MaxNameLength ? trimmed.Substring(0, MaxNameLength) : trimmed;
    }

    // Every athlete needs a first and a last name
    public static bool HasFullName(string first, string last) {
        return CleanPart(first).Length > 0 && CleanPart(last).Length > 0;
    }

    static string FullName(string first, string last, int id) {
        string full = (first + " " + last).Trim();
        return full.Length == 0 ? "PLAYER " + id : full;
    }

    static int Add(int balance, int amount) {
        return (int)Math.Min((long)balance + amount, int.MaxValue);
    }
}
