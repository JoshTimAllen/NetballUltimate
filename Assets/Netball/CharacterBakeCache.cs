using System.Collections.Generic;
using AdvancedPeopleSystem;
using UnityEngine;

// Baked athletes, kept for as long as the app runs. APS2 can combine a dressed character's parts into one mesh (BakeCharacter),
// which draws and animates far cheaper than the many parts, but the combining costs time. The first athlete with a look is baked
// and its mesh and materials are kept here. Every later athlete with that look, in this match or after a restart or the next
// match, takes the kept mesh (APS2's own pre-built path) and skips the bake. The kept meshes live in memory only: nothing is saved.
public static class CharacterBakeCache {
    static readonly Dictionary<string, CharacterPreBuilt> baked = new Dictionary<string, CharacterPreBuilt>();

    public static int Stored { get { return baked.Count; } }
    // Bakes done and kept meshes reused since the app started (the loading screen and the log read these)
    public static int Baked { get; private set; }
    public static int Reused { get; private set; }

    // Dresses body in the kept bake for key. False when there isn't one yet, and the body is left as it was.
    public static bool TryUse(CharacterCustomization body, string key) {
        CharacterPreBuilt kept;
        if (!baked.TryGetValue(key, out kept) || kept == null || kept.settings != body.Settings) return false;
        if (kept.preBuiltDatas.Count == 0 || kept.preBuiltDatas[0].meshes.Count == 0 || kept.preBuiltDatas[0].meshes[0] == null) return false;
        body.combinedCharacter = kept;
        body.BakeCharacter(true);
        if (!body.IsBaked()) return false;
        Reused++;
        return true;
    }

    // Bakes the body as it is dressed now and keeps the result under key. The blend shapes (the cloth loft) are baked in,
    // so the body can't be re-dressed afterwards.
    public static void Store(CharacterCustomization body, string key) {
        body.BakeCharacter(false, true);
        if (!body.IsBaked()) {
            Debug.LogWarning("[Bake] the character didn't bake: " + key);
            return;
        }
        var part = body.GetCharacterPart("Combined");
        if (part == null || part.skinnedMesh.Count == 0) return;

        var data = new PreBuiltData();
        foreach (var renderer in part.skinnedMesh) {
            // The combiner makes these renderers check their bounds every frame. A baked mesh keeps its own bounds
            renderer.updateWhenOffscreen = false;
            if (renderer.sharedMesh != null) renderer.sharedMesh.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            data.meshes.Add(renderer.sharedMesh);
        }
        data.materials.AddRange(part.skinnedMesh[0].sharedMaterials);

        var kept = ScriptableObject.CreateInstance<CharacterPreBuilt>();
        kept.hideFlags = HideFlags.DontUnloadUnusedAsset;
        kept.name = "Baked " + key;
        kept.settings = body.Settings;
        kept.preBuiltDatas.Add(data);
        baked[key] = kept;
        Baked++;
    }
}
