using System;
using System.Collections.Generic;
using System.Globalization;

// Every value Firebase Remote Config can change without a new build (see Docs/Analytics.md). One row each: the key, the
// built-in value, the range it is held inside, and what it sets. With nothing in the console the built-in values apply.
// The Firebase project is shared with Athletic Games: every key starts with netball_.
//
// Ad settings apply as soon as they are fetched. Prices, rewards, footwork and bot skill apply once, when the game starts, so a price
// doesn't change while the player is in the shop. A new value for those is used from the start after it was fetched.
public static class RemoteSettings {
    class Row {
        public string key;
        public int value, min, max;
        public bool atStart;        // only when the game starts
        public Action<int> set;
    }

    static readonly List<Row> Rows = new List<Row>();
    static bool startApplied;

    // The results-card ad's pacing: matches between ads, and matches before a new player's first one
    public static int EveryMatches { get; private set; } = AdPlacements.InterstitialEvery;
    public static int AfterMatches { get; private set; } = AdPlacements.InterstitialAfterMatches;
    // Seconds the loading ad waits after any other full-screen ad
    public static int LoadingGap { get; private set; } = AdPlacements.LoadingGapSeconds;
    // Switches every ad off
    public static bool AdsOn { get; private set; } = true;

    // The card that explains a rule the first time it is called, in offline matches only
    public static bool RuleCardsOn { get; private set; } = true;

    static RemoteSettings() {
        // ----- Ads: on or off -----
        Switch("netball_ads_on", v => AdsOn = v);
        Switch("netball_results_ad_on", v => AdPlacements.Get(AdPlacement.BetweenMatches).enabled = v);
        Switch("netball_loading_ad_on", v => AdPlacements.Get(AdPlacement.Loading).enabled = v);
        Switch("netball_ad_match_double_on", v => AdPlacements.Get(AdPlacement.MatchDouble).enabled = v);
        Switch("netball_ad_training_on", v => AdPlacements.Get(AdPlacement.FreeTrainingSession).enabled = v);
        Switch("netball_ad_reroll_on", v => AdPlacements.Get(AdPlacement.FreeDiceReroll).enabled = v);
        Switch("netball_ad_gift_on", v => AdPlacements.Get(AdPlacement.DailyBonus).enabled = v);
        Switch("netball_ad_coins_on", v => AdPlacements.Get(AdPlacement.CoinsForAd).enabled = v);

        // ----- Ads: how often -----
        Now("netball_results_ad_every", AdPlacements.InterstitialEvery, 1, 50, v => EveryMatches = v);
        Now("netball_results_ad_after", AdPlacements.InterstitialAfterMatches, 3, 100, v => AfterMatches = v);
        Now("netball_results_ad_gap_seconds", 300, 120, 86400, v => AdPlacements.Get(AdPlacement.BetweenMatches).cooldownSeconds = v);
        Now("netball_results_ad_per_day", 6, 1, 12, v => AdPlacements.Get(AdPlacement.BetweenMatches).perDay = v);
        Now("netball_loading_ad_gap_seconds", AdPlacements.LoadingGapSeconds, 0, 3600, v => LoadingGap = v);

        // ----- What ads pay -----
        AtStart("netball_ad_coins_reward", EconomyTuning.AdCoins, 50, 5000, v => EconomyTuning.AdCoins = v);
        AtStart("netball_ad_gift_reward", EconomyTuning.AdGiftCoins, 100, 20000, v => EconomyTuning.AdGiftCoins = v);
        AtStart("netball_ad_match_double_percent", 100, 25, 400, v => EconomyTuning.AdMultiplier = v / 100f);

        // ----- What matches pay, and prices -----
        AtStart("netball_match_coins_percent", 100, 25, 400, v => EconomyTuning.MatchCoinsMultiplier = v / 100f);
        AtStart("netball_athlete_price", EconomyTuning.AthleteCreateCost, 100, 50000, v => EconomyTuning.AthleteCreateCost = v);
        AtStart("netball_reroll_price", EconomyTuning.DiceRollCost, 50, 20000, v => EconomyTuning.DiceRollCost = v);
        AtStart("netball_free_sessions_per_day", EconomyTuning.FreeSessionsPerDay, 1, 30, v => EconomyTuning.FreeSessionsPerDay = v);
        AtStart("netball_extra_session_price", EconomyTuning.ExtraSessionBaseCoins, 10, 10000, v => EconomyTuning.ExtraSessionBaseCoins = v);

        // ----- Rules -----
        Switch("netball_rule_cards_on", v => RuleCardsOn = v);
        AtStart("netball_footwork_turn_degrees", 35, 20, 180, v => FootworkStep.AgainTurn = v);

        // ----- How good the bots are, 0 to 100 -----
        AtStart("netball_bot_skill_easy", 20, 0, 40, v => MatchSettings.BotSkill[0] = v / 100f);
        AtStart("netball_bot_skill_normal", 50, 30, 70, v => MatchSettings.BotSkill[1] = v / 100f);
        AtStart("netball_bot_skill_hard", 85, 60, 100, v => MatchSettings.BotSkill[2] = v / 100f);
    }

    static void Switch(string key, Action<bool> set) {
        Now(key, 1, 0, 1, v => set(v == 1));
    }

    static void Now(string key, int value, int min, int max, Action<int> set) {
        Rows.Add(new Row { key = key, value = value, min = min, max = max, set = set });
    }

    static void AtStart(string key, int value, int min, int max, Action<int> set) {
        Rows.Add(new Row { key = key, value = value, min = min, max = max, atStart = true, set = set });
    }

    public static Dictionary<string, object> Defaults() {
        var all = new Dictionary<string, object>();
        foreach (var r in Rows) all[r.key] = (long)r.value;
        return all;
    }

    // get returns the text of a Remote Config value. The first call of a run also sets the prices, rewards, footwork and bot skill
    public static void Apply(Func<string, string> get) {
        foreach (var r in Rows) {
            if (r.atStart && startApplied) continue;
            r.set(Math.Max(r.min, Math.Min(r.max, Read(get(r.key), r.value))));
        }
        startApplied = true;
        if (AdService.Instance != null) AdService.Instance.LoadMissing();
    }

    // The text as a whole number, or the built-in value when it isn't one
    static int Read(string text, int fallback) {
        text = (text ?? "").Trim().ToLowerInvariant();
        if (text == "true" || text == "on" || text == "yes") return 1;
        if (text == "false" || text == "off" || text == "no") return 0;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || double.IsNaN(value)) return fallback;
        return (int)Math.Round(Math.Max(-1000000.0, Math.Min(1000000.0, value)));
    }

    // The results-card ad group this player is in, for comparing players in the reports
    public static string AdGroup {
        get { return AdsOn && AdPlacements.Get(AdPlacement.BetweenMatches).enabled ? "every_" + EveryMatches : "off"; }
    }
}
