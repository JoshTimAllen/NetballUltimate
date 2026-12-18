// Every place an ad can be shown, and the rules for each. AdService reads this table, and Docs/Ads.md says why each
// placement is where it is.
//
// Each placement has its own AdMob ad unit (AdUnits below), so AdMob reports earnings per placement and each can have
// its own eCPM floor.
//
// Rewarded ads sit where a player has just earned something or just run out of something, and the player chooses them.
// Two interstitials: one after a score (offline matches and finished training, with guards: AdService.CanShow and InterstitialEvery),
// and one on the loading screen and when quitting (Josh's choice, Dec 18 2026; see Docs/Ads.md for the store policy risk).

public enum AdFormat { Rewarded, Interstitial, Banner }

public enum AdPlacement {
    MatchDouble,           // results card: +100% of the match's coins (EconomyService.DoubleLastMatch)
    FreeTrainingSession,   // roster, once the day's sessions are used up: one more session (EconomyService.AdSession)
    FreeDiceReroll,        // new athlete: one free reroll of the waiting roll (EconomyService.AdReroll)
    DailyBonus,            // coin ads panel: the free coin gift (EconomyService.DailyGift)
    ShopDiscount,          // not used: a discount is worth little while coins go on dice first. OFF
    BetweenMatches,        // interstitial leaving the results card (offline matches) or training's result card
    MenuBanner,            // banner: not used, the menus are full-screen art. OFF
    Loading,               // interstitial on the loading screen (play, practice, training, back to the menu) and on QUIT
    CoinsForAd,            // coin ads panel (the + by the coins): coins for an ad, a few times a day (EconomyService.CoinAd)
}

// The AdMob ad units, one per placement and store. Empty means Google's test unit for that format is used, so a build
// without real IDs never serves (or earns from) live ads.
public static class AdUnits {
    // The Netball Ultimate units from AdMob (Apps > Netball Ultimate > Ad units)
    public const string MatchDoubleAndroid = "ca-app-pub-7557229104752753/7023876139";       // Rewarded: match_double
    public const string FreeSessionAndroid = "ca-app-pub-7557229104752753/4092133027";       // Rewarded: free_session
    public const string FreeRerollAndroid = "ca-app-pub-7557229104752753/2064735487";        // Rewarded: free_reroll
    public const string DailyGiftAndroid = "ca-app-pub-7557229104752753/3902888771";         // Rewarded: daily_gift
    public const string BetweenMatchesAndroid = "ca-app-pub-7557229104752753/6916064921";    // Interstitial: between_matches
    public const string LoadingAndroid = "";                                                 // Interstitial: loading. Empty: uses between_matches
    public const string CoinsForAdAndroid = "ca-app-pub-7557229104752753/8233657621";        // Rewarded: coins_for_ad

    public const string MatchDoubleIos = "ca-app-pub-7557229104752753/7794032320";      // Rewarded: match_double
    public const string FreeSessionIos = "ca-app-pub-7557229104752753/7783966028";       // Rewarded: free_session
    public const string FreeRerollIos = "ca-app-pub-7557229104752753/5157802689";        // Rewarded: free_reroll
    public const string DailyGiftIos = "ca-app-pub-7557229104752753/2778730558";         // Rewarded: daily_gift
    public const string BetweenMatchesIos = "ca-app-pub-7557229104752753/1026985985";    // Interstitial: between_matches
    public const string LoadingIos = "";                                                // Interstitial: loading. Empty: uses between_matches
    public const string CoinsForAdIos = "ca-app-pub-7557229104752753/1927481603";          // Rewarded: coins_for_ad

    // Google's published test units
    const string TestRewardedAndroid = "ca-app-pub-3940256099942544/5224354917";
    const string TestInterstitialAndroid = "ca-app-pub-3940256099942544/1033173712";
    const string TestRewardedIos = "ca-app-pub-3940256099942544/1712485313";
    const string TestInterstitialIos = "ca-app-pub-3940256099942544/4411468910";

    // Test ads in the Editor and development builds, whatever is pasted above
    public static bool Testing {
        get { return UnityEngine.Application.isEditor || UnityEngine.Debug.isDebugBuild; }
    }

    public static bool HasLive(AdPlacement placement) {
        return For(placement, AdFormat.Rewarded) != TestRewardedAndroid && For(placement, AdFormat.Rewarded) != TestRewardedIos
            && For(placement, AdFormat.Interstitial) != TestInterstitialAndroid && For(placement, AdFormat.Interstitial) != TestInterstitialIos;
    }

    public static string For(AdPlacement placement, AdFormat format) {
#if UNITY_IOS
        bool ios = true;
#else
        bool ios = false;
#endif
        string live = "";
        switch (placement) {
            case AdPlacement.MatchDouble: live = ios ? MatchDoubleIos : MatchDoubleAndroid; break;
            case AdPlacement.FreeTrainingSession: live = ios ? FreeSessionIos : FreeSessionAndroid; break;
            case AdPlacement.FreeDiceReroll: live = ios ? FreeRerollIos : FreeRerollAndroid; break;
            case AdPlacement.DailyBonus: live = ios ? DailyGiftIos : DailyGiftAndroid; break;
            case AdPlacement.BetweenMatches: live = ios ? BetweenMatchesIos : BetweenMatchesAndroid; break;
            case AdPlacement.Loading:
                live = ios ? LoadingIos : LoadingAndroid;
                if (live == "") live = ios ? BetweenMatchesIos : BetweenMatchesAndroid;
                break;
            case AdPlacement.CoinsForAd: live = ios ? CoinsForAdIos : CoinsForAdAndroid; break;
        }
        string test = format == AdFormat.Interstitial
            ? (ios ? TestInterstitialIos : TestInterstitialAndroid)
            : (ios ? TestRewardedIos : TestRewardedAndroid);
        return Testing || string.IsNullOrEmpty(live) ? test : live;
    }
}

public class AdPlacementInfo {
    public AdPlacement placement;
    public AdFormat format;
    public bool enabled;
    public int perDay;             // 0 = no limit, as for every rewarded ad
    public int cooldownSeconds;    // gap before this placement can show again
    public string where;           // the screen and object it belongs on
    public string reward;          // what the player gets, shown on the button

    public string AdUnit { get { return AdUnits.For(placement, format); } }

    // A release build only shows placements that have their own live unit, so a placement still waiting for its AdMob ID
    // stays hidden rather than serving Google's test ads to players
    public bool HasUnit { get { return AdUnits.Testing || AdUnits.HasLive(placement); } }
}

public static class AdPlacements {
    // The built-in pacing. Firebase Remote Config can change it (RemoteSettings)
    // Interstitials never show before this many completed matches, so a new player's first session is ad-free
    public const int InterstitialAfterMatches = 5;
    // ...and then after every this-many completed matches at most
    public const int InterstitialEvery = 2;
    // The loading ad waits this long after any other full-screen ad, so two never play back to back
    public const int LoadingGapSeconds = 5;

    public static readonly AdPlacementInfo[] All = {
        new AdPlacementInfo {
            placement = AdPlacement.MatchDouble, format = AdFormat.Rewarded, enabled = true,
            perDay = 0, cooldownSeconds = 0,
            where = "Play scene > Netball HUD > Results Card > WATCH AD Button",
            reward = "+100% COINS",
        },
        new AdPlacementInfo {
            placement = AdPlacement.FreeTrainingSession, format = AdFormat.Rewarded, enabled = true,
            perDay = 0, cooldownSeconds = 0,
            where = "MainMenu scene > Roster panel > Ad Session Button (beside the extra session buttons)",
            reward = "1 FREE SESSION",
        },
        new AdPlacementInfo {
            placement = AdPlacement.FreeDiceReroll, format = AdFormat.Rewarded, enabled = true,
            perDay = 0, cooldownSeconds = 0,
            where = "MainMenu scene > Create panel > Ad Reroll Button (beside REROLL)",
            reward = "FREE REROLL",
        },
        new AdPlacementInfo {
            placement = AdPlacement.DailyBonus, format = AdFormat.Rewarded, enabled = true,
            perDay = 0, cooldownSeconds = 0,
            where = "MainMenu scene > Menu > Coin Ads > Coin Ads Gift Button",
            reward = "FREE GIFT",
        },
        new AdPlacementInfo {
            placement = AdPlacement.ShopDiscount, format = AdFormat.Rewarded, enabled = false,
            perDay = 1, cooldownSeconds = 0,
            where = "Not used",
            reward = "",
        },
        new AdPlacementInfo {
            placement = AdPlacement.BetweenMatches, format = AdFormat.Interstitial, enabled = true,
            perDay = 6, cooldownSeconds = 300,
            where = "Play scene > Results Card, after REMATCH or MAIN MENU is pressed, offline only; Training scene > result card",
            reward = "",
        },
        new AdPlacementInfo {
            placement = AdPlacement.Loading, format = AdFormat.Interstitial, enabled = true,
            perDay = 0, cooldownSeconds = 0,
            where = "Loading Screen, on every scene change; Menu > QUIT",
            reward = "",
        },
        new AdPlacementInfo {
            placement = AdPlacement.MenuBanner, format = AdFormat.Banner, enabled = false,
            perDay = 0, cooldownSeconds = 0,
            where = "Not used",
            reward = "",
        },
        new AdPlacementInfo {
            placement = AdPlacement.CoinsForAd, format = AdFormat.Rewarded, enabled = true,
            perDay = 0, cooldownSeconds = 0,
            where = "MainMenu scene > Menu > Coin Ads > Coin Ads Watch Button (opened by the + beside the coins)",
            reward = "+500 COINS",
        },
    };

    public static AdPlacementInfo Get(AdPlacement placement) {
        foreach (var info in All) {
            if (info.placement == placement) return info;
        }
        return null;
    }
}
