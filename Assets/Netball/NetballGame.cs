using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Builds one match at runtime from the settings the menu chose: hoops, the ball, the 14 players (ids 0-6 red, 7-13 green),
// the match rules, the human seat, the camera, the sound and the HUD. A hosted match is built the same way and then shared
// over the network. A joined match is built from the host's setup, and from then on it shows the host's state.
// Put this on one object in the Play scene. The court art stays as it is.
public class NetballGame : MonoBehaviour {
    const int PlayersPerTeam = 7;

    [Header("Look")]
    public Color redColour = new Color(0.9f, 0.18f, 0.18f);
    public Color greenColour = new Color(0.12f, 0.6f, 0.3f);

    // The court colours Settings offers. The first is the court as the scene has it
    public static readonly string[] CourtColourNames = { "ORANGE", "BLUE", "GREEN", "RED", "PURPLE", "GREY", "TAN" };
    public static readonly Color[] CourtColours = {
        new Color(0.992f, 0.647f, 0f), new Color(0.13f, 0.36f, 0.66f), new Color(0.2f, 0.47f, 0.3f), new Color(0.66f, 0.2f, 0.17f),
        new Color(0.38f, 0.26f, 0.56f), new Color(0.44f, 0.46f, 0.49f), new Color(0.8f, 0.6f, 0.38f) };
    public Color ballColour = new Color(1f, 0.97f, 0.85f);

    [Header("Controls")]
    public VariableJoystick moveJoystick;

    [Header("Bodies")]
    public GameObject maleModel;    // PlayerModelMale prefab
    public GameObject femaleModel;  // PlayerModelFemale prefab
    public GameObject maleShirt;    // MaleOutfit_1.fbx (its shirt is used and tinted)
    public GameObject femaleShirt;  // FemaleOutfit_1.fbx

    NetballMatch match;
    NetballBall ball;
    NetballController controller;
    NetballTeamBrain redBrain;
    NetballTeamBrain greenBrain;
    NetballNet net;
    NetballLobby lobby;
    GameObject bodyModel;
    bool mixedStandIns;             // a mixed match: athletes not on the roster alternate male and female
    GameObject bodyShirt;
    Material targetMat;
    NetballHUD hud;
    MatchSettings matchSettings;
    bool humanSeat;       // a person plays a seat on this device
    TeamSide humanTeam;   // the seat they play
    bool paid;            // the match has been paid out (once)

    // The net is white cord, like a real netball net. The ring is a strong orange, so it shows against the stands and the floor
    static readonly Color NetColour = new Color(0.93f, 0.93f, 0.9f);
    static readonly Color RingColour = new Color(1f, 0.5f, 0.1f);

    // The pole and arm are a deep blue, so they stand out from the orange court
    static readonly Color HoopColour = new Color(0.1f, 0.2f, 0.5f);

    // The padding round the foot of each pole
    static readonly Color PaddingColour = new Color(0.06f, 0.11f, 0.28f);

    void Start() {
        var session = GameSession.Ensure();

        if (session.Role == NetRole.Client) {
            // The lobby waits for the host to start. The match is built when the host's setup arrives
            net = gameObject.AddComponent<NetballNet>();
            net.LocalRoster = session.Economy.LineupSnapshots(session.Team);
            net.LocalDress = session.Economy.Dress(session.Team);
            net.SetupReceived += OnSetupReceived;
            net.Disconnected += OnDisconnected;
            net.Full += OnMatchFull;
            net.RoomChangedByHost += OnRoomChanged;
            lobby = gameObject.AddComponent<NetballLobby>();
            lobby.Setup(net, false, "CONNECTED TO THE HOST");
            session.OnlineMatch = net;
            net.PauseChanged += session.ApplyPause;
            net.JoinHost(session.JoinAddress, session.JoinPort);
            GameAnalytics.ShowScreen("lobby_guest");
            LoadingScreen.SceneReady();
            return;
        }

        MatchSettings settings = session.Settings;
        if (session.Practice) {
            // Practice starts with the three second rule off. The saved settings stay as they are.
            settings = Copy(settings);
            settings.threeSecondRule = false;
        }
        if (session.Tutorial) {
            // The tutorial's match: the easiest bots, four one-minute quarters, no three second rule while learning, and every other rule on whatever the settings say
            settings = Copy(settings);
            settings.difficultyLevel = 0;
            settings.quarterMinutesIndex = 0;
            settings.quarterCountIndex = MatchSettings.QuarterCountOptions.Length - 1;
            settings.threeSecondRule = false;
            settings.rulesOff = 0;
            settings.humanPlaysRed = true;
        }
        if (session.Role == NetRole.Host) {
            // Player 1 (red) waits in the lobby. The match is built when player 2 has joined and both players are ready
            net = gameObject.AddComponent<NetballNet>();
            net.LocalRoster = session.Economy.LineupSnapshots(session.Team);
            net.LocalDress = session.Economy.Dress(session.Team);
            net.OpenRoom(session.Settings.game);
            net.MatchStarting += BeginHostedMatch;
            session.OnlineRestartRequested += OnHostRoomRequest;
            lobby = gameObject.AddComponent<NetballLobby>();
            string address = session.Advertise ? "FOUND ON THIS WI-FI" : "THE OTHER PLAYER JOINS AT " + NetballNet.LocalAddress();
            lobby.Setup(net, true, address);
            net.PauseChanged += session.ApplyPause;
            if (net.StartListening(NetballNet.DefaultPort, session.Advertise)) session.OnlineMatch = net;
            else {
                GameAnalytics.Log("online_lost", ("when", "host_failed"));
                lobby.Notice("COULD NOT HOST - TRY AGAIN");
            }
            GameAnalytics.ShowScreen("lobby_host");
            LoadingScreen.SceneReady();
            return;
        }

        // Your team plays in your kit and name. The bots play as a country picked from the match seed, all in its basic kit
        bool you = settings.humanPlaysRed;
        TeamDress yours = session.Economy.Dress(session.Team);
        TeamDress red = you ? yours : BotCountry(settings.seed, "");
        TeamDress green = BotCountry(settings.seed * 7 + 3, red.country);
        // Built a frame at a time, so the loading screen can show how far it is
        StartCoroutine(StartOffline(session, settings, you, red, green));
    }

    IEnumerator StartOffline(GameSession session, MatchSettings settings, bool you, TeamDress red, TeamDress green) {
        var steps = BuildRoutine(settings, you, TeamSide.Red, you ? session.Economy.LineupSnapshots(session.Team) : null, null, red, green);
        while (steps.MoveNext()) yield return steps.Current;
        gameObject.AddComponent<MatchAnalytics>().Setup(match, settings, you, TeamSide.Red);
        if (session.Practice) {
            match.Begin();   // the score at 0 and the ends as in the first quarter. The tool then sets the court up
            var practice = gameObject.AddComponent<PracticeTool>();
            practice.Setup(this, match, controller, GetComponent<NetballInput>(), GameObject.Find("GAME UI/Canvas").transform, settings.difficultyLevel);
            LoadingScreen.SceneReady();
            yield break;
        }
        if (session.Tutorial) {
            // The player's side takes the first centre pass, so the first steps have a ball to practise with
            match.FirstCentrePass = TeamSide.Red;
            var tutorial = gameObject.AddComponent<NetballTutorial>();
            tutorial.SetupMatch(match, controller, greenBrain, GameObject.Find("GAME UI/Canvas").transform);
        }
        else if (you) {
            // A person's own offline match: the first time each rule is called, a card says what it means
            var tips = gameObject.AddComponent<NetballTutorial>();
            tips.SetupTips(match, controller, GameObject.Find("GAME UI/Canvas").transform);
        }
        match.Begin();
        LoadingScreen.SceneReady();
    }

    void OnDestroy() {
        if (GameSession.Instance == null) return;
        GameSession.Instance.OnlineRestartRequested -= OnHostRoomRequest;
        // The match is over for this device once its scene goes, so pausing no longer goes through it
        if (GameSession.Instance.OnlineMatch == net) GameSession.Instance.OnlineMatch = null;
    }

    // Host, online: RESTART MATCH and REMATCH start the match over for both players, with the same teams. BACK TO LOBBY takes
    // both players to the lobby, where the room's settings can change. The match waits there, and the lobby's countdown
    // starts it over (BeginHostedMatch)
    void OnHostRoomRequest(bool toLobby) {
        if (match == null || net == null) return;
        StartOver(matchSettings);
        if (!toLobby) {
            net.SendRestart();
            return;
        }
        match.Held = true;
        net.ReturnToLobby();
        lobby.Reopen("CHANGE THE ROOM, THEN BOTH PRESS READY");
    }

    // Guest, online: the host restarted the match, went back to the lobby, or started again from it. The host's snapshots
    // bring the score and the players. What this device counts and shows itself starts again here
    void OnRoomChanged(NetballNet.RoomChange change, GameSettings game) {
        if (match == null) return;
        paid = false;
        hud.ShowPayout("");
        match.Ball.ResetStats();
        if (change == NetballNet.RoomChange.ToLobby) {
            lobby.Reopen("THE HOST WENT BACK TO THE LOBBY");
        }
        else if (change == NetballNet.RoomChange.Rematch) {
            matchSettings.game = game;
            match.ConfigureGame(game);
            lobby.Close();
        }
    }

    // The same match from the line-up: same seed, so the same teams and players, with the score at 0
    void StartOver(MatchSettings settings) {
        if (MatchAnalytics.Current != null) MatchAnalytics.Current.Left();
        matchSettings = settings;
        match.Configure(settings);
        match.Held = false;
        paid = false;
        hud.ShowPayout("");
        match.Begin();
    }

    // The host's setup arrived: build the same match, with the same seed, and show the host's state from now on
    void OnSetupReceived(NetballSetup setup) {
        MatchSettings settings = Copy(GameSession.Ensure().Settings);
        settings.seed = setup.seed;
        settings.quarterMinutesIndex = setup.quarterMinutesIndex;
        settings.quarterCountIndex = setup.quarterCountIndex;
        settings.difficultyLevel = setup.difficultyLevel;
        settings.threeSecondRule = setup.threeSecondRule;
        settings.rulesOff = setup.rulesOff;
        settings.bodyIndex = setup.bodyIndex;
        settings.game = setup.game;
        Build(settings, setup.hasSeat, setup.seat, setup.redLineup, setup.greenLineup, setup.redDress, setup.greenDress);
        net.AttachClient(match);
        lobby.Close();
    }

    // The host went away, or the connection dropped. Say so, then go back to the menu.
    void OnDisconnected(string reason) {
        MatchAnalytics.ExitBy = "disconnected";
        GameAnalytics.Log("online_lost", ("when", match != null ? "match" : "lobby"));
        if (match != null) match.ShowRemoteNotice(reason.ToUpper(), new Color(1f, 0.35f, 0.35f));
        else if (lobby != null) lobby.Notice(reason.ToUpper());
        Invoke(nameof(LeaveMatch), 2.5f);
    }

    // The host already has two players, so this device can't join
    void OnMatchFull() {
        GameAnalytics.Log("online_lost", ("when", "full"));
        lobby.Notice("THAT MATCH IS FULL");
        Invoke(nameof(LeaveMatch), 2.5f);
    }

    // Both players are ready: this device builds the match, with red here and green for the guest, and the match begins
    void BeginHostedMatch() {
        if (match != null) {
            // Back in the lobby after a match: the same match starts over, with the room's settings as they are now
            MatchSettings again = Copy(matchSettings);
            again.game = net.MatchGame.Clone();
            StartOver(again);
            net.BeginRematch(again);
            lobby.Close();
            return;
        }
        // The room's game settings (or the host's main ones, when the host chose them) are what the match is played with
        MatchSettings settings = Copy(GameSession.Ensure().Settings);
        settings.game = net.MatchGame.Clone();
        Build(settings, true, TeamSide.Red, net.LocalRoster, net.GuestRoster, net.LocalDress, net.GuestDress);
        net.BeginHostedMatch(match, greenBrain, settings);
        lobby.Close();
        match.Begin();
    }

    void LeaveMatch() {
        GameSession.Ensure().ReturnToMenu();
    }

    // A person's match is paid once, at full time. Quitting before full time pays nothing, and an AI-only match pays nothing.
    // It is checked each frame, so a client pays from the phase the host sends.
    void Update() {
        RefreshAdOffer();
        if (paid || !humanSeat || match == null || match.CurrentPhase != NetballMatch.Phase.FullTime) return;
        paid = true;
        PayMatch();
    }

    // The results card's WATCH AD button: +50% of the match's coins, offered once the match is paid and an ad is ready
    string payoutLine = "";
    bool adWired;
    float adRefreshAt;

    void RefreshAdOffer() {
        if (hud == null || hud.WatchAdButton == null || Time.unscaledTime < adRefreshAt) return;
        adRefreshAt = Time.unscaledTime + 0.5f;
        var button = hud.WatchAdButton;
        if (!adWired) {
            adWired = true;
            button.onClick.AddListener(WatchAdForCoins);
        }
        var session = GameSession.Ensure();
        bool show = paid && !session.Practice && match != null && match.CurrentPhase == NetballMatch.Phase.FullTime
            && session.Economy.CanDoubleLastMatch && AdService.Instance != null && AdService.Instance.CanShow(AdPlacement.MatchDouble);
        if (button.gameObject.activeSelf != show) {
            button.gameObject.SetActive(show);
            if (show) GameAnalytics.Log("ad_offer", ("placement", AdPlacement.MatchDouble.ToString()));
        }
        if (show) {
            var label = button.GetComponentInChildren<UnityEngine.UI.Text>();
            if (label != null) label.text = "WATCH AD  +" + session.Economy.DoubleCoins.ToString("N0") + " COINS";
        }
    }

    void WatchAdForCoins() {
        AdService.Ensure().Show(AdPlacement.MatchDouble, result => {
            if (result != AdResult.Completed) return;
            var economy = GameSession.Ensure().Economy;
            int coinsBefore = economy.State.coins, gemsBefore = economy.State.gems;
            int bonus = economy.DoubleLastMatch(System.DateTime.Now);
            EconomySave.Save(economy);
            GameAnalytics.Money("ad_match_double", coinsBefore, gemsBefore);
            if (bonus > 0 && hud != null) hud.ShowPayout(payoutLine + "   +" + bonus.ToString("N0") + " FROM AD");
            adRefreshAt = 0f;
        });
    }

    void PayMatch() {
        var session = GameSession.Ensure();
        if (session.Practice) {
            hud.ShowPayout("PRACTICE MATCH: NO COINS");
            return;
        }
        var economy = session.Economy;
        var report = new MatchReport {
            goalsFor = humanTeam == TeamSide.Red ? match.RedScore : match.GreenScore,
            goalsAgainst = humanTeam == TeamSide.Red ? match.GreenScore : match.RedScore,
            minutes = Mathf.RoundToInt(matchSettings.QuarterSeconds / 60f) * matchSettings.QuarterCount,
            difficulty = matchSettings.difficultyLevel,
            friendMatch = session.Role != NetRole.Offline,
        };
        System.DateTime now = System.DateTime.Now;
        int coinsBefore = economy.State.coins, gemsBefore = economy.State.gems;
        MatchPayout payout = economy.SettleMatch(report, now);
        EconomySave.Save(economy);
        GameAnalytics.Money("match", coinsBefore, gemsBefore);
        GameAnalytics.MatchCounted(economy.State.matches);

        string line = "+" + payout.total.ToString("N0") + " COINS";
        if (report.friendMatch) line += "   FRIEND MATCH: HALF PAY";
        payoutLine = line;
        hud.ShowPayout(line);
    }

    // A copy, so changes made here don't reach the menu's settings
    static MatchSettings Copy(MatchSettings source) {
        return JsonUtility.FromJson<MatchSettings>(JsonUtility.ToJson(source));
    }

    // Builds the court, the athletes, the rules, the view and the HUD. hasHumanSeat puts a person in humanSide's seat.
    // All at once, for a match that starts from a lobby
    void Build(MatchSettings settings, bool hasHumanSeat, TeamSide humanSide, AthleteSnapshot[] redLineup, AthleteSnapshot[] greenLineup, TeamDress redDress, TeamDress greenDress) {
        var steps = BuildRoutine(settings, hasHumanSeat, humanSide, redLineup, greenLineup, redDress, greenDress);
        while (steps.MoveNext()) { }
        gameObject.AddComponent<MatchAnalytics>().Setup(match, settings, hasHumanSeat, humanSide);
    }

    // What building a match is made of, for the loading screen's bar: the court and the ball, 14 athletes, 2 umpires, 10
    // substitutes, 2 bench officials and 8 courtside spectators, the rest
    const int BuildSteps = 38;
    int builtSteps;
    float buildStarted;

    void Step(string what) {
        builtSteps++;
        LoadingScreen.Building(builtSteps / (float)BuildSteps, what);
    }

    // The same build a step at a time: it yields after each athlete and umpire, which is where a first bake takes its time.
    // The athletes' own scripts stay off until the whole match is built (see EnablePlayers), so no half-built match runs.
    IEnumerator BuildRoutine(MatchSettings settings, bool hasHumanSeat, TeamSide humanSide, AthleteSnapshot[] redLineup, AthleteSnapshot[] greenLineup, TeamDress redDress, TeamDress greenDress) {
        builtSteps = 0;
        buildStarted = Time.realtimeSinceStartup;
        matchSettings = settings;
        NetballMatch.SetTeamNames(redDress.name, greenDress.name);
        humanSeat = hasHumanSeat;
        humanTeam = humanSide;

        // Your court (CourtBounds) drives the zones and goal circles. Without it the rules use their built-in numbers.
        NetballRules.Court = FindAnyObjectByType<CourtBounds>();
        Debug.Log(NetballRules.Court != null
            ? "[Netball] Court: using the Court Bounds in the scene"
            : "[Netball] Court: no Court Bounds in the scene, using the built-in court numbers");

        PaintCourt(GameSession.Ensure().Settings.courtColourIndex);

        if (moveJoystick == null) moveJoystick = FindAnyObjectByType<VariableJoystick>();
        var input = gameObject.AddComponent<NetballInput>();
        input.moveJoystick = moveJoystick;

        var redMaterial = MakeToonMaterial(redColour);
        var greenMaterial = MakeToonMaterial(greenColour);
        var skinMaterial = MakeMaterial(new Color(0.85f, 0.7f, 0.55f));
        var ringMaterial = MakeMaterial(Color.white);
        targetMat = MakeMaterial(new Color(1f, 0.85f, 0.2f));
        var hoopMaterial = MakeMaterial(HoopColour);

        var nets = new[] { BuildHoop(NetballRules.HoopDistance, hoopMaterial), BuildHoop(-NetballRules.HoopDistance, hoopMaterial) };

        // The ball
        var ballGo = new GameObject("Ball");
        ballGo.transform.SetParent(transform, true);
        // The volleyball model, scaled and centred so it fills the ball's radius
        BallModel(ballGo.transform);
        ball = ballGo.AddComponent<NetballBall>();
        // The ball isn't synced by position: every device flies it from the throws and catches it is sent (see NetballBall)
        // Backspin on the ball in the air, a soft shadow under it, and the nets watch it go through
        ballGo.AddComponent<BallSpin>();
        ballGo.AddComponent<BallShadow>();
        foreach (var net in nets) net.Watch(ballGo.transform);

        // The match rules live on this object. The menu's settings set the quarter length and count
        match = GetComponent<NetballMatch>();
        if (match == null) match = gameObject.AddComponent<NetballMatch>();
        match.enabled = false;   // on again at the end of the build, so it never runs before the athletes are in
        match.Configure(settings);

        redBrain = new NetballTeamBrain(TeamSide.Red, match, ball, settings.Difficulty);
        redBrain.HumanSeat = hasHumanSeat && humanSide == TeamSide.Red;
        greenBrain = new NetballTeamBrain(TeamSide.Green, match, ball, settings.Difficulty);
        greenBrain.HumanSeat = hasHumanSeat && humanSide == TeamSide.Green;

        lookSeed = settings.seed;
        bodyModel = settings.bodyIndex == 1 ? femaleModel : maleModel;
        bodyShirt = settings.bodyIndex == 1 ? femaleShirt : maleShirt;
        mixedStandIns = settings.bodyIndex == (int)TeamGender.Mixed;
        // The human's athletes: their lineup, and only in a match played on this device. A friend match would need the other
        // device to have the same athletes, so it rolls its athletes as before until the roster travels with the setup.
        Step("COURT AND BALL");
        yield return null;
        var red = SpawnTeam(redBrain, redMaterial, skinMaterial, ringMaterial, redLineup, redDress);
        while (red.MoveNext()) yield return null;
        var green = SpawnTeam(greenBrain, greenMaterial, skinMaterial, ringMaterial, greenLineup, greenDress);
        while (green.MoveNext()) yield return null;

        match.Setup(ball, redBrain, greenBrain);

        // Two umpires, one on each sideline, each taking a half. Each is a man or a woman from the match seed, so both devices agree
        var umpireRng = new System.Random(settings.seed * 17 + 5);
        foreach (float umpireSide in new[] { 1f, -1f }) {
            bool female = umpireRng.NextDouble() < 0.5;
            NetballUmpire.Spawn(transform, female ? femaleModel : maleModel, female, umpireSide, ball, umpireRng);
            Step("UMPIRES");
            yield return null;
        }
        // The substitutes and bench officials, on the benches in the Play scene
        var benches = FindAnyObjectByType<TeamBenches>();
        if (benches != null && bodyModel != null) {
            var seating = SeatBenches(benches, redDress, greenDress, settings.seed);
            while (seating.MoveNext()) yield return null;
        }

        EnablePlayers(redBrain);
        EnablePlayers(greenBrain);
        match.enabled = true;

        // Sound: the match raises sound events and this plays them
        var sound = GetComponent<NetballAudio>();
        if (sound == null) sound = gameObject.AddComponent<NetballAudio>();
        sound.Setup(match);

        // The scorer's cheer and the teammates' applause after a goal, and the teams at full time
        var celebration = GetComponent<GoalCelebration>();
        if (celebration == null) celebration = gameObject.AddComponent<GoalCelebration>();
        celebration.Setup(match);

        // The crowd in the stands (an object in the Play scene) stands up for the goals
        var crowd = FindAnyObjectByType<StadiumCrowd>();
        if (crowd != null) crowd.Setup(match);

        // The human seat is red. Watching the AI leaves the seat empty.
        controller = gameObject.AddComponent<NetballController>();
        controller.Setup(match, ball, input, humanSide);
        controller.enabled = hasHumanSeat;

        var cam = Camera.main;
        NetballCamera rig = null;
        if (cam != null) {
            rig = cam.gameObject.AddComponent<NetballCamera>();
            rig.Setup(controller, ball, match);
            match.ShotTaken += rig.ShowAIShot;
            // The teams line up facing the camera's side of the court
            match.lineUpTowardZ = cam.transform.forward.z > 0f ? -1f : 1f;
        }

        // The HUD is laid out under the game canvas in the Play scene
        var canvas = GameObject.Find("GAME UI/Canvas").GetComponent<Canvas>();

        hud = gameObject.AddComponent<NetballHUD>();
        hud.Setup(match, ball, controller, input, canvas, hasHumanSeat, rig);

        // Interceptions and blocks: a call-out on the HUD and a swell from the crowd
        var moments = gameObject.AddComponent<PlayMoments>();
        moments.Setup(match);
        hud.WatchMoments(moments);
        sound.WatchMoments(moments);
        if (crowd != null) crowd.WatchMoments(moments);
        var bench = FindAnyObjectByType<TeamBenches>();
        if (bench != null) bench.Watch(match, moments);
        Step("SCREEN");
        Debug.Log("[Netball] match built in " + (Time.realtimeSinceStartup - buildStarted).ToString("F2") + " s. Characters baked so far: " + CharacterBakeCache.Baked + ", kept bakes reused: " + CharacterBakeCache.Reused + ", looks kept: " + CharacterBakeCache.Stored);
    }

    // Each team's five substitutes on their bench, in the team's dress with looks from the match seed (so both devices agree),
    // and the scorer and timekeeper in black and white on the middle bench. They stay animated (BenchPerson); the courtside
    // fans are posed sitting and baked (TeamBenches)
    IEnumerator SeatBenches(TeamBenches benches, TeamDress redDress, TeamDress greenDress, int seed) {
        benches.Release();
        var skinMaterial = MakeMaterial(new Color(0.85f, 0.7f, 0.55f));
        foreach (TeamSide side in new[] { TeamSide.Red, TeamSide.Green }) {
            Transform bench = side == TeamSide.Red ? benches.redBench : benches.greenBench;
            if (bench == null) continue;
            TeamDress dress = side == TeamSide.Red ? redDress : greenDress;
            var kitColour = new Color(dress.topR, dress.topG, dress.topB);
            var kit = MakeToonMaterial(kitColour);
            var shorts = new Color(dress.bottomR, dress.bottomG, dress.bottomB);
            int firstId = 100 + (side == TeamSide.Red ? 0 : TeamBenches.Subs);
            for (int i = 0; i < TeamBenches.Subs; i++) {
                bool female = mixedStandIns ? i % 2 == 0 : bodyModel == femaleModel;
                var go = new GameObject(side + " Sub " + (i + 1));
                go.transform.SetParent(transform, true);
                benches.Spot(bench, i, TeamBenches.Subs, out Vector3 at, out Quaternion facing);
                go.transform.SetPositionAndRotation(at, facing);
                AthleteSnapshot look = dress.Dress(StandInLook(female, lookSeed, firstId + i));
                var model = AthleteLook.Build(go.transform, female ? femaleModel : maleModel, female ? femaleShirt : maleShirt, look, kit, skinMaterial, "Body Model");
                AthleteLook.Style(go.transform, null, look, kitColour, shorts, true);
                benches.Seat(model, female, side, false, match, seed * 97 + firstId + i);
                Step("BENCHES");
                yield return null;
            }
        }
        if (benches.officialsBench != null) {
            var rng = new System.Random(seed * 23 + 11);
            string[] jobs = { "Scorer", "Timekeeper" };
            for (int i = 0; i < jobs.Length; i++) {
                bool female = rng.NextDouble() < 0.5;
                var go = new GameObject("Bench " + jobs[i]);
                go.transform.SetParent(transform, true);
                // Two of four places, with a gap between them
                benches.Spot(benches.officialsBench, i * 2 + 1, 4, out Vector3 at, out Quaternion facing);
                go.transform.SetPositionAndRotation(at, facing);
                var model = Instantiate(female ? femaleModel : maleModel, go.transform);
                model.name = "Body Model";
                var body = model.GetComponentInChildren<AdvancedPeopleSystem.CharacterCustomization>();
                if (body != null) AthleteLook.DressUmpire(body, female ? 1 : 0, rng, true);
                benches.Seat(model, female, TeamSide.Red, true, match, seed * 97 + 200 + i);
                Step("BENCHES");
                yield return null;
            }
        }
        // Spectators for the courtside chairs in everyday clothes, men and women in turn. Some wear a top in one team's
        // colour, the rest their own colours. Each is built once and copied across the chairs (TeamBenches.FillChairs)
        var fans = new List<GameObject>();
        if (benches.chairs != null && benches.chairs.Length > 0) {
            var fanRng = new System.Random(seed * 41 + 7);
            for (int i = 0; i < TeamBenches.Fans; i++) {
                bool female = i % 2 == 0;
                // Two supporters of each team; the other four each in a different colour of their own
                Color top = AthleteLook.FanColour(i, seed);
                if (i % 4 == 1) top = new Color(redDress.topR, redDress.topG, redDress.topB);
                else if (i % 4 == 3) top = new Color(greenDress.topR, greenDress.topG, greenDress.topB);
                var go = new GameObject("Fan " + (i + 1));
                go.transform.SetParent(transform, false);
                go.transform.SetPositionAndRotation(new Vector3(0f, -20f, 0f), Quaternion.identity);   // out of sight until copied
                var model = Instantiate(female ? femaleModel : maleModel, go.transform);
                model.name = "Body Model";
                var body = model.GetComponentInChildren<AdvancedPeopleSystem.CharacterCustomization>();
                if (body != null) AthleteLook.DressFan(body, female ? 1 : 0, fanRng, top, true);
                benches.Sit(model, female);
                fans.Add(go);
                Step("BENCHES");
                yield return null;
            }
        }
        yield return null;
        benches.FreezePosed();
        benches.FillChairs(fans, seed, transform);
    }

    // The athletes' scripts were left off while the match was built, so nothing ran half-built
    static void EnablePlayers(NetballTeamBrain brain) {
        foreach (var player in brain.players) player.enabled = true;
    }

    // A team's athletes. Everyone wears the team's dress (TeamDress): the roster athletes and those filling empty places.
    // The marker under their feet keeps the side's colour, so the two teams are easy to tell apart whatever they wear
    IEnumerator SpawnTeam(NetballTeamBrain brain, Material teamMaterial, Material skinMaterial, Material ringMaterial, AthleteSnapshot[] lineup, TeamDress dress) {
        wear[(int)brain.side] = new TeamWear {
            dress = dress, marker = teamMaterial, skin = skinMaterial, ring = ringMaterial,
            shirt = MakeToonMaterial(new Color(dress.topR, dress.topG, dress.topB)),
            shorts = new Color(dress.bottomR, dress.bottomG, dress.bottomB)
        };
        int firstId = brain.side == TeamSide.Red ? 0 : PlayersPerTeam;
        foreach (PlayerRole role in System.Enum.GetValues(typeof(PlayerRole))) {
            var go = new GameObject(brain.side + " " + role);
            go.transform.SetParent(transform, true);

            var player = go.AddComponent<NetballPlayer>();
            player.enabled = false;   // on again in EnablePlayers, once the whole match is built
            player.Init(match, firstId + (int)role, brain.side, role);
            // Every device runs every athlete from the input the moving device sends, and the sync only nudges it into place
            var sync = go.AddComponent<StarNetworkTransform>();
            sync.netId = (ushort)player.id;
            sync.gameDrivesMovement = true;

            // Each player gets their own style from the match's seeded numbers, so the same match replays the same way
            player.SetStyle(
                match.RandomRange(0.7f, 1.4f),
                match.RandomRange(0.7f, 0.95f),
                match.RandomRange(0.8f, 1.25f),
                match.RandomRange(-0.9f, 0.9f));
            player.RollAttributes(lineup);
            DressPlayer(player, lineup == null ? AthleteSnapshot.Empty() : lineup[(int)role], firstId + (int)role);

            Vector3 home = NetballRules.HomeSpot(brain.side, role);
            go.transform.position = home;
            go.transform.rotation = Quaternion.LookRotation(-home.normalized, Vector3.up);

            brain.players.Add(player);
            Step(brain.side == TeamSide.Red ? "RED TEAM" : "GREEN TEAM");
            yield return null;
        }
    }

    // What each team wears, kept so the practice tool can put another athlete in a place
    class TeamWear {
        public TeamDress dress;
        public Material shirt, marker, skin, ring;
        public Color shorts;
    }
    readonly TeamWear[] wear = new TeamWear[2];

    // Gives a player their body: a roster athlete's, or a stand-in's look (standInId) from the match seed. A player who
    // already has one changes into the new one, which is how the practice tool swaps athletes
    public void DressPlayer(NetballPlayer player, AthleteSnapshot athlete, int standInId) {
        var team = wear[(int)player.side];
        var go = player.gameObject;
        var look = go.GetComponent<NetballPlayerBody>();
        if (look == null) look = go.AddComponent<NetballPlayerBody>();
        else {
            for (int i = go.transform.childCount - 1; i >= 0; i--) {
                var old = go.transform.GetChild(i);
                old.SetParent(null, false);   // out of the way at once: Destroy only happens at the end of the frame
                old.gameObject.SetActive(false);
                Destroy(old.gameObject);
            }
        }
        Material kit = athlete.present && athlete.kit != Cosmetics.DefaultKit ? MakeToonMaterial(KitColour(athlete.kit)) : team.shirt;
        // Each roster athlete has their own body and skin. Athletes that are not on the roster use the match's body, which
        // for a mixed match alternates down the positions.
        bool female = athlete.present ? athlete.body == 1 : mixedStandIns ? standInId % PlayersPerTeam % 2 == 1 : bodyModel == femaleModel;
        GameObject model = female ? femaleModel : maleModel;
        GameObject outfit = female ? femaleShirt : maleShirt;
        Material skin = athlete.present ? MakeMaterial(new Color(AthleteAppearance.SkinR(athlete.skinTone), AthleteAppearance.SkinG(athlete.skinTone), AthleteAppearance.SkinB(athlete.skinTone))) : team.skin;
        look.Build(kit, skin, team.ring, model, outfit, targetMat, team.marker);
        // The team markers are a setting on this device (an online match uses each player's own)
        if (!GameSession.Ensure().Settings.teamMarkers) go.transform.Find("Team Marker").gameObject.SetActive(false);
        look.Female = female;
        AthleteSnapshot styled = team.dress.Dress(athlete.present ? athlete : StandInLook(female, lookSeed, standInId));
#if UNITY_EDITOR
        if (EditorLookOverride != null) styled = EditorLookOverride(player.side, styled);
#endif
        look.ApplyStyle(styled, team.shorts);
        player.athleteName = athlete.present && !string.IsNullOrEmpty(athlete.name) ? athlete.name : "";
    }

    // A goal: a padded pole, the arm, and the ring with its net (HoopNet), all at the hoop position for the side that attacks it
    HoopNet BuildHoop(float hoopX, Material material) {
        float sign = Mathf.Sign(hoopX);
        var root = new GameObject(sign > 0 ? "Hoop +X" : "Hoop -X");
        root.transform.SetParent(transform, true);
        const float ringRadius = 0.23f;
        float poleX = hoopX + sign * 0.7f;

        Primitive(root.transform, PrimitiveType.Cylinder, "Pole",
            new Vector3(poleX, 1.6f, 0f), new Vector3(0.1f, 1.6f, 0.1f), material);
        // The arm holds the ring from behind: it runs from the pole to the back of the ring, not across the opening
        float armLength = 0.7f - ringRadius + 0.005f;
        Primitive(root.transform, PrimitiveType.Cube, "Arm",
            new Vector3(poleX - sign * armLength * 0.5f, NetballRules.HoopHeight, 0f), new Vector3(armLength, 0.05f, 0.05f), material);

        PolePadding(root.transform, new Vector3(poleX, 0f, 0f));
        return RingAndNet(root.transform, new Vector3(hoopX, NetballRules.HoopHeight, 0f), ringRadius);
    }

    // A goal's ring and net (HoopNet): the ring a strong orange, so it stands out against the stands and the floor round the
    // court, the net white cord. The match's goals and the training ground's post both use it
    internal static HoopNet RingAndNet(Transform parent, Vector3 centre, float ringRadius) {
        return HoopNet.Create(parent, centre, ringRadius, Surface(MakeMaterial(RingColour), 0.55f), Surface(MakeMaterial(NetColour), 0.1f));
    }

    // The padding round the foot of a pole, navy with a gold band, like the match HUD. poleFoot is where the pole meets the floor
    internal static void PolePadding(Transform parent, Vector3 poleFoot) {
        Primitive(parent, PrimitiveType.Cylinder, "Pole Padding",
            poleFoot + new Vector3(0f, 0.95f, 0f), new Vector3(0.22f, 0.95f, 0.22f), Surface(MakeMaterial(PaddingColour), 0.25f));
        Primitive(parent, PrimitiveType.Cylinder, "Padding Band",
            poleFoot + new Vector3(0f, 1.78f, 0f), new Vector3(0.226f, 0.04f, 0.226f), Surface(MakeMaterial(NetballUI.Gold), 0.4f));
    }

    // The match ball's model (the volleyball from Resources/Ball), sized to the ball and centred on parent, with no colliders.
    // The match and the training ground both use it
    internal static GameObject BallModel(Transform parent) {
        var model = Instantiate(Resources.Load<GameObject>("Ball/Volleyball"), parent);
        foreach (var c in model.GetComponentsInChildren<Collider>()) Destroy(c);
        Bounds bounds = model.GetComponentInChildren<Renderer>().bounds;
        float size = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
        float scale = NetballRules.BallRadius * 2f / size;
        model.transform.localScale *= scale;
        model.transform.localPosition -= (bounds.center - model.transform.position) * scale;
        return model;
    }

    static Material Surface(Material material, float smoothness) {
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", smoothness);
        return material;
    }

    static void Primitive(Transform parent, PrimitiveType type, string name, Vector3 position, Vector3 scale, Material material) {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, true);
        go.transform.position = position;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = material;
        Destroy(go.GetComponent<Collider>());
    }

    int lookSeed;   // the match seed, for the looks of players who aren't on a roster

    // A look for a player who isn't on a roster: skin, hair and beard picked from the match seed, so both devices build the
    // same team. Its own random numbers, so the match's sequence is untouched. Not present, so it wears no items.
#if UNITY_EDITOR
    // Editor only: the store screenshot tool (ReleaseBuilder) changes each athlete's look in the match it captures, e.g. their shoes
    public static System.Func<TeamSide, AthleteSnapshot, AthleteSnapshot> EditorLookOverride;
#endif

    static AthleteSnapshot StandInLook(bool female, int seed, int playerId) {
        var rng = new System.Random(seed * 31 + playerId * 7919);
        int body = female ? 1 : 0;
        var look = AthleteSnapshot.Empty();
        look.body = body;
        look.skinTone = rng.Next(AthleteAppearance.SkinTones);
        look.hairStyle = rng.Next(AthleteAppearance.HairPresets(body));
        look.hairColour = rng.Next(AthleteAppearance.HairColours);
        look.beard = rng.NextDouble() < 0.35 ? rng.Next(AthleteAppearance.Beards(body)) : 0;
        return look;
    }

    // The bots' team: a country from the seed (not the other team's), in its basic kit. Its own random numbers, so the
    // match's sequence is untouched and both devices agree
    static TeamDress BotCountry(int seed, string notThis) {
        var countries = ItemCatalog.Countries();
        countries.Remove(notThis);
        if (countries.Count == 0) return TeamDress.Plain("GREEN", 0.12f, 0.6f, 0.3f);
        return TeamDress.Country(countries[new System.Random(seed * 131 + 17).Next(countries.Count)]);
    }

    // The colour of a kit from the shop. Unknown ids come out white.
    static Color KitColour(int kit) {
        ItemDef item;
        return Cosmetics.TryFind(kit, out item) ? new Color(item.r, item.g, item.b) : Color.white;
    }

    // The colour of the match ball: the cream default, or the ball from the shop
    Color BallColour(int ball) {
        ItemDef item;
        return ball != Cosmetics.DefaultBall && Cosmetics.TryFind(ball, out item) ? new Color(item.r, item.g, item.b) : ballColour;
    }

    // Paints the court surface (the biggest flat thing under the scene's Court, inside the lines) in the chosen colour.
    // The scene's own material is left as it is: the court gets a copy
    static void PaintCourt(int index) {
        var court = GameObject.Find("Court");
        if (court == null) return;
        Renderer surface = null;
        foreach (var r in court.GetComponentsInChildren<Renderer>()) {
            var size = r.bounds.size;
            if (size.x * size.z > 100f && (surface == null || size.x * size.z > surface.bounds.size.x * surface.bounds.size.z)) surface = r;
        }
        if (surface == null) return;
        Color colour = CourtColours[Mathf.Clamp(index, 0, CourtColours.Length - 1)];
        var material = surface.material;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", colour);
        if (material.HasProperty("_Color")) material.SetColor("_Color", colour);
    }

    // Kit and team colours use the athlete toon shader, so the shirts shade like the body
    internal static Material MakeToonMaterial(Color colour) {
        Shader shader = Shader.Find("Netball/AthleteToon");
        if (shader == null) return MakeMaterial(colour);
        var material = new Material(shader);
        material.SetColor("_Color", colour);
        return material;
    }

    internal static Material MakeMaterial(Color colour) {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        var material = new Material(shader);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", colour);
        if (material.HasProperty("_Color")) material.SetColor("_Color", colour);
        return material;
    }
}
