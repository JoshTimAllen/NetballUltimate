using System;

// How an athlete looks: the body (male or female model, chosen once at creation), skin tone, hair and beard. Skin, hair and
// beard are free to change. The kit, headband, boots and other worn things are items (Items.cs).
// The bodies are Advanced People System 2 characters (AthleteMale / AthleteFemale prefabs), so hair and beard styles are the
// indices of the presets in APS2's MaleSettings and FemaleSettings. Add a preset there and raise the count here.
public static class AthleteAppearance {
    public const int Bodies = 2;     // 0 male, 1 female
    public const int SkinTones = 6;

    public static readonly string[] BodyNames = { "MALE", "FEMALE" };

    // Hair presets in MaleSettings and FemaleSettings. A style of HairPresets(body) means no hair.
    static readonly int[] HairPresetCount = { 16, 15 };
    // Beard presets. Only the male body has them. A beard of 0 means none, otherwise preset beard - 1.
    static readonly int[] BeardPresetCount = { 10, 0 };

    public static int HairPresets(int body) { return HairPresetCount[ClampBody(body)]; }
    public static int HairStyles(int body) { return HairPresets(body) + 1; }
    public static int Beards(int body) { return BeardPresetCount[ClampBody(body)] + 1; }

    public static string HairStyleName(int body, int style) {
        style = ClampHairStyle(body, style);
        return style >= HairPresets(body) ? "NONE" : "STYLE " + (style + 1);
    }

    public static string BeardName(int body, int beard) {
        beard = ClampBeard(body, beard);
        return beard == 0 ? "NONE" : "STYLE " + beard;
    }

    // The APS2 preset index for a style, or -1 for none
    public static int HairPreset(int body, int style) {
        style = ClampHairStyle(body, style);
        return style >= HairPresets(body) ? -1 : style;
    }

    public static int BeardPreset(int body, int beard) {
        return ClampBeard(body, beard) - 1;
    }

    public static readonly string[] HairColourNames = { "BLACK", "DARK BROWN", "BROWN", "AUBURN", "BLONDE", "GREY", "RED" };
    public static int HairColours { get { return HairColourNames.Length; } }
    static readonly float[,] Hair = {
        { 0.06f, 0.05f, 0.05f },
        { 0.20f, 0.12f, 0.07f },
        { 0.38f, 0.24f, 0.13f },
        { 0.55f, 0.22f, 0.10f },
        { 0.88f, 0.74f, 0.42f },
        { 0.70f, 0.70f, 0.70f },
        { 0.80f, 0.30f, 0.12f },
    };

    // Skin tones from fairest to deepest, as RGB 0 to 1
    static readonly float[,] Skin = {
        { 0.96f, 0.84f, 0.72f },
        { 0.90f, 0.74f, 0.60f },
        { 0.78f, 0.58f, 0.42f },
        { 0.62f, 0.42f, 0.28f },
        { 0.45f, 0.28f, 0.18f },
        { 0.28f, 0.17f, 0.11f },
    };

    public static int ClampBody(int body) {
        return Math.Max(0, Math.Min(Bodies - 1, body));
    }

    public static int ClampSkin(int tone) {
        return Math.Max(0, Math.Min(SkinTones - 1, tone));
    }

    public static int ClampHairStyle(int body, int style) {
        return Math.Max(0, Math.Min(HairStyles(body) - 1, style));
    }

    public static int ClampBeard(int body, int beard) {
        return Math.Max(0, Math.Min(Beards(body) - 1, beard));
    }

    public static int ClampHairColour(int colour) {
        return Math.Max(0, Math.Min(HairColours - 1, colour));
    }

    public static float HairR(int c) { return Hair[ClampHairColour(c), 0]; }
    public static float HairG(int c) { return Hair[ClampHairColour(c), 1]; }
    public static float HairB(int c) { return Hair[ClampHairColour(c), 2]; }

    public static float SkinR(int tone) { return Skin[ClampSkin(tone), 0]; }
    public static float SkinG(int tone) { return Skin[ClampSkin(tone), 1]; }
    public static float SkinB(int tone) { return Skin[ClampSkin(tone), 2]; }
}
