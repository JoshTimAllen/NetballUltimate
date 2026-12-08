using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;

// The benches beside the court (an object in the Play scene): each team's substitutes sit on the bench at the end they
// defend first, and two bench officials (the scorer and the timekeeper) sit on the middle one. NetballGame builds the people;
// this seats them. The bench people stay animated (BenchPerson: gestures, the ball, cheers for their team), culled while off
// screen. The courtside fans are posed once and baked into merged plain meshes, so the chairs cost a few draw calls and no
// animation. Looks only: the match never reads it.
public class TeamBenches : MonoBehaviour {
    public Transform redBench;       // the bench at the red team's first defending end
    public Transform greenBench;
    public Transform officialsBench;
    public AnimationClip sitFemale;
    public AnimationClip sitMale;
    [Tooltip("Metres from the bench's middle, towards the back, where a sitter's root goes. Negative: towards the court. The clip " +
             "puts the hips about 0.3 m behind the root and the feet at it, so the root goes just past the bench's front edge")]
    public float seatBack = -0.47f;
    [Tooltip("Metres the sitters are lowered on a bench: the clip's seat is a little higher than the benches")]
    public float benchDrop = 0.04f;
    [Tooltip("How far through the sitting clip the pose is taken (0-1)")]
    [Range(0f, 1f)] public float poseAt = 0.3f;
    public const int Subs = 5;           // a netball team names 12: 7 on court, 5 on the bench

    readonly List<Mesh> baked = new List<Mesh>();

    void OnDestroy() {
        if (watched != null) watched.Sfx -= OnSfx;
        Release();
    }

    // Frees the meshes baked for the last match's sitters (their objects go with the match)
    public void Release() {
        foreach (var mesh in baked) if (mesh != null) Destroy(mesh);
        baked.Clear();
    }

    // Where sitter i of count sits on a bench, and which way they face (towards the court)
    public void Spot(Transform bench, int i, int count, out Vector3 position, out Quaternion rotation) {
        Bounds b = BenchBounds(bench);
        bool alongX = b.size.x >= b.size.z;
        float length = alongX ? b.size.x : b.size.z;
        float step = length / count;
        float along = -length * 0.5f + step * (i + 0.5f);
        Vector3 facing = alongX ? new Vector3(0f, 0f, -Mathf.Sign(b.center.z)) : new Vector3(-Mathf.Sign(b.center.x), 0f, 0f);
        position = new Vector3(b.center.x, -benchDrop, b.center.z) + (alongX ? Vector3.right : Vector3.forward) * along - facing * seatBack;
        rotation = Quaternion.LookRotation(facing, Vector3.up);
    }

    static Bounds BenchBounds(Transform bench) {
        var view = bench.GetComponentInChildren<Renderer>();
        return view != null ? view.bounds : new Bounds(bench.position, new Vector3(3.6f, 0.4f, 0.7f));
    }

    // Poses a built body sitting. FreezePosed then bakes it, so it costs only its draw calls from then on
    public void Sit(GameObject model, bool female) {
        var animator = model.GetComponentInChildren<Animator>();
        AnimationClip clip = female ? sitFemale : sitMale;
        if (animator == null || clip == null) return;
        animator.applyRootMotion = false;
        var graph = PlayableGraph.Create("Bench Sit");
        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        var output = AnimationPlayableOutput.Create(graph, "Sit", animator);
        var pose = AnimationClipPlayable.Create(graph, clip);
        pose.SetApplyFootIK(false);
        pose.SetTime(clip.length * poseAt);
        output.SetSourcePlayable(pose);
        graph.Evaluate(0f);
        graph.Destroy();
        animator.enabled = false;
        posed.Add(model);
    }

    // Bakes everyone posed since the last call. Call it a frame after the last Sit: APS2 applies a body's skin and hair
    // colours in its own update, so a body baked straight away comes out in the prefab's colours
    public void FreezePosed() {
        foreach (var model in posed) if (model != null) Freeze(model);
        posed.Clear();
    }

    readonly List<GameObject> posed = new List<GameObject>();

    // ----- The people on the benches, alive -----
    [Tooltip("Assets/Netball/Bench/Bench.controller: sitting, seated claps and cheers, stand-up cheers, and seated gestures")]
    public RuntimeAnimatorController benchController;
    readonly List<BenchPerson> people = new List<BenchPerson>();
    NetballMatch watched;
    int redSeen, greenSeen;
    NetballMatch.Cutscene lastCutscene = NetballMatch.Cutscene.None;
    bool wasFullTime;

    // Seats a built body to stay animated: substitutes cheer for their team, everyone gestures now and then and watches the
    // ball. Each one costs an Animator, culled while off screen. Falls back to a still pose without the controller
    public void Seat(GameObject model, bool female, TeamSide side, bool official, NetballMatch match, int seed) {
        var animator = model.GetComponentInChildren<Animator>();
        if (animator == null || benchController == null) {
            Sit(model, female);
            return;
        }
        animator.runtimeAnimatorController = benchController;
        animator.enabled = true;
        var person = animator.gameObject.GetComponent<BenchPerson>();
        if (person == null) person = animator.gameObject.AddComponent<BenchPerson>();
        person.side = side;
        person.official = official;
        person.female = female;
        person.Setup(match, model.transform.parent != null ? model.transform.parent : model.transform, seed);
        people.RemoveAll(p => p == null);
        people.Add(person);
    }

    // The match whose goals, moments and full time the benches react to
    public void Watch(NetballMatch match, PlayMoments moments) {
        if (watched != null) watched.Sfx -= OnSfx;
        watched = match;
        if (match == null) return;
        redSeen = match.RedScore;
        greenSeen = match.GreenScore;
        match.Sfx += OnSfx;
        if (moments != null) {
            moments.Intercepted += by => { if (by != null) Each(p => { if (p.side == by.side) p.TeamMoment(); }); };
            moments.BlockedBy += side => Each(p => { if (p.side == side) p.TeamMoment(); });
        }
    }

    void OnSfx(NetballSfx sfx) {
        if (sfx != NetballSfx.Goal || watched == null) return;
        // Which team it was, from the score
        TeamSide? scorer = null;
        if (watched.RedScore > redSeen) scorer = TeamSide.Red;
        else if (watched.GreenScore > greenSeen) scorer = TeamSide.Green;
        redSeen = watched.RedScore;
        greenSeen = watched.GreenScore;
        if (scorer == null) return;
        Each(p => { if (p.side == scorer.Value) p.TeamScored(); else p.OtherScored(); });
    }

    void Update() {
        if (watched == null) return;
        if (watched.CurrentCutscene != lastCutscene) {
            lastCutscene = watched.CurrentCutscene;
            if (lastCutscene == NetballMatch.Cutscene.LineUp) Each(p => p.Applaud());
        }
        bool fullTime = watched.CurrentPhase == NetballMatch.Phase.FullTime;
        if (fullTime && !wasFullTime) {
            int red = watched.RedScore, green = watched.GreenScore;
            Each(p => p.FullTime(p.side == TeamSide.Red ? red > green : green > red));
        }
        wasFullTime = fullTime;
    }

    void Each(System.Action<BenchPerson> act) {
        foreach (var p in people) if (p != null) act(p);
    }

    // ----- Courtside chairs -----
    [Tooltip("The courtside chairs, for the fans")]
    public Transform[] chairs = new Transform[0];
    [Range(0f, 1f)] public float chairsFilled = 0.75f;
    [Tooltip("Metres from a chair's middle, towards its back, where a fan's root goes. Negative: towards the court, since the clip sits the hips about 0.3 m behind the root")]
    public float chairBack = -0.28f;
    public const int Fans = 8;             // different spectators built; the chairs share copies of them

    // Where a fan in this chair sits, facing the court
    public Matrix4x4 ChairSpot(Transform chair) {
        var view = chair.GetComponentInChildren<Renderer>();
        Vector3 centre = view != null ? view.bounds.center : chair.position;
        Vector3 facing = Mathf.Abs(centre.z) >= Mathf.Abs(centre.x) * 0.5f ? new Vector3(0f, 0f, -Mathf.Sign(centre.z)) : new Vector3(-Mathf.Sign(centre.x), 0f, 0f);
        var at = new Vector3(centre.x, 0f, centre.z) - facing * chairBack;
        return Matrix4x4.TRS(at, Quaternion.LookRotation(facing, Vector3.up), Vector3.one);
    }

    // Fills most chairs with copies of the fans (already posed and frozen), each fan's parts merged across all their chairs
    // into one mesh, so the whole front row is a handful of draw calls. The fans' own objects are then removed
    public void FillChairs(List<GameObject> fans, int seed, Transform parent) {
        if (fans.Count == 0 || chairs == null) return;
        var rng = new System.Random(seed * 59 + 3);
        var seats = new List<Matrix4x4>[fans.Count];
        for (int f = 0; f < fans.Count; f++) seats[f] = new List<Matrix4x4>();
        int next = rng.Next(fans.Count);
        foreach (var chair in chairs) {
            if (chair == null || rng.NextDouble() >= chairsFilled) continue;
            // Never the same fan as the last chair, so neighbours differ
            next = (next + 1 + rng.Next(fans.Count - 1)) % fans.Count;
            seats[next].Add(ChairSpot(chair));
        }
        var row = new GameObject("Courtside Fans");
        row.transform.SetParent(parent, false);
        row.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        for (int f = 0; f < fans.Count; f++) {
            if (fans[f] == null) continue;
            if (seats[f].Count > 0) Merge(fans[f].transform, seats[f], row.transform);
            Destroy(fans[f]);
        }
    }

    void Merge(Transform fan, List<Matrix4x4> spots, Transform row) {
        Matrix4x4 toFan = fan.worldToLocalMatrix;
        var block = new MaterialPropertyBlock();
        foreach (var part in fan.GetComponentsInChildren<MeshRenderer>()) {
            var filter = part.GetComponent<MeshFilter>();
            if (!part.enabled || filter == null || filter.sharedMesh == null || !filter.sharedMesh.isReadable) continue;
            Mesh source = filter.sharedMesh;
            Matrix4x4 inFan = toFan * part.localToWorldMatrix;
            var materials = part.sharedMaterials;
            for (int sub = 0; sub < source.subMeshCount && sub < materials.Length; sub++) {
                // The colours of this material slot (APS2's skin and hair), else the renderer's own
                part.GetPropertyBlock(block, sub);
                if (block.isEmpty) part.GetPropertyBlock(block);
                var copies = new CombineInstance[spots.Count];
                for (int s = 0; s < spots.Count; s++)
                    copies[s] = new CombineInstance { mesh = source, subMeshIndex = sub, transform = spots[s] * inFan };
                var mesh = new Mesh { name = fan.name + " " + part.name + " " + sub };
                mesh.indexFormat = source.vertexCount * spots.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.CombineMeshes(copies, true, true);
                baked.Add(mesh);
                var go = new GameObject(mesh.name);
                go.transform.SetParent(row, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var view = go.AddComponent<MeshRenderer>();
                view.sharedMaterial = materials[sub];
                if (!block.isEmpty) view.SetPropertyBlock(block);
                view.shadowCastingMode = ShadowCastingMode.Off;
                view.receiveShadows = part.receiveShadows;
                view.lightProbeUsage = LightProbeUsage.Off;
                view.reflectionProbeUsage = ReflectionProbeUsage.Off;
                view.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            }
        }
    }

    // Each skinned mesh becomes a plain mesh in its posed shape, with the same materials and colours
    void Freeze(GameObject model) {
        var block = new MaterialPropertyBlock();
        foreach (var skinned in model.GetComponentsInChildren<SkinnedMeshRenderer>()) {
            if (!skinned.enabled || !skinned.gameObject.activeInHierarchy || skinned.sharedMesh == null) continue;
            var mesh = new Mesh { name = skinned.sharedMesh.name + " (sitting)" };
            skinned.BakeMesh(mesh, true);
            baked.Add(mesh);
            var still = new GameObject(skinned.name + " (sitting)");
            still.transform.SetPositionAndRotation(skinned.transform.position, skinned.transform.rotation);
            still.transform.SetParent(model.transform, true);
            // The baked mesh already carries the body's scale, so the copy undoes the model's
            still.transform.localScale = new Vector3(1f / Mathf.Max(0.0001f, model.transform.lossyScale.x), 1f / Mathf.Max(0.0001f, model.transform.lossyScale.y), 1f / Mathf.Max(0.0001f, model.transform.lossyScale.z));
            still.AddComponent<MeshFilter>().sharedMesh = mesh;
            var view = still.AddComponent<MeshRenderer>();
            view.sharedMaterials = skinned.sharedMaterials;
            // APS2 sets the skin and hair colours per material slot
            skinned.GetPropertyBlock(block);
            if (!block.isEmpty) view.SetPropertyBlock(block);
            for (int m = 0; m < skinned.sharedMaterials.Length; m++) {
                skinned.GetPropertyBlock(block, m);
                if (!block.isEmpty) view.SetPropertyBlock(block, m);
            }
            view.shadowCastingMode = skinned.shadowCastingMode;
            view.receiveShadows = skinned.receiveShadows;
            view.lightProbeUsage = LightProbeUsage.Off;
            view.reflectionProbeUsage = ReflectionProbeUsage.Off;
            view.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            skinned.enabled = false;
        }
    }
}
