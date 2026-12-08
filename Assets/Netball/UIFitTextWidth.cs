using UnityEngine;
using UnityEngine.UI;

// Shrinks a one-line legacy Text, and its letter spacing with it, so text set at runtime (an item or player name) never
// runs past its box. Short text keeps the designed size. The builder adds it to design text marked data-fit.
[RequireComponent(typeof(Text))]
public class UIFitTextWidth : MonoBehaviour {
    [SerializeField] int designSize;
    [SerializeField] float designSpacing;
    [SerializeField] int minSize = 6;

    Text text;
    UILetterSpacing spacing;
    string lastText;
    float lastWidth = -1f;

    void OnEnable() {
        text = GetComponent<Text>();
        spacing = GetComponent<UILetterSpacing>();
        if (designSize <= 0) designSize = text.fontSize;
        if (spacing != null && designSpacing == 0f) designSpacing = spacing.Spacing;
        lastText = null;
        Fit();
    }

    void LateUpdate() {
        Fit();
    }

    void Fit() {
        float width = ((RectTransform)transform).rect.width;
        if (text.text == lastText && Mathf.Approximately(width, lastWidth)) return;
        lastText = text.text;
        lastWidth = width;

        // Measure at the designed size, then scale the font and the spacing down together
        text.fontSize = designSize;
        float natural = text.preferredWidth + designSpacing * Mathf.Max(0, text.text.Length - 1);
        float scale = natural > width && natural > 0f ? width / natural : 1f;
        text.fontSize = Mathf.Max(minSize, Mathf.FloorToInt(designSize * scale));
        if (spacing != null) spacing.Spacing = designSpacing * text.fontSize / designSize;
    }
}
