using System;
using UnityEngine;

// Netball rules that can be switched off on the Match Rules screen. They are all on by default. Obstruction and the short
// pass rule are built in (MatchSettings.BuiltInRules): nobody can break them, since nobody but the holder may come within
// 0.9 m of the ball (NetballPlayer.BallSpace). The 3 second rule is its own setting (MatchSettings.threeSecondRule),
// since practice matches switch it off by themselves.
[Flags]
public enum MatchRule {
    Footwork = 1,             // no stepping with the ball (rule 13)
    Obstruction = 2,          // defenders stay 0.9 m from the ball (rule 16)
    OverAThird = 4,           // a pass can't cross both transverse lines (rule 12.3)
    CentrePassThird = 8,      // the first pass after a centre pass goes to the centre third (rule 8.14)
    CentrePassTurns = 16,     // centre passes take turns (rule 8.1). Off: the team scored against restarts
    ChangeEnds = 32,          // teams change ends every quarter (rule 2.2)
    NoShotFromFreePass = 64,  // the player taking a free pass may not shoot (rule 6.3)
    Repossession = 128,       // a player can't catch their own pass (rule 11.6)
    ShortPass = 256,          // a pass needs room for a defender to intercept it (rule 12.1)
}

// Game settings: the timing a match is played to. The main ones belong to the player, and are changed from GAME SETTINGS in
// the menu. A networked room carries its own set, which the host edits in the lobby. The room never changes the main ones.
[Serializable]
public class GameSettings {
    public static readonly int[] PassShootOptions = { 2, 3, 4, 5 };   // seconds a holder may keep the ball to pass or shoot
    public static readonly int[] WhistleOptions = { 2, 3, 5 };        // seconds before a free pass or penalty pass is taken

    public int passShootIndex = 1;   // index into PassShootOptions. 1 is 3 seconds, the rule
    public int whistleIndex = 1;     // index into WhistleOptions. 1 is 3 seconds, as it always was

    public float PassShootSeconds {
        get { return PassShootOptions[Mathf.Clamp(passShootIndex, 0, PassShootOptions.Length - 1)]; }
    }

    public float WhistleSeconds {
        get { return WhistleOptions[Mathf.Clamp(whistleIndex, 0, WhistleOptions.Length - 1)]; }
    }

    public static string PassShootLabel(int index) {
        return "PASS / SHOOT TIME LIMIT:   " + PassShootOptions[Mathf.Clamp(index, 0, PassShootOptions.Length - 1)] + " SECONDS";
    }

    public static string WhistleLabel(int index) {
        return "RESTART WHISTLE:   " + WhistleOptions[Mathf.Clamp(index, 0, WhistleOptions.Length - 1)] + " SECONDS";
    }

    public GameSettings Clone() {
        return JsonUtility.FromJson<GameSettings>(JsonUtility.ToJson(this));
    }
}

// The settings a match is started with. Chosen in the menu, read when the match is built.
[Serializable]
public class MatchSettings {
    public static readonly int[] QuarterMinuteOptions = { 1, 2, 3, 4 };
    public static readonly int[] QuarterCountOptions = { 2, 4 };

    public int difficultyLevel = 1;       // 0 easy, 1 normal, 2 hard
    public int quarterMinutesIndex = 1;   // index into QuarterMinuteOptions
    public int quarterCountIndex = 1;     // index into QuarterCountOptions
    public bool humanPlaysRed = true;     // the human seat. false = watch the AI play both sides
    public int bodyIndex = 1;             // the team that plays, as a TeamGender: 0 male, 1 female (the default), 2 mixed
    public bool playerLabels;             // role labels above the athletes
    public bool teamMarkers = true;       // the side's colour on the court under each athlete. Looks only, this device only
    public int cameraZoomIndex;           // the match's top view, closer in (NetballCamera.ZoomScales). This device only
    public int courtColourIndex = 6;      // the court's colour, an index into NetballGame.CourtColours. Looks only
    public bool switchButton;             // the SWITCH button and the Tab key
    public bool threeSecondRule = true;   // the 3 second hold rule. Off: the ball can be held as long as you like
    public int rulesOff;                  // MatchRule flags for the rules switched off. 0: every rule is on

    // Built in: obstruction and the short pass rule are always on, whatever rulesOff says
    public const int BuiltInRules = (int)MatchRule.Obstruction | (int)MatchRule.ShortPass;

    public static bool RuleOn(int rulesOff, MatchRule rule) {
        return ((int)rule & BuiltInRules) != 0 || (rulesOff & (int)rule) == 0;
    }

    public GameSettings game = new GameSettings();   // the game settings this match is played with
    public int seed = 1;                  // the match's random seed, so a match can be replayed or synced later

    // How good the bots are on EASY, NORMAL and HARD. Firebase Remote Config can change it (see RemoteSettings)
    public static readonly float[] BotSkill = { 0.2f, 0.5f, 0.85f };

    public float Difficulty {
        get { return BotSkill[Mathf.Clamp(difficultyLevel, 0, BotSkill.Length - 1)]; }
    }

    public float QuarterSeconds {
        get { return QuarterMinuteOptions[Mathf.Clamp(quarterMinutesIndex, 0, QuarterMinuteOptions.Length - 1)] * 60f; }
    }

    // Whether a rule is on for this match
    public bool Rule(MatchRule rule) {
        return RuleOn(rulesOff, rule);
    }

    public int QuarterCount {
        get { return QuarterCountOptions[Mathf.Clamp(quarterCountIndex, 0, QuarterCountOptions.Length - 1)]; }
    }
}
