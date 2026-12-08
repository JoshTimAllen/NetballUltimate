using UnityEngine;
using UnityEngine.UI;

// Helpers for building UI at runtime. Shared by the match HUD and the main menu.
// Sizes are pixels of a 1920x1080 reference, so layouts keep their proportions on any screen.
public static class NetballUI {
    public static readonly Color Gold = new Color(1f, 0.85f, 0.2f);
    static readonly Color DarkText = new Color(0.08f, 0.08f, 0.1f);

    public static Font DefaultFont() {
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (font == null) font = Font.CreateDynamicFontFromOSFont("Arial", 20);
        return font;
    }

    public static Canvas MakeCanvas(string name, int sortOrder) {
        var go = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortOrder;

        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        return canvas;
    }

    // A full-screen panel. Set blocksInput for dimming layers that should swallow clicks behind them.
    public static RectTransform MakePanel(string name, Transform parent, Color colour, bool blocksInput) {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Stretch((RectTransform)go.transform);
        var image = go.GetComponent<Image>();
        image.color = colour;
        image.raycastTarget = blocksInput;
        return (RectTransform)go.transform;
    }

    // A full-screen container inside the screen's safe area, so notches and rounded corners don't cover the UI
    public static RectTransform MakeSafeArea(Transform parent, string name) {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        Stretch(rt);

        SafeAreaFitter.FitAnchors(rt);
        return rt;
    }

    public static Image MakeImage(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, Color colour) {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Place((RectTransform)go.transform, anchor, pos, size);
        var image = go.GetComponent<Image>();
        image.color = colour;
        image.raycastTarget = false;
        return image;
    }

    public static Text MakeText(string name, Transform parent, Font font, Vector2 anchor, Vector2 pos, Vector2 size,
        int fontSize, Color colour, string content = "") {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(UnityEngine.UI.Outline));
        go.transform.SetParent(parent, false);
        Place((RectTransform)go.transform, anchor, pos, size);

        var text = go.GetComponent<Text>();
        text.font = font;
        text.fontSize = fontSize;
        text.color = colour;
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;
        text.text = content;

        var outline = go.GetComponent<UnityEngine.UI.Outline>();
        outline.effectColor = new Color(0f, 0f, 0f, 0.85f);
        outline.effectDistance = new Vector2(2f, -2f);
        return text;
    }

    // A button with a label. Light buttons get dark text so the label stays readable.
    public static Button MakeButton(string label, Transform parent, Font font, Vector2 anchor, Vector2 pos, Vector2 size,
        Color colour, int fontSize) {
        var go = new GameObject(label + " Button", typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        Place((RectTransform)go.transform, anchor, pos, size);

        var image = go.GetComponent<Image>();
        image.color = colour;

        var button = go.GetComponent<Button>();
        button.targetGraphic = image;
        var colours = button.colors;
        colours.disabledColor = new Color(colour.r * 0.35f, colour.g * 0.35f, colour.b * 0.35f, 0.7f);
        button.colors = colours;

        bool light = (colour.r + colour.g + colour.b) / 3f > 0.6f;
        var text = MakeText("Label", go.transform, font, new Vector2(0.5f, 0.5f), Vector2.zero, size, fontSize,
            light ? DarkText : Color.white, label);
        Stretch((RectTransform)text.transform);
        return button;
    }

    public static void Place(RectTransform rt, Vector2 anchor, Vector2 pos, Vector2 size) {
        rt.anchorMin = anchor;
        rt.anchorMax = anchor;
        rt.pivot = anchor;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    public static void Stretch(RectTransform rt) {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
