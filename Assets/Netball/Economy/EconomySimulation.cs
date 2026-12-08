using System;
using System.Globalization;
using System.Text;

// Plays the economy forward for a few kinds of player and reports coins, gems, the roster and training over several
// seasons. It runs the real EconomyService and the real rules. Only the play is made up: each side scores a Poisson number
// of goals (mean GoalMean), and each archetype has a fixed number of matches on its play days. Every archetype fills its
// lineup as coins allow, plays every free training session on the lowest stat it has, and levels up when it can afford
// to. The seed is fixed, so the same tuning always prints the same table.
// Netball > Economy > Simulate prints it to the Console.
public static class EconomySimulation {
    const double GoalMean = 2.5;
    const int MatchMinutes = 8;
    const float SessionScore = 0.5f;     // an average mini-game run
    const int DiceTrials = 20000;

    class Archetype {
        public string name;
        public int matchesPerPlayDay;
        public int playDaysPerWeek;
        public double adRate;          // chance of watching the ad after each match (the daily limit still applies)
        public string packEachSeason;  // a store product bought at the start of each season, or null
        public bool buysExtras;        // buys extra training sessions when it has coins to spare
    }

    static readonly Archetype[] Archetypes = {
        new Archetype { name = "Casual", matchesPerPlayDay = 1, playDaysPerWeek = 4, adRate = 0.3 },
        new Archetype { name = "Regular", matchesPerPlayDay = 3, playDaysPerWeek = 6, adRate = 0.8 },
        new Archetype { name = "Grinder", matchesPerPlayDay = 6, playDaysPerWeek = 7, adRate = 1.0, buysExtras = true },
        new Archetype { name = "Spender", matchesPerPlayDay = 3, playDaysPerWeek = 6, adRate = 0.8, packEachSeason = "gems_550" },
        new Archetype { name = "Whale", matchesPerPlayDay = 4, playDaysPerWeek = 7, adRate = 1.0, packEachSeason = "gems_7000", buysExtras = true },
        new Archetype { name = "Tryhard", matchesPerPlayDay = 12, playDaysPerWeek = 7, adRate = 1.0, buysExtras = true },
    };

    class SeasonLine {
        public long matches, earned, adCoins, sessions, levels;
        public long creationSpend, levelSpend, extraSpend, diceSpend, cosmeticSpend, gemsIn, gemsSpent;
        public int athletes, minLevel, balance;
        public double avgLevel;
    }

    public static string Run(int seasons = 6, int seed = 1) {
        var text = new StringBuilder();
        text.AppendLine("Economy simulation: " + seasons + " seasons (" + seasons * EconomyTuning.SeasonDays + " days), "
            + MatchMinutes + "-minute matches, goals Poisson(" + GoalMean.ToString(CultureInfo.InvariantCulture) + ") each side, seed " + seed);
        text.AppendLine();
        text.Append(PriceTable());
        text.AppendLine();
        text.Append(DiceCheck(seed));
        text.AppendLine();
        text.AppendLine("Archetype  Season  Matches  Earned  Ad coins  Creation  Levels  Extras  Dice  Cosmetics  Levels bought  Sessions  Gems in  Gems spent  Athletes  Avg lvl  Min lvl  Balance");
        var summaries = new StringBuilder();
        foreach (var archetype in Archetypes) {
            int rosterDay, maxDay;
            SeasonLine[] lines = SimulateArchetype(archetype, seasons, seed, out rosterDay, out maxDay);
            for (int s = 0; s < lines.Length; s++) {
                SeasonLine l = lines[s];
                text.AppendLine(Pad(archetype.name, 10) + Pad((s + 1).ToString(), 8) + Pad(l.matches.ToString(), 9)
                    + Pad(l.earned.ToString("N0"), 8) + Pad(l.adCoins.ToString("N0"), 10) + Pad(l.creationSpend.ToString("N0"), 10)
                    + Pad(l.levelSpend.ToString("N0"), 8) + Pad(l.extraSpend.ToString("N0"), 8) + Pad(l.diceSpend.ToString("N0"), 8)
                    + Pad(l.cosmeticSpend.ToString("N0"), 11) + Pad(l.levels.ToString(), 15)
                    + Pad(l.sessions.ToString(), 10) + Pad(l.gemsIn.ToString("N0"), 9) + Pad(l.gemsSpent.ToString("N0"), 12)
                    + Pad(l.athletes.ToString(), 10) + Pad(l.avgLevel.ToString("0.0", CultureInfo.InvariantCulture), 9)
                    + Pad(l.minLevel.ToString(), 9) + l.balance.ToString("N0"));
            }
            summaries.AppendLine(Pad(archetype.name, 10) + "  seven athletes on the lineup by day "
                + (rosterDay < 0 ? "never" : rosterDay.ToString()) + ", every trainable stat max by day "
                + (maxDay < 0 ? "never" : maxDay.ToString()));
        }
        text.AppendLine();
        text.AppendLine("Milestones (day 0 is the first day of season 1):");
        text.Append(summaries);
        return text.ToString();
    }

    // Coins, gems and training points for each level of one trainable stat, and the cost of the full starting lineup
    public static string PriceTable() {
        var text = new StringBuilder();
        text.AppendLine("Training prices, per trainable stat (season 1 prices):");
        text.AppendLine("Level    Coins  Gems  Points needed  Coins 0 to here  Points 0 to here");
        long coins = 0, points = 0;
        for (int level = 0; level < EconomyTuning.TrainingMaxLevel; level++) {
            coins += Training.CoinCost(level);
            points += Training.PointsToNext(level);
            text.AppendLine(Pad(level + " -> " + (level + 1), 10) + Pad(Training.CoinCost(level).ToString("N0"), 8)
                + Pad(Training.GemCost(level).ToString(), 6) + Pad(Training.PointsToNext(level).ToString(), 15)
                + Pad(coins.ToString("N0"), 17) + points.ToString("N0"));
        }
        long lineupCoins = coins * Training.StatCount * EconomyTuning.LineupSize;
        long lineupPoints = points * Training.StatCount * EconomyTuning.LineupSize;
        text.AppendLine("Starting lineup of " + EconomyTuning.LineupSize + " athletes, all " + Training.StatCount + " trainable stats to max: "
            + lineupCoins.ToString("N0") + " coins and " + lineupPoints.ToString("N0") + " training points.");
        return text.ToString();
    }

    // Checks the dice code: how often each tier comes up, and what it costs to reach Elite on both stats, with and without locks
    public static string DiceCheck(int seed) {
        var rng = new Random(seed + 101);
        var counts = new int[4];
        const int samples = 200000;
        float lowest = float.MaxValue, highest = float.MinValue;
        for (int i = 0; i < samples; i++) {
            DiceTier tier;
            float offset = Dice.Roll(rng, out tier);
            counts[(int)tier]++;
            lowest = Math.Min(lowest, offset);
            highest = Math.Max(highest, offset);
        }
        var text = new StringBuilder();
        text.AppendLine("Dice check (" + samples.ToString("N0") + " rolls):");
        text.AppendLine("  Tiers: Poor " + Percent(counts[0], samples) + ", Fair " + Percent(counts[1], samples)
            + ", Good " + Percent(counts[2], samples) + ", Elite " + Percent(counts[3], samples));
        text.AppendLine("  Offset range: " + (lowest * 100f).ToString("0.0", CultureInfo.InvariantCulture) + " cm to "
            + (highest * 100f).ToString("0.0", CultureInfo.InvariantCulture) + " cm (band " + (EconomyTuning.DiceBand * 100f).ToString("0", CultureInfo.InvariantCulture) + " cm either side)");
        text.AppendLine("  Expected cost, Elite on both stats: " + DiceCost(rng, (int)DiceTier.Elite, true).ToString("N0")
            + " coins with locks, " + DiceCost(rng, (int)DiceTier.Elite, false).ToString("N0") + " without");
        text.AppendLine("  Expected cost, Good or better on both stats: " + DiceCost(rng, (int)DiceTier.Good, true).ToString("N0")
            + " coins with locks, " + DiceCost(rng, (int)DiceTier.Good, false).ToString("N0") + " without");
        return text.ToString();
    }

    // Average coins to get both stats to `target` or better. With locks, a stat that reaches the target is locked and only
    // the other is rerolled (each lock costs DiceLockCost). Without locks, both are rolled each time.
    static double DiceCost(Random rng, int target, bool locks) {
        double total = 0;
        for (int trial = 0; trial < DiceTrials; trial++) {
            long coins = 0;
            var value = new int[2];
            var locked = new bool[2];
            while (true) {
                coins += EconomyTuning.DiceRollCost;
                for (int i = 0; i < 2; i++) {
                    if (!locked[i]) value[i] = (int)RollTier(rng);
                }
                if (locks) {
                    for (int i = 0; i < 2; i++) {
                        if (!locked[i] && value[i] >= target) {
                            locked[i] = true;
                            coins += EconomyTuning.DiceLockCost;
                        }
                    }
                    if (locked[0] && locked[1]) break;
                }
                else if (value[0] >= target && value[1] >= target) {
                    break;
                }
            }
            total += coins;
        }
        return total / DiceTrials;
    }

    static DiceTier RollTier(Random rng) {
        DiceTier tier;
        Dice.Roll(rng, out tier);
        return tier;
    }

    static SeasonLine[] SimulateArchetype(Archetype archetype, int seasons, int seed, out int rosterDay, out int maxDay) {
        var rng = new Random(seed);
        var diceRng = new Random(seed + 7);
        var start = EconomyTuning.SeasonOneStart;
        var economy = new EconomyService(new EconomyState(), start);
        var lines = new SeasonLine[seasons];
        for (int s = 0; s < seasons; s++) lines[s] = new SeasonLine();
        rosterDay = -1;
        maxDay = -1;

        int days = seasons * EconomyTuning.SeasonDays;
        for (int day = 0; day < days; day++) {
            int season = day / EconomyTuning.SeasonDays;
            SeasonLine line = lines[season];
            DateTime now = start.AddDays(day).AddHours(12);

            if (day % EconomyTuning.SeasonDays == 0 && archetype.packEachSeason != null) {
                GemPack pack;
                EconomyCatalog.TryFind(archetype.packEachSeason, out pack);
                if (economy.GrantPurchase("sim-" + season, pack.productId, now) == PurchaseResult.Granted) line.gemsIn += pack.gems;
            }

            if (day % 7 < archetype.playDaysPerWeek) {
                for (int m = 0; m < archetype.matchesPerPlayDay; m++) {
                    MatchPayout payout = economy.SettleMatch(RandomMatch(rng), now);
                    line.matches++;
                    line.earned += payout.credited;
                    if (rng.NextDouble() < archetype.adRate && economy.CanDoubleLastMatch(now)) {
                        int ad = economy.DoubleLastMatch(now);
                        line.earned += ad;
                        line.adCoins += ad;
                    }
                }
            }

            FillLineup(economy, now, line, diceRng);
            PlaySessions(economy, now, line, archetype.buysExtras);
            LevelUp(economy, now, line, archetype.packEachSeason != null);
            if (AllMaxed(economy)) {
                ChaseDice(economy, now, line, diceRng);
                BuyCosmetics(economy, now, line);
                BuyOffers(economy, now, line);
            }

            if (rosterDay < 0 && LineupFull(economy)) rosterDay = day;
            if (maxDay < 0 && AllMaxed(economy)) maxDay = day;
            if (day % EconomyTuning.SeasonDays == EconomyTuning.SeasonDays - 1) Snapshot(economy, line);
        }
        return lines;
    }

    // Creates an athlete for the first empty lineup slot, as long as coins allow
    static void FillLineup(EconomyService economy, DateTime now, SeasonLine line, Random diceRng) {
        while (true) {
            int position = -1;
            for (int p = 0; p < EconomyTuning.LineupSize; p++) {
                if (economy.State.lineup[p] == 0) {
                    position = p;
                    break;
                }
            }
            if (position < 0) return;
            int price = economy.State.athletes.Count == 0 ? 0 : EconomyTuning.AthleteCreateCost;
            if (economy.State.coins < price) return;

            Athlete created;
            int before = economy.State.coins;
            if (economy.CreateAthlete("SIM", (position + 1).ToString(), position % 2, 0, 0, 0, 0, 0, position, diceRng, now, out created) != CreateResult.Created) return;
            line.creationSpend += before - economy.State.coins;
        }
    }

    // Plays free sessions on the lowest trainable stat in the lineup, and buys extra sessions when it has coins to spare
    static void PlaySessions(EconomyService economy, DateTime now, SeasonLine line, bool buysExtras) {
        while (true) {
            Athlete target;
            TrainableStat stat;
            if (!LowestStat(economy, out target, out stat)) return;

            if (economy.SessionsLeft(now) <= 0) {
                if (!buysExtras) return;
                int price = economy.NextExtraSessionCoins(now);
                int reserve = LineupFull(economy) ? 0 : EconomyTuning.AthleteCreateCost;
                if (economy.State.coins - reserve < 3 * price) return;   // only with coins to spare
                int before = economy.State.coins;
                if (economy.BuyExtraSession(PayWith.Coins, now) != ExtraSessionResult.Bought) return;
                line.extraSpend += before - economy.State.coins;
            }

            int points;
            if (economy.PlaySession(target.id, stat, SessionScore, now, out points) != SessionResult.Played) return;
            line.sessions++;
        }
    }

    // Buys every level that has enough training points and coins, lowest level first. Gem buyers pay in gems when they can.
    // Until the lineup is full, the next athlete's price is kept back, so levels don't starve the roster.
    static void LevelUp(EconomyService economy, DateTime now, SeasonLine line, bool preferGems) {
        while (true) {
            int reserve = LineupFull(economy) ? 0 : EconomyTuning.AthleteCreateCost;
            Athlete target = null;
            TrainableStat stat = TrainableStat.Speed;
            int lowest = int.MaxValue;
            foreach (var athlete in economy.Lineup()) {
                if (athlete == null) continue;
                for (int s = 0; s < Training.StatCount; s++) {
                    var candidate = (TrainableStat)s;
                    int level = economy.LevelOf(athlete, candidate);
                    if (economy.IsMaxed(athlete, candidate)) continue;
                    if (athlete.points[s] < Training.PointsToNext(level)) continue;
                    if (level < lowest) {
                        lowest = level;
                        target = athlete;
                        stat = candidate;
                    }
                }
            }
            if (target == null) return;

            int coinPrice = economy.CoinPriceOf(target, stat);
            int gemPrice = economy.GemPriceOf(target, stat);
            if (preferGems && economy.State.gems >= gemPrice) {
                if (economy.BuyTrainingLevel(target.id, stat, PayWith.Gems, now) != TrainingResult.Bought) return;
                line.gemsSpent += gemPrice;
            }
            else {
                if (economy.State.coins - reserve < coinPrice) return;
                if (economy.BuyTrainingLevel(target.id, stat, PayWith.Coins, now) != TrainingResult.Bought) return;
                line.levelSpend += coinPrice;
            }
            line.levels++;
        }
    }

    // Once the lineup is fully trained, coins above a reserve go on the dice for the next athlete. An Elite stat of the waiting
    // roll is locked, and the other is rerolled until it is Elite too. This is the sink that keeps a maxed player's coins in use.
    static void ChaseDice(EconomyService economy, DateTime now, SeasonLine line, Random diceRng) {
        // Coins above the chase reserve go on dice. The reserve always covers one seasonal kit, so the shop is never starved.
        int reserve = Math.Max(2000, economy.ShopReserve(now));
        DraftRoll roll = economy.EnsureDraftRoll(diceRng);
        while (true) {
            int coins = economy.State.coins;
            if (roll.heightTier == DiceTier.Elite && !roll.lockHeight) {
                if (coins - reserve < EconomyTuning.DiceLockCost) break;
                economy.SetDraftLock(BodyStat.Height, true, PayWith.Coins, diceRng, now);
                line.diceSpend += EconomyTuning.DiceLockCost;
                continue;
            }
            if (roll.reachTier == DiceTier.Elite && !roll.lockReach) {
                if (coins - reserve < EconomyTuning.DiceLockCost) break;
                economy.SetDraftLock(BodyStat.Reach, true, PayWith.Coins, diceRng, now);
                line.diceSpend += EconomyTuning.DiceLockCost;
                continue;
            }
            if (roll.lockHeight && roll.lockReach) break;
            if (coins - reserve < EconomyTuning.DiceRollCost) break;
            if (economy.RerollDraft(diceRng, now) != RollResult.Rolled) break;
            line.diceSpend += EconomyTuning.DiceRollCost;
        }
    }

    // Buys this season's bought athletes when there's a roster place and coins above the reserve, cheapest first
    static void BuyOffers(EconomyService economy, DateTime now, SeasonLine line) {
        const int reserve = 2000;
        foreach (var offer in AthleteOffers.ForSale(economy.State.season)) {
            if (economy.State.boughtOffers.Contains(offer.id)) continue;
            if (offer.coins > economy.State.coins - reserve) continue;
            int before = economy.State.coins;
            Athlete bought;
            if (economy.BuyAthlete(offer.id, PayWith.Coins, now, out bought) != OfferResult.Bought) continue;
            line.cosmeticSpend += before - economy.State.coins;
        }
    }

    // Once the dice are done, buys what the shop has this season, cheapest first, keeping the same reserve. Permanent items
    // are bought once; seasonal kits come and go, so each season the shop offers something new.
    static void BuyCosmetics(EconomyService economy, DateTime now, SeasonLine line) {
        const int reserve = 2000;
        while (true) {
            ItemDef best = null;
            bool found = false;
            foreach (var item in Cosmetics.ForSale(economy.State.season)) {
                if (economy.OwnsCosmetic(item.id)) continue;
                if (item.coins > economy.State.coins - reserve) continue;
                if (item.priceType != PriceType.Coins) continue;
            if (!found || item.coins < best.coins) {
                    best = item;
                    found = true;
                }
            }
            if (!found) return;
            int before = economy.State.coins;
            if (economy.BuyCosmetic(best.id, PayWith.Coins, now) != CosmeticResult.Bought) return;
            line.cosmeticSpend += before - economy.State.coins;
        }
    }

    // The lowest-level stat that is still short of the points for its next level. A stat that already has enough points
    // doesn't need a session, so the sessions only go where they buy time.
    static bool LowestStat(EconomyService economy, out Athlete target, out TrainableStat stat) {
        target = null;
        stat = TrainableStat.Speed;
        int lowest = int.MaxValue;
        foreach (var athlete in economy.Lineup()) {
            if (athlete == null) continue;
            for (int s = 0; s < Training.StatCount; s++) {
                var candidate = (TrainableStat)s;
                if (economy.IsMaxed(athlete, candidate)) continue;
                int level = economy.LevelOf(athlete, candidate);
                if (athlete.points[s] >= Training.PointsToNext(level)) continue;
                if (level < lowest) {
                    lowest = level;
                    target = athlete;
                    stat = candidate;
                }
            }
        }
        return target != null;
    }

    static bool LineupFull(EconomyService economy) {
        foreach (var athlete in economy.Lineup()) {
            if (athlete == null) return false;
        }
        return true;
    }

    static bool AllMaxed(EconomyService economy) {
        foreach (var athlete in economy.Lineup()) {
            if (athlete == null) return false;
            for (int s = 0; s < Training.StatCount; s++) {
                if (!economy.IsMaxed(athlete, (TrainableStat)s)) return false;
            }
        }
        return true;
    }

    static void Snapshot(EconomyService economy, SeasonLine line) {
        double total = 0;
        int cells = 0;
        int min = int.MaxValue;
        foreach (var athlete in economy.Lineup()) {
            for (int s = 0; s < Training.StatCount; s++) {
                int level = athlete == null ? 0 : economy.LevelOf(athlete, (TrainableStat)s);
                total += level;
                cells++;
                min = Math.Min(min, level);
            }
        }
        line.avgLevel = total / Math.Max(1, cells);
        line.minLevel = min == int.MaxValue ? 0 : min;
        line.athletes = economy.State.athletes.Count;
        line.balance = economy.State.coins;
    }

    static MatchReport RandomMatch(Random rng) {
        return new MatchReport {
            goalsFor = Poisson(rng, GoalMean),
            goalsAgainst = Poisson(rng, GoalMean),
            minutes = MatchMinutes,
            difficulty = 1,
            friendMatch = false,
        };
    }

    static int Poisson(Random rng, double mean) {
        double limit = Math.Exp(-mean);
        int k = 0;
        double p = 1.0;
        do {
            k++;
            p *= rng.NextDouble();
        } while (p > limit);
        return k - 1;
    }

    static string Percent(int count, int total) {
        return (100.0 * count / total).ToString("0.0", CultureInfo.InvariantCulture) + "%";
    }

    static string Pad(string text, int width) {
        return text.PadRight(width);
    }
}
