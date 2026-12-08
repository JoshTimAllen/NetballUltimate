#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// Netball > Build Loading Screen makes the prefab Resources/UI/Loading Screen: a Canvas with the gameplay pictures from
// UI/Loading, a bar and its texts. LoadingScreen finds them by name, so keep the names. Run it again to rebuild the
// prefab after adding or changing pictures. The prefab is what you edit afterwards: open it and move things.
public static class LoadingScreenBuilder {
    const string PrefabPath = "Assets/Resources/UI/Loading Screen.prefab";
    const string PhotoFolder = "Assets/Netball/UI/Loading";
    const string FontPath = "Assets/Netball/UI/Fonts/NetballDisplay.ttf";

    static readonly Color Navy = new Color32(0x0c, 0x14, 0x26, 255);
    static readonly Color Track = new Color32(0x1f, 0x2b, 0x4a, 255);
    static readonly Color Gold = new Color32(0xff, 0xc9, 0x33, 255);
    static readonly Color Ice = new Color32(0xa6, 0xd2, 0xff, 255);

    static readonly string[] Tips = {
        "PASS THE BALL WITHIN THREE SECONDS OF CATCHING IT",
        "ONLY THE GOAL SHOOTER AND GOAL ATTACK CAN SCORE",
        "DEFEND FROM 0.9 METRES AWAY FROM THE PLAYER WITH THE BALL",
        "EVERY PLAYER STAYS IN THEIR OWN AREAS OF THE COURT",
        "THE GOAL KEEPER AND GOAL DEFENCE WIN THE BALL BACK",
    };

    [MenuItem("Netball/Build Loading Screen")]
    public static void Build() {
        var photos = new List<Sprite>();
        foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { PhotoFolder })) {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (importer.textureType != TextureImporterType.Sprite || importer.mipmapEnabled) {
                importer.textureType = TextureImporterType.Sprite;
                importer.mipmapEnabled = false;
                importer.maxTextureSize = 2048;
                importer.SaveAndReimport();
            }
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite != null) photos.Add(sprite);
        }
        var font = AssetDatabase.LoadAssetAtPath<Font>(FontPath);

        var root = new GameObject("Loading Screen", typeof(RectTransform));
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 5000;
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        root.AddComponent<GraphicRaycaster>();   // blocks the menu behind it
        root.AddComponent<CanvasGroup>();

        Fill(NewImage(root.transform, "Backdrop", Navy));
        foreach (string name in new[] { "Photo A", "Photo B" }) {
            var photo = NewImage(root.transform, name, Color.white);
            photo.preserveAspect = false;
            var fitter = photo.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;   // fills the screen without stretching
            fitter.aspectRatio = 16f / 9f;
            if (photos.Count > 0) photo.sprite = photos[0];
        }
        root.transform.Find("Photo B").GetComponent<Image>().color = new Color(1f, 1f, 1f, 0f);
        Fill(NewImage(root.transform, "Shade", new Color(0f, 0f, 0f, 0.3f)));

        var panel = NewImage(root.transform, "Bottom Panel", new Color(Navy.r, Navy.g, Navy.b, 0.9f));
        Place(panel.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0f, 330f));
        var edge = NewImage(panel.transform, "Panel Edge", Gold);
        Place(edge.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 6f));

        var title = Label(root.transform, "Title", "NETBALL ULTIMATE", font, 96, Gold, TextAnchor.UpperLeft, 12f);
        Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(120f, -90f), new Vector2(1400f, 130f));

        var status = Label(root.transform, "Status", "LOADING", font, 34, Color.white, TextAnchor.LowerLeft, 8f);
        Place(status.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(120f, 200f), new Vector2(1200f, 60f));

        var percent = Label(root.transform, "Percent", "0%", font, 72, Gold, TextAnchor.LowerRight, 4f);
        Place(percent.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-120f, 190f), new Vector2(400f, 90f));

        var bar = NewImage(root.transform, "Bar", Track);
        Place(bar.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 150f), new Vector2(-240f, 20f));
        var fill = NewImage(bar.transform, "Fill", Gold);
        Fill(fill);   // LoadingScreen moves its right edge (anchorMax.x) with the progress

        var tip = Label(root.transform, "Tip", Tips[0], font, 30, Ice, TextAnchor.MiddleLeft, 6f);
        Place(tip.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 60f), new Vector2(-240f, 60f));

        var screen = root.AddComponent<LoadingScreen>();
        screen.photos = photos.ToArray();
        screen.tips = Tips;

        Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
        AssetDatabase.SaveAssets();
        Debug.Log("[Loading] built " + PrefabPath + " with " + photos.Count + " pictures");
    }

    static Image NewImage(Transform parent, string name, Color colour) {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var image = go.GetComponent<Image>();
        image.color = colour;
        image.raycastTarget = false;
        return image;
    }

    static Text Label(Transform parent, string name, string text, Font font, int size, Color colour, TextAnchor anchor, float spacing) {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        go.transform.SetParent(parent, false);
        var label = go.GetComponent<Text>();
        label.font = font;
        label.text = text;
        label.fontSize = size;
        label.color = colour;
        label.alignment = anchor;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        label.raycastTarget = false;
        go.AddComponent<UILetterSpacing>().Spacing = spacing;
        return label;
    }

    static void Fill(Graphic graphic) {
        var rt = graphic.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    static void Place(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 position, Vector2 size) {
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = pivot;
        rt.anchoredPosition = position;
        rt.sizeDelta = size;
    }
}
#endif
