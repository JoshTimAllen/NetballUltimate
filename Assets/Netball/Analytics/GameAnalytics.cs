using System;
using System.Collections.Generic;
using Firebase.Analytics;
using UnityEngine;

// The one place the game reports what players do, through Firebase Analytics. The events are listed in Docs/Analytics.md.
// Events wait in memory until the privacy questions are settled (FirebaseService), then are sent, or dropped if the player
// said no. Nothing here holds a name, an account or anything the player typed.
public static class GameAnalytics {
    const int MaxWaiting = 60;

    struct Waiting {
        public string name;
        public (string key, object value)[] data;
    }

    static readonly List<Waiting> waiting = new List<Waiting>();
    static bool open, closed;

    public static string Screen { get; private set; } = "start";

#if UNITY_EDITOR
    // Editor checks listen here to see each event
    public static event Action<string, (string key, object value)[]> Logged;
#endif

    // Consent is settled and Firebase is running: send what waited, and everything from now on
    public static void Open() {
        open = true;
        closed = false;
        foreach (var w in waiting) Send(w.name, w.data);
        waiting.Clear();
    }

    // No consent: drop what waited, and everything from now on
    public static void Close() {
        open = false;
        closed = true;
        waiting.Clear();
    }

    public static void Log(string name, params (string key, object value)[] data) {
#if UNITY_EDITOR
        Logged?.Invoke(name, data);
#endif
        if (closed) return;
        if (open) Send(name, data);
        else if (waiting.Count < MaxWaiting) waiting.Add(new Waiting { name = name, data = data });
    }

    static void Send(string name, (string key, object value)[] data) {
        try {
            var list = new Parameter[data.Length];
            for (int i = 0; i < data.Length; i++) list[i] = ToParameter(data[i].key, data[i].value);
            FirebaseAnalytics.LogEvent(name, list);
        }
        catch (Exception e) {
            Debug.LogWarning("[Analytics] " + name + " wasn't logged: " + e.Message);
        }
    }

    static Parameter ToParameter(string key, object value) {
        switch (value) {
            case int i: return new Parameter(key, (long)i);
            case long l: return new Parameter(key, l);
            case float f: return new Parameter(key, (double)f);
            case double d: return new Parameter(key, d);
            case bool b: return new Parameter(key, b ? 1L : 0L);
            default: return new Parameter(key, value == null ? "" : value.ToString());
        }
    }

    public static void Property(string name, string value) {
        if (!open) return;
        try { FirebaseAnalytics.SetUserProperty(name, value); }
        catch (Exception e) { Debug.LogWarning("[Analytics] " + name + " wasn't set: " + e.Message); }
    }

    // The screen in front of the player. Firebase's own "Exits" figure counts the last screen of each visit
    public static void ShowScreen(string screen) {
        screen = screen.ToLowerInvariant().Replace(' ', '_');
        if (Screen == screen) return;
        Screen = screen;
        Log("screen_view", ("screen_name", screen), ("screen_class", "Unity"));
    }

    // The app went to the background: where the player was. The last one of a visit is where they left
    public static void AppExit() {
        if (AdService.Showing) return;   // a full-screen ad also pauses the game
        var session = GameSession.Instance;
        var match = MatchAnalytics.Current;
        Log("app_exit",
            ("screen_name", Screen),
            ("mode", match != null ? match.Mode : "none"),
            ("quarter", match != null ? match.Quarter : 0),
            ("tutorial_step", session != null ? ((NetballTutorial.Step)session.TutorialStep).ToString() : "None"),
            ("visit_seconds", Mathf.RoundToInt(Time.realtimeSinceStartup)));
    }
}
