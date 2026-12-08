using UnityEngine;

// Lets a bar or backdrop inside the safe area reach past it to the screen's edges, so the strip beside a notch or camera
// cutout isn't left empty. Only the sides the rect is stretched along are pushed out: a full-width bar grows left and
// right, a full-screen backdrop grows every way. The builder adds it to full-width design elements.
[RequireComponent(typeof(RectTransform))]
public class SafeAreaBleed : MonoBehaviour {
    Vector2 baseMin, baseMax;
    bool hasBase;
    Vector4 lastExtra = new Vector4(-1f, -1f, -1f, -1f);

    void OnEnable() {
        var rt = (RectTransform)transform;
        if (!hasBase) {
            baseMin = rt.offsetMin;
            baseMax = rt.offsetMax;
            hasBase = true;
        }
        lastExtra = new Vector4(-1f, -1f, -1f, -1f);
        Bleed();
    }

    void LateUpdate() {
        Bleed();
    }

    void Bleed() {
        var rt = (RectTransform)transform;
        var parent = rt.parent as RectTransform;
        var canvas = GetComponentInParent<Canvas>();
        if (parent == null || canvas == null) return;
        var screen = (RectTransform)canvas.rootCanvas.transform;

        // The screen's corners in the parent's space, against the parent's own rect
        var corners = new Vector3[4];
        screen.GetWorldCorners(corners);
        Vector2 min = parent.InverseTransformPoint(corners[0]);
        Vector2 max = parent.InverseTransformPoint(corners[2]);
        Rect own = parent.rect;
        var extra = new Vector4(
            Mathf.Max(0f, own.xMin - min.x), Mathf.Max(0f, own.yMin - min.y),
            Mathf.Max(0f, max.x - own.xMax), Mathf.Max(0f, max.y - own.yMax));
        if ((extra - lastExtra).sqrMagnitude < 0.01f) return;
        lastExtra = extra;

        bool acrossX = rt.anchorMin.x <= 0f && rt.anchorMax.x >= 1f;
        bool acrossY = rt.anchorMin.y <= 0f && rt.anchorMax.y >= 1f;
        rt.offsetMin = baseMin - new Vector2(acrossX ? extra.x : 0f, acrossY ? extra.y : 0f);
        rt.offsetMax = baseMax + new Vector2(acrossX ? extra.z : 0f, acrossY ? extra.w : 0f);
    }
}
