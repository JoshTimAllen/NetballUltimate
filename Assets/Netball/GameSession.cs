using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// The app's top level: which scene is up, the settings for the next match, pausing, volume, and moving between
// the menu and a match. It survives scene changes and holds no match state, so a networked match can be started
// the same way later.
public class GameSession : MonoBehaviour {
    public const string MenuScene = "MainMenu";
    public const string MatchScene = "Play";
    public const string TrainingScene = "Training";

    public static readonly float[] VolumeLevels = { 0f, 0.35f, 0.7f, 1f };

    const string KeyDifficulty = "nb_difficulty";
    const string KeyQuarterMinutes = "nb_quarter_minutes";
    const string KeyQuarterCount = "nb_quarter_count";
    const string KeyVolume = "nb_volume";
    const string KeyBody = "nb_body";
    const string KeyTeamView = "nb_team_view";
    const string KeyLabels = "nb_labels";
    const string KeyMarkers = "nb_team_markers";
    const string KeyCameraZoom = "nb_camera_zoom";
    const string KeyCourtColour = "nb_court_colour";
    const string KeySwitch = "nb_switch";
    const string KeyThreeSecond = "nb_three_second";
    const string KeyRulesOff = "nb_rules_off";
    const string KeyPassShoot = "nb_pass_shoot";
    const string KeyWhistle = "nb_whistle";

    public static GameSession Instance { get; private set; }

    public MatchSettings Settings { get; } = new MatchSettings();
    public EconomyService Economy { get; private set; }   // coins, gems and training. Saved by EconomySave

    // Training: the athlete and stat the Training scene drills, and its score when it hands back to the menu (-1 for a
    // session left early). The menu turns the score into training points.
    public int TrainingAthleteId { get; private set; }
    public TrainableStat TrainingStat { get; private set; }
    public float? TrainingResult { get; set; }
    public string TrainingDrill { get; private set; }
    public int TrainingMovedAgain { get; private set; }

    // Practice: a court the player sets up themselves (PracticeTool), with no clock and no pay
    public bool Practice { get; private set; }

    // The tutorial. It starts by itself the first time the menu opens, and HOW TO PLAY > TUTORIAL plays it again. The step
    // it is on (0 when it isn't running) is kept in PlayerPrefs, so a trip to the Training scene picks up where it was.
    // Tutorial is true while the tutorial's own match is being played
    const string KeyTutorialDone = "nb_tutorial_done";
    const string KeyTutorialStep = "nb_tutorial_step";
    public bool Tutorial { get; private set; }
    public bool TutorialSeen { get { return PlayerPrefs.GetInt(KeyTutorialDone, 0) == 1; } }
    public int TutorialStep {
        get { return PlayerPrefs.GetInt(KeyTutorialStep, 0); }
        set { PlayerPrefs.SetInt(KeyTutorialStep, value); PlayerPrefs.Save(); }
    }

    // Done or skipped: it won't start by itself again
    public void EndTutorial() {
        PlayerPrefs.SetInt(KeyTutorialDone, 1);
        TutorialStep = 0;
        Tutorial = false;
    }

    // The lessons in the tutorial's match are over: it counts as seen (nobody is made to play that match again), and the
    // menu goes on from menuStep (the team steps)
    public void FinishTutorialLessons(int menuStep) {
        PlayerPrefs.SetInt(KeyTutorialDone, 1);
        TutorialStep = menuStep;
    }

    public int VolumeIndex { get; private set; } = 3;
    public bool IsPaused { get; private set; }
    public bool IsInMatch { get { return SceneManager.GetActiveScene().name == MatchScene; } }

    public event Action<bool> PauseChanged;

    // How this device takes part in the match: alone, as the host, or as a client of a host
    public NetRole Role { get; private set; } = NetRole.Offline;
    public string JoinAddress { get; private set; } = "";
    public ushort JoinPort { get; private set; } = NetballNet.DefaultPort;

    // The host shows its match to other devices on the local network (LAN), or only waits for an address (direct)
    public bool Advertise { get; private set; }

    // Returns the session, creating it if the game was started straight from a scene (e.g. in the editor)
    public static GameSession Ensure() {
        if (Instance == null) new GameObject("Game Session").AddComponent<GameSession>();
        return Instance;
    }

    void Awake() {
        if (Instance != null && Instance != this) {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        Application.targetFrameRate = 60;
        Screen.sleepTimeout = SleepTimeout.NeverSleep;

        // Release builds keep warnings and errors only: the match logs every pass, interception and net ping,
        // and each Debug.Log costs a stack trace on a phone. Development builds and the editor log everything
        if (!Debug.isDebugBuild) Debug.unityLogger.filterLogType = LogType.Warning;

        // Phones play in landscape: the court is wide
        Screen.autorotateToPortrait = false;
        Screen.autorotateToPortraitUpsideDown = false;
        Screen.autorotateToLandscapeLeft = true;
        Screen.autorotateToLandscapeRight = true;

        LoadPrefs();
        Economy = EconomySave.Load(DateTime.Now);
#if UNITY_EDITOR
        // Editor play only: plenty of coins and gems to test with. Builds keep the real balance
        Economy.State.coins = Math.Max(Economy.State.coins, EconomyTuning.DefaultCoins);
        Economy.State.gems = Math.Max(Economy.State.gems, EconomyTuning.DefaultGems);
#endif
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDestroy() {
        if (Instance == this) {
            Instance = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }
    }

    void Update() {
        // Escape pauses a match, and is the back button on Android. It is the app's key, not a seat's, so it is read here
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame && IsInMatch) {
            if (IsPaused) Resume();
            else Pause();
        }
    }

    // Phones pause when they are put away or a call comes in
    void OnApplicationPause(bool paused) {
        if (!paused) return;
        GameAnalytics.AppExit();
        Pause();
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode) {
        IsPaused = false;
        Time.timeScale = 1f;
        AudioListener.pause = false;
        PauseChanged?.Invoke(false);
    }

    // =========================================================
    //  PAUSE
    // =========================================================

    // The network match this device is in, if any. Pausing goes through it, so either player pauses both devices
    public NetballNet OnlineMatch { get; set; }

    public void Pause() {
        if (IsPaused || !IsInMatch) return;
        if (OnlineMatch != null) {
            OnlineMatch.RequestPause(true);
            return;
        }
        ApplyPause(true);
    }

    public void Resume() {
        if (!IsPaused) return;
        if (OnlineMatch != null) {
            OnlineMatch.RequestPause(false);
            return;
        }
        ApplyPause(false);
    }

    // Stops or starts the match on this device. The network calls this on both devices, so the match stops for everyone
    public void ApplyPause(bool paused) {
        if (IsPaused == paused) return;
        IsPaused = paused;
        Time.timeScale = paused ? 0f : 1f;   // the match is driven by scaled time, so it stops
        AudioListener.pause = paused;
        PauseChanged?.Invoke(paused);
    }

    // =========================================================
    //  NAVIGATION
    // =========================================================

    public void StartMatch(bool humanPlaysRed) {
        Role = NetRole.Offline;
        Practice = false;
        Tutorial = false;
        Settings.humanPlaysRed = humanPlaysRed;
        StartMatchScene();
    }

    // This device hosts a match. It plays red, and the other device joins it.
    // lan: the match is advertised on the local network, so other devices can find it without the address.
    public void StartHostedMatch(bool lan) {
        Role = NetRole.Host;
        Practice = false;
        Tutorial = false;
        Advertise = lan;
        Settings.humanPlaysRed = true;
        StartMatchScene();
    }

    // This device joins a host at the address and port, and plays green if the seat is free. LAN and direct join the same way.
    public void StartJoinedMatch(string address, ushort port = NetballNet.DefaultPort) {
        Role = NetRole.Client;
        Practice = false;
        Tutorial = false;
        JoinAddress = address;
        JoinPort = port;
        StartMatchScene();
    }

    public void StartPractice() {
        Role = NetRole.Offline;
        Practice = true;
        Tutorial = false;
        Settings.humanPlaysRed = true;
        StartMatchScene();
    }

    // The tutorial's match, against easy bots (see NetballGame and NetballTutorial)
    public void StartTutorialMatch(bool keepSeed = false) {
        Role = NetRole.Offline;
        Practice = false;
        Tutorial = true;
        Settings.humanPlaysRed = true;
        StartMatchScene(keepSeed);
    }

    // Opens the Training scene for one athlete and one stat's drill
    public void StartTraining(int athleteId, TrainableStat stat) {
        Role = NetRole.Offline;
        TrainingAthleteId = athleteId;
        TrainingStat = stat;
        TrainingResult = null;
        Resume();
        GameAnalytics.ShowScreen("training");
        LoadingScreen.Load(TrainingScene, false);
    }

    // The Training scene is done: back to the menu with the drill's score
    // drill and movedAgain (reps lost to the footwork rule) are for the reports
    public void FinishTraining(float score, string drill, int movedAgain) {
        TrainingResult = score;
        TrainingDrill = drill;
        TrainingMovedAgain = movedAgain;
        Resume();
        LoadingScreen.Load(MenuScene, false);
    }

    // keepSeed: a restart plays the same match again. The seed picks the bots' country, their faces and play styles and
    // the umpires, so the same seed brings back the same opposing team. A new match from the menu rolls a new one.
    void StartMatchScene(bool keepSeed = false) {
        if (!keepSeed) Settings.seed = UnityEngine.Random.Range(1, int.MaxValue);
        Resume();
        GameAnalytics.ShowScreen("loading_match");
        LoadingScreen.Load(MatchScene, true);
    }

    public void RestartMatch() {
        if (Role == NetRole.Client) {
            // Only the host can restart an online match. The pause menu hides RESTART for the guest
            return;
        }
        if (Role == NetRole.Host) {
            // The host restarts the match for both players, in this scene (see NetballGame.RestartOnline)
            Resume();
            OnlineRestartRequested?.Invoke(false);
            return;
        }
        if (Tutorial) {
            StartTutorialMatch(true);
            return;
        }
        Settings.humanPlaysRed = Practice || Settings.humanPlaysRed;
        StartMatchScene(true);
    }

    // The host's room: the online match goes back to its lobby on both devices, to change room settings and ready up again
    public void ReturnToLobby() {
        if (Role != NetRole.Host) return;
        Resume();
        OnlineRestartRequested?.Invoke(true);
    }

    // Raised on the host by RESTART (false) and BACK TO LOBBY (true). NetballGame handles both
    public event System.Action<bool> OnlineRestartRequested;

    public void ReturnToMenu() {
        // Leaving the tutorial's match. Once its lessons are done the saved step is the team's, and the menu goes on from
        // there. Before that: a new player's first go isn't done, so the menu offers the match again (the saved step stays
        // at the match); a replay (HOW TO PLAY > TUTORIAL) just ends
        if (Tutorial) {
            Tutorial = false;
            if (TutorialSeen && TutorialStep >= (int)NetballTutorial.Step.Match) EndTutorial();
        }
        Role = NetRole.Offline;
        Resume();
        LoadingScreen.Load(MenuScene, false);
    }

    public void Quit() {
        AdService.WhileLoading(Application.Quit);
    }

    // =========================================================
    //  SETTINGS
    // =========================================================

    public void SetDifficulty(int level) {
        Settings.difficultyLevel = Mathf.Clamp(level, 0, 2);
        SavePrefs();
    }

    public void SetQuarterMinutes(int index) {
        Settings.quarterMinutesIndex = Mathf.Clamp(index, 0, MatchSettings.QuarterMinuteOptions.Length - 1);
        SavePrefs();
    }

    public void SetQuarterCount(int index) {
        Settings.quarterCountIndex = Mathf.Clamp(index, 0, MatchSettings.QuarterCountOptions.Length - 1);
        SavePrefs();
    }

    public void SetPlayerLabels(bool on) {
        Settings.playerLabels = on;
        SavePrefs();
    }

    public void SetCameraZoom(int index) {
        Settings.cameraZoomIndex = Mathf.Clamp(index, 0, NetballCamera.ZoomScales.Length - 1);
        SavePrefs();
    }

    public void SetTeamMarkers(bool on) {
        Settings.teamMarkers = on;
        SavePrefs();
    }

    public void SetCourtColour(int index) {
        Settings.courtColourIndex = Mathf.Clamp(index, 0, NetballGame.CourtColours.Length - 1);
        SavePrefs();
    }

    public void SetSwitchButton(bool on) {
        Settings.switchButton = on;
        SavePrefs();
    }

    public void SetThreeSecondRule(bool on) {
        Settings.threeSecondRule = on;
        SavePrefs();
    }

    public void SetRule(MatchRule rule, bool on) {
        // The built-in rules are always on: nothing to switch
        if (((int)rule & MatchSettings.BuiltInRules) != 0) return;
        if (on) Settings.rulesOff &= ~(int)rule;
        else Settings.rulesOff |= (int)rule;
        SavePrefs();
    }

    // Every rule back on, the 3 second rule too
    public void SetAllRulesOn() {
        Settings.rulesOff = 0;
        Settings.threeSecondRule = true;
        SavePrefs();
    }

    public void SetPassShootIndex(int index) {
        Settings.game.passShootIndex = Mathf.Clamp(index, 0, GameSettings.PassShootOptions.Length - 1);
        SavePrefs();
    }

    public void SetWhistleIndex(int index) {
        Settings.game.whistleIndex = Mathf.Clamp(index, 0, GameSettings.WhistleOptions.Length - 1);
        SavePrefs();
    }

    public void SetBody(int index) {
        Settings.bodyIndex = Mathf.Clamp(index, 0, 2);
        SavePrefs();
    }

    // The team that plays matches, set in Settings
    public TeamGender Team { get { return (TeamGender)Mathf.Clamp(Settings.bodyIndex, 0, 2); } }

    // The team the team screen shows. Kept apart from the one that plays, so looking at another team changes nothing.
    // Until it's picked, it's the team that plays.
    public TeamGender TeamView {
        get { return (TeamGender)Mathf.Clamp(PlayerPrefs.GetInt(KeyTeamView, (int)Team), 0, 2); }
        set { PlayerPrefs.SetInt(KeyTeamView, (int)value); PlayerPrefs.Save(); }
    }

    public void SetVolume(int index) {
        VolumeIndex = Mathf.Clamp(index, 0, VolumeLevels.Length - 1);
        AudioListener.volume = VolumeLevels[VolumeIndex];
        SavePrefs();
    }

    void LoadPrefs() {
        Settings.difficultyLevel = PlayerPrefs.GetInt(KeyDifficulty, 1);
        Settings.quarterMinutesIndex = PlayerPrefs.GetInt(KeyQuarterMinutes, 1);
        Settings.quarterCountIndex = PlayerPrefs.GetInt(KeyQuarterCount, 1);
        VolumeIndex = PlayerPrefs.GetInt(KeyVolume, 3);
        Settings.bodyIndex = PlayerPrefs.GetInt(KeyBody, (int)TeamGender.Female);   // a netball game: female team by default
        Settings.playerLabels = PlayerPrefs.GetInt(KeyLabels, 0) == 1;
        Settings.teamMarkers = PlayerPrefs.GetInt(KeyMarkers, 1) == 1;
        Settings.cameraZoomIndex = Mathf.Clamp(PlayerPrefs.GetInt(KeyCameraZoom, 0), 0, NetballCamera.ZoomScales.Length - 1);
        Settings.courtColourIndex = Mathf.Clamp(PlayerPrefs.GetInt(KeyCourtColour, 6), 0, NetballGame.CourtColours.Length - 1);
        Settings.switchButton = PlayerPrefs.GetInt(KeySwitch, 0) == 1;
        Settings.threeSecondRule = PlayerPrefs.GetInt(KeyThreeSecond, 1) == 1;
        // Older saves may have the built-in rules switched off. They are always on now
        Settings.rulesOff = PlayerPrefs.GetInt(KeyRulesOff, 0) & ~MatchSettings.BuiltInRules;
        Settings.game.passShootIndex = PlayerPrefs.GetInt(KeyPassShoot, 1);
        Settings.game.whistleIndex = PlayerPrefs.GetInt(KeyWhistle, 1);
        AudioListener.volume = VolumeLevels[Mathf.Clamp(VolumeIndex, 0, VolumeLevels.Length - 1)];
    }

    void SavePrefs() {
        PlayerPrefs.SetInt(KeyDifficulty, Settings.difficultyLevel);
        PlayerPrefs.SetInt(KeyQuarterMinutes, Settings.quarterMinutesIndex);
        PlayerPrefs.SetInt(KeyQuarterCount, Settings.quarterCountIndex);
        PlayerPrefs.SetInt(KeyVolume, VolumeIndex);
        PlayerPrefs.SetInt(KeyBody, Settings.bodyIndex);
        PlayerPrefs.SetInt(KeyLabels, Settings.playerLabels ? 1 : 0);
        PlayerPrefs.SetInt(KeyMarkers, Settings.teamMarkers ? 1 : 0);
        PlayerPrefs.SetInt(KeyCameraZoom, Settings.cameraZoomIndex);
        PlayerPrefs.SetInt(KeyCourtColour, Settings.courtColourIndex);
        PlayerPrefs.SetInt(KeySwitch, Settings.switchButton ? 1 : 0);
        PlayerPrefs.SetInt(KeyThreeSecond, Settings.threeSecondRule ? 1 : 0);
        PlayerPrefs.SetInt(KeyRulesOff, Settings.rulesOff);
        PlayerPrefs.SetInt(KeyPassShoot, Settings.game.passShootIndex);
        PlayerPrefs.SetInt(KeyWhistle, Settings.game.whistleIndex);
        PlayerPrefs.Save();
    }
}
