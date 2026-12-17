using System;
using System.Collections.Generic;
using System.Globalization;

// The results-card ad's pacing, which Firebase Remote Config can change without a new build (see FirebaseService and
// Docs/Analytics.md). With no value from Firebase the built-in numbers apply, so nothing changes until the console says so.
// The Firebase project is shared with Athletic Games: every key starts with netball_, and the console must target Netball's apps.
// Each value is held inside a safe range, so a typo in the console can't flood players with ads.
public static class AdTuning {
    public const string KeyOn = "netball_results_ad_on";
    public const string KeyEvery = "netball_results_ad_every";              // matches between ads
    public const string KeyAfter = "netball_results_ad_after";              // matches before a new player's first ad
    public const string KeyGap = "netball_results_ad_gap_seconds";
    public const string KeyPerDay = "netball_results_ad_per_day";

    const int DefaultGap = 300, DefaultPerDay = 6;

    public static int EveryMatches { get; private set; } = AdPlacements.InterstitialEvery;
    public static int AfterMatches { get; private set; } = AdPlacements.InterstitialAfterMatches;

    public static Dictionary<string, object> Defaults() {
        return new Dictionary<string, object> {
            { KeyOn, true },
            { KeyEvery, (long)AdPlacements.InterstitialEvery },
            { KeyAfter, (long)AdPlacements.InterstitialAfterMatches },
            { KeyGap, (long)DefaultGap },
            { KeyPerDay, (long)DefaultPerDay },
        };
    }

    // get returns the text of a Remote Config value
    public static void Apply(Func<string, string> get) {
        EveryMatches = Number(get(KeyEvery), AdPlacements.InterstitialEvery, 1, 50);
        AfterMatches = Number(get(KeyAfter), AdPlacements.InterstitialAfterMatches, 3, 100);
        var info = AdPlacements.Get(AdPlacement.BetweenMatches);
        info.enabled = !IsOff(get(KeyOn));
        info.cooldownSeconds = Number(get(KeyGap), DefaultGap, 120, 86400);
        info.perDay = Number(get(KeyPerDay), DefaultPerDay, 1, 12);
    }

    // The group this player is in, for comparing players in the reports
    public static string Group {
        get { return AdPlacements.Get(AdPlacement.BetweenMatches).enabled ? "every_" + EveryMatches : "off"; }
    }

    static int Number(string text, int fallback, int min, int max) {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)) return fallback;
        return Math.Max(min, Math.Min(max, value));
    }

    static bool IsOff(string text) {
        text = (text ?? "").Trim().ToLowerInvariant();
        return text == "false" || text == "0" || text == "off" || text == "no";
    }
}
