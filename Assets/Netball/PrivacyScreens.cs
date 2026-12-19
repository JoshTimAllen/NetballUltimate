using System;
using UnityEngine;
using UnityEngine.UI;

// The two privacy screens over the main menu, laid out in the MainMenu scene (Menu Canvas > Age Check and Tracking Explainer,
// designed in Design/UI/AgeCheck.html and TrackingExplainer.html). MainMenu adds this. AdConsent decides what the answers mean.
//   Age Check: the year the player was born, asked once, before anything else.
//   Tracking Explainer: iPhone and iPad only, right before Apple's own prompt.
public class PrivacyScreens : MonoBehaviour {
    const int OldestAge = 120;

    public static PrivacyScreens Instance { get; private set; }

    RectTransform agePanel, trackingPanel;
    readonly Text[] digits = new Text[4];
    Text ageStatus;
    Button ageContinue;
    string typed = "";
    Action ageDone, trackingDone;
    string screenUnder;

    // One of them is up: the menu under it doesn't react to the back button
    public bool Open {
        get { return (agePanel != null && agePanel.gameObject.activeSelf) || (trackingPanel != null && trackingPanel.gameObject.activeSelf); }
    }

    public void Setup(Transform menuCanvas, Action click) {
        Instance = this;
        agePanel = menuCanvas.Find("Age Check") as RectTransform;
        trackingPanel = menuCanvas.Find("Tracking Explainer") as RectTransform;
        if (agePanel != null) {
            for (int i = 0; i < digits.Length; i++) digits[i] = agePanel.Find("Age Digit " + (i + 1)).GetComponent<Text>();
            ageStatus = agePanel.Find("Age Check Status").GetComponent<Text>();
            ageContinue = Wire(agePanel, "Age Check Continue Button", click, ConfirmYear);
            for (int n = 0; n <= 9; n++) {
                string digit = n.ToString();
                Wire(agePanel, "Age Key " + digit + " Button", click, () => Type(digit));
            }
            Wire(agePanel, "Age Key DEL Button", click, Delete);
            agePanel.gameObject.SetActive(false);
        }
        else Debug.LogWarning("[Netball] The MainMenu scene has no Age Check screen. Rebuild it from Design/UI/AgeCheck.html.");
        if (trackingPanel != null) {
            Wire(trackingPanel, "Tracking Continue Button", click, CloseTracking);
            trackingPanel.gameObject.SetActive(false);
        }
    }

    static Button Wire(Transform parent, string name, Action click, Action action) {
        var button = parent.Find(name).GetComponent<Button>();
        button.onClick.AddListener(() => {
            click?.Invoke();
            action();
        });
        return button;
    }

    void OnDestroy() {
        if (Instance == this) Instance = null;
    }

    void Show(RectTransform panel, string screen) {
        screenUnder = GameAnalytics.Screen;
        GameAnalytics.ShowScreen(screen);
        panel.SetAsLastSibling();
        panel.gameObject.SetActive(true);
    }

    void Hide(RectTransform panel) {
        panel.gameObject.SetActive(false);
        GameAnalytics.ShowScreen(screenUnder);
    }

    // ----- Age -----

    // Asks for the year, unless it is already known. done runs once it is
    public void AskAge(Action done) {
        if (agePanel == null || AdConsent.Current.AgeKnown) {
            done?.Invoke();
            return;
        }
        ageDone = done;
        typed = "";
        RefreshYear();
        Show(agePanel, "age_check");
    }

    void Type(string digit) {
        if (typed.Length >= digits.Length) return;
        typed += digit;
        RefreshYear();
    }

    void Delete() {
        if (typed.Length > 0) typed = typed.Substring(0, typed.Length - 1);
        RefreshYear();
    }

    bool YearIsPossible {
        get { return typed.Length == digits.Length && int.Parse(typed) <= DateTime.Now.Year && int.Parse(typed) >= DateTime.Now.Year - OldestAge; }
    }

    void RefreshYear() {
        for (int i = 0; i < digits.Length; i++) digits[i].text = i < typed.Length ? typed[i].ToString() : "";
        ageContinue.interactable = YearIsPossible;
        ageStatus.text = typed.Length == digits.Length && !YearIsPossible ? "CHECK THE YEAR" : "";
    }

    void ConfirmYear() {
        if (!YearIsPossible) return;
        AdConsent.SetBirthYear(int.Parse(typed));
        Hide(agePanel);
        var done = ageDone;
        ageDone = null;
        done?.Invoke();
    }

    // ----- Tracking -----

    // False when the screen can't be shown
    public bool ExplainTracking(Action done) {
        if (trackingPanel == null) return false;
        trackingDone = done;
        Show(trackingPanel, "tracking_explainer");
        return true;
    }

    void CloseTracking() {
        Hide(trackingPanel);
        var done = trackingDone;
        trackingDone = null;
        done?.Invoke();
    }
}
