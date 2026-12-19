using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

// The main menu, the first screen. PLAY starts a match against the AI, WATCH THE AI plays both sides, SETTINGS sets the
// difficulty and match length, HOW TO PLAY shows the controls and rules. Built at runtime on one canvas, so the scene
// only needs this script, the menu music and click, and a camera. Settings are kept by GameSession.
public class MainMenu : MonoBehaviour {
    [Header("Sound")]
    public AudioClip music;   // Menu Sport.wav (Design/Audio/make_sport.py), loops while the menu is up
    public AudioClip click;   // Click.wav, on every button

    static readonly Color Gold = NetballUI.Gold;
    static readonly Color Blue = new Color(0.2f, 0.55f, 0.95f);
    static readonly Color Grey = new Color(0.4f, 0.4f, 0.45f);
    static readonly Color Maroon = new Color(0.6f, 0.25f, 0.25f);
    static readonly Color Clear = new Color(0f, 0f, 0f, 0f);
    static readonly Vector2 Middle = new Vector2(0.5f, 0.5f);
    static readonly Vector2 BottomCentre = new Vector2(0.5f, 0f);

    static readonly string[] DifficultyNames = { "EASY", "NORMAL", "HARD" };
    static readonly string[] VolumeNames = { "OFF", "LOW", "MEDIUM", "FULL" };

    const string KeyJoinAddress = "nb_join_address";

    const string HowToPlayText =
        "CONTROLS\n" +
        "Move: WASD, the arrow keys, or the stick (bottom left).\n" +
        "Pick: click or tap a teammate to pick them. The move controls move your pick. Click or tap them again to drop it. Q and E step through teammates.\n" +
        "Pass: Space, or PASS, thrown when you let go. The player with the ball passes to your pick if you have one, otherwise to the best option. With the ball, tap open court to pick a spot (up to 15 metres): PASS throws it there for your pick to run onto, or with no pick, for the nearest teammate allowed there. A receiver runs onto the ball by themselves until you move them.\n" +
        "Shoot: U, or SHOOT. Only from inside the goal circle.\n" +
        "Catch: C, or CATCH. Tries the best interception for where the ball is: regular, low, jump or stretch. Height, jump, reach and speed decide how well it works. Near a shooter in their circle it becomes BLOCK: jump as the ball leaves their hands.\n" +
        "Switch: Tab or SWITCH, if it is switched on in SETTINGS. Takes over another player for a few seconds.\n" +
        "Pause: Esc, or the PAUSE button. Skip a cut-scene: Enter, or SKIP.\n\n" +
        "RULES\n" +
        "Pass or shoot within 3 seconds of catching the ball, aiming included. SETTINGS can switch the rule off.\n" +
        "Centre passes take turns between the teams, whoever scored the last goal. Teams change ends every quarter.\n" +
        "Defenders stay 0.9 metres from the player with the ball, and 1 metre back from a throw-in.\n" +
        "Centre pass: the first pass must go to the centre third, so the receiver has to come over the transverse line.\n" +
        "The ball can't go straight from the centre circle into a goal circle.\n" +
        "A pass can't cross both transverse lines, so it can't go from one goal third straight into the other.\n" +
        "Players stay in their zones. Only the goal shooter and goal attack can shoot, from inside the goal circle.\n" +
        "Shots miss more often the further out they are.\n" +
        "Free pass: for a small foul (holding the ball too long, stepping with it). The other team gets the ball where it happened, and can't shoot straight from it.\n" +
        "Penalty pass: for a bigger foul (a defender too close, touching a shot on the way down). The other team gets the ball, and the player who fouled stands beside them, out of play, until it is passed.\n\n" +
        "COURT WORDS\n" +
        "Transverse lines: the two lines that split the court into thirds.\n" +
        "Centre third: the middle third, with the centre circle in it.\n" +
        "Goal third: each end third, with its goal circle.\n" +
        "Sideline and goal line: the outside edges of the court.";

    Font font;
    AudioSource musicSource;
    AudioSource clickSource;
    GameSession session;
    RectTransform mainPanel, settingsPanel, howPanel, playPanel, offlinePanel, onlinePanel, lanPanel, findPanel, directPanel, joinPanel;
    RectTransform hostRoot;     // the buttons for games found on the LAN
    Text findStatus;
    float findStartedAt;            // when the find screen opened, for the "nothing found yet" hint
    const float FindHintAfter = 6f;
    StarLanDiscovery discovery;
    const int MaxHostRows = 4;
    const float HostRowGap = 9f;
    Text seasonLabel;
    Text offlineDifficulty, offlineLength, offlineQuarters, offlineThreeSecond;
    Text walletCoins, walletGems;   // the coin and gem boxes on the screen that is up
    int shownCoins = -1, shownGems = -1;

    // v1 ships without store purchases (IAP). Gems only come from the store's gem packs, so while the store isn't connected
    // the gem box, every gem price and the real-money items are hidden. Turn this on once purchases work.
    static readonly bool GemsEnabled = false;

    static void HideChild(Transform parent, string name) {
        var child = parent.Find(name);
        if (child != null) child.gameObject.SetActive(false);
    }

    // What the shop and the kit showcase offer: everything on sale, less what can only be paid for through the store
    // while it isn't connected
    static List<ItemDef> ShopItems(int season) {
        var items = Cosmetics.ForSale(season);
        items.RemoveAll(item => item.priceType == PriceType.RealMoney || (!GemsEnabled && item.priceType == PriceType.Gems));
        return items;
    }
    Text addressText;
    string joinAddress = "";
    bool typingHooked;
    TouchScreenKeyboard touchKeyboard;
    Button difficultyButton, lengthButton, quartersButton, volumeButton, bodyButton, labelButton, switchOptionButton, threeSecondButton;
    Button controlsLayoutButton, matchRulesButton;

    // The Match Rules screen: one ON / OFF row per rule. The 3 second rule is its own setting, the rest are MatchRule flags
    RectTransform matchRulesPanel;

    // GAME SETTINGS: the timing a match is played to. Its own panel, opened from Settings. The lobby has the same two rows
    RectTransform gameSettingsPanel;
    // TEAM: who the player's teams play as. Its own panel, opened from Settings
    RectTransform teamSettingsPanel;
    Button teamButton, teamModeButton, countryPrevButton, countryNextButton, topPrevButton, topNextButton, bottomPrevButton, bottomNextButton;
    Text countryValue, topValue, bottomValue;
    Image topSwatch, bottomSwatch;
    InputField teamNameInput;
    const string KeyLastCountry = "nb_last_country_name";   // the country picked last, for switching back from custom
    Button passShootButton, whistleButton, gameSettingsButton;
    Button courtColourButton, markersButton, cameraZoomButton;
    Button threeSecondRuleRow;
    readonly System.Collections.Generic.Dictionary<MatchRule, Button> ruleRows = new System.Collections.Generic.Dictionary<MatchRule, Button>();
    static readonly (string button, MatchRule rule)[] RuleRowNames = {
        ("Footwork Rule Button", MatchRule.Footwork),
        ("Obstruction Rule Button", MatchRule.Obstruction),
        ("Over A Third Rule Button", MatchRule.OverAThird),
        ("Centre Third Rule Button", MatchRule.CentrePassThird),
        ("Centre Turns Rule Button", MatchRule.CentrePassTurns),
        ("Change Ends Rule Button", MatchRule.ChangeEnds),
        ("Free Pass Rule Button", MatchRule.NoShotFromFreePass),
        ("Repossession Rule Button", MatchRule.Repossession),
        ("Short Pass Rule Button", MatchRule.ShortPass),
    };
    RectTransform controlsPanel;
    ControlsEditor controlsEditor;
    RectTransform rosterPanel, createPanel;
    Text rosterWallet, rosterSessions, rosterStatus, rosterDetail, rosterHeight, rosterReach, createCost, createPosition, createStatus;
    Text rosterName, rosterPosition;
    GameObject rosterBadge;   // the gold position badge on the stage's name plate
    Button[] rosterSlots = new Button[EconomyTuning.LineupSize];
    Button rosterExtraCoins, rosterExtraGems;
    Button rosterAthleteKit, rosterSkinButton, rosterBeardButton, rosterHeadband, rosterBoots, rosterNameTag, createBeard;
    Text[] rosterRows = new Text[Training.StatCount];
    Button[] rosterLevelCoins = new Button[Training.StatCount], rosterLevelGems = new Button[Training.StatCount];
    Button createPrev, createNext, createBody, createSkin, createKit, createHeadband, createBoots, createNameTag, createGo;
    // Optional pieces of the new athlete screen: wired when the scene has them
    Button createHair, createHairColour, createReroll, createHeightLock, createReachLock, rosterHair, rosterHairColour, rosterItems;
    InputField createFirstName, createLastName, rosterFirstName, rosterLastName;
    Text createHeight, createReach;
#if UNITY_EDITOR || DEBUG
    Button rosterDevSession;
#endif
    Button adSessionButton, adRerollButton, dailyGiftButton, privacyButton;   // rewarded ads, shown only when one is ready
    float adRefreshAt;
    static bool adsStarted;
    int rosterFocus;                 // index into rosterAthletes; one past the end is the plus card
    TeamGender rosterView;           // the team the screen shows: its athletes and its lineup
    readonly List<Athlete> rosterAthletes = new List<Athlete>();   // the athletes who can play for that team
    readonly GameObject[] teamViewSelected = new GameObject[3];
    readonly Text[] teamViewLabels = new Text[3], teamViewCounts = new Text[3];
    int stageSignature;
    int draftPosition, draftBody, draftSkin, draftKit, draftHeadband, draftBoots, draftNameTag, draftHairStyle, draftHairColour, draftBeard;
    System.Random diceRandom = new System.Random();
    AthleteStage stage;

    [Header("Athletes")]
    public GameObject maleModel;      // PlayerModelMale prefab
    public GameObject femaleModel;    // PlayerModelFemale prefab
    public GameObject maleShirt;      // MaleOutfit_1.fbx
    public GameObject femaleShirt;    // FemaleOutfit_1.fbx

    [Header("UI")]
    public GameObject hostButtonPrefab;   // PillButton, one per game found on the LAN

    void Start() {
        session = GameSession.Ensure();
        font = NetballUI.DefaultFont();

        SetupAudio();
        SetupEventSystem();
        discovery = gameObject.AddComponent<StarLanDiscovery>();
        discovery.HostsChanged += RefreshHostButtons;
        BuildMenu();
        ShowMain();
        ApplyTrainingResult();

        // The tutorial starts by itself the first time, and goes on where it was after a training game.
        // Until the team is confirmed, every load opens the team screen first and the tutorial waits for CONFIRM TEAM
        tutorial = gameObject.AddComponent<NetballTutorial>();
        bool teamReady = TeamConfirmed || !AskTeam();

        // The player's age comes before everything, once. Then the tutorial, and ads once the menu is on screen: the other
        // privacy questions first, then the ad SDK. Once per run
        privacy = gameObject.AddComponent<PrivacyScreens>();
        privacy.Setup(GameObject.Find("Menu Canvas").transform, PlayClick);
        privacy.AskAge(() => {
            if (teamReady) StartTutorial();
            if (adsStarted) return;
            adsStarted = true;
            Invoke(nameof(StartAds), 1f);
        });
    }

    PrivacyScreens privacy;

    void StartAds() {
        AdConsent.Run(() => {
            AdService.Ensure().Initialize();
            FirebaseService.Begin();
        });
    }

    // =========================================================
    //  REWARDED ADS
    // =========================================================

    // Each ad button shows only when its reward is due and an ad is loaded and allowed
    void RefreshAdButtons() {
        if (session == null || session.Economy == null) return;
        var economy = session.Economy;
        var ads = AdService.Instance;
        System.DateTime now = System.DateTime.Now;
        ShowAdButton(dailyGiftButton, ads != null && ads.CanShow(AdPlacement.DailyBonus),
            AdPlacement.DailyBonus, "FREE GIFT  +" + EconomyTuning.AdGiftCoins.ToString("N0") + " COINS  (AD)");
        ShowAdButton(adSessionButton, ads != null && economy.CanAdSession(now) && ads.CanShow(AdPlacement.FreeTrainingSession),
            AdPlacement.FreeTrainingSession, "FREE SESSION  (WATCH AD)");
        ShowAdButton(adRerollButton, ads != null && economy.CanAdReroll() && ads.CanShow(AdPlacement.FreeDiceReroll),
            AdPlacement.FreeDiceReroll, "FREE REROLL  (WATCH AD)");
        if (privacyButton != null) privacyButton.gameObject.SetActive(AdConsent.PrivacyOptionsRequired);
        RefreshCoinAds();
    }

    // An offer is reported the first time its button is really on screen, once per visit to the menu
    readonly System.Collections.Generic.HashSet<AdPlacement> offered = new System.Collections.Generic.HashSet<AdPlacement>();

    void ReportOffer(AdPlacement placement) {
        if (offered.Add(placement)) GameAnalytics.Log("ad_offer", ("placement", placement.ToString()));
    }

    void ShowAdButton(Button button, bool show, AdPlacement placement, string label) {
        if (button == null) return;
        if (button.gameObject.activeSelf != show) button.gameObject.SetActive(show);
        if (show && button.gameObject.activeInHierarchy) ReportOffer(placement);
        if (show) SetLabel(button, label);
    }

    void WatchDailyGift() {
        AdService.Ensure().Show(AdPlacement.DailyBonus, result => {
            if (result != AdResult.Completed) return;
            int coinsBefore = session.Economy.State.coins, gemsBefore = session.Economy.State.gems;
            int coins = session.Economy.DailyGift(System.DateTime.Now);
            EconomySave.Save(session.Economy);
            GameAnalytics.Money("ad_gift", coinsBefore, gemsBefore);
            if (coins > 0) {
                Debug.Log("[Ads] Daily gift +" + coins);
                coinAdsMessage = "+" + coins.ToString("N0") + " COINS ADDED";
            }
            RefreshAdButtons();
        });
    }

    // =========================================================
    //  COIN ADS
    //  The + beside the coins opens a panel with two rewarded ads: the free gift and coins for an ad, as many
    //  times as the player likes. Each button works only while its ad is loaded. Designed in
    //  Design/UI/CoinAds.html (the + in CoinPlus.html).
    // =========================================================

    Transform coinPlusPanel;
    RectTransform coinAdsPanel;
    Button coinAdsGiftButton, coinAdsWatchButton;
    Text coinAdsGiftAmount, coinAdsGiftNote, coinAdsWatchAmount, coinAdsWatchNote, coinAdsStatus;
    string coinAdsMessage = "";

    void BindCoinAds(Transform parent) {
        coinAdsPanel = (RectTransform)parent;
        coinAdsGiftButton = Wire(parent, "Coin Ads Gift Button", WatchDailyGift);
        coinAdsWatchButton = Wire(parent, "Coin Ads Watch Button", WatchCoinAd);
        Wire(parent, "Coin Ads Close Button", CloseCoinAds);
        coinAdsGiftAmount = FindText(parent, "Coin Ads Gift Amount");
        coinAdsGiftNote = FindText(parent, "Coin Ads Gift Note");
        coinAdsWatchAmount = FindText(parent, "Coin Ads Watch Amount");
        coinAdsWatchNote = FindText(parent, "Coin Ads Watch Note");
        coinAdsStatus = FindText(parent, "Coin Ads Status");
        parent.gameObject.SetActive(false);
    }

    void OpenCoinAds() {
        if (coinAdsPanel == null) return;
        coinAdsMessage = "";
        if (!coinAdsPanel.gameObject.activeSelf) screenUnderCoinAds = GameAnalytics.Screen;
        coinAdsPanel.gameObject.SetActive(true);
        GameAnalytics.ShowScreen("menu_coin_ads");
        coinAdsPanel.SetAsLastSibling();
        RefreshCoinAds();
    }

    string screenUnderCoinAds = "menu_main";

    void CloseCoinAds() {
        if (coinAdsPanel == null) return;
        if (coinAdsPanel.gameObject.activeSelf) GameAnalytics.ShowScreen(screenUnderCoinAds);
        coinAdsPanel.gameObject.SetActive(false);
    }

    void RefreshCoinAds() {
        if (coinAdsPanel == null || !coinAdsPanel.gameObject.activeSelf || session == null || session.Economy == null) return;
        var ads = AdService.Instance;

        // An ad switched off from Firebase reads as not available, not as loading
        bool giftOff = !RemoteSettings.AdsOn || !AdPlacements.Get(AdPlacement.DailyBonus).enabled;
        bool watchOff = !RemoteSettings.AdsOn || !AdPlacements.Get(AdPlacement.CoinsForAd).enabled;
        bool giftReady = !giftOff && ads != null && ads.CanShow(AdPlacement.DailyBonus);
        SetText(coinAdsGiftAmount, "+" + EconomyTuning.AdGiftCoins.ToString("N0"));
        SetText(coinAdsGiftNote, giftOff ? "NOT AVAILABLE NOW" : "ANY TIME");
        SetCoinAdButton(coinAdsGiftButton, giftReady, giftOff ? "OFF" : giftReady ? "WATCH AD" : "LOADING");

        if (giftReady) ReportOffer(AdPlacement.DailyBonus);
        bool watchReady = !watchOff && ads != null && ads.CanShow(AdPlacement.CoinsForAd);
        SetText(coinAdsWatchAmount, "+" + EconomyTuning.AdCoins.ToString("N0"));
        if (watchReady) ReportOffer(AdPlacement.CoinsForAd);
        SetText(coinAdsWatchNote, watchOff ? "NOT AVAILABLE NOW" : "ANY TIME");
        SetCoinAdButton(coinAdsWatchButton, watchReady, watchOff ? "OFF" : watchReady ? "WATCH AD" : "LOADING");

        string status = coinAdsMessage;
        if (status.Length == 0) {
            status = (!giftOff && !giftReady) || (!watchOff && !watchReady)
                ? "ADS ARE LOADING.\nCHECK YOUR CONNECTION IF THIS STAYS."
                : "WATCH AS MANY\nAS YOU LIKE";
        }
        SetText(coinAdsStatus, status);
    }

    static void SetCoinAdButton(Button button, bool ready, string label) {
        if (button == null) return;
        button.interactable = ready;
        SetLabel(button, label);
    }

    void WatchCoinAd() {
        AdService.Ensure().Show(AdPlacement.CoinsForAd, result => {
            if (result != AdResult.Completed) return;
            int coinsBefore = session.Economy.State.coins, gemsBefore = session.Economy.State.gems;
            int coins = session.Economy.CoinAd(System.DateTime.Now);
            EconomySave.Save(session.Economy);
            GameAnalytics.Money("ad_coins", coinsBefore, gemsBefore);
            if (coins > 0) coinAdsMessage = "+" + coins.ToString("N0") + " COINS ADDED";
            RefreshAdButtons();
        });
    }

    void WatchAdSession() {
        AdService.Ensure().Show(AdPlacement.FreeTrainingSession, result => {
            if (result != AdResult.Completed) return;
            if (session.Economy.AdSession(System.DateTime.Now)) {
                EconomySave.Save(session.Economy);
                rosterStatus.text = "A FREE TRAINING SESSION IS READY";
            }
            RefreshRoster();
            RefreshAdButtons();
        });
    }

    void WatchAdReroll() {
        AdService.Ensure().Show(AdPlacement.FreeDiceReroll, result => {
            if (result != AdResult.Completed) return;
            if (session.Economy.AdReroll(diceRandom, System.DateTime.Now)) {
                EconomySave.Save(session.Economy);
                createStatus.text = "REROLLED FOR FREE. ONLY UNLOCKED STATS CHANGE";
            }
            RefreshCreate();
            RefreshAdButtons();
        });
    }

    NetballTutorial tutorial;

    void StartTutorial() {
        tutorial.SetupMenu(GameObject.Find("Menu Canvas").transform);
    }

    // ----- First load: the player looks at their team and confirms it. Asked on every load until they do -----

    const string KeyTeamConfirmed = "nb_team_confirmed";
    const string ConfirmTeamNote = "Pick a country or your own team, then tap CONFIRM TEAM. Change it any time in SETTINGS";
    Button confirmTeamButton, teamBackButton;
    Text teamNote;
    string teamNoteText;
    bool confirmingTeam;

    static bool TeamConfirmed { get { return PlayerPrefs.GetInt(KeyTeamConfirmed, 0) == 1; } }

    // Opens the team screen with CONFIRM TEAM in place of BACK. False when the screen has no confirm button
    bool AskTeam() {
        if (teamSettingsPanel == null || confirmTeamButton == null) return false;
        confirmingTeam = true;
        ShowTeamSettings();
        confirmTeamButton.gameObject.SetActive(true);
        if (teamBackButton != null) teamBackButton.gameObject.SetActive(false);
        SetText(teamNote, ConfirmTeamNote);
        return true;
    }

    void ConfirmTeam() {
        PlayerPrefs.SetInt(KeyTeamConfirmed, 1);
        PlayerPrefs.Save();
        EconomySave.Save(session.Economy);
        var identity = session.Economy.State.identity;
        GameAnalytics.Log("team_confirmed", ("country", identity.IsCountry ? identity.country : "custom"), ("gender", session.Team.ToString()));
        confirmingTeam = false;
        confirmTeamButton.gameObject.SetActive(false);
        if (teamBackButton != null) teamBackButton.gameObject.SetActive(true);
        SetText(teamNote, teamNoteText);
        ShowMain();
        StartTutorial();
    }

    // HOW TO PLAY > TUTORIAL plays it again from the start, on the main screen
    void ReplayTutorial() {
        ShowMain();
        tutorial.Replay();
    }

    void Update() {
        // Escape (or the Android back button) steps back from a sub-panel to the main menu
        // The controls editor steps back to Settings, leaving the layout as it was saved
        // The team still to be confirmed: there's no going back from it
        bool escape = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
        if (privacy != null && privacy.Open) escape = false;
        if (escape && coinAdsPanel != null && coinAdsPanel.gameObject.activeSelf) CloseCoinAds();
        else if (escape && !OnMain && !confirmingTeam) {
            if (confirmPanel != null && confirmPanel.gameObject.activeSelf) CloseConfirm();
            else if (controlsPanel.gameObject.activeSelf) ShowSettings();
            else if (gameSettingsPanel != null && gameSettingsPanel.gameObject.activeSelf) ShowSettings();
            else if (teamSettingsPanel != null && teamSettingsPanel.gameObject.activeSelf) ShowSettings();
            else if (matchRulesPanel != null && matchRulesPanel.gameObject.activeSelf) ShowSettings();
            else if (inventoryPanel != null && inventoryPanel.gameObject.activeSelf) LeaveInventory();
            else if (showcasePanel != null && showcasePanel.gameObject.activeSelf) ShowShop();
            else if (createPanel.gameObject.activeSelf) ShowRosterFromCreate();
            else ShowMain();
        }
        if (joinPanel.gameObject.activeSelf) ReadAddressInput();
        if (findPanel.gameObject.activeSelf && discovery.Hosts.Count == 0 && findStatus != null) findStatus.text = FindWaitText();
        if (rosterPanel.gameObject.activeSelf) FollowStageSlide();
#if UNITY_EDITOR || DEBUG
        // Dev only: F9 adds coins for testing. Stripped from release builds.
        if (Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame) {
            session.Economy.State.coins += 10000;
            EconomySave.Save(session.Economy);
        }
#endif
        RefreshWallet();
        if (Time.unscaledTime >= adRefreshAt) {
            adRefreshAt = Time.unscaledTime + 0.5f;
            RefreshAdButtons();
        }
    }

    void SetupAudio() {
        musicSource = gameObject.AddComponent<AudioSource>();
        musicSource.playOnAwake = false;
        musicSource.loop = true;
        musicSource.spatialBlend = 0f;
        musicSource.clip = music;
        if (music != null) musicSource.Play();

        clickSource = gameObject.AddComponent<AudioSource>();
        clickSource.playOnAwake = false;
        clickSource.spatialBlend = 0f;
    }

    // A menu with no match scene around it still needs an EventSystem to take clicks and taps. Input comes from the Input System
    static void SetupEventSystem() {
        if (FindAnyObjectByType<EventSystem>() != null) return;
        new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
    }

    // =========================================================
    //  BUILD
    // =========================================================

    void BuildMenu() {
        // The canvas, background and main screen are laid out in the MainMenu scene. The other screens are still built here.
        var root = GameObject.Find("Menu Canvas").transform.Find("Menu");

        mainPanel = (RectTransform)root.Find("Main");
        BindMain(mainPanel);

        settingsPanel = (RectTransform)root.Find("Settings");
        BindSettings(settingsPanel);

        matchRulesPanel = (RectTransform)root.Find("Match Rules");
        if (matchRulesPanel != null) BindMatchRules(matchRulesPanel);

        gameSettingsPanel = (RectTransform)root.Find("Game Settings");
        if (gameSettingsPanel != null) BindGameSettings(gameSettingsPanel);

        teamSettingsPanel = (RectTransform)root.Find("Team Settings");
        if (teamSettingsPanel != null) BindTeamSettings(teamSettingsPanel);

        controlsPanel = (RectTransform)root.Find("Controls");
        BindControls(controlsPanel);

        howPanel = (RectTransform)root.Find("How To Play");
        BindHowToPlay(howPanel);

        playPanel = (RectTransform)root.Find("Play");
        BindPlay(playPanel);

        offlinePanel = (RectTransform)root.Find("Offline");
        BindOffline(offlinePanel);

        onlinePanel = (RectTransform)root.Find("Online");
        BindOnline(onlinePanel);

        lanPanel = (RectTransform)root.Find("LAN");
        BindLan(lanPanel);

        findPanel = (RectTransform)root.Find("Find");
        BindFind(findPanel);

        directPanel = (RectTransform)root.Find("Direct");
        BindDirect(directPanel);

        joinPanel = (RectTransform)root.Find("Join");
        BindJoin(joinPanel);

        stage = gameObject.AddComponent<AthleteStage>();
        stage.Build(maleModel, femaleModel, maleShirt, femaleShirt);

        rosterPanel = (RectTransform)root.Find("Roster");
        BindRoster(rosterPanel);

        shopPanel = (RectTransform)root.Find("Shop");
        BindShop(shopPanel);

        showcasePanel = (RectTransform)root.Find("Kit Showcase");
        if (showcasePanel != null) BindShowcase(showcasePanel);

        createPanel = (RectTransform)root.Find("Create");
        BindCreate(createPanel);

        inventoryPanel = (RectTransform)root.Find("Inventory");
        if (inventoryPanel != null) BindInventory(inventoryPanel);
        else Debug.LogWarning("[Netball] The MainMenu scene has no Inventory screen yet. Rebuild it from Design/UI/Inventory.html.");

        var confirm = root.Find("Confirm");
        if (confirm != null) BindConfirm(confirm);
        else Debug.LogWarning("[Netball] The MainMenu scene has no Confirm screen yet. Rebuild it from Design/UI/Confirm.html.");

        coinPlusPanel = root.Find("Coin Plus");
        if (coinPlusPanel != null) WireOptional(coinPlusPanel, "Coins Plus Button", OpenCoinAds);
        var coinAds = root.Find("Coin Ads");
        if (coinAds != null) BindCoinAds(coinAds);
        else Debug.LogWarning("[Netball] The MainMenu scene has no Coin Ads screen yet. Rebuild it from Design/UI/CoinAds.html.");
    }

    // The main screen is laid out in the scene. Its buttons are found by name and given their actions here.
    void BindMain(Transform parent) {
        Wire(parent, "PLAY Button", ShowPlay);
        Wire(parent, "ROSTER Button", ShowRoster);
        Wire(parent, "SHOP Button", ShowShop);
        Wire(parent, "SETTINGS Button", ShowSettings);
        Wire(parent, "HOW TO PLAY Button", ShowHowToPlay);
        // No QUIT button on any screen. An older scene still has one: it is hidden
        var quit = parent.Find("QUIT Button");
        if (quit != null) quit.gameObject.SetActive(false);
        parent.Find("Footer").GetComponent<Text>().text = "v" + Application.version;
        seasonLabel = parent.Find("Season Label").GetComponent<Text>();
        dailyGiftButton = WireOptional(parent, "Daily Gift Button", WatchDailyGift);
        if (dailyGiftButton != null) dailyGiftButton.gameObject.SetActive(false);
    }

    // The season ribbon on the main screen
    void RefreshSeason() {
        System.DateTime now = System.DateTime.Now;
        session.Economy.EnsureSeason(now);
        // Seasons are off: the pink ribbon stays as art, with no countdown
        seasonLabel.text = EconomyTuning.SeasonsEnabled
            ? "SEASON " + (session.Economy.State.season + 1) + " · " + EconomyService.DaysLeftInSeason(now) + " DAYS LEFT"
            : "SEASON 1";
    }

    // The coin and gem boxes at the top of most screens. Updated only when a count changes
    void RefreshWallet() {
        if (session == null || session.Economy == null) return;
        var state = session.Economy.State;
        if (walletCoins != null && state.coins != shownCoins) {
            shownCoins = state.coins;
            walletCoins.text = WalletText(state.coins, 999999);
        }
        if (walletGems != null && state.gems != shownGems) {
            shownGems = state.gems;
            walletGems.text = WalletText(state.gems, 999);
        }
    }

    // The value boxes only fit a few digits next to the COINS / GEMS label baked into the box art,
    // so bigger counts are shortened (12.5K, 100K, 1.2M) instead of running over the label
    static string WalletText(int value, int maxPlain) {
        if (value <= maxPlain) return value.ToString("N0");
        if (value < 10000) return (value / 100 / 10f).ToString("0.#") + "K";
        if (value < 1000000) return (value / 1000) + "K";
        if (value < 10000000) return (value / 100000 / 10f).ToString("0.#") + "M";
        return (value / 1000000) + "M";
    }

    static Text FindText(Transform parent, string name) {
        var child = parent.Find(name);
        return child == null ? null : child.GetComponent<Text>();
    }

    // Gives a button from the scene its click sound and its action. Returns the button, for the screens that change its label.
    Button Wire(Transform parent, string name, UnityAction onClick) {
        var button = parent.Find(name).GetComponent<Button>();
        button.onClick.AddListener(PlayClick);
        button.onClick.AddListener(onClick);
        return button;
    }

    // Wire for a button the scene may not have yet. Null when it's missing.
    Button WireOptional(Transform parent, string name, UnityAction onClick) {
        return parent.Find(name) == null ? null : Wire(parent, name, onClick);
    }

    static T FindOptional<T>(Transform parent, string name) where T : Component {
        var child = parent.Find(name);
        return child == null ? null : child.GetComponent<T>();
    }

    void BindSettings(Transform parent) {
        difficultyButton = Wire(parent, "Difficulty Button", CycleDifficulty);
        // Quarter length and count moved to GAME SETTINGS. An older layout still has them here
        lengthButton = WireOptional(parent, "Length Button", CycleLength);
        quartersButton = WireOptional(parent, "Quarters Button", CycleQuarters);
        volumeButton = Wire(parent, "Volume Button", CycleVolume);

        bodyButton = Wire(parent, "Body Button", CycleBody);
        labelButton = Wire(parent, "Labels Button", CycleLabels);
        markersButton = WireOptional(parent, "Markers Button", CycleMarkers);
        cameraZoomButton = WireOptional(parent, "Camera Zoom Button", CycleCameraZoom);
        courtColourButton = WireOptional(parent, "Court Colour Button", CycleCourtColour);
        switchOptionButton = Wire(parent, "Switch Option Button", CycleSwitchOption);
        // Tap to move was taken out. A scene still built with its row hides it
        var oldMoveRow = parent.Find("Move Button");
        if (oldMoveRow != null) oldMoveRow.gameObject.SetActive(false);
        // Older layouts had the 3 second rule here. It now lives on the Match Rules screen with the other rules
        threeSecondButton = WireOptional(parent, "Three Second Button", CycleThreeSecond);
        matchRulesButton = WireOptional(parent, "Match Rules Button", ShowMatchRules);
        gameSettingsButton = WireOptional(parent, "Game Settings Button", ShowGameSettings);
        controlsLayoutButton = Wire(parent, "Controls Layout Button", ShowControls);
        teamButton = WireOptional(parent, "Team Button", ShowTeamSettings);
        privacyButton = WireOptional(parent, "Privacy Button", () => AdService.Ensure().OpenPrivacyOptions());
        if (privacyButton != null) privacyButton.gameObject.SetActive(false);

        Wire(parent, "BACK Button", ShowMain);
        RefreshSettings();
    }

    // The controls editor: drag the match controls where your thumbs want them, or swap them for the other hand
    void BindControls(RectTransform parent) {
        controlsEditor = parent.gameObject.AddComponent<ControlsEditor>();
        var hand = Wire(parent, "Hand Button", () => controlsEditor.SwapHand());
        controlsEditor.Bind(hand.GetComponentInChildren<Text>());
        Wire(parent, "Reset Button", () => controlsEditor.ResetLayout());
        Wire(parent, "Done Button", () => {
            controlsEditor.Save();
            ShowSettings();
        });
    }

    void ShowControls() {
        SetPanel(controlsPanel);
        controlsEditor.Open();
    }

    void BindHowToPlay(Transform parent) {
        parent.Find("How Body").GetComponent<Text>().text = HowToPlayText;
        Wire(parent, "BACK Button", ShowMain);
        WireOptional(parent, "TUTORIAL Button", ReplayTutorial);
    }

    // =========================================================
    //  TEAM
    //  Every athlete is a card on the stage. Slide through them, or use the arrows. The card in front is the one you're
    //  working on. The seven chips under the stage are the lineup: one athlete per position, who plays in a match. Kept by
    //  GameSession.
    // =========================================================

    static readonly string[] PositionNames = { "GS", "GA", "WA", "C", "WD", "GD", "GK" };
    static readonly string[] TeamNames = { "MALE", "FEMALE", "MIXED" };   // by TeamGender

    // "JANE SMITH" becomes "JS"
    static string Initials(string name) {
        string initials = "";
        foreach (string word in name.Split(' ')) {
            if (word.Length > 0) initials += word[0];
        }
        return initials;
    }

    // The team screen is laid out in the scene. Its pieces are found by name here, and the buttons are given their actions.
    void BindRoster(Transform parent) {
        rosterWallet = parent.Find("Roster Wallet").GetComponent<Text>();
        rosterSessions = parent.Find("Roster Sessions").GetComponent<Text>();

        BindStage(parent, TapRosterStage);
        Wire(parent, "Previous Athlete Button", () => SlideRoster(-1));

        // Which team is shown: male, female or mixed. Each has its own lineup. The choice is kept for next time.
        rosterView = session.TeamView;
        for (int v = 0; v < teamViewSelected.Length; v++) {
            var team = (TeamGender)v;
            var tab = Wire(parent, "Team View " + v + " Button", () => ShowTeamView(team)).transform;
            teamViewSelected[v] = tab.Find("Selected").gameObject;
            teamViewLabels[v] = tab.Find("Label").GetComponent<Text>();
            teamViewCounts[v] = tab.Find("Count").GetComponent<Text>();
        }
        Wire(parent, "Next Athlete Button", () => SlideRoster(1));

        // The lineup: one chip per position under the stage. A position with no athlete opens the maker for it.
        for (int p = 0; p < EconomyTuning.LineupSize; p++) {
            int position = p;
            rosterSlots[p] = Wire(parent, "Lineup Chip " + p + " Button", () => SelectLineupChip(position));
        }

        // The focused athlete
        rosterDetail = parent.Find("Roster Detail").GetComponent<Text>();
        rosterName = parent.Find("Roster Name").GetComponent<Text>();
        rosterBadge = parent.Find("Position Badge").gameObject;
        rosterPosition = rosterBadge.transform.Find("Roster Position").GetComponent<Text>();
        rosterHeight = parent.Find("Roster Height").GetComponent<Text>();
        rosterReach = parent.Find("Roster Reach").GetComponent<Text>();
        // Height and reach are fixed once an athlete is made: the rolls and locks are on the new athlete screen now
        foreach (string old in new[] { "Height Lock Button", "Height Gem Lock Button", "Reach Lock Button", "Reach Gem Lock Button", "Reroll Button" }) {
            var button = parent.Find(old);
            if (button != null) button.gameObject.SetActive(false);
        }

        // Training: tap a stat to play its mini-game. Levels are bought with coins or gems once the points are there.
        for (int i = 0; i < Training.StatCount; i++) {
            var stat = (TrainableStat)i;
            float y = -10f - i * 62f;
            rosterRows[i] = Wire(parent, "Training Row " + i + " Button", () => TryTrain(stat)).GetComponentInChildren<Text>();
            rosterLevelCoins[i] = Wire(parent, "Training Coins " + i + " Button", () => TryLevel(stat, PayWith.Coins));
            rosterLevelGems[i] = Wire(parent, "Training Gems " + i + " Button", () => TryLevel(stat, PayWith.Gems));
            if (!GemsEnabled) rosterLevelGems[i].gameObject.SetActive(false);
        }

        // Looks
        rosterHeadband = Wire(parent, "Headband Button", () => CycleAccessory(CosmeticKind.Headband));
        rosterBoots = Wire(parent, "Boots Button", () => CycleAccessory(CosmeticKind.Boots));
        rosterNameTag = Wire(parent, "Name Tag Button", () => CycleAccessory(CosmeticKind.NameTag));
        rosterAthleteKit = Wire(parent, "Athlete Kit Button", CycleAthleteKit);
        rosterSkinButton = Wire(parent, "Athlete Skin Button", CycleSkin);
        rosterBeardButton = WireOptional(parent, "Athlete Beard Button", CycleBeard);
        rosterHair = WireOptional(parent, "Athlete Hair Button", CycleHair);
        rosterFirstName = FindOptional<InputField>(parent, "Athlete First Name Input");
        rosterLastName = FindOptional<InputField>(parent, "Athlete Last Name Input");
        foreach (var box in new[] { rosterFirstName, rosterLastName }) {
            if (box == null) continue;
            box.characterLimit = EconomyService.MaxNameLength;
            box.onEndEdit.AddListener(_ => RenameFocused());
        }
        WireOptional(parent, "Inventory Button", () => ShowInventory(rosterPanel));
        rosterItems = WireOptional(parent, "Athlete Items Button", ShowAthleteItems);
        rosterHairColour = WireOptional(parent, "Athlete Hair Colour Button", CycleHairColour);
        RetireLooksEditing(parent);

        // Extra sessions, and the stand-in session in dev builds
        rosterExtraCoins = Wire(parent, "Extra Coins Button", () => TryExtra(PayWith.Coins));
        rosterExtraGems = Wire(parent, "Extra Gems Button", () => TryExtra(PayWith.Gems));
        if (!GemsEnabled) rosterExtraGems.gameObject.SetActive(false);
        adSessionButton = WireOptional(parent, "Ad Session Button", WatchAdSession);
        if (adSessionButton != null) adSessionButton.gameObject.SetActive(false);
#if UNITY_EDITOR || DEBUG
        rosterDevSession = Wire(parent, "Dev Session Button", TryDevSession);
#else
        Destroy(parent.Find("Dev Session Button").gameObject);
#endif

        Wire(parent, "Set In Lineup Button", SetFocusedInLineup);
        Wire(parent, "New Athlete Button", () => ShowCreate(DraftPositionForNew()));
        Wire(parent, "BACK Button", ShowMain);
        rosterStatus = parent.Find("Roster Status").GetComponent<Text>();
        RefreshRoster();
    }

    // The stage image is laid out in the scene. It shows the stage camera's render texture, and dragging it slides the cards.
    // A tap that isn't a drag calls onTap.
    void BindStage(Transform parent, System.Action onTap = null) {
        var image = parent.Find("Stage Image");
        var raw = image.GetComponent<RawImage>();
        raw.texture = stage.Texture;
        // Each screen's stage frame has its own shape. Crop the render to that shape instead of stretching it
        Rect frame = ((RectTransform)image).rect;
        float renderAspect = (float)stage.Texture.width / stage.Texture.height;
        float frameAspect = frame.height > 0f ? frame.width / frame.height : renderAspect;
        if (frameAspect > renderAspect) {
            float h = renderAspect / frameAspect;
            raw.uvRect = new Rect(0f, (1f - h) * 0.5f, 1f, h);
        } else {
            float w = frameAspect / renderAspect;
            raw.uvRect = new Rect((1f - w) * 0.5f, 0f, w, 1f);
        }
        var drag = image.GetComponent<StageDrag>();
        drag.stage = stage;
        drag.onTap = onTap;
    }

    // Looks are fixed once an athlete is made, clothes come from the inventory, and names can't be changed. These
    // controls are switched off rather than deleted, so they can come back later. The name plate stays on.
    void RetireLooksEditing(Transform parent) {
        foreach (string old in new[] {
            "Athlete Kit Button", "Athlete Skin Button", "Athlete Beard Button", "Athlete Hair Button", "Athlete Hair Colour Button",
            "Headband Button", "Boots Button", "Name Tag Button", "Athlete First Name Input", "Athlete Last Name Input"
        }) {
            var item = parent.Find(old);
            if (item != null) item.gameObject.SetActive(false);
        }
    }

    void RefreshRoster() {
        var economy = session.Economy;
        System.DateTime now = System.DateTime.Now;
        economy.EnsureSeason(now);
        rosterAthletes.Clear();
        foreach (var a in economy.State.athletes) {
            if (EconomyService.CanPlayFor(a, rosterView)) rosterAthletes.Add(a);
        }
        rosterFocus = Mathf.Clamp(rosterFocus, 0, rosterAthletes.Count);
        ShowCardsIfChanged();
        stage.Focus(rosterFocus);
        RefreshRosterDetails();
    }

    // The cards are rebuilt only when an athlete's look changes, so a slide doesn't flicker
    void ShowCardsIfChanged() {
        var athletes = rosterAthletes;
        var cards = new List<AthleteSnapshot>(athletes.Count);
        // The cards wear the team's kit or colours: the stage dresses them (TeamDress)
        TeamDress dress = session.Economy.Dress(rosterView);
        stage.dress = dress;
        int signature = 17 + (int)rosterView * 7919 + dress.teamKit * 104729 + dress.basicKit * 1299709;
        unchecked { signature = signature * 31 + (dress.country ?? "").GetHashCode() + (int)(dress.topR * 255) * 7 + (int)(dress.bottomR * 255) * 13 + (int)(dress.topG * 255) * 17 + (int)(dress.topB * 255) * 19; }
        foreach (var a in athletes) {
            cards.Add(AthleteSnapshot.From(a));
            unchecked {
                signature = signature * 31 + a.id;
                signature = signature * 31 + a.body;
                signature = signature * 31 + a.skinTone;
                signature = signature * 31 + a.kit;
                signature = signature * 31 + a.headband;
                signature = signature * 31 + a.boots;
                signature = signature * 31 + a.nameTag;
                signature = signature * 31 + a.hairStyle * 7 + a.hairColour;
                signature = signature * 31 + a.beard;
                foreach (var w in a.worn) signature = signature * 31 + w.itemId;
                signature = signature * 31 + a.position;
                signature = signature * 31 + (a.name ?? "").GetHashCode();
            }
        }
        if (signature == stageSignature) return;
        stageSignature = signature;
        stage.Show(cards, rosterFocus, true);
    }

    // Everything on the team screen except the stage
    void RefreshRosterDetails() {
        var economy = session.Economy;
        System.DateTime now = System.DateTime.Now;
        var state = economy.State;
        // Coins and gems are in the boxes at the top, so this line is the season only
        rosterWallet.text = EconomyTuning.SeasonsEnabled ? "SEASON " + (state.season + 1) + "  ·  " + EconomyService.DaysLeftInSeason(now) + " DAYS LEFT" : "";
        rosterSessions.text = "TRAINING SESSIONS LEFT  " + economy.SessionsLeft(now);

        // The tabs: the team on show is filled gold, and each says how many athletes can play for it
        for (int v = 0; v < teamViewSelected.Length; v++) {
            bool on = v == (int)rosterView;
            teamViewSelected[v].SetActive(on);
            teamViewLabels[v].color = on ? TabTextOn : TabText;
            teamViewCounts[v].color = on ? TabTextOn : TabCount;
            int n = 0;
            foreach (var athlete in state.athletes) if (EconomyService.CanPlayFor(athlete, (TeamGender)v)) n++;
            teamViewCounts[v].text = n.ToString();
        }

        Athlete[] lineup = economy.Lineup(rosterView);
        for (int p = 0; p < EconomyTuning.LineupSize; p++) {
            // Chips are small, so they show initials. The full name is on the name plate.
            SetLabel(rosterSlots[p], PositionNames[p] + "  " + (lineup[p] == null ? "+" : Initials(lineup[p].name)));
        }

        int count = rosterAthletes.Count;
        Athlete a = SelectedAthlete();
        bool any = a != null;
        if (!any) {
            rosterDetail.text = count == 0 ? (rosterView == TeamGender.Mixed ? "NO PLAYERS YET · TAP +" : "NO " + TeamNames[(int)rosterView] + " PLAYERS · TAP +")
                : "TAP + TO MAKE A NEW PLAYER";
            rosterName.text = "";
            rosterBadge.SetActive(false);
            rosterHeight.text = "";
            rosterReach.text = "";
        }
        else {
            // The name plate: position badge, name, then which athlete this is
            rosterBadge.SetActive(true);
            rosterPosition.text = PositionNames[a.position];
            rosterName.text = a.name;
            rosterDetail.text = (rosterFocus + 1) + " OF " + count + "  ·  " + AthleteAppearance.BodyNames[a.body];
            float[] values = AthleteStats.Compute(a);
            rosterHeight.text = "HEIGHT  " + values[3].ToString("0.00") + " m    " + a.heightTier.ToString().ToUpperInvariant();
            rosterReach.text = "REACH  " + values[5].ToString("0.00") + " m    " + a.reachTier.ToString().ToUpperInvariant();
        }

        // Training rows
        for (int i = 0; i < Training.StatCount; i++) {
            if (!any) {
                rosterRows[i].text = "";
                SetLabel(rosterLevelCoins[i], "");
                SetLabel(rosterLevelGems[i], "");
                rosterLevelCoins[i].interactable = false;
                rosterLevelGems[i].interactable = false;
                continue;
            }
            var stat = (TrainableStat)i;
            int level = a.level[i];
            bool maxed = level >= EconomyTuning.TrainingMaxLevel;
            int need = Training.PointsToNext(level);
            int coinPrice = economy.CoinPriceOf(a, stat);
            int gemPrice = economy.GemPriceOf(a, stat);
            bool ready = a.points[i] >= need;
            rosterRows[i].text = Training.Names[i] + "  " + level + "/" + EconomyTuning.TrainingMaxLevel + "  " + Training.EffectText(level)
                + "  " + a.points[i] + "/" + need;
            SetLabel(rosterLevelCoins[i], maxed ? "MAX" : coinPrice.ToString("N0"));
            rosterLevelCoins[i].interactable = !maxed && ready && state.coins >= coinPrice;
            SetLabel(rosterLevelGems[i], maxed ? "MAX" : gemPrice.ToString());
            rosterLevelGems[i].interactable = !maxed && ready && state.gems >= gemPrice;
        }

        // Looks
        rosterHeadband.interactable = any;
        rosterBoots.interactable = any;
        rosterNameTag.interactable = any;
        rosterAthleteKit.interactable = any;
        rosterSkinButton.interactable = any;
        SetInteractable(rosterBeardButton, any && AthleteAppearance.Beards(a.body) > 1);
        SetInteractable(rosterHair, any);
        SetInteractable(rosterHairColour, any);
        SetInteractable(rosterItems, any);
        SetLabel(rosterHair, any ? "HAIR  " + AthleteAppearance.HairStyleName(a.body, a.hairStyle) : "");
        SetLabel(rosterHairColour, any ? "HAIR COLOUR  " + AthleteAppearance.HairColourNames[AthleteAppearance.ClampHairColour(a.hairColour)] : "");
        if (rosterFirstName != null && !rosterFirstName.isFocused) {
            rosterFirstName.interactable = any;
            rosterFirstName.SetTextWithoutNotify(any ? a.firstName ?? "" : "");
        }
        if (rosterLastName != null && !rosterLastName.isFocused) {
            rosterLastName.interactable = any;
            rosterLastName.SetTextWithoutNotify(any ? a.lastName ?? "" : "");
        }
        SetLabel(rosterHeadband, any ? AccessoryLabel("HEADBAND", a.headband, "NONE") : "");
        SetLabel(rosterBoots, any ? AccessoryLabel("SHOES", a.boots, "DEFAULT") : "");
        SetLabel(rosterNameTag, any ? AccessoryLabel("NAME TAG", a.nameTag, "PLAIN") : "");
        SetLabel(rosterAthleteKit, any ? "KIT  " + Cosmetics.KitName(a.kit) : "");
        SetLabel(rosterSkinButton, any ? "SKIN  " + (a.skinTone + 1) + " OF " + AthleteAppearance.SkinTones : "");
        SetLabel(rosterBeardButton, !any ? "" : AthleteAppearance.Beards(a.body) > 1 ? "BEARD  " + AthleteAppearance.BeardName(a.body, a.beard) : "NO BEARD");

        // Extra sessions, and the stand-in session in dev builds
        int extraCoins = economy.NextExtraSessionCoins(now);
        bool extrasLeft = economy.Today(now).extraSessionsBought < EconomyTuning.MaxExtraSessionsPerDay;
        SetLabel(rosterExtraCoins, "EXTRA SESSION  " + extraCoins.ToString("N0") + " COINS");
        rosterExtraCoins.interactable = extrasLeft && state.coins >= extraCoins;
        SetLabel(rosterExtraGems, "EXTRA SESSION  " + EconomyService.GemPriceFor(extraCoins) + " GEMS");
        rosterExtraGems.interactable = extrasLeft && state.gems >= EconomyService.GemPriceFor(extraCoins);
#if UNITY_EDITOR || DEBUG
        rosterDevSession.interactable = any && economy.SessionsLeft(now) > 0;
#endif
    }

    // Called each frame while the team screen is up: a drag that crosses to another card updates the details
    void FollowStageSlide() {
        int count = rosterAthletes.Count;
        int index = Mathf.Clamp(stage.TargetIndex, 0, count);
        if (index == rosterFocus) return;
        rosterFocus = index;
        RefreshRosterDetails();
    }

    void SlideRoster(int step) {
        int count = rosterAthletes.Count;
        rosterFocus = Mathf.Clamp(rosterFocus + step, 0, count);
        rosterStatus.text = "";
        RefreshRoster();
    }

    // The focused athlete, or null on the new-athlete card
    Athlete SelectedAthlete() {
        return rosterFocus < rosterAthletes.Count ? rosterAthletes[rosterFocus] : null;
    }

    // Shows one team: its athletes on the stage and its lineup in the chips. Kept for next time.
    void ShowTeamView(TeamGender team) {
        if (team == rosterView) return;
        Athlete focused = SelectedAthlete();
        rosterView = team;
        session.TeamView = team;
        rosterStatus.text = "";
        // Stay on the same athlete if they play for this team too, else start at the first
        rosterFocus = 0;
        RefreshRoster();
        if (focused != null && EconomyService.CanPlayFor(focused, team)) FocusAthlete(focused.id);
    }

    // A tap on the stage. The plus card makes a new athlete for the team on show.
    void TapRosterStage() {
        if (stage.TargetIndex >= rosterAthletes.Count) ShowCreate(DraftPositionForNew());
    }

    void FocusAthlete(int athleteId) {
        var athletes = rosterAthletes;
        for (int i = 0; i < athletes.Count; i++) {
            if (athletes[i].id == athleteId) {
                rosterFocus = i;
                break;
            }
        }
        rosterStatus.text = "";
        RefreshRoster();
    }

    // A lineup chip shows its athlete. An empty chip opens the maker for that position.
    void SelectLineupChip(int position) {
        Athlete a = session.Economy.Lineup(rosterView)[position];
        if (a == null) {
            ShowCreate(position);
            return;
        }
        FocusAthlete(a.id);
    }

    // Puts the focused athlete in their position's lineup slot. It replaces whoever was there.
    void SetFocusedInLineup() {
        Athlete a = SelectedAthlete();
        var economy = session.Economy;
        if (a == null) {
            rosterStatus.text = "SLIDE TO A PLAYER FIRST";
            return;
        }
        if (economy.SetLineup(rosterView, a.position, a.id) == LineupResult.Set) {
            EconomySave.Save(economy);
            rosterStatus.text = a.name + " IS " + PositionNames[a.position] + " IN THE " + TeamNames[(int)rosterView] + " LINEUP";
        } else {
            rosterStatus.text = "CAN'T PUT " + a.name + " IN THE " + TeamNames[(int)rosterView] + " LINEUP";
        }
        RefreshRoster();
    }

    // The position for a new athlete: the focused athlete's, else the first empty one
    int DraftPositionForNew() {
        Athlete a = SelectedAthlete();
        if (a != null) return a.position;
        Athlete[] lineup = session.Economy.Lineup(rosterView);
        for (int p = 0; p < lineup.Length; p++) {
            if (lineup[p] == null) return p;
        }
        return 0;
    }

    // A name box on the team screen was left: the focused athlete takes the new name
    void RenameFocused() {
        Athlete a = SelectedAthlete();
        if (a == null) return;
        string first = rosterFirstName != null ? rosterFirstName.text : a.firstName;
        string last = rosterLastName != null ? rosterLastName.text : a.lastName;
        if (first == a.firstName && last == a.lastName) return;
        if (!EconomyService.HasFullName(first, last)) {
            // Both names are needed: put the old ones back in the boxes
            if (rosterFirstName != null) rosterFirstName.SetTextWithoutNotify(a.firstName ?? "");
            if (rosterLastName != null) rosterLastName.SetTextWithoutNotify(a.lastName ?? "");
            rosterStatus.text = "ENTER A FIRST AND LAST NAME";
            return;
        }
        session.Economy.Rename(a.id, first, last);
        EconomySave.Save(session.Economy);
        stageSignature = 0;
        rosterStatus.text = "RENAMED " + a.name;
        RefreshRoster();
    }

    void CycleHair() {
        Athlete a = SelectedAthlete();
        if (a == null) return;
        session.Economy.SetHair(a.id, (a.hairStyle + 1) % AthleteAppearance.HairStyles(a.body), a.hairColour);
        EconomySave.Save(session.Economy);
        RefreshRoster();
    }

    void CycleBeard() {
        Athlete a = SelectedAthlete();
        if (a == null) return;
        session.Economy.SetBeard(a.id, (a.beard + 1) % AthleteAppearance.Beards(a.body));
        EconomySave.Save(session.Economy);
        RefreshRoster();
    }

    void CycleHairColour() {
        Athlete a = SelectedAthlete();
        if (a == null) return;
        session.Economy.SetHair(a.id, a.hairStyle, (a.hairColour + 1) % AthleteAppearance.HairColours);
        EconomySave.Save(session.Economy);
        RefreshRoster();
    }

    void CycleSkin() {
        Athlete a = SelectedAthlete();
        if (a == null) return;
        session.Economy.SetSkinTone(a.id, (a.skinTone + 1) % AthleteAppearance.SkinTones);
        EconomySave.Save(session.Economy);
        RefreshRoster();
    }

    // =========================================================
    //  NEW ATHLETE
    //  Pick a position, a name, a body, a skin tone, hair, a kit and the accessories, and roll height and reach. The athlete
    //  stands on the stage as you choose, so you see what you make before you pay. The body and the roll are fixed once made;
    //  the roll waits in the save until it is used, so leaving the screen doesn't reroll it.
    // =========================================================

    // The new athlete screen is laid out in the scene. Its pieces are found by name here, and the buttons are given their actions.
    void BindCreate(Transform parent) {
        createCost = parent.Find("Create Cost").GetComponent<Text>();
        BindStage(parent);

        createPosition = parent.Find("Create Position").GetComponent<Text>();
        createPrev = Wire(parent, "Position Previous Button", () => ShiftDraftPosition(-1));
        createNext = Wire(parent, "Position Next Button", () => ShiftDraftPosition(1));
        createBody = Wire(parent, "Create Body Button", ToggleDraftBody);
        createSkin = Wire(parent, "Create Skin Button", CycleDraftSkin);
        createKit = Wire(parent, "Create Kit Button", CycleDraftKit);
        createHeadband = Wire(parent, "Create Headband Button", () => CycleDraftAccessory(CosmeticKind.Headband));
        createBoots = Wire(parent, "Create Boots Button", () => CycleDraftAccessory(CosmeticKind.Boots));
        createNameTag = Wire(parent, "Create Name Tag Button", () => CycleDraftAccessory(CosmeticKind.NameTag));
        createGo = Wire(parent, "Create Athlete Button", TryCreateAthlete);
        createFirstName = FindOptional<InputField>(parent, "Create First Name Input");
        createLastName = FindOptional<InputField>(parent, "Create Last Name Input");
        if (createFirstName != null) createFirstName.characterLimit = EconomyService.MaxNameLength;
        if (createLastName != null) createLastName.characterLimit = EconomyService.MaxNameLength;
        createHair = WireOptional(parent, "Create Hair Button", () => { draftHairStyle = (draftHairStyle + 1) % AthleteAppearance.HairStyles(draftBody); RefreshCreate(); });
        createBeard = WireOptional(parent, "Create Beard Button", () => { draftBeard = (draftBeard + 1) % AthleteAppearance.Beards(draftBody); RefreshCreate(); });
        createHairColour = WireOptional(parent, "Create Hair Colour Button", () => { draftHairColour = (draftHairColour + 1) % AthleteAppearance.HairColours; RefreshCreate(); });
        createHeight = FindOptional<Text>(parent, "Create Height");
        createReach = FindOptional<Text>(parent, "Create Reach");
        createReroll = WireOptional(parent, "Create Reroll Button", TryReroll);
        adRerollButton = WireOptional(parent, "Ad Reroll Button", WatchAdReroll);
        if (adRerollButton != null) adRerollButton.gameObject.SetActive(false);
        createHeightLock = WireOptional(parent, "Create Height Lock Button", () => TryLock(BodyStat.Height, PayWith.Coins));
        createReachLock = WireOptional(parent, "Create Reach Lock Button", () => TryLock(BodyStat.Reach, PayWith.Coins));
        Wire(parent, "BACK Button", ShowRosterFromCreate);
        createStatus = parent.Find("Create Status").GetComponent<Text>();
    }

    void ShowCreate(int position) {
        draftPosition = position;
        // A new athlete starts with the female body, except for the male team. The body can still be changed.
        draftBody = rosterView == TeamGender.Male ? 0 : 1;
        draftSkin = 0;
        draftKit = Cosmetics.DefaultKit;
        draftHeadband = Cosmetics.DefaultKit;
        draftBoots = Cosmetics.DefaultBall;
        draftNameTag = Cosmetics.DefaultKit;
        draftHairStyle = 0;
        draftHairColour = 0;
        draftBeard = 0;
        if (createFirstName != null) createFirstName.text = "";
        if (createLastName != null) createLastName.text = "";
        session.Economy.EnsureDraftRoll(diceRandom);
        EconomySave.Save(session.Economy);
        createStatus.text = "";
        SetPanel(createPanel);
        RefreshCreate();
    }

    void ShowRosterFromCreate() {
        rosterStatus.text = "";
        SetPanel(rosterPanel);
        // The stage was showing the draft, so the roster cards must be rebuilt even if the roster itself hasn't changed
        stageSignature = 0;
        RefreshRoster();
    }

    void RefreshCreate() {
        var economy = session.Economy;
        var state = economy.State;
        createPosition.text = "POSITION  " + PositionNames[draftPosition];
        SetLabel(createBody, "BODY  " + AthleteAppearance.BodyNames[draftBody]);
        SetLabel(createSkin, "SKIN  " + (draftSkin + 1) + " OF " + AthleteAppearance.SkinTones);
        if (!economy.OwnedIdsOfKind(CosmeticKind.Kit, draftBody).Contains(draftKit)) draftKit = Cosmetics.DefaultKit;
        if (!economy.OwnedIdsOfKind(CosmeticKind.Headband, draftBody).Contains(draftHeadband)) draftHeadband = 0;
        if (!economy.OwnedIdsOfKind(CosmeticKind.Boots, draftBody).Contains(draftBoots)) draftBoots = 0;
        if (!economy.OwnedIdsOfKind(CosmeticKind.NameTag, draftBody).Contains(draftNameTag)) draftNameTag = 0;
        SetLabel(createKit, "KIT  " + Cosmetics.KitName(draftKit));
        draftHairStyle = AthleteAppearance.ClampHairStyle(draftBody, draftHairStyle);
        draftBeard = AthleteAppearance.ClampBeard(draftBody, draftBeard);
        SetLabel(createHair, "HAIR  " + AthleteAppearance.HairStyleName(draftBody, draftHairStyle));
        bool beards = AthleteAppearance.Beards(draftBody) > 1;
        SetLabel(createBeard, beards ? "BEARD  " + AthleteAppearance.BeardName(draftBody, draftBeard) : "NO BEARD");
        SetInteractable(createBeard, beards);
        SetLabel(createHairColour, "COLOUR  " + AthleteAppearance.HairColourNames[draftHairColour]);

        // The waiting roll. It becomes this athlete's for good when they are made
        DraftRoll roll = economy.EnsureDraftRoll(diceRandom);
        float[] baseline = AthleteStats.Baseline(draftPosition);
        SetText(createHeight, "HEIGHT  " + (baseline[3] + roll.heightRoll).ToString("0.00") + " m    " + roll.heightTier.ToString().ToUpperInvariant());
        SetText(createReach, "REACH  " + (baseline[5] + roll.reachRoll).ToString("0.00") + " m    " + roll.reachTier.ToString().ToUpperInvariant());
        int lockCoins = EconomyTuning.DiceLockCost;
        SetLabel(createHeightLock, roll.lockHeight ? "UNLOCK" : "LOCK " + lockCoins.ToString("N0"));
        SetLabel(createReachLock, roll.lockReach ? "UNLOCK" : "LOCK " + lockCoins.ToString("N0"));
        SetInteractable(createHeightLock, roll.lockHeight || state.coins >= lockCoins);
        SetInteractable(createReachLock, roll.lockReach || state.coins >= lockCoins);
        SetLabel(createReroll, "REROLL  " + EconomyTuning.DiceRollCost.ToString("N0") + " COINS");
        SetInteractable(createReroll, !(roll.lockHeight && roll.lockReach) && state.coins >= EconomyTuning.DiceRollCost);
        SetLabel(createHeadband, AccessoryLabel("HEADBAND", draftHeadband, "NONE"));
        SetLabel(createBoots, AccessoryLabel("SHOES", draftBoots, "DEFAULT"));
        SetLabel(createNameTag, AccessoryLabel("NAME TAG", draftNameTag, "PLAIN"));

        int price = state.athletes.Count == 0 ? 0 : EconomyTuning.AthleteCreateCost;
        createCost.text = (price == 0 ? "YOUR FIRST PLAYER IS FREE" : "COST  " + price.ToString("N0") + " COINS")
            + "        COINS  " + state.coins.ToString("N0");
        createGo.interactable = state.coins >= price;

        stage.Show(new List<AthleteSnapshot> { DraftLook() }, 0, false);
    }

    // The athlete as they would be made, for the stage
    AthleteSnapshot DraftLook() {
        var look = new Athlete {
            name = "NEW",
            position = draftPosition,
            body = draftBody,
            skinTone = draftSkin,
            hairStyle = draftHairStyle,
            hairColour = draftHairColour,
            beard = draftBeard,
            kit = draftKit,
            headband = draftHeadband,
            boots = draftBoots,
            nameTag = draftNameTag,
        };
        return AthleteSnapshot.From(look);
    }

    void ShiftDraftPosition(int step) {
        draftPosition = (draftPosition + step + EconomyTuning.LineupSize) % EconomyTuning.LineupSize;
        RefreshCreate();
    }

    void ToggleDraftBody() {
        draftBody = 1 - draftBody;
        RefreshCreate();
    }

    void CycleDraftSkin() {
        draftSkin = (draftSkin + 1) % AthleteAppearance.SkinTones;
        RefreshCreate();
    }

    void CycleDraftKit() {
        var kits = session.Economy.OwnedIdsOfKind(CosmeticKind.Kit, draftBody);
        draftKit = kits[(kits.IndexOf(draftKit) + 1) % kits.Count];
        RefreshCreate();
    }

    void CycleDraftAccessory(CosmeticKind kind) {
        var ids = session.Economy.OwnedIdsOfKind(kind, draftBody);
        int current = kind == CosmeticKind.Headband ? draftHeadband : kind == CosmeticKind.Boots ? draftBoots : draftNameTag;
        int next = ids[(ids.IndexOf(current) + 1) % ids.Count];
        if (kind == CosmeticKind.Headband) draftHeadband = next;
        else if (kind == CosmeticKind.Boots) draftBoots = next;
        else draftNameTag = next;
        RefreshCreate();
    }

    // Making an athlete is free for the first, and costs coins after that. The player confirms the cost first.
    void TryCreateAthlete() {
        var economy = session.Economy;
        if (!EconomyService.HasFullName(createFirstName != null ? createFirstName.text : "", createLastName != null ? createLastName.text : "")) {
            createStatus.text = "ENTER A FIRST AND LAST NAME";
            return;
        }
        int price = economy.State.athletes.Count == 0 ? 0 : EconomyTuning.AthleteCreateCost;
        if (price == 0) {
            DoCreateAthlete();
            return;
        }
        int have = economy.State.coins;
        if (have < price) {
            GameAnalytics.CantAfford("athlete", PayWith.Coins);
            createStatus.text = "NOT ENOUGH COINS";
            return;
        }
        string who = ((createFirstName != null ? createFirstName.text : "") + " " + (createLastName != null ? createLastName.text : "")).Trim();
        if (who.Length == 0) who = "A NEW PLAYER";
        AskBeforeSpending("NEW PLAYER", who + " at " + PositionNames[draftPosition] + ".\n" + SpendText(price, have, false), "CREATE", DoCreateAthlete);
    }

    void DoCreateAthlete() {
        var economy = session.Economy;
        int coinsBefore = session.Economy.State.coins, gemsBefore = session.Economy.State.gems;
        Athlete created;
        string first = createFirstName != null ? createFirstName.text : "";
        string last = createLastName != null ? createLastName.text : "";
        var result = economy.CreateAthlete(first, last, draftBody, draftSkin, draftHairStyle, draftHairColour, draftBeard, draftKit, draftPosition,
            diceRandom, System.DateTime.Now, out created);
        if (result == CreateResult.Created) {
            economy.EquipAccessory(created.id, CosmeticKind.Headband, draftHeadband);
            economy.EquipAccessory(created.id, CosmeticKind.Boots, draftBoots);
            economy.EquipAccessory(created.id, CosmeticKind.NameTag, draftNameTag);
            EconomySave.Save(economy);
            // An athlete made with the other body shows up in their own team
            if (!EconomyService.CanPlayFor(created, rosterView)) {
                rosterView = (TeamGender)created.body;
                session.TeamView = rosterView;
            }
            GameAnalytics.Log("athlete_created", ("position", PositionNames[draftPosition]), ("athletes", economy.State.athletes.Count));
            GameAnalytics.Money("athlete", coinsBefore, gemsBefore);
            GameAnalytics.DescribePlayer();
            ShowRosterFromCreate();
            FocusAthlete(created.id);
            rosterStatus.text = created.name + " IS IN THE " + PositionNames[draftPosition] + " SLOT";
            return;
        }
        createStatus.text = result == CreateResult.NotEnough ? "NOT ENOUGH COINS"
            : result == CreateResult.NoName ? "ENTER A FIRST AND LAST NAME" : "";
        RefreshCreate();
    }

    // =========================================================
    //  ATHLETE ACTIONS
    // =========================================================

    // Locks or unlocks one stat of the waiting roll on the new athlete screen
    // Locking costs once. Unlocking is free, and needs no confirmation.
    void TryLock(BodyStat stat, PayWith pay) {
        var economy = session.Economy;
        if (economy.State.draftRoll.Locked(stat)) {
            DoLock(stat, pay);
            return;
        }
        int coins = EconomyTuning.DiceLockCost;
        int cost = pay == PayWith.Coins ? coins : EconomyService.GemPriceFor(coins);
        int have = pay == PayWith.Coins ? economy.State.coins : economy.State.gems;
        if (have < cost) {
            DoLock(stat, pay);
            return;
        }
        string title = "LOCK " + (stat == BodyStat.Height ? "HEIGHT" : "REACH");
        AskBeforeSpending(title, "A locked stat stays the same when you reroll.\n" + SpendText(cost, have, pay == PayWith.Gems), "LOCK", () => DoLock(stat, pay));
    }

    void DoLock(BodyStat stat, PayWith pay) {
        var economy = session.Economy;
        bool locking = !economy.State.draftRoll.Locked(stat);
        int coinsBefore = session.Economy.State.coins, gemsBefore = session.Economy.State.gems;
        LockResult result = economy.SetDraftLock(stat, locking, pay, diceRandom, System.DateTime.Now);
        GameAnalytics.Money("stat_lock", coinsBefore, gemsBefore);
        if (result == LockResult.NotEnough) {
            GameAnalytics.CantAfford("stat_lock", pay);
            createStatus.text = "NOT ENOUGH " + (pay == PayWith.Coins ? "COINS" : "GEMS");
        }
        else if (result == LockResult.Locked || result == LockResult.Unlocked) {
            EconomySave.Save(economy);
            createStatus.text = (stat == BodyStat.Height ? "HEIGHT " : "REACH ") + (locking ? "LOCKED" : "UNLOCKED");
        }
        RefreshCreate();
    }

    void TryReroll() {
        var economy = session.Economy;
        var roll = economy.State.draftRoll;
        int cost = EconomyTuning.DiceRollCost;
        if (!(roll.lockHeight && roll.lockReach) && economy.State.coins >= cost) {
            AskBeforeSpending("REROLL", "Rerolls the stats that aren't locked.\n" + SpendText(cost, economy.State.coins, false), "REROLL", DoReroll);
            return;
        }
        DoReroll();   // all locked, or not enough coins: the screen says why
    }

    void DoReroll() {
        int coinsBefore = session.Economy.State.coins, gemsBefore = session.Economy.State.gems;
        RollResult result = session.Economy.RerollDraft(diceRandom, System.DateTime.Now);
        if (result == RollResult.Rolled) {
            EconomySave.Save(session.Economy);
            GameAnalytics.Money("reroll", coinsBefore, gemsBefore);
            createStatus.text = "REROLLED. ONLY UNLOCKED STATS CHANGE";
        }
        else if (result == RollResult.NotEnough) {
            GameAnalytics.CantAfford("reroll", PayWith.Coins);
            createStatus.text = "NOT ENOUGH COINS";
        }
        else if (result == RollResult.AllLocked) createStatus.text = "UNLOCK A STAT TO REROLL";
        RefreshCreate();
    }

    // A training level. If it can't be bought yet, the screen says why without a confirmation.
    void TryLevel(TrainableStat stat, PayWith pay) {
        Athlete a = SelectedAthlete();
        if (a == null) return;
        var economy = session.Economy;
        int i = (int)stat;
        bool ready = a.level[i] < EconomyTuning.TrainingMaxLevel && a.points[i] >= Training.PointsToNext(a.level[i]);
        int cost = pay == PayWith.Coins ? economy.CoinPriceOf(a, stat) : economy.GemPriceOf(a, stat);
        int have = pay == PayWith.Coins ? economy.State.coins : economy.State.gems;
        if (!ready || have < cost) {
            DoLevel(stat, pay);
            return;
        }
        string title = "LEVEL UP " + Training.Names[i];
        AskBeforeSpending(title, Training.Names[i] + " goes from " + a.level[i] + " to " + (a.level[i] + 1) + ".\n" + SpendText(cost, have, pay == PayWith.Gems), "BUY", () => DoLevel(stat, pay));
    }

    void DoLevel(TrainableStat stat, PayWith pay) {
        Athlete a = SelectedAthlete();
        if (a == null) return;
        int coinsBefore = session.Economy.State.coins, gemsBefore = session.Economy.State.gems;
        TrainingResult result = session.Economy.BuyTrainingLevel(a.id, stat, pay, System.DateTime.Now);
        switch (result) {
            case TrainingResult.Bought:
                EconomySave.Save(session.Economy);
                GameAnalytics.Money("training_level", coinsBefore, gemsBefore);
                GameAnalytics.Log("stat_level_up", ("stat", stat.ToString()), ("level", session.Economy.LevelOf(a, stat)));
                rosterStatus.text = Training.Names[(int)stat] + " IS NOW LEVEL " + session.Economy.LevelOf(a, stat);
                break;
            case TrainingResult.NotReady:
                rosterStatus.text = "NEEDS MORE TRAINING POINTS FIRST";
                break;
            case TrainingResult.NotEnough:
                GameAnalytics.CantAfford("training_level", pay);
                rosterStatus.text = pay == PayWith.Coins ? "NOT ENOUGH COINS" : "NOT ENOUGH GEMS";
                break;
            case TrainingResult.MaxLevel:
                rosterStatus.text = Training.Names[(int)stat] + " IS ALREADY MAX";
                break;
        }
        RefreshRoster();
    }

    void TryExtra(PayWith pay) {
        var economy = session.Economy;
        System.DateTime now = System.DateTime.Now;
        int coins = economy.NextExtraSessionCoins(now);
        int cost = pay == PayWith.Coins ? coins : EconomyService.GemPriceFor(coins);
        int have = pay == PayWith.Coins ? economy.State.coins : economy.State.gems;
        bool room = economy.Today(now).extraSessionsBought < EconomyTuning.MaxExtraSessionsPerDay;
        if (!room || have < cost) {
            DoExtra(pay);
            return;
        }
        AskBeforeSpending("EXTRA SESSION", "One more training session today.\n" + SpendText(cost, have, pay == PayWith.Gems), "BUY", () => DoExtra(pay));
    }

    void DoExtra(PayWith pay) {
        int coinsBefore = session.Economy.State.coins, gemsBefore = session.Economy.State.gems;
        ExtraSessionResult result = session.Economy.BuyExtraSession(pay, System.DateTime.Now);
        if (result == ExtraSessionResult.Bought) {
            EconomySave.Save(session.Economy);
            GameAnalytics.Money("extra_session", coinsBefore, gemsBefore);
            rosterStatus.text = "AN EXTRA TRAINING SESSION IS READY";
        }
        else if (result == ExtraSessionResult.MaxExtras) rosterStatus.text = "NO MORE EXTRA SESSIONS TODAY";
        else {
            GameAnalytics.CantAfford("extra_session", pay);
            rosterStatus.text = pay == PayWith.Coins ? "NOT ENOUGH COINS" : "NOT ENOUGH GEMS";
        }
        RefreshRoster();
    }

    // Starts the mini-game for this stat on the selected athlete. A session is only used once a game is played.
    // Back from the Training scene: its score becomes training points for the athlete that trained
    void ApplyTrainingResult() {
        if (!session.TrainingResult.HasValue) return;
        float score = session.TrainingResult.Value;
        session.TrainingResult = null;
        ShowRoster();
        FocusAthlete(session.TrainingAthleteId);
        FinishTraining(session.TrainingAthleteId, session.TrainingStat, score);
    }

    void TryTrain(TrainableStat stat) {
        Athlete a = SelectedAthlete();
        if (a == null) {
            rosterStatus.text = "PICK A PLAYER FROM THE TEAM FIRST";
            return;
        }
        if (session.Economy.SessionsLeft(System.DateTime.Now) <= 0) {
            GameAnalytics.Log("out_of_sessions");
            rosterStatus.text = "NO TRAINING SESSIONS LEFT TODAY";
            return;
        }
        int athleteId = a.id;
        if (tutorial != null) tutorial.TrainingStarted();
        session.StartTraining(athleteId, stat);
    }

    // The game's score (0 to 1) becomes training points. A cancelled game (score below 0) uses no session.
    void FinishTraining(int athleteId, TrainableStat stat, float score) {
        GameAnalytics.Log(score < 0f ? "training_exit" : "training_complete", ("stat", stat.ToString()), ("score", Mathf.Max(0f, score)),
            ("drill", session.TrainingDrill), ("moved_again", session.TrainingMovedAgain));
        if (score < 0f) {
            rosterStatus.text = "TRAINING CANCELLED";
            RefreshRoster();
            return;
        }
        int points;
        SessionResult result = session.Economy.PlaySession(athleteId, stat, score, System.DateTime.Now, out points);
        if (result == SessionResult.Played) {
            EconomySave.Save(session.Economy);
            rosterStatus.text = Training.Names[(int)stat] + " SESSION: +" + points + " POINTS (" + Mathf.RoundToInt(score * 100f) + "%)";
        }
        else rosterStatus.text = "NO TRAINING SESSIONS LEFT TODAY";
        RefreshRoster();
    }

#if UNITY_EDITOR || DEBUG
    // Stand-in for a mini-game: plays a session at an average score on the lowest trainable stat
    void TryDevSession() {
        Athlete a = SelectedAthlete();
        if (a == null) return;
        int stat = 0;
        for (int i = 1; i < Training.StatCount; i++) {
            if (a.level[i] < a.level[stat]) stat = i;
        }
        int points;
        SessionResult result = session.Economy.PlaySession(a.id, (TrainableStat)stat, 0.5f, System.DateTime.Now, out points);
        if (result == SessionResult.Played) {
            EconomySave.Save(session.Economy);
            rosterStatus.text = "SESSION: +" + points + " POINTS FOR " + Training.Names[stat];
        }
        else rosterStatus.text = "NO TRAINING SESSIONS LEFT TODAY";
        RefreshRoster();
    }
#endif

    // =========================================================
    //  SHOP
    //  Kits colour an athlete's shirt, balls colour the match ball, and headbands, boots and name tags are worn by athletes.
    //  Bought athletes come ready-made, three a season. Seasonal kits are only on sale in their season. Kept by GameSession.
    // =========================================================

    // =========================================================
    //  SHOP
    //  A store of cards split into categories: a row of tabs, then a grid of eight cards (four by two) with an arrow either
    //  side to page through. Each card shows the item's rarity, art, name and kind, with a coin price and a gem price.
    //  Nothing is bought until the player confirms (AskBeforeSpending). Designed in Design/UI/gen_shop.py. Kept by GameSession.
    // =========================================================

    const int ShopSlots = 8;   // cards on a page

    // The category tabs, in the order the design lays them out, and the kinds of item each one holds (none for every item)
    static readonly string[] ShopCategoryNames = { "ALL", "KITS", "HEADWEAR", "FOOTWEAR", "EXTRAS", "BALLS" };
    static readonly CosmeticKind[][] ShopCategories = {
        new CosmeticKind[0],
        new[] { CosmeticKind.Kit, CosmeticKind.Shorts },
        new[] { CosmeticKind.Hat, CosmeticKind.Headband, CosmeticKind.Glasses },
        new[] { CosmeticKind.Boots, CosmeticKind.Socks },
        new[] { CosmeticKind.Wristband, CosmeticKind.Backpack, CosmeticKind.NameTag },
        new[] { CosmeticKind.Ball },
    };
    static readonly Color TabText = Color.white, TabTextOn = new Color(0.027f, 0.102f, 0.227f), TabCount = new Color(0.16f, 0.88f, 1f);

    RectTransform shopPanel;
    Text shopNote, shopStatus, shopPageLabel, shopEmptyText;
    RectTransform[] shopCards = new RectTransform[ShopSlots];
    Image[] shopIcons = new Image[ShopSlots], shopRarityBars = new Image[ShopSlots];
    Text[] shopNames = new Text[ShopSlots], shopKinds = new Text[ShopSlots], shopRarities = new Text[ShopSlots], shopOwned = new Text[ShopSlots];
    Button[] shopCoinButtons = new Button[ShopSlots], shopGemButtons = new Button[ShopSlots];
    GameObject[] shopTabSelected = new GameObject[ShopCategoryNames.Length];
    Text[] shopTabLabels = new Text[ShopCategoryNames.Length], shopTabCounts = new Text[ShopCategoryNames.Length];
    Button shopPrevPage, shopNextPage;
    GameObject shopEmpty;
    List<ItemDef> shopRows = new List<ItemDef>();
    int shopPage, shopCategory, shopNameSize;
    float shopNameSpacing;

    // The shop is laid out in the scene. Each card is a parent with its art, texts and two price buttons inside it, and
    // each tab is a button with its gold "Selected" fill, label and item count inside it.
    void BindShop(Transform parent) {
        shopNote = parent.Find("Shop Note").GetComponent<Text>();
        for (int t = 0; t < ShopCategoryNames.Length; t++) {
            int category = t;
            var tab = Wire(parent, "Shop Tab " + t + " Button", () => { shopCategory = category; shopPage = 0; RefreshShop(); }).transform;
            shopTabSelected[t] = tab.Find("Selected").gameObject;
            shopTabLabels[t] = tab.Find("Label").GetComponent<Text>();
            shopTabCounts[t] = tab.Find("Count").GetComponent<Text>();
            shopTabLabels[t].text = ShopCategoryNames[t];
        }
        for (int i = 0; i < ShopSlots; i++) {
            int slot = i;
            var card = parent.Find("Shop Card " + i) as RectTransform;
            shopCards[i] = card;
            shopIcons[i] = card.Find("Shop Icon " + i).GetComponent<Image>();
            shopRarityBars[i] = card.Find("Shop Rarity " + i).GetComponent<Image>();
            shopRarities[i] = card.Find("Shop Rarity Text " + i).GetComponent<Text>();
            shopOwned[i] = card.Find("Shop Owned " + i).GetComponent<Text>();
            shopNames[i] = card.Find("Shop Name " + i).GetComponent<Text>();
            shopNameSize = shopNames[i].fontSize;
            var nameSpacing = shopNames[i].GetComponent<UILetterSpacing>();
            if (nameSpacing != null) shopNameSpacing = nameSpacing.Spacing;
            shopKinds[i] = card.Find("Shop Kind " + i).GetComponent<Text>();
            shopCoinButtons[i] = Wire(card, "Shop Coins " + i + " Button", () => ShopAction(slot, PayWith.Coins));
            shopGemButtons[i] = Wire(card, "Shop Gems " + i + " Button", () => ShopAction(slot, PayWith.Gems));
        }
        shopPageLabel = parent.Find("Shop Page Label").GetComponent<Text>();
        shopEmpty = parent.Find("Shop Empty").gameObject;
        shopEmptyText = shopEmpty.GetComponent<Text>();
        shopPrevPage = Wire(parent, "Shop Previous Page Button", () => { shopPage--; RefreshShop(); });
        shopNextPage = Wire(parent, "Shop Next Page Button", () => { shopPage++; RefreshShop(); });
        WireOptional(parent, "Inventory Button", () => ShowInventory(shopPanel));
        Wire(parent, "BACK Button", ShowMain);
        shopStatus = parent.Find("Shop Status").GetComponent<Text>();
        RefreshShop();
    }

    static bool InShopCategory(ItemDef item, int category) {
        var kinds = ShopCategories[category];
        return kinds.Length == 0 || System.Array.IndexOf(kinds, item.kind) >= 0;
    }

    // The colour of each rarity, on the card's strip and label
    static Color RarityColour(ItemRarity rarity) {
        switch (rarity) {
            case ItemRarity.Rare: return new Color(0.16f, 0.88f, 1f);
            case ItemRarity.Epic: return new Color(0.77f, 0.42f, 1f);
            case ItemRarity.Legendary: return new Color(1f, 0.77f, 0.2f);
            default: return new Color(0.62f, 0.71f, 0.85f);
        }
    }

    void RefreshShop() {
        var economy = session.Economy;
        System.DateTime now = System.DateTime.Now;
        economy.EnsureSeason(now);
        var state = economy.State;

        shopNote.text = EconomyTuning.SeasonsEnabled ? "SEASON " + (state.season + 1) + "  ·  NEW ITEMS EACH SEASON" : "";
        var forSale = ShopItems(state.season);
        shopRows = forSale.FindAll(item => InShopCategory(item, shopCategory));
        for (int t = 0; t < ShopCategoryNames.Length; t++) {
            bool on = t == shopCategory;
            shopTabSelected[t].SetActive(on);
            shopTabLabels[t].color = on ? TabTextOn : TabText;
            shopTabCounts[t].color = on ? TabTextOn : TabCount;
            int category = t;
            shopTabCounts[t].text = forSale.FindAll(item => InShopCategory(item, category)).Count.ToString();
        }

        int pages = Mathf.Max(1, (shopRows.Count + ShopSlots - 1) / ShopSlots);
        shopPage = Mathf.Clamp(shopPage, 0, pages - 1);
        shopPageLabel.text = "PAGE " + (shopPage + 1) + " / " + pages;
        // The arrows only show when there is another page that way
        shopPrevPage.gameObject.SetActive(shopPage > 0);
        shopNextPage.gameObject.SetActive(shopPage < pages - 1);
        // The "add items" prompt is for the editor only. An empty category just says so.
        shopEmpty.SetActive(shopRows.Count == 0);
        shopEmptyText.text = forSale.Count == 0 && Application.isEditor
            ? "NO ITEMS ARE FOR SALE YET\nADD THEM IN NETBALL  >  ITEMS  >  ITEM EDITOR"
            : "NOTHING IN THIS CATEGORY YET";
        for (int i = 0; i < ShopSlots; i++) {
            int index = shopPage * ShopSlots + i;
            bool has = index < shopRows.Count;
            shopCards[i].gameObject.SetActive(has);
            if (has) RefreshShopCard(i, shopRows[index], economy);
        }
    }

    void RefreshShopCard(int i, ItemDef item, EconomyService economy) {
        var state = economy.State;
        int copies = economy.CountInInventory(item.id);
        foreach (var colour in Cosmetics.ColoursFor(item.id, state.season)) copies += economy.CountInInventory(colour.id);
        string body = item.gender == ItemGender.Male ? "MALE" : item.gender == ItemGender.Female ? "FEMALE" : "";
        // Long names shrink to fit on one line instead of running over the card's edges
        Text name = shopNames[i];
        name.text = item.name;
        name.fontSize = shopNameSize;
        var spacing = name.GetComponent<UILetterSpacing>();
        float width = name.rectTransform.rect.width;
        // The letter spacing shrinks with the font, so wide names keep the same look
        System.Func<float> spread = () => spacing != null ? shopNameSpacing * name.fontSize / shopNameSize * name.text.Length : 0f;
        while (name.fontSize > shopNameSize / 2 && name.preferredWidth + spread() > width) name.fontSize--;
        if (spacing != null) spacing.Spacing = shopNameSpacing * name.fontSize / shopNameSize;
        shopKinds[i].text = ItemKindLabel(item) + (body.Length > 0 ? "  \u00b7  " + body : "");
        shopOwned[i].text = copies > 0 ? "OWNED " + copies : "";
        Color rarity = RarityColour(item.rarity);
        shopRarityBars[i].color = rarity;
        shopRarities[i].color = rarity;
        shopRarities[i].text = item.rarity.ToString().ToUpperInvariant();
        ShowItemIcon(shopIcons[i], item);

        Button coin = shopCoinButtons[i], gem = shopGemButtons[i];
        if (item.IsTeamKit && showcasePanel != null) {
            // Team kits are looked at and bought in the showcase, on a male and a female teammate
            coin.gameObject.SetActive(true);
            SetLabel(coin, copies > 0 ? "OWNED · VIEW" : "VIEW KIT");
            coin.interactable = true;
            gem.gameObject.SetActive(false);
            return;
        }
        if (item.IsTeamKit && copies > 0) {
            // A team kit already owned is put on the team shown on the team screen, not bought again
            bool inUse = economy.TeamKit(rosterView) == item.id;
            bool suits = item.SuitsTeam(rosterView);
            coin.gameObject.SetActive(true);
            SetLabel(coin, inUse ? "IN USE" : suits ? "USE" : "NOT " + TeamNames[(int)rosterView]);
            coin.interactable = suits && !inUse;
            gem.gameObject.SetActive(false);
            return;
        }
        if (item.kind == CosmeticKind.Ball && copies > 0) {
            // A ball already owned is put in use, not bought again
            bool inUse = state.ballSkin == item.id;
            coin.gameObject.SetActive(true);
            SetLabel(coin, inUse ? "IN USE" : "USE");
            coin.interactable = !inUse;
            gem.gameObject.SetActive(false);
            return;
        }
        if (item.priceType == PriceType.RealMoney) {
            // Real-money items are bought through the store, which isn't connected yet
            coin.gameObject.SetActive(true);
            SetLabel(coin, "$" + item.usd.ToString("0.00"));
            coin.interactable = false;
            gem.gameObject.SetActive(false);
            return;
        }
        bool coins = item.priceType == PriceType.Coins;
        coin.gameObject.SetActive(coins);
        if (coins) {
            SetLabel(coin, item.coins.ToString("N0"));
            coin.interactable = state.coins >= item.coins;
        }
        int gems = EconomyService.GemPriceOfItem(item);
        gem.gameObject.SetActive(GemsEnabled);
        SetLabel(gem, gems.ToString("N0"));   // the button's art has the gem
        gem.interactable = state.gems >= gems;
    }

    // A card's button. Checks the price, then asks before buying. A ball already owned is only put in use.
    void ShopAction(int slot, PayWith pay) {
        int index = shopPage * ShopSlots + slot;
        if (index >= shopRows.Count) return;
        var economy = session.Economy;
        ItemDef item = shopRows[index];
        if (item.IsTeamKit && showcasePanel != null) {
            ShowKitShowcase(item.id);
            return;
        }
        if (item.IsTeamKit && economy.CountInInventory(item.id) > 0) {
            shopStatus.text = UseTeamKit(item, false);
            RefreshShop();
            return;
        }
        if (item.kind == CosmeticKind.Ball && economy.CountInInventory(item.id) > 0) {
            economy.EquipBall(item.id);
            EconomySave.Save(economy);
            shopStatus.text = item.name + " BALL IN USE";
            RefreshShop();
            return;
        }
        var state = economy.State;
        bool gems = pay == PayWith.Gems;
        int cost = gems ? EconomyService.GemPriceOfItem(item) : item.coins;
        int have = gems ? state.gems : state.coins;
        if (have < cost) {
            GameAnalytics.CantAfford(item.name, pay);
            shopStatus.text = gems ? "NOT ENOUGH GEMS" : "NOT ENOUGH COINS";
            return;
        }
        var colours = Cosmetics.ColoursFor(item.id, state.season);
        if (colours.Count > 0) {
            // Sold in colours: the player picks one in the dialog, and that colour is bought
            AskColourBeforeSpending(colours, SpendText(cost, have, gems), colour => BuyShopItem(colour, pay));
            return;
        }
        AskBeforeSpending("BUY " + item.name, SpendText(cost, have, gems), "BUY", () => BuyShopItem(item, pay));
    }

    void BuyShopItem(ItemDef item, PayWith pay) {
        var economy = session.Economy;
        int coinsBefore = session.Economy.State.coins, gemsBefore = session.Economy.State.gems;
        switch (economy.BuyCosmetic(item.id, pay, System.DateTime.Now)) {
            case CosmeticResult.Bought:
                EconomySave.Save(economy);
                GameAnalytics.Money(item.name, coinsBefore, gemsBefore);
                GameAnalytics.Log("shop_buy", ("item_id", item.id), ("item_name", item.name), ("paid_with", pay.ToString()));
                shopStatus.text = "BOUGHT " + item.name + ". IT IS IN YOUR INVENTORY";
                break;
            case CosmeticResult.NotEnough:
                shopStatus.text = pay == PayWith.Coins ? "NOT ENOUGH COINS" : "NOT ENOUGH GEMS";
                break;
            case CosmeticResult.NotForSale:
                shopStatus.text = "THAT ITEM IS NO LONGER ON SALE";
                break;
            default:
                shopStatus.text = "";
                break;
        }
        RefreshShop();
    }

    // =========================================================
    //  KIT SHOWCASE
    //  The team kits on sale, one at a time, on a male and a female teammate turning on a turntable. The arrows go through
    //  the kits, and BUY at the bottom buys the one showing (after the usual confirm). Laid out in Design/UI/KitShowcase.html.
    // =========================================================

    RectTransform showcasePanel;
    KitShowcase kitShowcase;
    Text showcaseName, showcaseCount, showcaseStatus;
    Button showcaseBuy;
    readonly List<ItemDef> showcaseKits = new List<ItemDef>();
    int showcaseIndex;

    void BindShowcase(Transform parent) {
        kitShowcase = gameObject.AddComponent<KitShowcase>();
        kitShowcase.Build(maleModel, femaleModel, maleShirt, femaleShirt);
        var image = parent.Find("Showcase Image");
        if (image != null) {
            var raw = image.GetComponent<RawImage>();
            raw.texture = kitShowcase.Texture;
            Rect frame = ((RectTransform)image).rect;
            float renderAspect = (float)kitShowcase.Texture.width / kitShowcase.Texture.height;
            float frameAspect = frame.height > 0f ? frame.width / frame.height : renderAspect;
            raw.uvRect = frameAspect > renderAspect
                ? new Rect(0f, (1f - renderAspect / frameAspect) * 0.5f, 1f, renderAspect / frameAspect)
                : new Rect((1f - frameAspect / renderAspect) * 0.5f, 0f, frameAspect / renderAspect, 1f);
            raw.raycastTarget = true;
            image.gameObject.AddComponent<ShowcaseDrag>().showcase = kitShowcase;
        }
        showcaseName = FindText(parent, "Showcase Name");
        showcaseCount = FindText(parent, "Showcase Count");
        showcaseStatus = FindText(parent, "Showcase Status");
        Wire(parent, "Showcase Previous Button", () => StepShowcase(-1));
        Wire(parent, "Showcase Next Button", () => StepShowcase(1));
        showcaseBuy = Wire(parent, "Showcase Buy Button", BuyShowcaseKit);
        Wire(parent, "BACK Button", ShowShop);
    }

    void ShowKitShowcase(int kitId) {
        var economy = session.Economy;
        showcaseKits.Clear();
        showcaseKits.AddRange(ShopItems(economy.State.season).FindAll(item => item.IsTeamKit));
        showcaseIndex = Mathf.Max(0, showcaseKits.FindIndex(item => item.id == kitId));
        SetText(showcaseStatus, "");
        SetPanel(showcasePanel);
        ShowcaseKit();
    }

    void StepShowcase(int step) {
        if (showcaseKits.Count == 0) return;
        showcaseIndex = ((showcaseIndex + step) % showcaseKits.Count + showcaseKits.Count) % showcaseKits.Count;
        SetText(showcaseStatus, "");
        ShowcaseKit();
    }

    // Dresses the pair in the kit showing and fills in its name, place in the list and price
    void ShowcaseKit() {
        if (showcaseKits.Count == 0) {
            SetText(showcaseName, "NO TEAM KITS ON SALE");
            SetText(showcaseCount, "");
            showcaseBuy.gameObject.SetActive(false);
            return;
        }
        ItemDef kit = showcaseKits[showcaseIndex];
        kitShowcase.Show(kit.id);
        SetText(showcaseName, kit.name);
        SetText(showcaseCount, "KIT " + (showcaseIndex + 1) + " OF " + showcaseKits.Count);
        RefreshShowcaseBuy();
    }

    void RefreshShowcaseBuy() {
        ItemDef kit = showcaseKits[showcaseIndex];
        var economy = session.Economy;
        showcaseBuy.gameObject.SetActive(true);
        bool owned = economy.CountInInventory(kit.id) > 0;
        bool gems = kit.priceType == PriceType.Gems;
        int cost = gems ? EconomyService.GemPriceOfItem(kit) : kit.coins;
        if (owned) SetLabel(showcaseBuy, "OWNED");
        else if (kit.priceType == PriceType.RealMoney) SetLabel(showcaseBuy, "$" + kit.usd.ToString("0.00"));
        else SetLabel(showcaseBuy, "BUY  ·  " + cost.ToString("N0") + (gems ? " GEMS" : " COINS"));
        showcaseBuy.interactable = !owned && kit.priceType != PriceType.RealMoney;
    }

    void BuyShowcaseKit() {
        if (showcaseKits.Count == 0) return;
        ItemDef kit = showcaseKits[showcaseIndex];
        var state = session.Economy.State;
        PayWith pay = kit.priceType == PriceType.Gems ? PayWith.Gems : PayWith.Coins;
        bool gems = pay == PayWith.Gems;
        int cost = gems ? EconomyService.GemPriceOfItem(kit) : kit.coins;
        int have = gems ? state.gems : state.coins;
        if (have < cost) {
            SetText(showcaseStatus, gems ? "NOT ENOUGH GEMS" : "NOT ENOUGH COINS");
            return;
        }
        AskBeforeSpending("BUY " + kit.name, SpendText(cost, have, gems), "BUY", () => {
            BuyShopItem(kit, pay);
            SetText(showcaseStatus, shopStatus.text);
            RefreshShowcaseBuy();
        });
    }

    // An item's name with its kind, unless the name already says it (COURT SHOES)
    static string ItemTitle(ItemDef item) {
        string kind = ItemKindLabel(item);
        return item.name.EndsWith(kind) ? item.name : item.name + " " + kind;
    }

    // An item's kind as the menus show it. Team kits say so, since they dress the whole team. Arm and leg pieces share a kind
    // (Wristband, Socks) with items that look nothing like them, so those say what they are from their own name: ARM SLEEVES
    // are SLEEVES and GLOVES are GLOVES (they read "ARM SLEEVES WRISTBAND" and "GLOVES WRISTBAND" before)
    static string ItemKindLabel(ItemDef item) {
        if (item.IsTeamKit) return string.IsNullOrEmpty(item.country) ? "TEAM KIT" : item.country + " KIT";
        string kind = KindLabel(item.kind);
        if (item.kind == CosmeticKind.Wristband || item.kind == CosmeticKind.Socks) {
            string name = (item.name ?? "").Trim().ToUpperInvariant();
            if (name.Length > 0 && !name.Contains(kind)) return name.Substring(name.LastIndexOf(' ') + 1);
        }
        return kind;
    }

    // The name of a kind of item, as the menus show it
    static string KindLabel(CosmeticKind kind) {
        switch (kind) {
            case CosmeticKind.Kit: return "KIT";
            case CosmeticKind.Ball: return "BALL";
            case CosmeticKind.Headband: return "HEADBAND";
            case CosmeticKind.Boots: return "SHOES";
            case CosmeticKind.Wristband: return "ARMS";   // gloves and arm sleeves
            case CosmeticKind.Socks: return "LEGS";       // leg sleeves
            case CosmeticKind.Glasses: return "GLASSES";
            case CosmeticKind.Hat: return "HAT";
            case CosmeticKind.Shorts: return "SHORTS";
            case CosmeticKind.Backpack: return "BAG";
            default: return "NAME TAG";
        }
    }

    void ShowShop() {
        shopStatus.text = "";
        shopPage = 0;
        shopCategory = 0;
        RefreshShop();
        SetPanel(shopPanel);
    }

    // =========================================================
    //  CONFIRM
    //  One dialog for every purchase and every spend. The action runs only when the player presses the yes button, and
    //  the dialog shows the cost and what is left. Designed in Design/UI/Confirm.html.
    // =========================================================

    const int ConfirmColours = 7;
    RectTransform confirmPanel;
    Text confirmKicker, confirmTitle, confirmMessage;
    Button confirmYes;
    System.Action confirmedAction;
    // The colour swatches, for items sold in colours. Each is a button with its "Swatch" colour and gold "Selected" ring.
    readonly List<Button> confirmColourButtons = new List<Button>();
    List<ItemDef> confirmColours;
    int confirmColour;

    void BindConfirm(Transform parent) {
        confirmKicker = FindText(parent, "Confirm Kicker");
        confirmTitle = FindText(parent, "Confirm Title");
        confirmMessage = FindText(parent, "Confirm Message");
        confirmYes = Wire(parent, "Confirm Yes Button", AcceptConfirm);
        Wire(parent, "Confirm No Button", CloseConfirm);
        for (int i = 0; i < ConfirmColours; i++) {
            int colour = i;
            var button = WireOptional(parent, "Confirm Colour " + i + " Button", () => PickConfirmColour(colour));
            if (button == null) break;
            confirmColourButtons.Add(button);
        }
        confirmPanel = (RectTransform)parent;
        parent.gameObject.SetActive(false);
    }

    // Asks before buying an item sold in colours. The first colour is picked to start; yes buys the one picked.
    void AskColourBeforeSpending(List<ItemDef> colours, string message, System.Action<ItemDef> onYes) {
        if (confirmColourButtons.Count == 0) {
            // A scene built before the swatches: the first colour, as before
            AskBeforeSpending("BUY " + colours[0].name, message, "BUY", () => onYes(colours[0]));
            return;
        }
        AskBeforeSpending("", message, "BUY", () => onYes(confirmColours[confirmColour]));
        confirmColours = colours;
        if (confirmKicker != null) confirmKicker.text = "PICK A COLOUR";
        for (int i = 0; i < confirmColourButtons.Count; i++) {
            bool has = i < colours.Count;
            confirmColourButtons[i].gameObject.SetActive(has);
            if (has) confirmColourButtons[i].transform.Find("Swatch").GetComponent<Image>().color = new Color(colours[i].r, colours[i].g, colours[i].b);
        }
        PickConfirmColour(0);
    }

    void PickConfirmColour(int index) {
        if (confirmColours == null || index >= confirmColours.Count) return;
        confirmColour = index;
        for (int i = 0; i < confirmColourButtons.Count; i++) confirmColourButtons[i].transform.Find("Selected").gameObject.SetActive(i == index);
        confirmTitle.text = "BUY " + confirmColours[index].name;
    }

    // Asks before spending. Nothing is taken until yes is pressed.
    void AskBeforeSpending(string title, string message, string yesLabel, System.Action onYes) {
        if (confirmPanel == null) {
            Debug.LogError("[Netball] No Confirm screen in the MainMenu scene, so nothing was spent. Rebuild it from Design/UI/Confirm.html.");
            return;
        }
        confirmTitle.text = title;
        confirmMessage.text = message;
        SetLabel(confirmYes, yesLabel);
        // Plain confirms have no swatches
        confirmColours = null;
        if (confirmKicker != null) confirmKicker.text = "ARE YOU SURE?";
        foreach (var b in confirmColourButtons) b.gameObject.SetActive(false);
        confirmedAction = onYes;
        confirmPanel.SetAsLastSibling();
        confirmPanel.gameObject.SetActive(true);
    }

    void AcceptConfirm() {
        var action = confirmedAction;
        CloseConfirm();
        if (action != null) action();
    }

    void CloseConfirm() {
        confirmedAction = null;
        if (confirmPanel != null) confirmPanel.gameObject.SetActive(false);
    }

    // The cost, and the balance before and after, for a confirmation message
    static string SpendText(int cost, int have, bool gems) {
        string unit = gems ? " gems" : " coins";
        return "Cost: " + cost.ToString("N0") + unit + ".\nYou have " + have.ToString("N0") + " and will have " + (have - cost).ToString("N0") + ".";
    }

    // The next kit from the player's inventory that fits the athlete. The team colour is always first.
    void CycleAthleteKit() {
        Athlete a = SelectedAthlete();
        if (a == null) return;
        var economy = session.Economy;
        var kits = economy.WearableIds(a, CosmeticKind.Kit);
        int next = kits[(kits.IndexOf(a.kit) + 1) % kits.Count];
        economy.EquipKit(a.id, next);
        EconomySave.Save(economy);
        RefreshRoster();
    }

    // The next headband, boots colour or name tag from the player's inventory that fits the athlete. The default (none,
    // default or plain) is always first. The one taken off goes back to the inventory.
    void CycleAccessory(CosmeticKind kind) {
        Athlete a = SelectedAthlete();
        if (a == null) return;
        var economy = session.Economy;
        var ids = economy.WearableIds(a, kind);
        int current = kind == CosmeticKind.Headband ? a.headband : kind == CosmeticKind.Boots ? a.boots : a.nameTag;
        int next = ids[(ids.IndexOf(current) + 1) % ids.Count];
        economy.EquipAccessory(a.id, kind, next);
        EconomySave.Save(economy);
        RefreshRoster();
    }

    static string AccessoryLabel(string prefix, int id, string blank) {
        ItemDef item;
        return prefix + "  " + (id != 0 && Cosmetics.TryFind(id, out item) ? item.name : blank);
    }

    // =========================================================
    //  INVENTORY
    //  The player's inventory: everything bought and not worn. From here an item can be put on an athlete, upgraded for
    //  stats, or sold. The source button switches to one athlete's own inventory, the items they wear, where an item can be
    //  taken off (back to the player's inventory) or upgraded. Balls stay in the player's inventory and are picked for matches.
    // =========================================================

    const int InventorySlots = 16;
    static readonly string[] StatLabels = { "SPEED", "AGILITY", "ACCURACY", "HEIGHT", "JUMP", "REACH" };

    RectTransform inventoryPanel, inventoryReturn;
    Button invSource, invFilter, invPrevPage, invNextPage, invWearPrev, invWearNext, invWear, invSell, invUpgrade, invUpgradeGems;
    Button[] invSlots = new Button[InventorySlots];
    Image[] invIcons = new Image[InventorySlots];
    Text[] invNames = new Text[InventorySlots], invLevels = new Text[InventorySlots], invWornTexts = new Text[InventorySlots];
    GameObject[] invSelected = new GameObject[InventorySlots];
    Text invPage, invStatus, invDetailName, invDetailKind, invDetailWorn, invDetailStats, invWearAthlete;
    Image invDetailIcon;
    int invSourceIndex = -1;      // -1 for the player's inventory, else the athlete's index in the roster
    int invKind = -1;             // -1 for every kind, else a CosmeticKind
    int invPageIndex, invSelectedUid, invWearIndex;
    List<ItemInstance> invShown = new List<ItemInstance>();

    void BindInventory(Transform parent) {
        invSource = Wire(parent, "Inventory Source Button", CycleInventorySource);
        invFilter = Wire(parent, "Inventory Filter Button", CycleInventoryFilter);
        invPrevPage = Wire(parent, "Inventory Previous Page Button", () => { invPageIndex--; RefreshInventory(); });
        invNextPage = Wire(parent, "Inventory Next Page Button", () => { invPageIndex++; RefreshInventory(); });
        invPage = parent.Find("Inventory Page").GetComponent<Text>();
        for (int i = 0; i < InventorySlots; i++) {
            int slot = i;
            var button = Wire(parent, "Inventory Slot " + i + " Button", () => SelectInventorySlot(slot));
            invSlots[i] = button;
            invIcons[i] = button.transform.Find("Icon").GetComponent<Image>();
            invNames[i] = button.transform.Find("Name").GetComponent<Text>();
            invLevels[i] = button.transform.Find("Level").GetComponent<Text>();
            invWornTexts[i] = button.transform.Find("Worn").GetComponent<Text>();
            invSelected[i] = button.transform.Find("Selected").gameObject;
        }
        invDetailIcon = parent.Find("Detail Icon").GetComponent<Image>();
        invDetailName = parent.Find("Detail Name").GetComponent<Text>();
        invDetailKind = parent.Find("Detail Kind").GetComponent<Text>();
        invDetailWorn = parent.Find("Detail Worn").GetComponent<Text>();
        invDetailStats = parent.Find("Detail Stats").GetComponent<Text>();
        invWearAthlete = parent.Find("Wear Athlete").GetComponent<Text>();
        invWearPrev = Wire(parent, "Wear Previous Button", () => ShiftWearAthlete(-1));
        invWearNext = Wire(parent, "Wear Next Button", () => ShiftWearAthlete(1));
        invWear = Wire(parent, "Wear Button", WearSelected);
        invSell = Wire(parent, "Sell Button", SellSelected);
        invUpgrade = Wire(parent, "Upgrade Button", () => UpgradeSelected(PayWith.Coins));
        invUpgradeGems = Wire(parent, "Upgrade Gems Button", () => UpgradeSelected(PayWith.Gems));
        invStatus = parent.Find("Inventory Status").GetComponent<Text>();
        Wire(parent, "Shop Button", ShowShop);
        Wire(parent, "BACK Button", LeaveInventory);
    }

    // Opens the inventory. Back returns to the screen it was opened from. From the team screen it starts on the player's
    // inventory, with the focused athlete picked to wear things.
    void ShowInventory(RectTransform from) {
        if (inventoryPanel == null) return;
        inventoryReturn = from;
        invSourceIndex = -1;
        invPageIndex = 0;
        invSelectedUid = 0;
        Athlete focused = from == rosterPanel ? SelectedAthlete() : null;
        invWearIndex = focused != null ? session.Economy.State.athletes.IndexOf(focused) : 0;
        invStatus.text = "";
        SetPanel(inventoryPanel);
        RefreshInventory();
    }

    // Opens the focused athlete's own inventory: what they wear, where each item can be taken off or upgraded
    void ShowAthleteItems() {
        Athlete focused = SelectedAthlete();
        if (focused == null) {
            rosterStatus.text = "PICK A PLAYER FIRST";
            return;
        }
        ShowInventory(rosterPanel);
        invSourceIndex = session.Economy.State.athletes.IndexOf(focused);
        RefreshInventory();
    }

    void LeaveInventory() {
        if (inventoryReturn == rosterPanel) ShowRoster();
        else if (inventoryReturn == shopPanel) ShowShop();
        else ShowMain();
    }

    Athlete InventoryAthlete() {
        var athletes = session.Economy.State.athletes;
        return invSourceIndex >= 0 && invSourceIndex < athletes.Count ? athletes[invSourceIndex] : null;
    }

    Athlete WearTarget() {
        var athletes = session.Economy.State.athletes;
        if (athletes.Count == 0) return null;
        invWearIndex = (invWearIndex % athletes.Count + athletes.Count) % athletes.Count;
        return athletes[invWearIndex];
    }

    void CycleInventorySource() {
        int count = session.Economy.State.athletes.Count;
        invSourceIndex = invSourceIndex + 1 >= count ? -1 : invSourceIndex + 1;
        invPageIndex = 0;
        invSelectedUid = 0;
        invStatus.text = "";
        RefreshInventory();
    }

    void CycleInventoryFilter() {
        int kinds = System.Enum.GetValues(typeof(CosmeticKind)).Length;
        invKind = invKind + 1 >= kinds ? -1 : invKind + 1;
        invPageIndex = 0;
        RefreshInventory();
    }

    void ShiftWearAthlete(int step) {
        // For a team kit the arrows pick who it is for: male only, female only, or all teams
        ItemInstance inst;
        ItemDef def = SelectedItemDef(out inst);
        if (def != null && def.IsTeamKit && InventoryAthlete() == null) kitScope = ((KitScope() + step) % 3 + 3) % 3;
        else invWearIndex += step;
        RefreshInventory();
    }

    // Who a team kit goes on or comes off: 0 male only, 1 female only, 2 all teams. Until it's picked, the team on the team screen
    int kitScope = -1;
    static readonly string[] KitScopeNames = { "MALE ONLY", "FEMALE ONLY", "ALL" };

    int KitScope() {
        return kitScope >= 0 ? kitScope : rosterView == TeamGender.Female ? 1 : rosterView == TeamGender.Mixed ? 2 : 0;
    }

    // The teams a scope covers. ALL covers the mixed team too
    static TeamGender[] KitScopeTeams(int scope) {
        if (scope == 0) return new[] { TeamGender.Male };
        if (scope == 1) return new[] { TeamGender.Female };
        return new[] { TeamGender.Male, TeamGender.Female, TeamGender.Mixed };
    }

    // Whether every team in the scope that the kit suits is wearing it
    bool KitWornByScope(ItemDef def, int scope) {
        bool any = false;
        foreach (var team in KitScopeTeams(scope)) {
            if (!def.SuitsTeam(team)) continue;
            any = true;
            if (session.Economy.TeamKit(team) != def.id) return false;
        }
        return any;
    }

    void SelectInventorySlot(int slot) {
        int index = invPageIndex * InventorySlots + slot;
        if (index >= invShown.Count) return;
        invSelectedUid = invShown[index].uid;
        invStatus.text = "";
        RefreshInventory();
    }

    void RefreshInventory() {
        var economy = session.Economy;
        var state = economy.State;
        Athlete owner = InventoryAthlete();
        List<ItemInstance> source = owner != null ? owner.worn : state.inventory;

        invShown = new List<ItemInstance>();
        foreach (var inst in source) {
            ItemDef def;
            if (!ItemCatalog.TryFind(inst.itemId, out def)) continue;
            if (invKind >= 0 && (int)def.kind != invKind) continue;
            if (def.IsBasicKit) continue;   // a country's own kit: free, and never kept as an item
            invShown.Add(inst);
        }
        if (invShown.Find(x => x.uid == invSelectedUid) == null) invSelectedUid = invShown.Count > 0 ? invShown[0].uid : 0;

        SetLabel(invSource, owner != null ? owner.name.ToUpperInvariant() + " INVENTORY" : "MAIN INVENTORY  " + state.inventory.Count + "/" + EconomyTuning.MaxInventory);
        SetLabel(invFilter, invKind < 0 ? "ALL ITEMS" : KindLabel((CosmeticKind)invKind));
        int pages = Mathf.Max(1, (invShown.Count + InventorySlots - 1) / InventorySlots);
        invPageIndex = Mathf.Clamp(invPageIndex, 0, pages - 1);
        invPage.text = (invPageIndex + 1) + "/" + pages;
        invPrevPage.interactable = invPageIndex > 0;
        invNextPage.interactable = invPageIndex < pages - 1;

        for (int i = 0; i < InventorySlots; i++) {
            int index = invPageIndex * InventorySlots + i;
            bool has = index < invShown.Count;
            invSlots[i].gameObject.SetActive(has);
            if (!has) continue;
            ItemInstance inst = invShown[index];
            ItemDef def;
            ItemCatalog.TryFind(inst.itemId, out def);
            ShowItemIcon(invIcons[i], def);
            invNames[i].text = ItemTitle(def);
            invLevels[i].text = def.maxLevel > 0 ? "LV " + inst.level : "";
            invWornTexts[i].text = def.kind == CosmeticKind.Ball && state.ballSkin == def.id ? "IN USE"
                : def.IsTeamKit ? TeamKitUse(def.id)
                : def.gender == ItemGender.Male ? "MALE" : def.gender == ItemGender.Female ? "FEMALE" : "";
            invSelected[i].SetActive(inst.uid == invSelectedUid);
        }
        RefreshInventoryDetail(owner);
    }

    void ShowItemIcon(Image image, ItemDef def) {
        Sprite icon = def != null ? ItemDatabase.Icon(def.id) : null;
        image.sprite = icon;
        image.color = icon != null ? Color.white : def != null ? new Color(def.r, def.g, def.b) : Color.clear;
    }

    void RefreshInventoryDetail(Athlete owner) {
        var economy = session.Economy;
        var state = economy.State;
        Athlete wearer;
        ItemInstance inst = invSelectedUid != 0 ? economy.FindItem(invSelectedUid, out wearer) : null;
        ItemDef def = null;
        if (inst != null) ItemCatalog.TryFind(inst.itemId, out def);
        bool any = def != null;

        invDetailIcon.gameObject.SetActive(any);
        if (any) ShowItemIcon(invDetailIcon, def);
        invDetailName.text = any ? ItemTitle(def) : owner != null ? owner.name.ToUpperInvariant() + " WEARS NOTHING HERE" : "NO ITEMS YET";
        if (!any) {
            invDetailKind.text = owner == null ? "BUY ITEMS IN THE SHOP. THEY ARRIVE HERE" : "";
            invDetailWorn.text = "";
            invDetailStats.text = "";
            invWearAthlete.text = "";
            foreach (var b in new[] { invWear, invSell, invUpgrade, invUpgradeGems, invWearPrev, invWearNext }) b.gameObject.SetActive(false);
            return;
        }
        foreach (var b in new[] { invWear, invSell, invUpgrade }) b.gameObject.SetActive(true);
        invUpgradeGems.gameObject.SetActive(GemsEnabled);

        // Only single-body items say who they're for; anything unlabelled fits everyone
        string forBody = def.gender == ItemGender.Male ? "  ·  MALE ONLY" : def.gender == ItemGender.Female ? "  ·  FEMALE ONLY" : "";
        invDetailKind.text = ItemKindLabel(def) + "  ·  " + def.rarity.ToString().ToUpperInvariant() + forBody;
        string level = def.maxLevel > 0 ? "LEVEL " + inst.level + " OF " + def.maxLevel + "  ·  " : "";
        invDetailWorn.text = level + (owner != null ? "WORN BY " + owner.name.ToUpperInvariant() : "IN YOUR INVENTORY");

        var lines = new System.Text.StringBuilder();
        for (int s = 0; s < AthleteStats.Count; s++) {
            float now = def.Bonus(s, inst.level);
            float next = def.Bonus(s, Mathf.Min(inst.level + 1, def.maxLevel));
            if (now == 0f && next == 0f) continue;
            lines.Append(StatLabels[s]).Append("  ").Append(Percent(now));
            if (inst.level < def.maxLevel && next != now) lines.Append("   (NEXT LEVEL ").Append(Percent(next)).Append(")");
            lines.Append('\n');
        }
        if (lines.Length == 0) lines.Append("LOOKS ONLY: NO STATS\n");
        lines.Append("SELLS FOR ").Append(EconomyService.SellPrice(inst).ToString("N0")).Append(" COINS");
        invDetailStats.text = lines.ToString();

        // Wearing: an item in the player's inventory goes on the athlete picked here. A ball is picked for matches.
        bool ball = def.kind == CosmeticKind.Ball;
        bool picking = owner == null && !ball;
        invWearPrev.gameObject.SetActive(picking);
        invWearNext.gameObject.SetActive(picking);
        if (owner != null) {
            // Anything someone wears can come off, even a kit that has since become a team kit
            invWearAthlete.text = "ON " + owner.name.ToUpperInvariant() + "  (" + PositionNames[owner.position] + ")";
            SetLabel(invWear, "TAKE OFF");
            invWear.interactable = true;
        }
        else if (ball) {
            bool inUse = state.ballSkin == def.id;
            invWearAthlete.text = "THE BALL FOR YOUR MATCHES";
            SetLabel(invWear, inUse ? "IN USE" : "USE BALL");
            invWear.interactable = !inUse;
        }
        else if (def.IsTeamKit) {
            // A team kit goes on, or comes off, the teams picked with the arrows: male only, female only or all
            int scope = KitScope();
            bool suits = false;
            foreach (var team in KitScopeTeams(scope)) suits |= def.SuitsTeam(team);
            bool worn = KitWornByScope(def, scope);
            invWearAthlete.text = "FOR:  " + KitScopeNames[scope] + (suits ? "" : "  · DOESN'T FIT");
            SetLabel(invWear, worn ? "TAKE OFF" : "PUT ON");
            invWear.interactable = suits;
        }
        else {
            Athlete target = WearTarget();
            bool fits = target != null && def.Fits(target.body);
            invWearAthlete.text = target == null ? "MAKE A PLAYER TO WEAR ITEMS"
                : "WEAR ON  " + target.name.ToUpperInvariant() +"  (" + PositionNames[target.position] + ")" + (fits ? "" : "  · DOESN'T FIT");
            SetLabel(invWear, "WEAR");
            invWear.interactable = fits;
        }

        // Selling is from the player's inventory only
        int sell = EconomyService.SellPrice(inst);
        SetLabel(invSell, owner != null ? "TAKE OFF TO SELL" : "SELL  " + sell.ToString("N0") + " COINS");
        invSell.interactable = owner == null;

        int price = EconomyService.UpgradePrice(inst);
        bool upgradable = price >= 0;
        SetLabel(invUpgrade, def.maxLevel == 0 ? "NO UPGRADES" : upgradable ? "UPGRADE  " + price.ToString("N0") + " COINS" : "MAX LEVEL");
        invUpgrade.interactable = upgradable && state.coins >= price;
        int gems = upgradable ? EconomyService.GemPriceFor(price) : 0;
        invUpgradeGems.gameObject.SetActive(upgradable && GemsEnabled);
        SetLabel(invUpgradeGems, "UPGRADE  " + gems + " GEMS");
        invUpgradeGems.interactable = upgradable && state.gems >= gems;
    }

    // Puts a team kit on the team shown on the team screen and saves. With toggle, a kit already on takes it off.
    // Returns the status line.
    string UseTeamKit(ItemDef def, bool toggle) {
        var economy = session.Economy;
        string team = TeamNames[(int)rosterView];
        bool inUse = economy.TeamKit(rosterView) == def.id;
        if (inUse && toggle) {
            economy.SetTeamKit(rosterView, 0);
            EconomySave.Save(economy);
            stageSignature = 0;
            return "THE " + team + " TEAM WEARS THEIR OWN KITS AGAIN";
        }
        switch (economy.SetTeamKit(rosterView, def.id)) {
            case EquipResult.Equipped:
                EconomySave.Save(economy);
                stageSignature = 0;
                return "THE " + team + " TEAM NOW WEARS " + def.name;
            case EquipResult.WrongTeam: return def.name + " IS FOR THE " + TeamNames[(int)def.gender - 1] + " TEAM";
            case EquipResult.WrongCountry: return def.name + " IS ONLY FOR " + def.country + ". PICK " + def.country + " IN SETTINGS > TEAM";
            default: return "";
        }
    }

    // Puts a team kit on, or takes it off, every team in the scope it suits, and saves. On when any of them isn't wearing it yet.
    // Returns the status line.
    string UseTeamKitFor(ItemDef def, int scope) {
        var economy = session.Economy;
        bool takeOff = KitWornByScope(def, scope);
        string who = scope == 2 ? "ALL TEAMS" : "THE " + TeamNames[scope] + " TEAM";
        if (!takeOff && !def.SuitsCountry(economy.State.identity.country)) return def.name + " IS ONLY FOR " + def.country + ". PICK " + def.country + " IN SETTINGS > TEAM";
        foreach (var team in KitScopeTeams(scope)) {
            if (!def.SuitsTeam(team)) continue;
            if (takeOff) economy.SetTeamKit(team, 0);
            else economy.SetTeamKit(team, def.id);
        }
        EconomySave.Save(economy);
        stageSignature = 0;
        return takeOff ? def.name + " IS OFF " + who : who + (scope == 2 ? " NOW WEAR " : " NOW WEARS ") + def.name;
    }

    // Which teams wear a team kit, for its inventory slot: "MALE · MIXED", or "TEAM KIT" when none do
    string TeamKitUse(int kit) {
        string teams = "";
        for (int v = 0; v < TeamNames.Length; v++) {
            if (session.Economy.TeamKit((TeamGender)v) != kit) continue;
            teams += (teams.Length > 0 ? " \u00b7 " : "") + TeamNames[v];
        }
        return teams.Length > 0 ? teams : "TEAM KIT";
    }

    static string Percent(float fraction) {
        return (fraction >= 0f ? "+" : "") + (fraction * 100f).ToString("0.#") + "%";
    }

    ItemDef SelectedItemDef(out ItemInstance inst) {
        Athlete wearer;
        inst = session.Economy.FindItem(invSelectedUid, out wearer);
        ItemDef def = null;
        if (inst != null) ItemCatalog.TryFind(inst.itemId, out def);
        return def;
    }

    void WearSelected() {
        var economy = session.Economy;
        ItemInstance inst;
        ItemDef def = SelectedItemDef(out inst);
        if (def == null) return;
        Athlete owner = InventoryAthlete();
        if (owner != null) {
            economy.UnequipItem(owner.id, def.kind);
            invStatus.text = def.name + " IS BACK IN YOUR MAIN INVENTORY";
        }
        else if (def.kind == CosmeticKind.Ball) {
            economy.EquipBall(def.id);
            invStatus.text = def.name + " BALL IN USE";
        }
        else if (def.IsTeamKit) {
            invStatus.text = UseTeamKitFor(def, KitScope());
        }
        else {
            Athlete target = WearTarget();
            if (target == null) return;
            switch (economy.EquipItem(target.id, inst.uid)) {
                case ItemResult.Done: invStatus.text = target.name + " NOW WEARS " + def.name; break;
                case ItemResult.WrongBody: invStatus.text = "THAT ITEM DOESN'T FIT " + target.name; break;
                default: invStatus.text = ""; break;
            }
        }
        EconomySave.Save(economy);
        stageSignature = 0;
        RefreshInventory();
    }

    void SellSelected() {
        var economy = session.Economy;
        ItemInstance inst;
        ItemDef def = SelectedItemDef(out inst);
        if (def == null) return;
        int coinsBefore = session.Economy.State.coins, gemsBefore = session.Economy.State.gems;
        int coins;
        if (economy.SellItem(inst.uid, System.DateTime.Now, out coins) == ItemResult.Done) {
            EconomySave.Save(economy);
            GameAnalytics.Money("sell_item", coinsBefore, gemsBefore);
            invStatus.text = "SOLD " + def.name + " FOR " + coins.ToString("N0") + " COINS";
        }
        else invStatus.text = "TAKE IT OFF FIRST";
        RefreshInventory();
    }

    void UpgradeSelected(PayWith pay) {
        ItemInstance inst;
        ItemDef def = SelectedItemDef(out inst);
        if (def == null) return;
        int price = EconomyService.UpgradePrice(inst);
        if (price < 0) {
            DoUpgrade(inst.uid, pay);   // already at max level: the inventory says so
            return;
        }
        int cost = pay == PayWith.Coins ? price : EconomyService.GemPriceFor(price);
        int have = pay == PayWith.Coins ? session.Economy.State.coins : session.Economy.State.gems;
        if (have < cost) {
            DoUpgrade(inst.uid, pay);   // says not enough
            return;
        }
        int uid = inst.uid, level = inst.level;
        AskBeforeSpending("UPGRADE " + def.name, "Level " + level + " to " + (level + 1) + ".\n" + SpendText(cost, have, pay == PayWith.Gems), "UPGRADE", () => DoUpgrade(uid, pay));
    }

    void DoUpgrade(int uid, PayWith pay) {
        var economy = session.Economy;
        Athlete wearer;
        ItemInstance inst = economy.FindItem(uid, out wearer);
        ItemDef def = null;
        if (inst != null) ItemCatalog.TryFind(inst.itemId, out def);
        if (def == null) return;
        int coinsBefore = session.Economy.State.coins, gemsBefore = session.Economy.State.gems;
        switch (economy.UpgradeItem(uid, pay, System.DateTime.Now)) {
            case ItemResult.Done:
                EconomySave.Save(economy);
                GameAnalytics.Money("item_upgrade", coinsBefore, gemsBefore);
                invStatus.text = def.name + " IS NOW LEVEL " + inst.level;
                break;
            case ItemResult.MaxLevel: invStatus.text = def.name + " IS AT MAX LEVEL"; break;
            case ItemResult.NotEnough:
                GameAnalytics.CantAfford("item_upgrade", pay);
                invStatus.text = pay == PayWith.Coins ? "NOT ENOUGH COINS" : "NOT ENOUGH GEMS"; break;
        }
        RefreshInventory();
    }

    // A menu button that plays the click sound, then does its action
    Button MenuButton(string label, Transform parent, Vector2 pos, Vector2 size, Color colour, int fontSize, UnityAction onClick) {
        var button = NetballUI.MakeButton(label, parent, font, Middle, pos, size, colour, fontSize);
        button.onClick.AddListener(PlayClick);
        button.onClick.AddListener(onClick);
        return button;
    }

    void PlayClick() {
        if (click != null) clickSource.PlayOneShot(click);
    }

    // =========================================================
    //  PANELS
    // =========================================================

    bool OnMain { get { return mainPanel.gameObject.activeSelf; } }

    void ShowMain() {
        RefreshSeason();
        SetPanel(mainPanel);
    }

    void ShowSettings() {
        RefreshSettings();
        SetPanel(settingsPanel);
    }

    void BindMatchRules(Transform parent) {
        threeSecondRuleRow = Wire(parent, "Three Second Rule Button", () => {
            session.SetThreeSecondRule(!session.Settings.threeSecondRule);
            RefreshMatchRules();
        });
        foreach (var row in RuleRowNames) {
            MatchRule rule = row.rule;
            ruleRows[rule] = Wire(parent, row.button, () => {
                session.SetRule(rule, !session.Settings.Rule(rule));
                RefreshMatchRules();
            });
        }
        Wire(parent, "ALL ON Button", () => {
            session.SetAllRulesOn();
            RefreshMatchRules();
        });
        Wire(parent, "BACK Button", ShowSettings);
    }

    void BindGameSettings(Transform parent) {
        if (lengthButton == null) lengthButton = WireOptional(parent, "Length Button", CycleLength);
        if (quartersButton == null) quartersButton = WireOptional(parent, "Quarters Button", CycleQuarters);
        passShootButton = WireOptional(parent, "Pass Shoot Button", CyclePassShoot);
        whistleButton = WireOptional(parent, "Whistle Button", CycleWhistle);
        WireOptional(parent, "BACK Button", ShowSettings);
    }

    void ShowGameSettings() {
        if (gameSettingsPanel == null) return;
        RefreshGameSettings();
        SetPanel(gameSettingsPanel);
    }

    void CyclePassShoot() {
        session.SetPassShootIndex((session.Settings.game.passShootIndex + 1) % GameSettings.PassShootOptions.Length);
        RefreshGameSettings();
    }

    void CycleWhistle() {
        session.SetWhistleIndex((session.Settings.game.whistleIndex + 1) % GameSettings.WhistleOptions.Length);
        RefreshGameSettings();
    }

    // Each row's name is in its art: the label is the value
    void RefreshGameSettings() {
        var game = session.Settings.game;
        SetLabel(lengthButton, LengthText());
        SetLabel(quartersButton, QuartersText());
        SetLabel(passShootButton, game.PassShootSeconds + " SEC");
        SetLabel(whistleButton, game.WhistleSeconds + " SEC");
        SetLabel(gameSettingsButton, LengthText() + " · " + game.PassShootSeconds + " S");
    }

    // ----- TEAM: a country (its name and its basic kit) or a custom team (its own name, top and bottom colours) -----

    void BindTeamSettings(Transform parent) {
        teamModeButton = Wire(parent, "Mode Button", ToggleTeamMode);
        countryPrevButton = Wire(parent, "Country Previous Button", () => StepCountry(-1));
        countryNextButton = Wire(parent, "Country Next Button", () => StepCountry(1));
        topPrevButton = Wire(parent, "Top Previous Button", () => StepColour(true, -1));
        topNextButton = Wire(parent, "Top Next Button", () => StepColour(true, 1));
        bottomPrevButton = Wire(parent, "Bottom Previous Button", () => StepColour(false, -1));
        bottomNextButton = Wire(parent, "Bottom Next Button", () => StepColour(false, 1));
        countryValue = FindText(parent, "Country Row/Country Value");
        topValue = FindText(parent, "Top Row/Top Value");
        bottomValue = FindText(parent, "Bottom Row/Bottom Value");
        topSwatch = FindOptional<Image>(parent, "Top Swatch");
        bottomSwatch = FindOptional<Image>(parent, "Bottom Swatch");
        teamNameInput = FindOptional<InputField>(parent, "Team Name Input");
        if (teamNameInput != null) {
            teamNameInput.characterLimit = EconomyService.MaxNameLength;
            teamNameInput.onEndEdit.AddListener(SetTeamName);
        }
        teamGenderButton = WireOptional(parent, "Gender Button", CycleTeamGender);
        teamBackButton = Wire(parent, "BACK Button", ShowSettings);
        confirmTeamButton =WireOptional(parent, "Confirm Team Button", ConfirmTeam);
        if (confirmTeamButton != null) confirmTeamButton.gameObject.SetActive(false);
        teamNote = FindText(parent, "Team Settings Note");
        if (teamNote != null) teamNoteText = teamNote.text;
    }

    void ShowTeamSettings() {
        if (teamSettingsPanel == null) return;
        RefreshTeamSettings();
        SetPanel(teamSettingsPanel);
    }

    // PLAYERS: the team that plays, the same setting as the PLAYERS row in Settings. Female comes first here, as the default.
    // The team screen then shows that team too
    Button teamGenderButton;
    static readonly TeamGender[] TeamGenderOrder = { TeamGender.Female, TeamGender.Male, TeamGender.Mixed };

    void CycleTeamGender() {
        int at = System.Array.IndexOf(TeamGenderOrder, session.Team);
        var next = TeamGenderOrder[(at + 1) % TeamGenderOrder.Length];
        session.SetBody((int)next);
        rosterView = next;
        session.TeamView = next;
        stageSignature = 0;
        RefreshTeamSettings();
    }

    // Custom keeps the typed name and colours; a country brings back the one picked last
    void ToggleTeamMode() {
        var economy = session.Economy;
        if (economy.State.identity.IsCountry) economy.SetCountry("");
        else economy.SetCountry(LastCountry());
        SaveTeam();
    }

    // The arrows step through the countries. From a custom team, they switch to the country picked last
    void StepCountry(int step) {
        var economy = session.Economy;
        var countries = ItemCatalog.Countries();
        if (countries.Count == 0) return;
        string now = economy.State.identity.IsCountry ? economy.State.identity.country : null;
        int index = now != null ? countries.IndexOf(now) : -1;
        string next = now == null ? LastCountry() : countries[((index + step) % countries.Count + countries.Count) % countries.Count];
        economy.SetCountry(next);
        PlayerPrefs.SetString(KeyLastCountry, next);
        SaveTeam();
    }

    string LastCountry() {
        var countries = ItemCatalog.Countries();
        if (countries.Count == 0) return "";
        string saved = ItemCatalog.CurrentCountry(PlayerPrefs.GetString(KeyLastCountry, ItemCatalog.DefaultCountry));
        return countries.Contains(saved) ? saved : countries[0];
    }

    void StepColour(bool top, int step) {
        var id = session.Economy.State.identity;
        session.Economy.SetCustomColours(top ? id.customTop + step : id.customTop, top ? id.customBottom : id.customBottom + step);
        SaveTeam();
    }

    void SetTeamName(string name) {
        if (session.Economy.State.identity.IsCountry) return;
        session.Economy.SetCustomName(name);
        SaveTeam();
    }

    void SaveTeam() {
        EconomySave.Save(session.Economy);
        stageSignature = 0;   // the team screen's cards change kit
        RefreshTeamSettings();
    }

    void RefreshTeamSettings() {
        var id = session.Economy.State.identity;
        bool country = id.IsCountry;
        SetLabel(teamModeButton, country ? "COUNTRY" : "CUSTOM");
        SetText(countryValue, country ? id.country : "NONE");
        // A country names the team; the custom name waits underneath for going back to custom
        if (teamNameInput != null) {
            teamNameInput.SetTextWithoutNotify(country ? id.country : id.customName);
            teamNameInput.interactable = !country;
        }
        // The colours are a custom team's. A country plays in its own kit
        SetText(topValue, TeamColours.Names[TeamColours.Clamp(id.customTop)]);
        SetText(bottomValue, TeamColours.Names[TeamColours.Clamp(id.customBottom)]);
        if (topSwatch != null) topSwatch.color = new Color(TeamColours.R(id.customTop), TeamColours.G(id.customTop), TeamColours.B(id.customTop));
        if (bottomSwatch != null) bottomSwatch.color = new Color(TeamColours.R(id.customBottom), TeamColours.G(id.customBottom), TeamColours.B(id.customBottom));
        foreach (var b in new[] { topPrevButton, topNextButton, bottomPrevButton, bottomNextButton }) SetInteractable(b, !country);
        SetLabel(teamButton, session.Economy.TeamName);
        SetLabel(teamGenderButton, TeamNames[(int)session.Team]);
    }

    void ShowMatchRules() {
        if (matchRulesPanel == null) return;
        RefreshMatchRules();
        SetPanel(matchRulesPanel);
    }

    void RefreshMatchRules() {
        var s = session.Settings;
        SetLabel(threeSecondRuleRow, s.threeSecondRule ? "ON" : "OFF");
        foreach (var kv in ruleRows) {
            // Built-in rules are always on: labelled and greyed out so they can't be changed
            bool builtIn = ((int)kv.Key & MatchSettings.BuiltInRules) != 0;
            SetLabel(kv.Value, builtIn ? "BUILT IN" : s.Rule(kv.Key) ? "ON" : "OFF");
            SetInteractable(kv.Value, !builtIn);
        }
    }

    // How many rules are switched off, for the Settings row
    string MatchRulesText() {
        var s = session.Settings;
        int off = s.threeSecondRule ? 0 : 1;
        foreach (var row in RuleRowNames) if (!s.Rule(row.rule)) off++;
        return off == 0 ? "ALL ON" : off + " OFF";
    }

    void ShowHowToPlay() {
        SetPanel(howPanel);
    }

    void ShowRoster() {
        rosterStatus.text = "";
        // The stage is shared with the new athlete screen, so the team's cards are always rebuilt on the way in
        stageSignature = 0;
        RefreshRoster();
        SetPanel(rosterPanel);
    }

    void SetPanel(RectTransform shown) {
        GameAnalytics.ShowScreen("menu_" + shown.name);
        mainPanel.gameObject.SetActive(shown == mainPanel);
        settingsPanel.gameObject.SetActive(shown == settingsPanel);
        if (matchRulesPanel != null) matchRulesPanel.gameObject.SetActive(shown == matchRulesPanel);
        if (gameSettingsPanel != null) gameSettingsPanel.gameObject.SetActive(shown == gameSettingsPanel);
        if (teamSettingsPanel != null) teamSettingsPanel.gameObject.SetActive(shown == teamSettingsPanel);
        controlsPanel.gameObject.SetActive(shown == controlsPanel);
        howPanel.gameObject.SetActive(shown == howPanel);
        playPanel.gameObject.SetActive(shown == playPanel);
        offlinePanel.gameObject.SetActive(shown == offlinePanel);
        onlinePanel.gameObject.SetActive(shown == onlinePanel);
        lanPanel.gameObject.SetActive(shown == lanPanel);
        findPanel.gameObject.SetActive(shown == findPanel);
        directPanel.gameObject.SetActive(shown == directPanel);
        joinPanel.gameObject.SetActive(shown == joinPanel);
        rosterPanel.gameObject.SetActive(shown == rosterPanel);
        shopPanel.gameObject.SetActive(shown == shopPanel);
        createPanel.gameObject.SetActive(shown == createPanel);
        if (inventoryPanel != null) inventoryPanel.gameObject.SetActive(shown == inventoryPanel);
        if (showcasePanel != null) showcasePanel.gameObject.SetActive(shown == showcasePanel);
        if (kitShowcase != null) kitShowcase.SetLive(shown == showcasePanel);

        if (shown != findPanel) discovery.StopSearching();

        walletCoins = FindText(shown, "Coins Value");
        walletGems = FindText(shown, "Gems Value");
        if (!GemsEnabled) {
            HideChild(shown, "Gems Box");
            HideChild(shown, "Gems Value");
            walletGems = null;
        }
        shownCoins = -1;
        shownGems = -1;
        RefreshWallet();

        // The + beside the coins shows on every screen that shows the coins. Changing screen closes the coin ads panel
        if (coinPlusPanel != null) coinPlusPanel.gameObject.SetActive(walletCoins != null);
        if (coinAdsPanel != null) coinAdsPanel.gameObject.SetActive(false);
    }

    // =========================================================
    //  SETTINGS
    //  Each row cycles through its options. The choice is saved by GameSession.
    // =========================================================

    void CycleDifficulty() {
        session.SetDifficulty((session.Settings.difficultyLevel + 1) % DifficultyNames.Length);
        RefreshSettings();
    }

    void CycleLength() {
        session.SetQuarterMinutes((session.Settings.quarterMinutesIndex + 1) % MatchSettings.QuarterMinuteOptions.Length);
        RefreshSettings();
    }

    void CycleQuarters() {
        session.SetQuarterCount((session.Settings.quarterCountIndex + 1) % MatchSettings.QuarterCountOptions.Length);
        RefreshSettings();
    }

    void CycleLabels() {
        session.SetPlayerLabels(!session.Settings.playerLabels);
        RefreshSettings();
    }

    // The match's top view, closer in each press, then back to normal
    void CycleCameraZoom() {
        session.SetCameraZoom((session.Settings.cameraZoomIndex + 1) % NetballCamera.ZoomScales.Length);
        RefreshSettings();
    }

    void CycleMarkers() {
        session.SetTeamMarkers(!session.Settings.teamMarkers);
        RefreshSettings();
    }

    void CycleCourtColour() {
        session.SetCourtColour((session.Settings.courtColourIndex + 1) % NetballGame.CourtColours.Length);
        RefreshSettings();
    }

    void CycleSwitchOption() {
        session.SetSwitchButton(!session.Settings.switchButton);
        RefreshSettings();
    }

    void CycleThreeSecond() {
        session.SetThreeSecondRule(!session.Settings.threeSecondRule);
        RefreshSettings();
    }

    void CycleBody() {
        session.SetBody((session.Settings.bodyIndex + 1) % TeamNames.Length);
        RefreshSettings();
    }

    void CycleVolume() {
        session.SetVolume((session.VolumeIndex + 1) % VolumeNames.Length);
        RefreshSettings();
    }

    // Each row's name is part of its art. The label is the value only
    void RefreshSettings() {
        var s = session.Settings;
        SetLabel(difficultyButton, DifficultyText());
        SetLabel(lengthButton, LengthText());
        SetLabel(quartersButton, QuartersText());
        SetLabel(volumeButton, Pick(VolumeNames, session.VolumeIndex));
        SetLabel(bodyButton, TeamNames[(int)session.Team]);
        SetLabel(labelButton, s.playerLabels ? "ON" : "OFF");
        SetLabel(markersButton, s.teamMarkers ? "ON" : "OFF");
        SetLabel(cameraZoomButton, Pick(NetballCamera.ZoomNames, s.cameraZoomIndex));
        SetLabel(courtColourButton, Pick(NetballGame.CourtColourNames, s.courtColourIndex));
        SetLabel(switchOptionButton, s.switchButton ? "ON" : "OFF");
        SetLabel(threeSecondButton, s.threeSecondRule ? "ON" : "OFF");
        SetLabel(matchRulesButton, MatchRulesText());
        SetLabel(controlsLayoutButton, ControlsLayout.LeftHanded ? "LEFT HAND" : "RIGHT HAND");
        SetLabel(teamButton, session.Economy.TeamName);
        RefreshGameSettings();
    }

    string DifficultyText() {
        return Pick(DifficultyNames, session.Settings.difficultyLevel);
    }

    string LengthText() {
        return Pick(MatchSettings.QuarterMinuteOptions, session.Settings.quarterMinutesIndex) + " MIN";
    }

    string QuartersText() {
        return Pick(MatchSettings.QuarterCountOptions, session.Settings.quarterCountIndex).ToString();
    }

    // =========================================================
    //  MULTIPLAYER
    //  HOST runs the match on this device, with the other player joining at the address shown. JOIN takes the host's address.
    // =========================================================

    // Play: the mode chooser. Offline, LAN and direct each open their own screen.
    // The ONLINE button is switched off in the scene until online is built
    void BindPlay(Transform parent) {
        Wire(parent, "OFFLINE Button", ShowOffline);
        Wire(parent, "LAN Button", ShowLan);
        Wire(parent, "DIRECT CONNECTION Button", ShowDirect);
        Wire(parent, "ONLINE Button", ShowOnline);
        Wire(parent, "BACK Button", ShowMain);
    }

    void BindOffline(Transform parent) {
        Wire(parent, "PLAY VS AI Button", () => session.StartMatch(true));
        Wire(parent, "WATCH THE AI Button", () => session.StartMatch(false));
        Wire(parent, "PRACTICE Button", () => session.StartPractice());
        Wire(parent, "BACK Button", ShowPlay);
        offlineDifficulty = parent.Find("Difficulty Value").GetComponent<Text>();
        offlineLength = parent.Find("Length Value").GetComponent<Text>();
        offlineQuarters = parent.Find("Quarters Value").GetComponent<Text>();
        offlineThreeSecond = parent.Find("Three Second Value").GetComponent<Text>();
    }

    // The strip under the two offline modes shows the match rules from SETTINGS
    void RefreshOfflineRules() {
        offlineDifficulty.text = DifficultyText();
        offlineLength.text = LengthText();
        offlineQuarters.text = QuartersText();
        offlineThreeSecond.text = session.Settings.threeSecondRule ? "ON" : "OFF";
    }

    // Online is not built yet. The two modes are shown locked; only BACK works
    void BindOnline(Transform parent) {
        Wire(parent, "BACK Button", ShowPlay);
    }

    // LAN: this device hosts a match that other devices on the same Wi-Fi can find, or looks for one to join
    void BindLan(Transform parent) {
        Wire(parent, "HOST A MATCH Button", () => session.StartHostedMatch(true));
        Wire(parent, "FIND GAMES Button", ShowFind);
        Wire(parent, "BACK Button", ShowPlay);
    }

    // The games found on the LAN, one button each. Tapping one joins it on the same address and port as direct join
    void BindFind(Transform parent) {
        findStatus = parent.Find("Find Status").GetComponent<Text>();
        hostRoot = (RectTransform)parent.Find("Host List");
        Wire(parent, "BACK Button", ShowLan);
    }

    // DIRECT: host a match at this device's address, or join one by typing its address. The host panel shows the address
    void BindDirect(Transform parent) {
        parent.Find("Direct Note").GetComponent<Text>().text = NetballNet.LocalAddress();
        Wire(parent, "HOST A MATCH Button", () => session.StartHostedMatch(false));
        Wire(parent, "JOIN A MATCH Button", ShowJoin);
        Wire(parent, "BACK Button", ShowPlay);
    }

    // Rebuilds the games found on the LAN, one button per game, and says how many there are
    void RefreshHostButtons() {
        if (hostRoot == null || findStatus == null) return;
        foreach (Transform row in hostRoot) Destroy(row.gameObject);

        var hosts = discovery.Hosts;
        findStatus.text = hosts.Count > 0 ? "Tap a game to join it" : FindWaitText();
        for (int i = 0; i < hosts.Count && i < MaxHostRows; i++) {
            StarLanHost host = hosts[i];
            var row = Instantiate(hostButtonPrefab, hostRoot);
            // Rows stack down from the top of the list, at the prefab's size
            var rect = (RectTransform)row.transform;
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -i * (rect.sizeDelta.y + HostRowGap));
            row.GetComponentInChildren<Text>().text = host.Name + "   " + host.Address;
            var button = row.GetComponent<Button>();
            button.onClick.AddListener(PlayClick);
            button.onClick.AddListener(() => session.StartJoinedMatch(host.Address, host.Port));
        }
    }

    // While nothing is found: searching, then after a few seconds what the other player needs to do
    string FindWaitText() {
        return Time.unscaledTime - findStartedAt < FindHintAfter
            ? "Searching for matches on this Wi-Fi"
            : "Nothing yet. On the other device tap PLAY, LAN, then HOST (same Wi-Fi)";
    }

    void BindJoin(Transform parent) {
        addressText = parent.Find("Address").GetComponent<Text>();
        // On a phone, tapping the address box brings the keyboard back after it was closed
        var addressButton = addressText.GetComponent<Button>();
        if (addressButton != null) addressButton.onClick.AddListener(OpenAddressKeyboard);
        Wire(parent, "CONNECT Button", ConnectToHost);
        Wire(parent, "BACK Button", ShowDirect);
    }

    void ShowPlay() {
        SetPanel(playPanel);
    }

    void ShowOffline() {
        RefreshOfflineRules();
        SetPanel(offlinePanel);
    }

    void ShowOnline() {
        SetPanel(onlinePanel);
    }

    void ShowLan() {
        SetPanel(lanPanel);
    }

    // Searching runs only while the find screen is up. SetPanel stops it when the screen changes
    void ShowFind() {
        findStartedAt = Time.unscaledTime;
        SetPanel(findPanel);
        discovery.StartSearching();
        RefreshHostButtons();
    }

    void ShowDirect() {
        SetPanel(directPanel);
    }

    void ShowJoin() {
        joinAddress = PlayerPrefs.GetString(KeyJoinAddress, "");
        RefreshAddress();
        SetPanel(joinPanel);

        // A phone brings up its own keyboard. Elsewhere the keys type straight into the address
        OpenAddressKeyboard();
    }

    void OpenAddressKeyboard() {
        if (!TouchScreenKeyboard.isSupported) return;
        if (touchKeyboard != null && touchKeyboard.status == TouchScreenKeyboard.Status.Visible) return;
        touchKeyboard = TouchScreenKeyboard.Open(joinAddress, TouchScreenKeyboardType.URL);
    }

    void ReadAddressInput() {
        if (touchKeyboard != null && touchKeyboard.status == TouchScreenKeyboard.Status.Visible) {
            if (touchKeyboard.text != joinAddress) {
                joinAddress = touchKeyboard.text;
                RefreshAddress();
            }
            return;
        }

        if (Keyboard.current == null) return;
        if (!typingHooked) {
            Keyboard.current.onTextInput += AddTypedCharacter;
            typingHooked = true;
        }
        if (Keyboard.current.backspaceKey.wasPressedThisFrame && joinAddress.Length > 0) {
            joinAddress = joinAddress.Substring(0, joinAddress.Length - 1);
            RefreshAddress();
        }
        if (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame) {
            ConnectToHost();
        }
    }

    // Letters, digits, dots, dashes and colons: enough for an IP address or a host name
    void AddTypedCharacter(char c) {
        if (!joinPanel.gameObject.activeSelf || joinAddress.Length >= 64) return;
        if (touchKeyboard != null && touchKeyboard.status == TouchScreenKeyboard.Status.Visible) return;
        if (!char.IsLetterOrDigit(c) && c != '.' && c != '-' && c != ':') return;
        joinAddress += c;
        RefreshAddress();
    }

    void RefreshAddress() {
        addressText.text = joinAddress.Length == 0 ? "_" : joinAddress + "_";
    }

    void ConnectToHost() {
        string address = joinAddress.Trim();
        if (address.Length == 0) {
            addressText.text = "TYPE THE HOST'S ADDRESS FIRST";
            return;
        }
        PlayerPrefs.SetString(KeyJoinAddress, address);
        PlayerPrefs.Save();
        touchKeyboard = null;
        session.StartJoinedMatch(address);
    }

    static void SetLabel(Button button, string text) {
        if (button == null) return;
        button.GetComponentInChildren<Text>().text = text;
    }

    static void SetText(Text text, string value) {
        if (text != null) text.text = value;
    }

    static void SetInteractable(Button button, bool on) {
        if (button != null) button.interactable = on;
    }

    // An option from a list, with the index kept in range in case saved settings are out of date
    static T Pick<T>(T[] options, int index) {
        return options[Mathf.Clamp(index, 0, options.Length - 1)];
    }
}
