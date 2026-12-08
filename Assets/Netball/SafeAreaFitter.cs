using UnityEngine;

// Keeps a full-screen group inside the screen's safe area, so notches and rounded corners don't cover the UI.
// Put it on the full-screen RectTransform under a Canvas. It re-fits when the screen changes size or rotates.
[RequireComponent(typeof(RectTransform))]
public class SafeAreaFitter : MonoBehaviour {
    Rect lastSafe;
    int lastWidth, lastHeight;

    void Awake() {
        Fit();
    }

    void Update() {
        if (Screen.safeArea != lastSafe || Screen.width != lastWidth || Screen.height != lastHeight) Fit();
    }

    void Fit() {
        lastSafe = Screen.safeArea;
        lastWidth = Screen.width;
        lastHeight = Screen.height;
        FitAnchors((RectTransform)transform);
    }

    // Anchors a full-screen rect to the safe area. A phone can report a safe area that doesn't match the current screen
    // (it lags a rotation, or it reports the portrait cutout while the phone is in landscape). Used as it is, that squashes
    // the whole UI into a sliver, so an area that doesn't fit the screen falls back to the full screen.
    public static void FitAnchors(RectTransform rt) {
        int w = Screen.width;
        int h = Screen.height;
        Rect safe = Screen.safeArea;
        bool usable = w > 0 && h > 0
            && safe.width >= 0.5f * w && safe.height >= 0.5f * h
            && safe.xMin >= 0f && safe.yMin >= 0f && safe.xMax <= w + 1f && safe.yMax <= h + 1f;
        Debug.Log("SafeArea: screen " + w + "x" + h + " safe " + safe + (usable ? "" : ", not usable, using the full screen"));

        if (!usable) {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            return;
        }
        rt.anchorMin = new Vector2(safe.xMin / w, safe.yMin / h);
        rt.anchorMax = new Vector2(safe.xMax / w, safe.yMax / h);
    }
}
