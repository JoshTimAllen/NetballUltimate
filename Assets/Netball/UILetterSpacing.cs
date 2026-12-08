using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Letter spacing for a legacy Text, like CSS letter-spacing: the spacing (in canvas units) is added after every character,
// spaces included, and each line is shifted back so centred and right-aligned text stays where it was. Put it above any
// Shadow or Outline on the same object, so they copy the spread-out letters.
[RequireComponent(typeof(Text))]
public class UILetterSpacing : BaseMeshEffect {
    [SerializeField] float spacing;

    static readonly List<int> quadChars = new List<int>();

    public float Spacing {
        get { return spacing; }
        set {
            spacing = value;
            if (graphic != null) graphic.SetVerticesDirty();
        }
    }

    public override void ModifyMesh(VertexHelper vh) {
        if (!IsActive() || spacing == 0f) return;
        var text = (Text)graphic;
        string s = text.text;
        if (string.IsNullOrEmpty(s)) return;

        int quads = vh.currentVertCount / 4;
        if (!MapQuadsToCharacters(s, quads)) return;

        IList<UILineInfo> lines = text.cachedTextGenerator.lines;
        if (lines.Count == 0) return;
        float alignShift = AlignShift(text.alignment);

        var vertex = new UIVertex();
        int line = 0;
        for (int q = 0; q < quads; q++) {
            int c = quadChars[q];
            while (line + 1 < lines.Count && lines[line + 1].startCharIdx <= c) line++;
            int start = lines[line].startCharIdx;
            int end = line + 1 < lines.Count ? lines[line + 1].startCharIdx : s.Length;
            float offset = (c - start) * spacing - alignShift * LineLength(s, start, end) * spacing;

            for (int v = q * 4; v < q * 4 + 4; v++) {
                vh.PopulateUIVertex(ref vertex, v);
                vertex.position.x += offset;
                vh.SetUIVertex(vertex, v);
            }
        }
    }

    // Which character each quad draws. Depending on the Unity version, spaces and line breaks may or may not get a quad
    static bool MapQuadsToCharacters(string s, int quads) {
        quadChars.Clear();
        if (quads == s.Length) {
            for (int i = 0; i < s.Length; i++) quadChars.Add(i);
            return true;
        }
        for (int i = 0; i < s.Length; i++) {
            if (s[i] != '\n') quadChars.Add(i);
        }
        if (quadChars.Count == quads) return true;

        quadChars.Clear();
        for (int i = 0; i < s.Length; i++) {
            if (!char.IsWhiteSpace(s[i])) quadChars.Add(i);
        }
        return quadChars.Count == quads;
    }

    // The characters on a line, not counting the break or the spaces it wrapped at
    static int LineLength(string s, int start, int end) {
        while (end > start && char.IsWhiteSpace(s[end - 1])) end--;
        return end - start;
    }

    static float AlignShift(TextAnchor anchor) {
        switch (anchor) {
            case TextAnchor.UpperCenter:
            case TextAnchor.MiddleCenter:
            case TextAnchor.LowerCenter:
                return 0.5f;
            case TextAnchor.UpperRight:
            case TextAnchor.MiddleRight:
            case TextAnchor.LowerRight:
                return 1f;
            default:
                return 0f;
        }
    }
}
