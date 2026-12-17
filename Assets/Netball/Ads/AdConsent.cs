using System;
using System.Threading;
using GoogleMobileAds.Ump.Api;
using UnityEngine;

// The privacy questions that must be settled before any ad is requested, in the order the stores expect:
//
//   1. Age check (neutral: "What year were you born?"). Google Play Families policy and COPPA. Under 13 -> child-directed
//      ads only: no tracking prompt, no personalised ads. 13-15 -> under the age of consent in the EU/UK.
//   2. Privacy consent (GDPR in the EU/EEA/UK, US state laws). Shown by the ad network's consent platform (Google UMP or
//      similar), only where the law needs it.
//   3. iOS App Tracking Transparency prompt (AdTracking). Only on iOS 14.5+, only for players 13 and over, and only after
//      our own one-screen explanation (the "pre-prompt"), which raises the share who allow tracking.
//   4. AdService.Initialize.
//
// Step 2 is Google's User Messaging Platform (with the Mobile Ads plugin). The screens for step 1 and step 3's pre-prompt
// are still to be built as Canvas objects in the MainMenu scene ("Age Check" and "Tracking Explainer"). Until the age is
// known, ads are non-personalised and the tracking prompt isn't asked.
public static class AdConsent {
    const string KeyBirthYear = "privacy_birth_year";
    const string KeyDoNotSell = "privacy_do_not_sell";
    const string KeyExplainerSeen = "privacy_tracking_explainer_seen";

    public const int ChildAge = 13;          // COPPA
    public const int AgeOfConsent = 16;      // GDPR's default; some EU countries use 13-15

    public struct State {
        public bool AgeKnown;
        public bool ChildDirected;
        public bool UnderAgeOfConsent;
        public bool Personalized;            // false = non-personalised ads only
        public bool DoNotSell;               // US "Do Not Sell or Share My Personal Information"
        public AdTracking.Status Tracking;   // iOS only; NotDetermined elsewhere
    }

    public static State Current {
        get {
            int year = PlayerPrefs.GetInt(KeyBirthYear, 0);
            int age = year > 0 ? DateTime.Now.Year - year : 0;
            var s = new State {
                AgeKnown = year > 0,
                ChildDirected = year > 0 && age < ChildAge,
                UnderAgeOfConsent = year > 0 && age < AgeOfConsent,
                DoNotSell = PlayerPrefs.GetInt(KeyDoNotSell, 0) == 1,
                Tracking = AdTracking.CurrentStatus,
            };
            s.Personalized = s.AgeKnown && !s.ChildDirected && !s.UnderAgeOfConsent && !s.DoNotSell
                && s.Tracking != AdTracking.Status.Denied && s.Tracking != AdTracking.Status.Restricted;
            return s;
        }
    }

    // The Age Check screen calls this with the year the player picked. Asked once, and not changeable after,
    // so a child can't just pick an older year straight away
    public static void SetBirthYear(int year) {
        if (PlayerPrefs.GetInt(KeyBirthYear, 0) > 0) return;
        PlayerPrefs.SetInt(KeyBirthYear, year);
        PlayerPrefs.Save();
    }

    // Settings > PRIVACY > "Do not sell or share my info" toggle (US)
    public static void SetDoNotSell(bool on) {
        PlayerPrefs.SetInt(KeyDoNotSell, on ? 1 : 0);
        PlayerPrefs.Save();
    }

    // Runs steps 1-3 and then calls done. Call from the main menu, once it's on screen (not on the very first frame:
    // Apple rejects apps that ask for tracking before the player has seen the app)
    public static void Run(Action done) {
        // TODO UI: when the age isn't known, show the "Age Check" panel; its CONTINUE button calls SetBirthYear and Run(done)
        // On Android, Google's consent callbacks arrive on the Android UI thread, not Unity's main thread. Running Unity
        // code there (PlayerPrefs, new GameObjects, MobileAds) blocked that thread and caused ANRs in 1.1.0, so each
        // callback is posted back to the thread Run was called on (Unity's main thread) before doing anything
        var main = SynchronizationContext.Current;
        void OnMain(Action action) {
            if (main != null) main.Post(_ => action(), null);
            else action();
        }
        var request = new ConsentRequestParameters { TagForUnderAgeOfConsent = Current.UnderAgeOfConsent };
        ConsentInformation.Update(request, updateError => OnMain(() => {
            if (updateError != null) {
                Debug.Log("[Ads] Consent info didn't update: " + updateError.Message);
                AskTracking(done);
                return;
            }
            // Shows Google's consent form only where the law needs it (EU/EEA/UK, some US states), and only once
            ConsentForm.LoadAndShowConsentFormIfRequired(formError => OnMain(() => {
                if (formError != null) Debug.Log("[Ads] Consent form: " + formError.Message);
                AskTracking(done);
            }));
        }));
    }

    // Whether ads may be requested: Google's consent answer allows it (or no answer is needed where the player is)
    public static bool CanRequestAds {
        get {
            try { return ConsentInformation.CanRequestAds(); }
            catch (Exception) { return false; }
        }
    }

    // Whether analytics may run. Where the GDPR applies, only once the player has allowed storage on their device (purpose 1
    // of the consent form). No answer yet counts as no. Never for a player known to be a child
    public static bool AnalyticsAllowed {
        get {
            if (Application.isEditor) return true;
            var state = Current;
            if (state.ChildDirected || state.UnderAgeOfConsent) return false;
            try {
                var status = ConsentInformation.ConsentStatus;
                if (status == ConsentStatus.NotRequired) return true;
                if (status != ConsentStatus.Obtained) return false;
                if (GoogleMobileAds.Api.ApplicationPreferences.GetInt("IABTCF_gdprApplies") != 1) return true;
                string purposes = GoogleMobileAds.Api.ApplicationPreferences.GetString("IABTCF_PurposeConsents");
                return !string.IsNullOrEmpty(purposes) && purposes[0] == '1';
            }
            catch (Exception) { return false; }
        }
    }

    // Whether the PRIVACY button has to be shown in Settings (it does wherever a consent form was shown)
    public static bool PrivacyOptionsRequired {
        get {
            try { return ConsentInformation.PrivacyOptionsRequirementStatus == PrivacyOptionsRequirementStatus.Required; }
            catch (Exception) { return false; }
        }
    }

    public static void ShowPrivacyOptions() {
        var main = SynchronizationContext.Current;
        ConsentForm.ShowPrivacyOptionsForm(error => {
            // Back to Unity's thread, as in Run. The new answer applies to analytics straight away
            Action after = () => {
                if (error != null) Debug.Log("[Ads] Privacy options: " + error.Message);
                FirebaseService.Begin();
            };
            if (main != null) main.Post(_ => after(), null);
            else after();
        });
    }

    static void AskTracking(Action done) {
        if (!Current.AgeKnown || Current.ChildDirected || !AdTracking.CanAsk) {
            done?.Invoke();
            return;
        }
        if (PlayerPrefs.GetInt(KeyExplainerSeen, 0) == 0) {
            // TODO UI: show the "Tracking Explainer" panel ("Allow tracking so the free ads you choose to watch are ones
            // you'd like. It keeps Netball Ultimate free."). Its CONTINUE button calls ExplainerDone(done).
            ExplainerDone(done);
            return;
        }
        AdTracking.Request(_ => done?.Invoke());
    }

    public static void ExplainerDone(Action done) {
        PlayerPrefs.SetInt(KeyExplainerSeen, 1);
        PlayerPrefs.Save();
        AdTracking.Request(_ => done?.Invoke());
    }
}
