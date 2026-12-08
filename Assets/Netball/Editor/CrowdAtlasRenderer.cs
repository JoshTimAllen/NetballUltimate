using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

// Netball > Crowd > Render Atlas (in Play mode): renders the people for the stand crowd (StadiumCrowd) into
// Assets/Netball/Crowd/Crowd Atlas.png. The game's own APS2 bodies in everyday clothes (AthleteLook.DressFan), each posed
// with the animation clips below, seen from the front, cut out and packed into a grid:
//   16 people a row, 128x256 a person (feet at the bottom middle, 1.1 m x 2.2 m), poses one after another, each pose taking
//   People/16 rows: seated, seated cheer, standing cheer frame A, standing cheer frame B.
// The two standing frames are the two most different moments of each person's cheer, so the crowd can flip between them.
// Each pose's outline (the part of a cell anyone fills) goes to Crowd Atlas.json, and is put on the Stadium Crowd in the
// Play scene when Play mode ends. Play mode is needed because APS2 dresses and colours a body in its own updates.
[InitializeOnLoad]
public static class CrowdAtlasRenderer {
    public const int People = 32, Columns = 16, Poses = 4;
    const int CellW = 128, CellH = 256, Super = 2;          // rendered at twice the size, then halved, for clean edges
    const float CardW = 1.1f, CardH = 2.2f;                 // metres a cell covers (StadiumCrowd.cardSize)
    const int Layer = 31;                                   // an unused layer, so only the person is in the picture
    const string AtlasPath = "Assets/Netball/Crowd/Crowd Atlas.png";
    const string CropsPath = "Assets/Netball/Crowd/Crowd Atlas.json";
    const string Pending = "Netball.CrowdAtlas.ApplyCrops";

    const string KI = "Assets/Animations/Kevin Iglesias/Human Animations/Animations/";
    const string MX = "Assets/Animations/Mixamo/";
    // The Mixamo seated clips sit the hips 0.36 m further forward and 0.09 m higher than Kevin Iglesias's (see BenchPerson)
    static readonly Vector3 MixamoSeat = new Vector3(0f, -0.09f, -0.36f);

    // Tops for the crowd: bright and varied, as a crowd looks from across an arena
    static readonly Color[] Tops = {
        new Color(0.85f, 0.15f, 0.15f), new Color(0.15f, 0.35f, 0.85f), new Color(0.95f, 0.8f, 0.1f), new Color(0.1f, 0.6f, 0.25f),
        new Color(0.95f, 0.95f, 0.95f), new Color(0.15f, 0.15f, 0.18f), new Color(0.95f, 0.5f, 0.1f), new Color(0.55f, 0.2f, 0.7f),
        new Color(0.2f, 0.75f, 0.85f), new Color(0.95f, 0.45f, 0.6f), new Color(0.5f, 0.5f, 0.55f), new Color(0.6f, 0.85f, 0.2f),
        new Color(0.1f, 0.15f, 0.45f), new Color(0.75f, 0.1f, 0.35f), new Color(0.95f, 0.9f, 0.6f), new Color(0.3f, 0.55f, 0.45f),
    };

    static CrowdAtlasRenderer() {
        // Back in Edit mode after a render (a newer outline file than the last one applied): put the outlines on the crowd
        EditorApplication.playModeStateChanged += state => {
            if (state != PlayModeStateChange.EnteredEditMode || !File.Exists(CropsPath)) return;
            string stamp = File.GetLastWriteTimeUtc(CropsPath).Ticks.ToString();
            if (EditorPrefs.GetString(Pending, "") == stamp) return;
            ApplyCrops();
        };
    }

    [MenuItem("Netball/Crowd/Render Atlas (Play mode)")]
    public static void Render() {
        if (!EditorApplication.isPlaying) {
            Debug.LogWarning("[Crowd] Enter Play mode first: APS2 dresses the people in its own updates.");
            return;
        }
        var job = Run();
        EditorApplication.CallbackFunction step = null;
        step = () => {
            bool more;
            try { more = EditorApplication.isPlaying && job.MoveNext(); }
            catch (System.Exception e) { Debug.LogException(e); more = false; }
            if (!more) EditorApplication.update -= step;
        };
        EditorApplication.update += step;
    }

    [MenuItem("Netball/Crowd/Apply Atlas Outlines")]
    public static void ApplyCrops() {
        if (!File.Exists(CropsPath)) return;
        var crops = JsonUtility.FromJson<Crops>(File.ReadAllText(CropsPath));
        var crowd = Object.FindAnyObjectByType<StadiumCrowd>();
        if (crowd == null || crops == null || crops.rects == null || EditorApplication.isPlayingOrWillChangePlaymode) return;
        Undo.RecordObject(crowd, "Crowd atlas outlines");
        crowd.people = People;
        crowd.columns = Columns;
        crowd.rows = Poses * ((People + Columns - 1) / Columns);
        crowd.crops = crops.rects;
        EditorUtility.SetDirty(crowd);
        EditorSceneManager.MarkSceneDirty(crowd.gameObject.scene);
        EditorSceneManager.SaveScene(crowd.gameObject.scene);
        EditorPrefs.SetString(Pending, File.GetLastWriteTimeUtc(CropsPath).Ticks.ToString());
        Debug.Log("[Crowd] outlines applied to " + crowd.name + " in " + crowd.gameObject.scene.path);
    }

    [System.Serializable]
    class Crops { public Rect[] rects; }

    static AnimationClip Clip(string path, string name = null) {
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
            if (o is AnimationClip c && !c.name.StartsWith("__") && (name == null || c.name == name)) return c;
        Debug.LogWarning("[Crowd] missing clip " + path + (name != null ? " / " + name : ""));
        return null;
    }

    static IEnumerator Run() {
        var female = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Netball/AthleteFemale.prefab");
        var male = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Netball/AthleteMale.prefab");
        AnimationClip sitF = Clip(KI + "Female/Misc/Sit/HumanF@SitMedium01 - Loop.fbx"), sitM = Clip(KI + "Male/Misc/Sit/HumanM@SitMedium01 - Loop.fbx");
        AnimationClip sitCheer = Clip(MX + "Sitting/Cheering While Sitting.fbx");
        AnimationClip[] cheers = {
            Clip(MX + "Cheer/Standing Cheering.fbx", "Standing Cheering Loop"),
            Clip(MX + "Cheer/Standing Clap.fbx", "Standing Clap Loop"),
            Clip(MX + "Cheer/Standing Clap 2.fbx", "Standing Clap 2 Loop"),
            null,   // Kevin Iglesias Cheer01, by body
            null,   // Cheer02
        };

        // Build and dress everyone, then give APS2 a few frames to apply their colours
        var rng = new System.Random(2611);
        var bodies = new List<GameObject>();
        var isFemale = new List<bool>();
        for (int i = 0; i < People; i++) {
            bool f = (i % 2 == 0) != (i / 8 % 2 == 1);
            var go = Object.Instantiate(f ? female : male, new Vector3(300f + i * 4f, -60f, 300f), Quaternion.identity);
            go.name = "Crowd Person " + i;
            var body = go.GetComponentInChildren<AdvancedPeopleSystem.CharacterCustomization>();
            Color shirt = Tops[i % Tops.Length];
            if (i >= Tops.Length) shirt = Color.Lerp(shirt, i % 3 == 0 ? Color.white : Color.black, 0.18f);
            if (body != null) AthleteLook.DressFan(body, f ? 1 : 0, rng, shirt, false);
            bodies.Add(go);
            isFemale.Add(f);
        }
        for (int k = 0; k < 4; k++) yield return null;

        var camGo = new GameObject("Crowd Atlas Camera");
        var cam = camGo.AddComponent<Camera>();
        cam.orthographic = true;
        cam.orthographicSize = CardH * 0.5f;
        cam.aspect = CardW / CardH;
        cam.cullingMask = 1 << Layer;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 20f;
        cam.enabled = false;
        // sRGB, so the pixels read back are the colours the PNG should hold
        // A light from the camera's side, so faces aren't left in the arena's shadow
        var lightGo = new GameObject("Crowd Atlas Light");
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 0.9f;
        light.shadows = LightShadows.None;
        lightGo.transform.rotation = Quaternion.LookRotation(new Vector3(0.25f, -0.45f, -1f));
        var rt = new RenderTexture(CellW * Super, CellH * Super, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        cam.targetTexture = rt;
        var read = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);

        int poseRows = (People + Columns - 1) / Columns;
        int width = Columns * CellW, height = Poses * poseRows * CellH;
        var atlas = new Color[width * height];
        // Each pose's outline in cell pixels: left, right (exclusive) and top (exclusive); the feet are always at the bottom
        var left = new int[Poses]; var right = new int[Poses]; var top = new int[Poses];
        for (int p = 0; p < Poses; p++) left[p] = CellW;

        for (int i = 0; i < People; i++) {
            var go = bodies[i];
            var animator = go.GetComponentInChildren<Animator>();
            if (animator == null) continue;
            animator.applyRootMotion = false;
            bool f = isFemale[i];
            AnimationClip cheer = cheers[i % cheers.Length];
            if (i % cheers.Length == 3) cheer = Clip(KI + (f ? "Female/Social/Emotions/HumanF@Cheer01.fbx" : "Male/Social/Emotions/HumanM@Cheer01.fbx"));
            if (i % cheers.Length == 4) cheer = Clip(KI + (f ? "Female/Social/Emotions/HumanF@Cheer02.fbx" : "Male/Social/Emotions/HumanM@Cheer02.fbx"));
            FindFrames(animator, cheer, out float a, out float b);
            float sitCheerAt = HighestHands(animator, sitCheer);

            for (int pose = 0; pose < Poses; pose++) {
                AnimationClip clip; float t; Vector3 shift = Vector3.zero; bool ground = false;
                switch (pose) {
                    case 0: clip = f ? sitF : sitM; t = clip != null ? clip.length * 0.3f : 0f; break;
                    case 1: clip = sitCheer; t = sitCheerAt; shift = MixamoSeat; break;
                    case 2: clip = cheer; t = a; ground = true; break;
                    default: clip = cheer; t = b; ground = true; break;
                }
                if (clip == null) continue;
                Pose(animator, clip, t);
                var parts = Bake(go, Layer, shift, ground);
                Vector3 root = go.transform.position;
                cam.transform.SetPositionAndRotation(root + new Vector3(0f, CardH * 0.5f, 6f), Quaternion.LookRotation(Vector3.back));
                Color[] black = Shoot(cam, rt, read, Color.black), white = Shoot(cam, rt, read, Color.white);
                // Gone at once: the next pose is shot in this same frame
                foreach (var part in parts) { Object.DestroyImmediate(part.GetComponent<MeshFilter>().sharedMesh); Object.DestroyImmediate(part); }

                int cx = (i % Columns) * CellW;
                int cy = height - ((i / Columns) + pose * poseRows + 1) * CellH;   // rows count down from the top
                for (int y = 0; y < CellH; y++) {
                    for (int x = 0; x < CellW; x++) {
                        // Alpha from the black and white shots; colour un-premultiplied; 2x2 box filtered
                        float sa = 0f; Color sc = Color.clear;
                        for (int dy = 0; dy < Super; dy++)
                            for (int dx = 0; dx < Super; dx++) {
                                int k = (y * Super + dy) * rt.width + x * Super + dx;
                                Color bk = black[k], wh = white[k];
                                float al = Mathf.Clamp01(1f - ((wh.r - bk.r) + (wh.g - bk.g) + (wh.b - bk.b)) / 3f);
                                sa += al;
                                sc += new Color(bk.r, bk.g, bk.b, 0f);   // black shot = colour x alpha
                            }
                        float alpha = sa / (Super * Super);
                        Color c = alpha > 0.004f ? new Color(sc.r / sa, sc.g / sa, sc.b / sa, alpha) : Color.clear;
                        atlas[(cy + y) * width + cx + x] = c;
                        if (alpha > 0.5f) {
                            left[pose] = Mathf.Min(left[pose], x);
                            right[pose] = Mathf.Max(right[pose], x + 1);
                            top[pose] = Mathf.Max(top[pose], y + 1);
                        }
                    }
                }
            }
            yield return null;
        }

        Dilate(atlas, width, height, 6);
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
        tex.SetPixels(atlas);
        tex.Apply();
        File.WriteAllBytes(AtlasPath, tex.EncodeToPNG());
        Object.Destroy(tex);

        // Each pose's outline as a share of a cell, with a pixel to spare, the feet always at the bottom
        var rects = new Rect[Poses];
        for (int p = 0; p < Poses; p++) {
            float x0 = Mathf.Max(0, left[p] - 1), x1 = Mathf.Min(CellW, right[p] + 1), y1 = Mathf.Min(CellH, top[p] + 1);
            rects[p] = new Rect(x0 / CellW, 0f, (x1 - x0) / CellW, y1 / CellH);
        }
        File.WriteAllText(CropsPath, JsonUtility.ToJson(new Crops { rects = rects }, true));

        foreach (var go in bodies) Object.Destroy(go);
        Object.Destroy(camGo);
        Object.Destroy(lightGo);
        rt.Release();
        Object.Destroy(read);
        AssetDatabase.ImportAsset(AtlasPath, ImportAssetOptions.ForceUpdate);
        Debug.Log("[Crowd] atlas rendered: " + People + " people x " + Poses + " poses, " + width + "x" + height + ". Outlines: " + string.Join(" ", System.Array.ConvertAll(rects, x => x.ToString("F3"))) + ". They go on the Stadium Crowd when Play mode ends.");
    }

    static void Pose(Animator animator, AnimationClip clip, float t) {
        var graph = PlayableGraph.Create("Crowd Atlas");
        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        var output = AnimationPlayableOutput.Create(graph, "Pose", animator);
        var play = AnimationClipPlayable.Create(graph, clip);
        play.SetApplyFootIK(false);
        play.SetTime(t);
        output.SetSourcePlayable(play);
        graph.Evaluate(0f);
        graph.Destroy();
    }

    // The two most different moments of a cheer: hands highest, and the moment the hands are furthest from there
    static void FindFrames(Animator animator, AnimationClip clip, out float a, out float b) {
        a = b = 0f;
        if (clip == null) return;
        Transform lh = animator.GetBoneTransform(HumanBodyBones.LeftHand), rh = animator.GetBoneTransform(HumanBodyBones.RightHand);
        Transform root = animator.transform;
        const int N = 30;
        var l = new Vector3[N]; var r = new Vector3[N];
        float best = float.MinValue;
        for (int i = 0; i < N; i++) {
            Pose(animator, clip, clip.length * i / N);
            l[i] = root.InverseTransformPoint(lh.position);
            r[i] = root.InverseTransformPoint(rh.position);
            float h = l[i].y + r[i].y;
            if (h > best) { best = h; a = clip.length * i / N; }
        }
        int ai = Mathf.RoundToInt(a / clip.length * N) % N;
        float far = -1f;
        for (int i = 0; i < N; i++) {
            float d = (l[i] - l[ai]).magnitude + (r[i] - r[ai]).magnitude;
            if (d > far) { far = d; b = clip.length * i / N; }
        }
    }

    static float HighestHands(Animator animator, AnimationClip clip) {
        if (clip == null) return 0f;
        Transform lh = animator.GetBoneTransform(HumanBodyBones.LeftHand), rh = animator.GetBoneTransform(HumanBodyBones.RightHand);
        float best = float.MinValue, at = 0f;
        for (int i = 0; i < 30; i++) {
            float t = clip.length * i / 30f;
            Pose(animator, clip, t);
            float h = lh.position.y + rh.position.y;
            if (h > best) { best = h; at = t; }
        }
        return at;
    }

    // The posed body's skinned meshes as plain meshes on the picture layer, with the body's colours. ground: lifted or
    // lowered so the lowest point is on the floor (a standing pose); otherwise moved by shift (seated, in the body's axes)
    static List<GameObject> Bake(GameObject go, int layer, Vector3 shift, bool ground) {
        var made = new List<GameObject>();
        var block = new MaterialPropertyBlock();
        float lowest = float.MaxValue;
        foreach (var skin in go.GetComponentsInChildren<SkinnedMeshRenderer>()) {
            if (!skin.enabled || !skin.gameObject.activeInHierarchy || skin.sharedMesh == null) continue;
            var mesh = new Mesh();
            skin.BakeMesh(mesh, true);
            var part = new GameObject("Crowd Part");
            part.layer = layer;
            part.transform.SetPositionAndRotation(skin.transform.position, skin.transform.rotation);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var view = part.AddComponent<MeshRenderer>();
            view.sharedMaterials = skin.sharedMaterials;
            skin.GetPropertyBlock(block);
            if (!block.isEmpty) view.SetPropertyBlock(block);
            for (int m = 0; m < skin.sharedMaterials.Length; m++) {
                skin.GetPropertyBlock(block, m);
                if (!block.isEmpty) view.SetPropertyBlock(block, m);
            }
            view.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            foreach (var v in mesh.vertices) lowest = Mathf.Min(lowest, part.transform.TransformPoint(v).y);
            made.Add(part);
        }
        Vector3 move = go.transform.rotation * shift;
        if (ground && lowest < float.MaxValue) move = new Vector3(0f, go.transform.position.y - lowest, 0f);
        foreach (var part in made) part.transform.position += move;
        return made;
    }

    static Color[] Shoot(Camera cam, RenderTexture rt, Texture2D read, Color background) {
        cam.backgroundColor = new Color(background.r, background.g, background.b, 0f);
        cam.Render();
        var was = RenderTexture.active;
        RenderTexture.active = rt;
        read.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        read.Apply();
        RenderTexture.active = was;
        return read.GetPixels();
    }

    // Spreads the edge colours into the see-through pixels around them (alpha stays 0), so mipmaps and filtering don't
    // bring a dark fringe in
    static void Dilate(Color[] px, int w, int h, int passes) {
        var filled = new bool[px.Length];
        for (int i = 0; i < px.Length; i++) filled[i] = px[i].a > 0.004f;
        for (int pass = 0; pass < passes; pass++) {
            var next = (bool[])filled.Clone();
            for (int y = 0; y < h; y++) {
                for (int x = 0; x < w; x++) {
                    int i = y * w + x;
                    if (filled[i]) continue;
                    Color sum = Color.clear; int n = 0;
                    if (x > 0 && filled[i - 1]) { sum += px[i - 1]; n++; }
                    if (x < w - 1 && filled[i + 1]) { sum += px[i + 1]; n++; }
                    if (y > 0 && filled[i - w]) { sum += px[i - w]; n++; }
                    if (y < h - 1 && filled[i + w]) { sum += px[i + w]; n++; }
                    if (n == 0) continue;
                    px[i] = new Color(sum.r / n, sum.g / n, sum.b / n, 0f);
                    next[i] = true;
                }
            }
            filled = next;
        }
    }
}
