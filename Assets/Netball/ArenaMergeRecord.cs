using UnityEngine;
#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

// Lives on the "Arena (merged)" object in the Play scene: the arena renderers that Netball > Arena > Merge Meshes switched
// off because merged copies of them now draw instead. Unmerge Meshes switches these back on.
public class ArenaMergeRecord : MonoBehaviour {
    public Renderer[] originals = new Renderer[0];
}

#if UNITY_EDITOR
// Netball > Arena > Merge Meshes / Unmerge Meshes.
// The arena's repeated pieces (1,146 seat cards, chairs, lamps, pillars, exit signs, ad boards, the court lines) were one
// draw call each, and a second each for the sun's shadows: over 1,300 draw calls, a lot for a phone. Merge builds one mesh
// per material for each 16 m patch of the arena (the renderer is Forward, so each object is lit by its 4 nearest spot
// lights; a patch keeps that choice local, so the lighting looks the same), saves them in Assets/Netball/Arena, puts them
// under "Arena (merged)" and switches the originals' renderers off. The originals stay in the hierarchy.
// Before moving or editing arena pieces: Unmerge (it deletes the merged copies and switches the originals back on), edit,
// then Merge again.
public static class ArenaMerge {
    const string RootName = "Arena (merged)";
    const string Folder = "Assets/Netball/Arena";
    const float Patch = 16f;
    static readonly string[] Roots = { "GameObject (1)", "Court" };   // the arena, and the court markings

    [MenuItem("Netball/Arena/Merge Meshes")]
    public static string Merge() {
        var scene = EditorSceneManager.GetActiveScene();
        var log = new System.Text.StringBuilder();
        Unmerge();

        var parts = new List<MeshRenderer>();
        foreach (var rootName in Roots) {
            var root = GameObject.Find(rootName);
            if (root == null) continue;
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(false)) {
                var filter = r.GetComponent<MeshFilter>();
                if (!r.enabled || filter == null || filter.sharedMesh == null) continue;
                if (r.GetComponentInParent<Animator>() != null || r.GetComponentInParent<LODGroup>() != null) continue;
                // One material, one submesh: every repeated arena piece is like this, and it keeps the merge simple
                if (r.sharedMaterials.Length != 1 || filter.sharedMesh.subMeshCount != 1 || r.sharedMaterial == null) continue;
                parts.Add(r);
            }
        }

        // Each piece goes to the group for its material, lightmap and patch of floor
        var groups = new Dictionary<(Material, int, int, int), List<(MeshRenderer r, int sub)>>();
        foreach (var r in parts) {
            Vector3 c = r.bounds.center;
            int px = Mathf.FloorToInt(c.x / Patch), pz = Mathf.FloorToInt(c.z / Patch);
            var key = (r.sharedMaterial, r.lightmapIndex, px, pz);
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<(MeshRenderer, int)>();
            list.Add((r, 0));
        }

        Directory.CreateDirectory(Folder);
        var holder = new GameObject(RootName);
        var record = holder.AddComponent<ArenaMergeRecord>();
        var switchedOff = new HashSet<Renderer>();
        int made = 0, mergedParts = 0;
        foreach (var kv in groups.OrderBy(k => k.Key.Item1.name).ThenBy(k => k.Key.Item3).ThenBy(k => k.Key.Item4)) {
            var list = kv.Value;
            // A lone piece stays as it is, unless its renderer is going off anyway for its other materials
            if (list.Count < 2) continue;
            var (material, lightmap, px, pz) = kv.Key;
            int index = 0;
            while (index < list.Count) {
                var combine = new List<CombineInstance>();
                int verts = 0;
                while (index < list.Count) {
                    var (r, sub) = list[index];
                    var mesh = r.GetComponent<MeshFilter>().sharedMesh;
                    if (verts + mesh.vertexCount > 65000 && combine.Count > 0) break;
                    combine.Add(new CombineInstance { mesh = mesh, subMeshIndex = sub, transform = r.transform.localToWorldMatrix, lightmapScaleOffset = r.lightmapScaleOffset });
                    verts += mesh.vertexCount;
                    index++;
                }
                bool lightmapped = lightmap >= 0 && lightmap < 65534;
                var merged = new Mesh { name = "Arena " + material.name + " " + px + "_" + pz + " " + made };
                merged.CombineMeshes(combine.ToArray(), true, true, lightmapped);
                merged.RecalculateBounds();
                AssetDatabase.CreateAsset(merged, Folder + "/" + merged.name + ".asset");

                var go = new GameObject(merged.name);
                go.transform.SetParent(holder.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = merged;
                var mr = go.AddComponent<MeshRenderer>();
                var first = list[0].r;
                mr.sharedMaterial = material;
                mr.shadowCastingMode = first.shadowCastingMode;
                mr.receiveShadows = first.receiveShadows;
                mr.lightProbeUsage = first.lightProbeUsage;
                mr.reflectionProbeUsage = first.reflectionProbeUsage;
                if (lightmapped) {
                    mr.lightmapIndex = lightmap;
                    mr.lightmapScaleOffset = new Vector4(1f, 1f, 0f, 0f);
                }
                made++;
                mergedParts += combine.Count;
            }
            foreach (var (r, sub) in list) switchedOff.Add(r);
        }

        record.originals = switchedOff.ToArray();
        foreach (var r in record.originals) {
            r.enabled = false;
            EditorUtility.SetDirty(r);
        }
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(scene);
        log.AppendLine("merged " + mergedParts + " pieces from " + record.originals.Length + " renderers into " + made + " meshes");
        Debug.Log("[Arena] " + log.ToString().Trim());
        return log.ToString();
    }

    [MenuItem("Netball/Arena/Unmerge Meshes")]
    public static void Unmerge() {
        var holder = GameObject.Find(RootName);
        if (holder == null) return;
        var record = holder.GetComponent<ArenaMergeRecord>();
        if (record != null) {
            foreach (var r in record.originals) {
                if (r == null) continue;
                r.enabled = true;
                EditorUtility.SetDirty(r);
            }
        }
        foreach (var filter in holder.GetComponentsInChildren<MeshFilter>(true)) {
            string path = AssetDatabase.GetAssetPath(filter.sharedMesh);
            if (!string.IsNullOrEmpty(path) && path.StartsWith(Folder)) AssetDatabase.DeleteAsset(path);
        }
        Object.DestroyImmediate(holder);
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        Debug.Log("[Arena] unmerged: the original renderers are back on");
    }
}
#endif
