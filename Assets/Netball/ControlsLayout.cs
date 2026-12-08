using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

// Where the match controls sit on screen, set in the controls editor in Settings and saved on this device. Each control is
// kept as an anchor (a screen edge or the middle) and an offset from it, so it stays near the same edge on any screen.
// With nothing saved the controls stay where the design puts them, mirrored for left-handed play.
public static class ControlsLayout {
    public const string Stick = "Stick";     // the joystick
    public const string Switch = "Switch";   // SWITCH, and CANCEL in its place while aiming
    public const string Catch = "Catch";
    public const string Pass = "Pass";
    public const string Shoot = "Shoot";
    public static readonly string[] Names = { Stick, Switch, Catch, Pass, Shoot };

    const string Key = "ControlsLayout";

    [Serializable]
    public class Spot {
        public string name;
        public float ax, ay, x, y;
    }

    [Serializable]
    class Saved {
        public bool leftHanded;
        public List<Spot> spots = new List<Spot>();
    }

    static Saved saved;

    static Saved Data {
        get {
            if (saved == null) {
                string json = PlayerPrefs.GetString(Key, "");
                try { saved = string.IsNullOrEmpty(json) ? new Saved() : JsonUtility.FromJson<Saved>(json); }
                catch (ArgumentException) { saved = new Saved(); }
                if (saved == null) saved = new Saved();
                if (saved.spots == null) saved.spots = new List<Spot>();
            }
            return saved;
        }
    }

    public static bool LeftHanded { get { return Data.leftHanded; } }
    public static bool Customised { get { return Data.spots.Count > 0; } }

    public static void Save(bool leftHanded, List<Spot> spots) {
        Data.leftHanded = leftHanded;
        Data.spots = spots ?? new List<Spot>();
        PlayerPrefs.SetString(Key, JsonUtility.ToJson(Data));
        PlayerPrefs.Save();
    }

    // Puts a control where the player left it, or at the design's place for their hand
    public static void Apply(RectTransform control, string name) {
        if (control == null) return;
        foreach (var spot in Data.spots) {
            if (spot.name == name) {
                Place(control, spot);
                return;
            }
        }
        if (Data.leftHanded) Mirror(control);
    }

    public static Spot Read(RectTransform control, string name) {
        return new Spot { name = name, ax = control.anchorMin.x, ay = control.anchorMin.y, x = control.anchoredPosition.x, y = control.anchoredPosition.y };
    }

    public static void Place(RectTransform control, Spot spot) {
        control.pivot = new Vector2(0.5f, 0.5f);
        control.anchorMin = new Vector2(spot.ax, spot.ay);
        control.anchorMax = new Vector2(spot.ax, spot.ay);
        control.anchoredPosition = new Vector2(spot.x, spot.y);
    }

    // Flips a control to the other side of the screen, for the other hand
    public static void Mirror(RectTransform control) {
        control.anchorMin = new Vector2(1f - control.anchorMin.x, control.anchorMin.y);
        control.anchorMax = new Vector2(1f - control.anchorMax.x, control.anchorMax.y);
        control.anchoredPosition = new Vector2(-control.anchoredPosition.x, control.anchoredPosition.y);
    }

    // Keeps a control where it is, but anchored to the edge it is now nearest: the same thirds the design uses
    public static void Reanchor(RectTransform control) {
        var parent = control.parent as RectTransform;
        if (parent == null) return;
        Rect area = parent.rect;
        Vector2 local = control.localPosition;
        float nx = (local.x - area.xMin) / area.width;
        float ny = (local.y - area.yMin) / area.height;
        float ax = nx < 1f / 3f ? 0f : nx > 2f / 3f ? 1f : 0.5f;
        float ay = ny > 0.78f ? 1f : ny < 0.39f ? 0f : 0.5f;
        control.pivot = new Vector2(0.5f, 0.5f);
        control.anchorMin = new Vector2(ax, ay);
        control.anchorMax = new Vector2(ax, ay);
        control.anchoredPosition = local - new Vector2(area.xMin + ax * area.width, area.yMin + ay * area.height);
    }
}

// Drags one control around the controls editor. It stays on screen and below the editor's top bar.
public class ControlDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler {
    public float topMargin;      // canvas units kept clear at the top, for the editor's bar
    public Action moved;

    RectTransform rt;
    Canvas canvas;

    void Awake() {
        rt = (RectTransform)transform;
        canvas = GetComponentInParent<Canvas>();
    }

    public void OnBeginDrag(PointerEventData eventData) {
        rt.SetAsLastSibling();
    }

    public void OnDrag(PointerEventData eventData) {
        float scale = canvas != null ? canvas.rootCanvas.scaleFactor : 1f;
        rt.anchoredPosition += eventData.delta / Mathf.Max(0.0001f, scale);
        Clamp();
    }

    public void OnEndDrag(PointerEventData eventData) {
        ControlsLayout.Reanchor(rt);
        if (moved != null) moved();
    }

    void Clamp() {
        var parent = rt.parent as RectTransform;
        if (parent == null) return;
        Rect area = parent.rect;
        Vector2 half = rt.rect.size * 0.5f;
        Vector2 local = rt.localPosition;
        Vector2 kept = new Vector2(
            Mathf.Clamp(local.x, area.xMin + half.x, area.xMax - half.x),
            Mathf.Clamp(local.y, area.yMin + half.y, area.yMax - topMargin - half.y));
        rt.anchoredPosition += kept - local;
    }
}

// The controls editor screen in Settings: the match controls over a court, each one draggable. SWAP mirrors them for the
// other hand, RESET puts them back where the design has them, and DONE saves.
public class ControlsEditor : MonoBehaviour {
    const float TopBar = 84f * 1.5f;   // the editor's top bar, in canvas units

    readonly Dictionary<string, RectTransform> controls = new Dictionary<string, RectTransform>();
    readonly Dictionary<string, ControlsLayout.Spot> defaults = new Dictionary<string, ControlsLayout.Spot>();
    bool leftHanded;
    UnityEngine.UI.Text handLabel;

    public void Bind(UnityEngine.UI.Text handText) {
        handLabel = handText;
        foreach (var name in ControlsLayout.Names) {
            var control = transform.Find(name + " Control") as RectTransform;
            if (control == null) {
                Debug.LogWarning("[Netball] Controls editor is missing " + name + " Control");
                continue;
            }
            controls[name] = control;
            defaults[name] = ControlsLayout.Read(control, name);
            var image = control.GetComponent<UnityEngine.UI.Image>();
            if (image != null) image.raycastTarget = true;
            var drag = control.GetComponent<ControlDrag>();
            if (drag == null) drag = control.gameObject.AddComponent<ControlDrag>();
            drag.topMargin = TopBar;
        }
    }

    // Shows the layout as it is saved now
    public void Open() {
        leftHanded = ControlsLayout.LeftHanded;
        foreach (var pair in controls) {
            ControlsLayout.Place(pair.Value, defaults[pair.Key]);
            ControlsLayout.Apply(pair.Value, pair.Key);
        }
        RefreshHand();
    }

    public void SwapHand() {
        leftHanded = !leftHanded;
        foreach (var control in controls.Values) ControlsLayout.Mirror(control);
        RefreshHand();
    }

    public void ResetLayout() {
        foreach (var pair in controls) {
            ControlsLayout.Place(pair.Value, defaults[pair.Key]);
            if (leftHanded) ControlsLayout.Mirror(pair.Value);
        }
    }

    public void Save() {
        var spots = new List<ControlsLayout.Spot>();
        foreach (var pair in controls) spots.Add(ControlsLayout.Read(pair.Value, pair.Key));
        ControlsLayout.Save(leftHanded, spots);
    }

    void RefreshHand() {
        if (handLabel != null) handLabel.text = leftHanded ? "LEFT HANDED" : "RIGHT HANDED";
    }
}
