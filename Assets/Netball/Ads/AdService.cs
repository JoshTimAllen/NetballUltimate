using System;
using System.Collections;
using GoogleMobileAds.Api;
using UnityEngine;

public enum AdResult { Completed, Skipped, NotReady, Failed, NotAllowed }

// The one place the game asks for an ad, through Google Mobile Ads (the plugin copied from Athletic Games). Screens call
// CanShow to decide whether to show their ad button, and Show when it is pressed. A reward is given only on
// AdResult.Completed.
//
// Each placement has its own ad unit (AdUnits) and keeps one ad of its own loaded. After each show the next one loads; a failed load retries after 5 s, 10 s, 20 s ... up to 2 minutes.
//
// Order at startup (see AdConsent): age check -> privacy consent (Google UMP) -> iOS tracking prompt -> Initialize.
// An ad is never requested before consent is settled.
public class AdService : MonoBehaviour {
    const string KeyDay = "ads_day";
    const string KeyCountPrefix = "ads_count_";
    const string KeyLastPrefix = "ads_last_";
    const string KeyLastInterstitialMatch = "ads_last_interstitial_match";
    const string KeyDrillsSince = "ads_drills_since_interstitial";

    public static AdService Instance { get; private set; }

    public bool Initialized { get; private set; }
    // A full-screen ad is over the game
    public static bool Showing { get; private set; }
    bool starting;
    // When the last full-screen ad of any kind closed (Time.realtimeSinceStartup)
    static float lastClosed = float.NegativeInfinity;

    // Fired when an ad opens and closes, so the game can mute audio and hold the clock
    public event Action AdOpened;
    public event Action AdClosed;
    // Fired when an ad finishes loading, so screens can show their ad buttons
    public event Action AdsChanged;

    // One loaded ad per placement, each from that placement's own ad unit
    readonly System.Collections.Generic.Dictionary<AdPlacement, RewardedAd> rewardedAds = new System.Collections.Generic.Dictionary<AdPlacement, RewardedAd>();
    readonly System.Collections.Generic.Dictionary<AdPlacement, InterstitialAd> interstitialAds = new System.Collections.Generic.Dictionary<AdPlacement, InterstitialAd>();
    readonly System.Collections.Generic.HashSet<AdPlacement> loading = new System.Collections.Generic.HashSet<AdPlacement>();
    readonly System.Collections.Generic.Dictionary<AdPlacement, float> retryAfter = new System.Collections.Generic.Dictionary<AdPlacement, float>();

    public static AdService Ensure() {
        if (Instance != null) return Instance;
        var go = new GameObject("AdService");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<AdService>();
        return Instance;
    }

    // Call once consent is settled (AdConsent.Run's callback)
    public void Initialize() {
        if (Initialized || starting) return;
        if (!AdConsent.CanRequestAds) {
            Debug.Log("[Ads] Consent doesn't allow ads yet");
            return;
        }
        starting = true;
        var consent = AdConsent.Current;
        MobileAds.RaiseAdEventsOnUnityMainThread = true;
        MobileAds.SetRequestConfiguration(new RequestConfiguration {
            TagForChildDirectedTreatment = consent.ChildDirected ? TagForChildDirectedTreatment.True : TagForChildDirectedTreatment.Unspecified,
            TagForUnderAgeOfConsent = consent.UnderAgeOfConsent ? TagForUnderAgeOfConsent.True : TagForUnderAgeOfConsent.Unspecified,
            MaxAdContentRating = consent.ChildDirected ? MaxAdContentRating.G : MaxAdContentRating.PG,
        });
        MobileAds.Initialize(_ => {
            starting = false;
            Initialized = true;
            Debug.Log("[Ads] Initialised" + (AdUnits.Testing ? " (test ads)" : ""));
            foreach (var info in AdPlacements.All) {
                if (info.enabled) Load(info.placement);
            }
        });
    }

    AdRequest Request() {
        var request = new AdRequest();
        // Non-personalised ads unless every privacy answer allows personalised ones
        if (!AdConsent.Current.Personalized) request.Extras.Add("npa", "1");
        return request;
    }

    // Starts fetching an ad for this placement from its own unit, so it is ready when the button is pressed
    public void Load(AdPlacement placement) {
        var info = AdPlacements.Get(placement);
        if (info == null || !RemoteSettings.AdsOn || !info.enabled || !info.HasUnit || !Initialized || loading.Contains(placement) || IsReady(placement)) return;
        string unit = info.AdUnit;
        if (info.format == AdFormat.Rewarded) {
            Drop(placement);
            loading.Add(placement);
            RewardedAd.Load(unit, Request(), (ad, error) => Loaded(placement, error, () => rewardedAds[placement] = ad, ad == null));
        }
        else if (info.format == AdFormat.Interstitial) {
            Drop(placement);
            loading.Add(placement);
            InterstitialAd.Load(unit, Request(), (ad, error) => Loaded(placement, error, () => interstitialAds[placement] = ad, ad == null));
        }
    }

    void Loaded(AdPlacement placement, LoadAdError error, Action keep, bool empty) {
        loading.Remove(placement);
        if (error != null || empty) {
            if (failureReported.Add(placement)) {
                GameAnalytics.Log("ad_load_failed", ("placement", placement.ToString()), ("code", error != null ? error.GetCode() : -1));
            }
            float wait = retryAfter.TryGetValue(placement, out float w) ? w : 5f;
            Debug.Log("[Ads] " + placement + " didn't load: " + error + ". Retrying in " + wait + " s");
            retryAfter[placement] = Mathf.Min(wait * 2f, 120f);
            StartCoroutine(Retry(placement, wait));
            return;
        }
        retryAfter[placement] = 5f;
        keep();
        AdsChanged?.Invoke();
    }

    IEnumerator Retry(AdPlacement placement, float seconds) {
        yield return new WaitForSecondsRealtime(seconds);
        Load(placement);
    }

    // Throws away a spent or stale ad for this placement
    void Drop(AdPlacement placement) {
        if (rewardedAds.TryGetValue(placement, out RewardedAd r)) { if (r != null) r.Destroy(); rewardedAds.Remove(placement); }
        if (interstitialAds.TryGetValue(placement, out InterstitialAd i)) { if (i != null) i.Destroy(); interstitialAds.Remove(placement); }
    }

    // Fetches an ad for every placement that has none, such as one Remote Config has just switched on
    public void LoadMissing() {
        foreach (var info in AdPlacements.All) {
            if (info.enabled) Load(info.placement);
        }
    }

    // What AdMob says an ad earned, for each placement
    static void Paid(AdPlacement placement, AdValue paid) {
        GameAnalytics.Log("ad_earned", ("placement", placement.ToString()), ("amount", paid.Value / 1000000.0),
            ("ad_currency", paid.CurrencyCode), ("precision", paid.Precision.ToString()));
    }

    // A failed load is reported once a run for each placement: loads retry for as long as the game is open
    readonly System.Collections.Generic.HashSet<AdPlacement> failureReported = new System.Collections.Generic.HashSet<AdPlacement>();

    // Whether this placement's ad is fetched and ready to play now
    public bool IsReady(AdPlacement placement) {
        if (!Initialized) return false;
        if (rewardedAds.TryGetValue(placement, out RewardedAd r)) return r != null && r.CanShowAd();
        if (interstitialAds.TryGetValue(placement, out InterstitialAd i)) return i != null && i.CanShowAd();
        return false;
    }

    // Whether this placement may show an ad now: switched on, consent done, under its caps, past its cooldown.
    // Screens hide their ad button when this is false
    public bool CanShow(AdPlacement placement) {
        return Blocked(placement) == null;
    }

    // Why this placement can't show an ad now, or null when it can. Analytics reports the reason
    public string Blocked(AdPlacement placement) {
        var info = AdPlacements.Get(placement);
        if (info == null || !RemoteSettings.AdsOn || !info.enabled || !info.HasUnit) return "off";
        if (!Initialized) return "not_started";
        if (placement == AdPlacement.Loading) {
            if (Showing) return "showing";
            if (GameSession.Instance != null && GameSession.Instance.Economy.HasPaid) return "paid";
            if (Time.realtimeSinceStartup - lastClosed < RemoteSettings.LoadingGap) return "cooldown";
        }
        else if (info.format == AdFormat.Interstitial) {
            string notDue = InterstitialNotDue();
            if (notDue != null) return notDue;
        }
        if (info.perDay > 0 && CountToday(placement) >= info.perDay) return "daily_limit";
        if (info.cooldownSeconds > 0 && SecondsSinceLast(placement) < info.cooldownSeconds) return "cooldown";
        return IsReady(placement) ? null : "no_ad";
    }

    // The forced ad: never in a new player's first matches, at most every few matches (RemoteSettings), and never for a player who paid
    static string InterstitialNotDue() {
        var session = GameSession.Instance;
        if (session == null) return "not_started";
        var economy = session.Economy;
        if (economy.HasPaid) return "paid";
        int matches = economy.State.matches;
        if (matches < RemoteSettings.AfterMatches) return "new_player";
        // A finished training drill counts as a match here
        int since = matches - PlayerPrefs.GetInt(KeyLastInterstitialMatch, 0) + PlayerPrefs.GetInt(KeyDrillsSince, 0);
        return since >= RemoteSettings.EveryMatches ? null : "too_soon";
    }

    // Plays the ad and reports how it ended. Give the reward only on Completed
    public void Show(AdPlacement placement, Action<AdResult> done) {
        if (!CanShow(placement)) {
            done?.Invoke(IsReady(placement) ? AdResult.NotAllowed : AdResult.NotReady);
            return;
        }
        var info = AdPlacements.Get(placement);
        if (info.format == AdFormat.Interstitial) ShowInterstitial(placement, done);
        else ShowRewarded(placement, done);
    }

    void ShowRewarded(AdPlacement placement, Action<AdResult> done) {
        var ad = rewardedAds[placement];
        rewardedAds.Remove(placement);
        bool earned = false, finished = false;
        Action<AdResult> end = result => {
            if (finished) return;
            finished = true;
            ad.Destroy();
            Finish(placement, result, done);
        };
        ad.OnAdPaid += paid => Paid(placement, paid);
        ad.OnAdFullScreenContentClosed += () => end(earned ? AdResult.Completed : AdResult.Skipped);
        ad.OnAdFullScreenContentFailed += error => {
            Debug.Log("[Ads] Rewarded failed to show: " + error);
            end(AdResult.Failed);
        };
        AudioListener.pause = true;
        Showing = true;
        AdOpened?.Invoke();
        ad.Show(reward => earned = true);
    }

    void ShowInterstitial(AdPlacement placement, Action<AdResult> done) {
        var ad = interstitialAds[placement];
        interstitialAds.Remove(placement);
        bool finished = false;
        Action<AdResult> end = result => {
            if (finished) return;
            finished = true;
            ad.Destroy();
            if (placement == AdPlacement.BetweenMatches && result == AdResult.Completed && GameSession.Instance != null) {
                PlayerPrefs.SetInt(KeyLastInterstitialMatch, GameSession.Instance.Economy.State.matches);
                PlayerPrefs.SetInt(KeyDrillsSince, 0);
            }
            Finish(placement, result, done);
        };
        ad.OnAdPaid += paid => Paid(placement, paid);
        ad.OnAdFullScreenContentClosed += () => end(AdResult.Completed);
        ad.OnAdFullScreenContentFailed += error => {
            Debug.Log("[Ads] Interstitial failed to show: " + error);
            end(AdResult.Failed);
        };
        AudioListener.pause = true;
        Showing = true;
        AdOpened?.Invoke();
        ad.Show();
    }

    void Finish(AdPlacement placement, AdResult result, Action<AdResult> done) {
        if (result == AdResult.Completed) Count(placement);
        if (result != AdResult.Failed) lastClosed = Time.realtimeSinceStartup;
        AudioListener.pause = false;
        Showing = false;
        GameAnalytics.Log("ad_result", ("placement", placement.ToString()), ("result", result.ToString()));
        AdClosed?.Invoke();
        Load(placement);
        AdsChanged?.Invoke();
        done?.Invoke(result);
    }

    // The interstitial between matches: shows it if one is due, then carries on either way
    public void BetweenMatches(Action then) {
        if (!CanShow(AdPlacement.BetweenMatches)) {
            then?.Invoke();
            return;
        }
        Show(AdPlacement.BetweenMatches, _ => then?.Invoke());
    }

    // The ad on the loading screen and on QUIT: plays it if one is ready, then carries on either way
    public static void WhileLoading(Action then) {
        if (Instance == null || !Instance.CanShow(AdPlacement.Loading)) then?.Invoke();
        else Instance.Show(AdPlacement.Loading, _ => then?.Invoke());
    }

    // Leaving training's result card: the same interstitial, with the same pacing. Only from the result card, never from LEAVE
    // part way: Google Play bans an ad between a button and what it does, and allows one after a score screen
    public static void AfterTraining(Action then) {
        PlayerPrefs.SetInt(KeyDrillsSince, PlayerPrefs.GetInt(KeyDrillsSince, 0) + 1);
        string blocked = Instance == null ? "not_started" : Instance.Blocked(AdPlacement.BetweenMatches);
        GameAnalytics.Log("results_exit", ("choice", "training"), ("ad", blocked ?? "shown"));
        if (Instance == null) then?.Invoke();
        else Instance.BetweenMatches(then);
    }

    // Lets the player change their privacy choices again (Settings > PRIVACY button). Required by GDPR and Google's UMP
    public void OpenPrivacyOptions() {
        AdConsent.ShowPrivacyOptions();
    }

    // The iOS tracking prompt's answer, sent by Assets/Plugins/iOS/AdTracking.mm through UnitySendMessage
    void OnTrackingAnswer(string status) {
        AdTracking.Answered(status);
    }

    void OnDestroy() {
        foreach (var r in rewardedAds.Values) if (r != null) r.Destroy();
        foreach (var i in interstitialAds.Values) if (i != null) i.Destroy();
    }

    // ----- Daily counts, in PlayerPrefs -----

    static string Today() { return DateTime.Now.ToString("yyyy-MM-dd"); }

    static void ResetIfNewDay() {
        if (PlayerPrefs.GetString(KeyDay, "") == Today()) return;
        PlayerPrefs.SetString(KeyDay, Today());
        foreach (var info in AdPlacements.All) PlayerPrefs.DeleteKey(KeyCountPrefix + info.placement);
    }

    public static int CountToday(AdPlacement placement) {
        ResetIfNewDay();
        return PlayerPrefs.GetInt(KeyCountPrefix + placement, 0);
    }

    static double SecondsSinceLast(AdPlacement placement) {
        string last = PlayerPrefs.GetString(KeyLastPrefix + placement, "");
        if (!DateTime.TryParse(last, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime when)) return double.MaxValue;
        return (DateTime.UtcNow - when).TotalSeconds;
    }

    static void Count(AdPlacement placement) {
        ResetIfNewDay();
        PlayerPrefs.SetInt(KeyCountPrefix + placement, CountToday(placement) + 1);
        PlayerPrefs.SetString(KeyLastPrefix + placement, DateTime.UtcNow.ToString("o"));
        PlayerPrefs.Save();
    }
}
