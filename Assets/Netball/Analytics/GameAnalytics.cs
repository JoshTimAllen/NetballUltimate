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

    // Coins or gems that came in or went out since the given balances, and what for. Names are Firebase's standard ones
    public static void Money(string what, int coinsBefore, int gemsBefore) {
        var session = GameSession.Instance;
        if (session == null) return;
        Moved(what, "coins", session.Economy.State.coins - coinsBefore);
        Moved(what, "gems", session.Economy.State.gems - gemsBefore);
    }

    static void Moved(string what, string currency, int change) {
        if (change > 0) Log("earn_virtual_currency", ("virtual_currency_name", currency), ("value", change), ("source", what));
        else if (change < 0) Log("spend_virtual_currency", ("virtual_currency_name", currency), ("value", -change), ("item_name", what));
    }

    // The player wanted something they couldn't pay for
    public static void CantAfford(string what, PayWith pay) {
        var session = GameSession.Instance;
        Log("cant_afford", ("item_name", what), ("virtual_currency_name", pay == PayWith.Coins ? "coins" : "gems"),
            ("balance", session == null ? 0 : pay == PayWith.Coins ? session.Economy.State.coins : session.Economy.State.gems));
    }

    static readonly int[] Milestones = { 1, 3, 5, 10, 25, 50, 100, 250 };

    // Called after each finished match that a person played
    public static void MatchCounted(int matches) {
        if (Array.IndexOf(Milestones, matches) >= 0) Log("matches_" + matches);
        DescribePlayer();
    }

    // Once a day: how far the player has got
    const string KeyDaily = "analytics_daily";

    static void DailyReport(EconomyState state) {
        string today = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (PlayerPrefs.GetString(KeyDaily, "") == today) return;
        PlayerPrefs.SetString(KeyDaily, today);
        int levels = 0, items = state.inventory.Count;
        foreach (var a in state.athletes) {
            foreach (int level in a.level) levels += level;
            items += a.worn.Count;
        }
        Log("daily_report", ("matches", state.matches), ("days_played", state.days.Count), ("coins", state.coins),
            ("gems", state.gems), ("athletes", state.athletes.Count), ("training_levels", levels), ("items", items));
    }

    // What kind of player this is, so any report can be split by it
    public static void DescribePlayer() {
        var session = GameSession.Instance;
        if (!open || session == null || session.Economy == null) return;
        var state = session.Economy.State;
        Property("build_type", Debug.isDebugBuild ? "dev" : "release");
        Property("results_ad_group", RemoteSettings.AdGroup);
        Property("matches_played", Band(state.matches, 0, 1, 5, 10, 25, 50, 100));
        Property("days_played", Band(state.days.Count, 0, 1, 2, 4, 8, 15, 30));
        Property("athletes_owned", Band(state.athletes.Count, 0, 1, 2, 4, 7, 14));
        Property("difficulty", new[] { "easy", "normal", "hard" }[Mathf.Clamp(session.Settings.difficultyLevel, 0, 2)]);
        Property("team_gender", session.Team.ToString());
        Property("team_country", state.identity.IsCountry ? state.identity.country : "custom");
        Property("tutorial_done", session.TutorialSeen ? "yes" : "no");
        Property("has_paid", session.Economy.HasPaid ? "yes" : "no");
        DailyReport(state);
    }

    // 7 with starts 0, 1, 5, 10 is "5-9". The last one is open: "100+"
    public static string Band(int n, params int[] starts) {
        for (int i = starts.Length - 1; i >= 0; i--) {
            if (n < starts[i]) continue;
            if (i == starts.Length - 1) return starts[i] + "+";
            return starts[i + 1] - 1 == starts[i] ? starts[i].ToString() : starts[i] + "-" + (starts[i + 1] - 1);
        }
        return "0";
    }

    // The first few errors of a run, so a broken screen shows up in the reports
    const int MaxErrors = 3;
    static int errors;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void WatchErrors() {
        errors = 0;
        Application.logMessageReceived -= OnLog;
        Application.logMessageReceived += OnLog;
    }

    static void OnLog(string message, string stack, LogType type) {
        if (type != LogType.Exception || errors >= MaxErrors) return;
        errors++;
        Log("game_error", ("message", FirstLine(message)), ("code_line", FirstLine(stack)), ("on_screen", Screen));
    }

    // Cut to the length Firebase takes
    static string FirstLine(string text) {
        if (string.IsNullOrEmpty(text)) return "";
        text = text.Split('\n')[0].Trim();
        return text.Length <= 100 ? text : text.Substring(0, 100);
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
