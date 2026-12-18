using UnityEngine;

// What an athlete looks like. A device that shows the match adds this to each NetballPlayer. A server doesn't, so its
// athletes run the match with no body at all.
[RequireComponent(typeof(NetballPlayer))]
public class NetballPlayerBody : MonoBehaviour {
    Color kitColour = Color.white;   // the shirt colour, for ApplyStyle
    TextMesh label;
    Animator bodyAnimator;     // the body model's, for the bib on its chest bone
    float bodyScale = 1f;

    // A woman's body (the female model): celebrations pick the female or male version of each clip, and running uses the
    // women's or men's walks, runs and side-steps
    bool female;
    public bool Female {
        get { return female; }
        set {
            female = value;
            GetComponent<NetballPlayer>().MoveState = value ? "Move F" : "Move M";
        }
    }

    // Builds the player's visuals as primitives: body, head, team marker, and a ring for the player being controlled.
    // teamMaterial is the shirt; markerMaterial (the side's colour) the marker under the feet, else the shirt's
    public void Build(Material teamMaterial, Material skinMaterial, Material ringMaterial, GameObject bodyPrefab = null, GameObject shirtOutfit = null, Material targetMaterial = null, Material markerMaterial = null) {
        var player = GetComponent<NetballPlayer>();
        kitColour = AthleteLook.ColourOf(teamMaterial);
        var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        body.name = "Body";
        body.transform.SetParent(transform, false);
        body.transform.localPosition = new Vector3(0f, 0.9f, 0f);
        body.transform.localScale = new Vector3(0.6f, 0.9f, 0.6f);
        body.GetComponent<Renderer>().sharedMaterial = teamMaterial;
        Destroy(body.GetComponent<Collider>());

        var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        head.name = "Head";
        head.transform.SetParent(transform, false);
        head.transform.localPosition = new Vector3(0f, 1.9f, 0f);
        head.transform.localScale = Vector3.one * 0.42f;
        head.GetComponent<Renderer>().sharedMaterial = skinMaterial;
        Destroy(head.GetComponent<Collider>());

        // The team marker: a soft contact shadow under the feet with a faint glow of the side's colour round it, painted
        // on the court rather than sitting on it as a solid disc
        var marker = new GameObject("Team Marker");
        marker.transform.SetParent(transform, false);
        marker.transform.localPosition = new Vector3(0f, MarkerLift, 0f);
        marker.transform.localScale = Vector3.one * MarkerSize;
        marker.AddComponent<MeshFilter>().sharedMesh = MarkerQuad();
        var markerView = marker.AddComponent<MeshRenderer>();
        markerView.sharedMaterial = MarkerMaterial(AthleteLook.ColourOf(markerMaterial != null ? markerMaterial : teamMaterial));
        markerView.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        markerView.receiveShadows = false;
        markerView.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        markerView.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

        // A ring round the feet of the athlete in control, wide enough to see from the broadcast view. It is a ring, not a
        // disc, so the team marker still shows inside it
        var ring = FlatRing("Control Ring", 0.03f, 1.6f, 0.74f, ringMaterial);
        ring.SetActive(false);

        // The role label, lying on the court in front of the athlete's feet (shown when the setting is on)
        var labelObject = new GameObject("Role Label");
        labelObject.transform.SetParent(transform, false);
        labelObject.transform.localPosition = new Vector3(0f, NetballPlayer.LabelLift, 0f);
        label = labelObject.AddComponent<TextMesh>();
        label.text = player.role.ToString();
        label.anchor = TextAnchor.UpperCenter;
        label.alignment = TextAlignment.Center;
        label.characterSize = 0.055f;
        label.fontSize = 64;
        label.font = NetballUI.DefaultFont();
        labelObject.GetComponent<MeshRenderer>().sharedMaterial = label.font.material;
        labelObject.SetActive(false);

        // Gold ring under a teammate the human has tapped as the pass target
        GameObject targetRing = null;
        if (targetMaterial != null) {
            targetRing = FlatRing("Target Ring", 0.045f, 1.9f, 0.8f, targetMaterial);
            targetRing.SetActive(false);
        }

        // A body model (with its animator) replaces the capsule and head. The team marker and control ring stay.
        Animator animator = null;
        if (bodyPrefab != null) {
            var model = Instantiate(bodyPrefab, transform);
            model.name = "Body Model";
            model.transform.localScale = Vector3.one * (player.Height / 1.78f);
            animator = model.GetComponentInChildren<Animator>();
            bodyAnimator = animator;
            bodyScale = player.Height / 1.78f;
            var feet = animator.gameObject.AddComponent<NetballFootIK>();   // before the hands, which move with the body
            feet.Under.Add(marker.transform);
            feet.Under.Add(ring.transform);
            if (targetRing != null) feet.Under.Add(targetRing.transform);
            animator.gameObject.AddComponent<NetballHandIK>().Setup(player);
            Destroy(transform.Find("Body").gameObject);
            Destroy(transform.Find("Head").gameObject);
            // An APS2 body (CharacterCustomization) wears its own shirt, coloured in ApplyStyle. Other bodies get the glued-on shirt
            bool customizable = model.GetComponentInChildren<AdvancedPeopleSystem.CharacterCustomization>() != null;
            if (shirtOutfit != null && !customizable) DressShirt(model.transform, shirtOutfit, teamMaterial);
        }

        player.AttachBody(ring, targetRing, label, animator);
    }

    // ----- Team marker -----
    const float MarkerSize = 1.15f;      // metres across, glow included
    const float MarkerLift = 0.008f;     // just above the court lines, under the control ring
    const float MarkerStrength = 0.65f;  // how strongly it shows over the court (the texture sets the shape)
    const float MarkerDull = 0.22f;      // how far the side colour is pulled towards grey, so it reads as painted, not lit

    static Mesh markerQuad;
    static Texture2D markerTexture;
    static readonly System.Collections.Generic.Dictionary<Color, Material> markerMaterials = new System.Collections.Generic.Dictionary<Color, Material>();

    // One see-through material per side colour, shared by the side's athletes
    static Material MarkerMaterial(Color side) {
        float grey = side.grayscale;
        side = Color.Lerp(side, new Color(grey, grey, grey), MarkerDull) * 0.9f;
        side.a = MarkerStrength;
        if (markerMaterials.TryGetValue(side, out Material cached) && cached != null) return cached;
        // Sprites/Default is always in the build and blends, unlit (as the ball shadow)
        var material = new Material(Shader.Find("Sprites/Default")) { name = "Team Marker", mainTexture = MarkerTexture(), color = side };
        material.renderQueue = 2985;   // after the court, before the ball shadow and other see-through things
        markerMaterials[side] = material;
        return material;
    }

    // Flat on the floor, facing up, one metre across
    static Mesh MarkerQuad() {
        if (markerQuad != null) return markerQuad;
        markerQuad = new Mesh { name = "Team Marker" };
        markerQuad.vertices = new[] { new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f) };
        markerQuad.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
        markerQuad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        markerQuad.RecalculateBounds();
        markerQuad.UploadMeshData(true);
        return markerQuad;
    }

    // A dark shadow in the middle (black, so the side's colour doesn't tint it) and a soft band of white round it that the
    // material's colour turns into the side's colour. Both fade out smoothly, so there is no hard edge on the court
    static Texture2D MarkerTexture() {
        if (markerTexture != null) return markerTexture;
        const int n = 64;
        markerTexture = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "Team Marker", wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[n * n];
        for (int y = 0; y < n; y++) {
            for (int x = 0; x < n; x++) {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float s = Mathf.Clamp01(1f - r / 0.42f);
                float shadow = 0.6f * s * s * (3f - 2f * s);
                float band = (r - 0.66f) / 0.15f;
                float glow = r >= 1f ? 0f : 0.8f * Mathf.Exp(-band * band) * Mathf.Clamp01((1f - r) / 0.12f);
                float alpha = 1f - (1f - shadow) * (1f - glow);
                float white = alpha > 0f ? glow / (shadow + glow) : 1f;
                byte w = (byte)(white * 255f);
                pixels[y * n + x] = new Color32(w, w, w, (byte)(alpha * 255f));
            }
        }
        markerTexture.SetPixels32(pixels);
        markerTexture.Apply(true, true);
        return markerTexture;
    }

    // A flat ring lying on the court under the athlete: diameter metres across, the hole inner of that across
    GameObject FlatRing(string name, float height, float diameter, float inner, Material material) {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, height, 0f);
        go.transform.localScale = new Vector3(diameter, 1f, diameter);
        go.AddComponent<MeshFilter>().sharedMesh = RingMesh(inner);
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    // One ring mesh per hole size, shared by every athlete: a flat ring one unit across, facing up
    static readonly System.Collections.Generic.Dictionary<float, Mesh> ringMeshes = new System.Collections.Generic.Dictionary<float, Mesh>();

    static Mesh RingMesh(float inner) {
        if (ringMeshes.TryGetValue(inner, out Mesh cached) && cached != null) return cached;
        const int segments = 48;
        var vertices = new Vector3[segments * 2];
        var normals = new Vector3[segments * 2];
        var triangles = new int[segments * 6];
        for (int i = 0; i < segments; i++) {
            float a = i * Mathf.PI * 2f / segments;
            var round = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            vertices[i * 2] = round * 0.5f;
            vertices[i * 2 + 1] = round * 0.5f * inner;
            normals[i * 2] = Vector3.up;
            normals[i * 2 + 1] = Vector3.up;
            int outer0 = i * 2, inner0 = i * 2 + 1, outer1 = ((i + 1) % segments) * 2, inner1 = outer1 + 1;
            triangles[i * 6] = outer0;
            triangles[i * 6 + 1] = inner0;
            triangles[i * 6 + 2] = outer1;
            triangles[i * 6 + 3] = outer1;
            triangles[i * 6 + 4] = inner0;
            triangles[i * 6 + 5] = inner1;
        }
        var mesh = new Mesh { name = "Flat Ring " + inner };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.triangles = triangles;
        ringMeshes[inner] = mesh;
        return mesh;
    }

    // The headband, boots and name tag from an athlete's shop items. Called after Build, so the body and the label exist.
    // shorts is the plain shorts' colour (a custom team's), under any kit the athlete wears
    public void ApplyStyle(AthleteSnapshot style, Color? shorts = null) {
        AthleteLook.Style(transform, label, style, kitColour, shorts, true);
        // The position bib goes on last, over the dressed body
        PositionBib.Wear(transform, bodyAnimator, GetComponent<NetballPlayer>().role, Female, bodyScale);
    }

    // Puts the shirt from an outfit on the body. The shirt is bound to the body's own bones, so it moves with the
    // animation, and it is tinted in the team's colour. The rest of the outfit is dropped.
    internal static void DressShirt(Transform body, GameObject outfit, Material teamMaterial) {
        var kit = UnityEngine.Object.Instantiate(outfit);
        Color colour = teamMaterial.HasProperty("_BaseColor") ? teamMaterial.GetColor("_BaseColor") : teamMaterial.color;

        foreach (var shirt in kit.GetComponentsInChildren<SkinnedMeshRenderer>()) {
            if (!shirt.name.ToLower().Contains("shirt")) continue;

            shirt.transform.SetParent(body, false);
            shirt.rootBone = FindBone(body, shirt.rootBone != null ? shirt.rootBone.name : "Root") ?? body;

            var bones = shirt.bones;
            for (int i = 0; i < bones.Length; i++) {
                if (bones[i] != null) bones[i] = FindBone(body, bones[i].name) ?? body;
            }
            shirt.bones = bones;

            var material = new Material(shirt.sharedMaterial);
            // The shirt shades like the body: the toon shader, with the team colour set below
            Shader toon = Shader.Find("Netball/AthleteToon");
            if (toon != null) material.shader = toon;
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", colour);
            if (material.HasProperty("_Color")) material.SetColor("_Color", colour);
            shirt.sharedMaterial = material;
        }
        Destroy(kit);
    }

    static Transform FindBone(Transform root, string name) {
        foreach (var t in root.GetComponentsInChildren<Transform>()) {
            if (t.name == name) return t;
        }
        return null;
    }
}
