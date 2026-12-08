using System.Collections.Generic;
using UnityEngine;

// The position letters every netball player wears, on the chest and on the back. Just the letters, white with a dark
// edge so they read on any kit, no patch behind them. They are printed on the shirt: a small mesh laid on the shirt's own
// surface (found with rays in the body's bind pose) and skinned to the same bones, so the letters bend and move with the
// cloth. A body whose mesh can't be read gets a small curved panel fixed to the chest bone instead. The letters come from one texture (Resources/Bibs/Bibs.png, eight cells in a row, GS to GK, see-through
// round the letters), picked by the mesh's UVs. Every athlete shares one material (Resources/Bibs/Bib.mat, Lit with alpha
// clipping, kept as an asset so builds keep its shader variant) and nothing is drawn on a canvas.
public static class PositionBib {
    const int Cells = 8;                 // cells in the texture, the last one spare
    const float Width = 0.23f, Height = 0.2f;   // panel size in metres on a 1.78 m athlete
    const float Bend = 0.2f;             // radius the panel curves round the torso with

    // From the chest bone to the front and back of the shirt, and up, on a 1.78 m athlete in the build pose, and the tilt
    // (degrees, top out) that lays each panel on the shirt. Tuned by eye from close-up renders of both bodies. Low enough
    // to leave the country name across the upper back, and the crest on the chest, showing
    static readonly Vector3 MaleFront = new Vector3(0f, -0.04f, 0.185f), MaleBack = new Vector3(0f, -0.05f, -0.165f);
    static readonly Vector3 FemaleFront = new Vector3(0f, -0.07f, 0.2f), FemaleBack = new Vector3(0f, -0.05f, -0.115f);
    const float MaleFrontTilt = -10f, FemaleFrontTilt = 0f, BackTilt = 0f;

    static Material material;
    static readonly Dictionary<int, Mesh> meshes = new Dictionary<int, Mesh>();

    // Puts the role's bib on an athlete whose body model has a humanoid animator. root is the athlete (its forward is the
    // body's front); scale the body model's scale. Does nothing for a body with no chest bone.
    public static void Wear(Transform root, Animator animator, PlayerRole role, bool female, float scale) {
        if (animator == null || !animator.isHuman) return;
        Transform chest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
        if (chest == null) chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        if (chest == null) return;
        Material shared = Material();
        if (shared == null) return;
        // Printed on the shirt: the letters are laid on the shirt's own surface and skinned to the same bones, so they bend
        // and move with the cloth. A body whose shirt can't be read gets the old panels on the chest bone
        if (Printed(root, chest, role, female, scale, shared)) return;
        Panel(root, chest, role, (female ? FemaleFront : MaleFront) * scale, female ? FemaleFrontTilt : MaleFrontTilt, false, scale, shared);
        Panel(root, chest, role, (female ? FemaleBack : MaleBack) * scale, BackTilt, true, scale, shared);
    }

    // ----- Printed on the shirt -----
    const int GridX = 12, GridY = 8;      // the letters' grid: enough to follow the curve of the torso
    const float Lift = 0.004f;           // metres off the shirt, so the shirt doesn't show through

    // Finds the body's skinned mesh and its shirt, casts a grid of rays at the chest and at the back in the mesh's bind
    // pose (the pose its vertices are stored in, whatever the animation is doing), and builds one small skinned mesh from
    // the hits, each point weighted to the bones like the shirt under it
    static bool Printed(Transform root, Transform chest, PlayerRole role, bool female, float scale, Material shared) {
        SkinnedMeshRenderer body = null;
        int chestIndex = -1;
        foreach (var s in root.GetComponentsInChildren<SkinnedMeshRenderer>()) {
            if (!s.enabled || !s.gameObject.activeInHierarchy || s.sharedMesh == null || !s.sharedMesh.isReadable) continue;
            int i = System.Array.IndexOf(s.bones, chest);
            if (i < 0) continue;
            if (body == null || s.sharedMesh.vertexCount > body.sharedMesh.vertexCount) { body = s; chestIndex = i; }
        }
        if (body == null) return false;
        Mesh source = body.sharedMesh;
        // Athletes sharing a baked body share its letters
        var key = (source, (int)role, Mathf.RoundToInt(scale * 1000f), female);
        if (printed.TryGetValue(key, out Mesh made) && made != null) {
            Attach(made, body, shared);
            return true;
        }
        Matrix4x4[] binds = source.bindposes;
        if (chestIndex >= binds.Length) return false;
        Vector3[] vertices = source.vertices;
        BoneWeight[] weights = source.boneWeights;
        if (weights.Length != vertices.Length) return false;

        // Everything in the renderer's space (the mesh's own), with the body's axes and sizes brought into it
        Transform space = body.transform;
        Vector3 chestAt = binds[chestIndex].inverse.MultiplyPoint3x4(Vector3.zero);
        Vector3 forward = space.InverseTransformDirection(root.forward).normalized;
        Vector3 up = space.InverseTransformDirection(root.up).normalized;
        Vector3 right = Vector3.Cross(up, forward).normalized;
        float toLocal = space.InverseTransformVector(root.up).magnitude;   // metres to mesh units

        // The shirt: of the mesh's parts, the one the rays at the chest hit most
        int[][] parts = new int[source.subMeshCount][];
        for (int sub = 0; sub < parts.Length; sub++) parts[sub] = source.GetTriangles(sub);
        int shirt = ShirtPart(parts, vertices, chestAt, forward, up, right, toLocal * scale);
        if (shirt < 0) return false;

        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var boneWeights = new List<BoneWeight>();
        var triangles = new List<int>();
        float u0 = (float)(int)role / Cells, u1 = ((int)role + 1f) / Cells;
        for (int side = 0; side < 2; side++) {
            bool back = side == 1;
            Vector3 facing = back ? -forward : forward;
            float drop = (back ? (female ? FemaleBack.y : MaleBack.y) : (female ? FemaleFront.y : MaleFront.y)) * scale * toLocal;
            Vector3 centre = chestAt + up * drop;
            float w = Width * scale * toLocal, h = Height * scale * toLocal;
            int first = points.Count;
            var hit = new bool[(GridX + 1) * (GridY + 1)];
            for (int y = 0; y <= GridY; y++) {
                for (int x = 0; x <= GridX; x++) {
                    float tx = (float)x / GridX, ty = (float)y / GridY;
                    Vector3 from = centre + right * ((tx - 0.5f) * w) + up * ((ty - 0.5f) * h) + facing * (0.6f * toLocal * scale);
                    bool ok = Cast(parts[shirt], vertices, from, -facing, out Vector3 at, out Vector3 normal, out int a, out int b, out int c, out Vector3 bary);
                    hit[y * (GridX + 1) + x] = ok;
                    points.Add(ok ? at + normal * (Lift * toLocal) : from);
                    normals.Add(ok ? normal : facing);
                    // Seen from the front the body's right is on the left; from behind it is on the right
                    uvs.Add(new Vector2(back ? Mathf.Lerp(u0, u1, tx) : Mathf.Lerp(u1, u0, tx), ty));
                    boneWeights.Add(ok ? Blend(weights[a], weights[b], weights[c], bary) : new BoneWeight { boneIndex0 = chestIndex, weight0 = 1f });
                }
            }
            for (int y = 0; y < GridY; y++) {
                for (int x = 0; x < GridX; x++) {
                    int i00 = y * (GridX + 1) + x, i10 = i00 + 1, i01 = i00 + GridX + 1, i11 = i01 + 1;
                    if (!hit[i00] || !hit[i10] || !hit[i01] || !hit[i11]) continue;
                    int p00 = first + i00, p10 = first + i10, p01 = first + i01, p11 = first + i11;
                    // Wound to face out of the shirt
                    bool flip = Vector3.Dot(Vector3.Cross(points[p10] - points[p00], points[p11] - points[p00]), facing) < 0f;
                    if (!flip) triangles.AddRange(new[] { p00, p10, p11, p00, p11, p01 });
                    else triangles.AddRange(new[] { p00, p11, p10, p00, p01, p11 });
                }
            }
        }
        if (triangles.Count == 0) return false;

        var mesh = new Mesh { name = "Bib " + role };
        mesh.SetVertices(points);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.boneWeights = boneWeights.ToArray();
        mesh.bindposes = binds;
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        foreach (var gone in new List<(Mesh, int, int, bool)>(printed.Keys)) if (printed[gone] == null || gone.Item1 == null) printed.Remove(gone);
        printed[key] = mesh;
        Attach(mesh, body, shared);
        return true;
    }

    static readonly Dictionary<(Mesh, int, int, bool), Mesh> printed = new Dictionary<(Mesh, int, int, bool), Mesh>();

    static void Attach(Mesh mesh, SkinnedMeshRenderer body, Material shared) {
        Transform space = body.transform;
        var go = new GameObject("Bib (printed)");
        go.transform.SetParent(space.parent, false);
        go.transform.localPosition = space.localPosition;
        go.transform.localRotation = space.localRotation;
        go.transform.localScale = space.localScale;
        var skin = go.AddComponent<SkinnedMeshRenderer>();
        skin.sharedMesh = mesh;
        skin.bones = body.bones;
        skin.rootBone = body.rootBone;
        skin.localBounds = body.localBounds;
        skin.sharedMaterial = shared;
        skin.quality = SkinQuality.Auto;
        skin.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        skin.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        skin.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
    }

    static int ShirtPart(int[][] parts, Vector3[] vertices, Vector3 chestAt, Vector3 forward, Vector3 up, Vector3 right, float metre) {
        var votes = new int[parts.Length];
        for (int side = 0; side < 2; side++) {
            Vector3 facing = side == 0 ? forward : -forward;
            for (int i = -1; i <= 1; i++) {
                Vector3 from = chestAt + right * (i * 0.06f * metre) + up * (-0.05f * metre) + facing * (0.6f * metre);
                int best = -1;
                float nearest = float.MaxValue;
                for (int sub = 0; sub < parts.Length; sub++) {
                    if (Cast(parts[sub], vertices, from, -facing, out Vector3 at, out _, out _, out _, out _, out _)) {
                        float d = (at - from).sqrMagnitude;
                        if (d < nearest) { nearest = d; best = sub; }
                    }
                }
                if (best >= 0) votes[best]++;
            }
        }
        int pick = -1;
        for (int sub = 0; sub < votes.Length; sub++) if (votes[sub] > 0 && (pick < 0 || votes[sub] > votes[pick])) pick = sub;
        return pick;
    }

    // The nearest triangle of these hit by a ray, both sides counted
    static bool Cast(int[] tris, Vector3[] v, Vector3 from, Vector3 dir, out Vector3 at, out Vector3 normal, out int ia, out int ib, out int ic, out Vector3 bary) {
        float best = float.MaxValue;
        at = normal = bary = Vector3.zero;
        ia = ib = ic = 0;
        for (int t = 0; t < tris.Length; t += 3) {
            Vector3 a = v[tris[t]], b = v[tris[t + 1]], c = v[tris[t + 2]];
            Vector3 e1 = b - a, e2 = c - a;
            Vector3 p = Vector3.Cross(dir, e2);
            float det = Vector3.Dot(e1, p);
            if (Mathf.Abs(det) < 1e-9f) continue;
            float inv = 1f / det;
            Vector3 s = from - a;
            float u = Vector3.Dot(s, p) * inv;
            if (u < 0f || u > 1f) continue;
            Vector3 q = Vector3.Cross(s, e1);
            float w = Vector3.Dot(dir, q) * inv;
            if (w < 0f || u + w > 1f) continue;
            float d = Vector3.Dot(e2, q) * inv;
            if (d <= 0f || d >= best) continue;
            best = d;
            at = from + dir * d;
            normal = Vector3.Cross(e1, e2).normalized;
            if (Vector3.Dot(normal, dir) > 0f) normal = -normal;
            ia = tris[t]; ib = tris[t + 1]; ic = tris[t + 2];
            bary = new Vector3(1f - u - w, u, w);
        }
        return best < float.MaxValue;
    }

    // The three corners' bone weights mixed by where the point is between them, kept to the four strongest bones
    static BoneWeight Blend(BoneWeight a, BoneWeight b, BoneWeight c, Vector3 k) {
        var sum = new Dictionary<int, float>();
        void Add(BoneWeight w, float s) {
            Put(sum, w.boneIndex0, w.weight0 * s); Put(sum, w.boneIndex1, w.weight1 * s);
            Put(sum, w.boneIndex2, w.weight2 * s); Put(sum, w.boneIndex3, w.weight3 * s);
        }
        Add(a, k.x); Add(b, k.y); Add(c, k.z);
        var top = new List<KeyValuePair<int, float>>(sum);
        top.Sort((x, y) => y.Value.CompareTo(x.Value));
        var bw = new BoneWeight();
        float total = 0f;
        for (int i = 0; i < top.Count && i < 4; i++) total += top[i].Value;
        if (total <= 0f) total = 1f;
        if (top.Count > 0) { bw.boneIndex0 = top[0].Key; bw.weight0 = top[0].Value / total; }
        if (top.Count > 1) { bw.boneIndex1 = top[1].Key; bw.weight1 = top[1].Value / total; }
        if (top.Count > 2) { bw.boneIndex2 = top[2].Key; bw.weight2 = top[2].Value / total; }
        if (top.Count > 3) { bw.boneIndex3 = top[3].Key; bw.weight3 = top[3].Value / total; }
        return bw;
    }

    static void Put(Dictionary<int, float> sum, int bone, float w) {
        if (w <= 0f) return;
        sum.TryGetValue(bone, out float have);
        sum[bone] = have + w;
    }

    static void Panel(Transform root, Transform chest, PlayerRole role, Vector3 offset, float tilt, bool back, float scale, Material shared) {
        var go = new GameObject(back ? "Bib Back" : "Bib Front");
        go.AddComponent<MeshFilter>().sharedMesh = PanelMesh((int)role);
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = shared;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        // Faces out of the chest, or out of the back, in the athlete's own axes, tilted to lie on the shirt, then fixed to
        // the bone
        go.transform.rotation = root.rotation * (back ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity) * Quaternion.Euler(tilt, 0f, 0f);
        go.transform.position = chest.position + root.rotation * offset;
        go.transform.localScale = Vector3.one * scale;
        go.transform.SetParent(chest, true);
    }

    static Material Material() {
        if (material != null) return material;
        material = Resources.Load<Material>("Bibs/Bib");
        if (material == null) Debug.LogWarning("[Netball] Resources/Bibs/Bib.mat is missing, so the players have no position letters.");
        return material;
    }

    // One curved panel per role, facing +Z, its letters read from the front. Shared by both teams
    static Mesh PanelMesh(int role) {
        if (meshes.TryGetValue(role, out Mesh cached) && cached != null) return cached;
        const int columns = 8;
        var vertices = new Vector3[(columns + 1) * 2];
        var normals = new Vector3[vertices.Length];
        var uvs = new Vector2[vertices.Length];
        var triangles = new int[columns * 6];
        float u0 = (float)role / Cells, u1 = (role + 1f) / Cells;
        for (int i = 0; i <= columns; i++) {
            float t = (float)i / columns;
            float angle = (t - 0.5f) * Width / Bend;   // the arc the panel's width covers
            var position = new Vector3(Mathf.Sin(angle) * Bend, 0f, (Mathf.Cos(angle) - 1f) * Bend);
            var normal = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
            float u = Mathf.Lerp(u1, u0, t);   // seen from the front, +X is on the left
            vertices[i * 2] = position + Vector3.down * Height * 0.5f;
            vertices[i * 2 + 1] = position + Vector3.up * Height * 0.5f;
            normals[i * 2] = normals[i * 2 + 1] = normal;
            uvs[i * 2] = new Vector2(u, 0f);
            uvs[i * 2 + 1] = new Vector2(u, 1f);
            if (i < columns) {
                int b = i * 2;
                triangles[i * 6] = b;
                triangles[i * 6 + 1] = b + 2;
                triangles[i * 6 + 2] = b + 1;
                triangles[i * 6 + 3] = b + 2;
                triangles[i * 6 + 4] = b + 3;
                triangles[i * 6 + 5] = b + 1;
            }
        }
        var mesh = new Mesh { name = "Bib " + role };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        meshes[role] = mesh;
        return mesh;
    }
}
