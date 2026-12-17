using System;
using System.IO;
using Firebase;
using Firebase.Analytics;
using Firebase.RemoteConfig;
using UnityEngine;

// Starts Firebase once the privacy questions are settled (AdConsent.Run), then fetches the ad settings (AdTuning).
// A player who refuses consent, or whose answer isn't known yet, sends nothing and keeps the built-in settings.
// The game plays the same when Firebase can't start.
public static class FirebaseService {
    const string KeyCollecting = "firebase_collecting";

    static bool started, running;

    public static async void Begin() {
        bool allowed = AdConsent.AnalyticsAllowed;
        // The SDK remembers that it was switched on, so a player who has since refused still needs it switched off
        if (!allowed && PlayerPrefs.GetInt(KeyCollecting, 0) == 0) return;
        if (running) {
            Collect(allowed);
            return;
        }
        if (started || !HasConfig) return;
        started = true;
        try {
            // Only checks. The "fix" version can open a Google Play Services update screen over the game
            var status = await FirebaseApp.CheckDependenciesAsync();
            if (status != DependencyStatus.Available) {
                Debug.LogWarning("[Firebase] Not available on this device: " + status);
                return;
            }
            var app = FirebaseApp.DefaultInstance;
            running = true;
            Collect(AdConsent.AnalyticsAllowed);
            if (!AdConsent.AnalyticsAllowed) return;
            await LoadConfig();
        }
        catch (Exception e) {
            Debug.LogWarning("[Firebase] Didn't start: " + e.Message);
        }
    }

    static void Collect(bool allowed) {
        FirebaseAnalytics.SetAnalyticsCollectionEnabled(allowed);
        PlayerPrefs.SetInt(KeyCollecting, allowed ? 1 : 0);
        PlayerPrefs.Save();
        if (!allowed) {
            GameAnalytics.Close();
            return;
        }
        GameAnalytics.Open();
        GameAnalytics.Property("build_type", Debug.isDebugBuild ? "dev" : "release");
        GameAnalytics.Property("results_ad_group", AdTuning.Group);
    }

    static async System.Threading.Tasks.Task LoadConfig() {
        var config = FirebaseRemoteConfig.DefaultInstance;
        await config.SetDefaultsAsync(AdTuning.Defaults());
        ApplyConfig(config);      // the last values fetched, in case this start is offline
        try {
            await config.FetchAsync(Debug.isDebugBuild ? TimeSpan.Zero : TimeSpan.FromHours(1));
            await config.ActivateAsync();
            ApplyConfig(config);
        }
        catch (Exception e) {
            Debug.Log("[Firebase] Ad settings weren't fetched: " + e.Message);
        }
    }

    static void ApplyConfig(FirebaseRemoteConfig config) {
        AdTuning.Apply(key => config.GetValue(key).StringValue);
        GameAnalytics.Property("results_ad_group", AdTuning.Group);
        Debug.Log("[Firebase] Results ad: " + AdTuning.Group);
    }

    // iOS raises a native error without its config file, so look first. The other platforms report it as an exception
    static bool HasConfig {
        get {
#if UNITY_IOS && !UNITY_EDITOR
            return File.Exists(Path.Combine(Application.dataPath, "..", "GoogleService-Info.plist"));
#else
            return true;
#endif
        }
    }
}
