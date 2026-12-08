using System.Collections.Generic;
using AdvancedPeopleSystem;
using UnityEngine;

// How an athlete looks. The bodies are Advanced People System 2 characters (the AthleteMale and AthleteFemale prefabs, each a
// CharacterCustomization): the skin, hair and beard, and the shirt, shorts, shoes, hat, accessory and backpack all come from
// APS2's presets. The kit colours the shirt. Shop items carry their own APS2 CharacterElementsPreset (ItemDatabase.Entry); items with no preset
// (wristbands, socks) are simple shapes on the body's bones. The match, the menu stage and training all build athletes here,
// so they always look the same. A body prefab without CharacterCustomization falls back to the glued-on shirt.
public static class AthleteLook {
    // The netball outfit before any items: a t-shirt, shorts and trainers, by preset index in MaleSettings / FemaleSettings
    static readonly int[] DefaultShirt = { 0, 0 };
    static readonly int[] DefaultShorts = { 1, 4 };
    static readonly int[] DefaultShoes = { 0, 0 };

    // Builds the body under parent, from the body prefab for the athlete's body. Returns the model's root.
    public static GameObject Build(Transform parent, GameObject bodyPrefab, GameObject shirtOutfit, AthleteSnapshot look, Material kit, Material skin, string name) {
        var model = Object.Instantiate(bodyPrefab, parent);
        model.name = name;
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;
        if (model.GetComponentInChildren<CharacterCustomization>() == null) {
            if (shirtOutfit != null) NetballPlayerBody.DressShirt(model.transform, shirtOutfit, kit);
            Tint(model.transform, skin);
        }
        return model;
    }

    // The colour of a material, for the kit
    public static Color ColourOf(Material material) {
        if (material == null) return Color.white;
        return material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor") : material.color;
    }

    // Everything an athlete wears and how they look. The root is the athlete's, and the label is their name tag. kit is the
    // plain shirt's colour and shorts the plain shorts' (a custom team's colours), both under any kit the athlete wears.
    // An athlete filling an empty place (not present) still wears the team's kit, from style.items.
    // bake: the match's athletes are baked into one mesh each (CharacterBakeCache), the menu's stages stay editable
    public static void Style(Transform root, TextMesh label, AthleteSnapshot style, Color kit, Color? shorts = null, bool bake = false) {
        var body = root.GetComponentInChildren<CharacterCustomization>();
        if (body != null) Customize(body, style, kit, shorts ?? DefaultShortsColour, bake);
        if (!style.present) return;

        ItemDef item;
        if (style.items != null) {
            foreach (int id in style.items) {
                if (!Cosmetics.TryFind(id, out item)) continue;
                if (ItemDatabase.Model(id) != null) Attach(root, item, style.body);
                else if (item.apsElement < 0 || ItemDatabase.Preset(id, style.body, 0) == null) Simple(root, item, body != null);
            }
        }
        if (label != null && style.nameTag != Cosmetics.DefaultKit && Cosmetics.TryFind(style.nameTag, out item)) {
            label.text = style.name;
            label.color = new Color(item.r, item.g, item.b);
            label.gameObject.SetActive(true);
        }
    }

    // The APS2 body: colours, hair, beard, the netball outfit, then the items that pick a preset, then the kit colour
    static void Customize(CharacterCustomization body, AthleteSnapshot look, Color kit, Color shortsColour, bool bake) {
        int b = AthleteAppearance.ClampBody(look.body);
        var skinColour = new Color(AthleteAppearance.SkinR(look.skinTone), AthleteAppearance.SkinG(look.skinTone), AthleteAppearance.SkinB(look.skinTone));
        var hairColour = new Color(AthleteAppearance.HairR(look.hairColour), AthleteAppearance.HairG(look.hairColour), AthleteAppearance.HairB(look.hairColour));
        body.SetBodyColor(BodyColorPart.Skin, skinColour);
        body.SetBodyColor(BodyColorPart.Hair, hairColour);

        // The skin and hair colours are material properties, not part of the baked mesh, so athletes that only differ
        // in those share one bake
        string key = bake ? AthleteKey(b, look, kit, shortsColour) : null;
        if (key != null && CharacterBakeCache.TryUse(body, key)) {
            body.SetBodyColor(BodyColorPart.Skin, skinColour);
            body.SetBodyColor(BodyColorPart.Hair, hairColour);
            return;
        }

        // APS2 leaves the head off until it is set. Head 0 is APS2's default head for both bodies
        body.SetElementByIndex(CharacterElementType.Head, 0);
        body.SetElementByIndex(CharacterElementType.Hair, AthleteAppearance.HairPreset(b, look.hairStyle));
        if (AthleteAppearance.Beards(b) > 1) body.SetElementByIndex(CharacterElementType.Beard, AthleteAppearance.BeardPreset(b, look.beard));

        // The database's basic top and shorts when it has them, else the APS2 presets
        var top = ItemDatabase.DefaultPreset(b, 0);
        var shorts = ItemDatabase.DefaultPreset(b, 1);
        if (top != null) body.SetElementByPreset(CharacterElementType.Shirt, top);
        else body.SetElementByIndex(CharacterElementType.Shirt, DefaultShirt[b]);
        if (shorts != null) body.SetElementByPreset(CharacterElementType.Pants, shorts);
        else body.SetElementByIndex(CharacterElementType.Pants, DefaultShorts[b]);
        body.SetElementByIndex(CharacterElementType.Shoes, DefaultShoes[b]);
        body.SetElementByIndex(CharacterElementType.Hat, -1);
        body.SetElementByIndex(CharacterElementType.Accessory, -1);
        body.SetElementByIndex(CharacterElementType.Item1, -1);

        var tints = new List<KeyValuePair<CharacterElementType, Color>>();
        var own = new HashSet<CharacterElementType>();   // slots a worn item dressed, so the default colours don't flatten them
        if (look.items != null) {
            foreach (int id in look.items) {
                ItemDef item;
                if (!Cosmetics.TryFind(id, out item)) continue;
                var colour = new Color(item.r, item.g, item.b);
                if (item.apsElement >= 0 && ItemDatabase.Preset(id, b, 0) != null) {
                    Wear(body, item.apsElement, ItemDatabase.Preset(id, b, 0), item.apsTint, colour, tints, own);
                    Wear(body, item.apsElement2, ItemDatabase.Preset(id, b, 1), item.apsTint, colour, tints, own);
                }
                else if (item.kind == CosmeticKind.Boots) {
                    // Boots without a preset of their own colour the trainers
                    tints.Add(new KeyValuePair<CharacterElementType, Color>(CharacterElementType.Shoes, colour));
                }
            }
        }
        if (!own.Contains(CharacterElementType.Shirt)) TintElement(body, CharacterElementType.Shirt, kit);
        if (!own.Contains(CharacterElementType.Pants)) TintElement(body, CharacterElementType.Pants, shortsColour);
        // The default trainers are black. Coloured court shoes put their own on, or colour them below
        if (!own.Contains(CharacterElementType.Shoes)) TintElement(body, CharacterElementType.Shoes, DefaultShoesColour);
        foreach (var t in tints) TintElement(body, t.Key, t.Value);
        // APS2 hides the body parts a garment fully covers (its hide parts). Parts it only half covers (the shoulders under a
        // top, the thighs under shorts) stay, so the garment sits a touch out from the skin there and the skin can't poke through
        HideCovered(body);
        Loft(body, CharacterElementType.Shirt);
        Loft(body, CharacterElementType.Pants);

        if (key != null) {
            CharacterBakeCache.Store(body, key);
            body.SetBodyColor(BodyColorPart.Skin, skinColour);
            body.SetBodyColor(BodyColorPart.Hair, hairColour);
        }
    }

    // Everything that shapes an athlete's baked mesh: body, hair, beard, items and the two kit colours
    static string AthleteKey(int body, AthleteSnapshot look, Color kit, Color shorts) {
        var key = new System.Text.StringBuilder();
        key.Append(body).Append('|').Append(look.hairStyle).Append('|').Append(look.beard).Append('|');
        key.Append(ColorUtility.ToHtmlStringRGBA(kit)).Append('|').Append(ColorUtility.ToHtmlStringRGBA(shorts)).Append('|');
        if (look.items != null) foreach (int id in look.items) key.Append(id).Append(',');
        return key.ToString();
    }

    // Every athlete wears a top and shorts, so the chest, the stomach and the hips are hidden under them whatever preset
    // the kit uses (the presets list them too). Not the shoulders: that part runs down the upper arm, so hiding it cuts
    // the arm off below a short sleeve. (HideParts is also what the bake reads: a hidden part isn't combined into the
    // baked mesh.)
    static readonly string[] CoveredParts = { "Chest", "Stomach", "Hip" };

    static void HideCovered(CharacterCustomization body) {
        body.HideParts(CoveredParts);
        ClothCut.Apply(body);
    }

    // How far a garment sits out from the skin, as APS2's own "Fat" body shape on the garment only (0 to 100). The body
    // keeps its shape. Raise it if skin shows through a garment, lower it if clothes look puffy
    const float ClothLoft = 45f;

    static void Loft(CharacterCustomization body, CharacterElementType element) {
        var anchor = body.GetClothesAnchor(element);
        if (anchor == null) return;
        foreach (var mesh in anchor.skinnedMesh) {
            if (mesh == null || mesh.sharedMesh == null || !mesh.gameObject.activeSelf) continue;
            int fat = mesh.sharedMesh.GetBlendShapeIndex("Fat");
            if (fat >= 0) mesh.SetBlendShapeWeight(fat, ClothLoft);
        }
    }

    // The umpires' black and white, by APS2 preset name in MaleSettings / FemaleSettings: the white shirt with black sleeves
    // and black trousers for a man, the black jacket over white and black trousers for a woman, and black trainers
    static readonly string[] UmpireShirt = { "Shirt Type 4", "Shirt Type 8" };
    static readonly string[] UmpirePants = { "Pants Type 4", "Pants Type 10" };

    // An umpire: their own skin and hair from rng, dressed in black and white. No items, no kit colour
    public static void DressUmpire(CharacterCustomization body, int bodyIndex, System.Random rng, bool bake = false) {
        int b = AthleteAppearance.ClampBody(bodyIndex);
        int tone = rng.Next(AthleteAppearance.SkinTones);
        int hair = rng.Next(AthleteAppearance.HairColours);
        var skinColour = new Color(AthleteAppearance.SkinR(tone), AthleteAppearance.SkinG(tone), AthleteAppearance.SkinB(tone));
        var hairColour = new Color(AthleteAppearance.HairR(hair), AthleteAppearance.HairG(hair), AthleteAppearance.HairB(hair));
        body.SetBodyColor(BodyColorPart.Skin, skinColour);
        body.SetBodyColor(BodyColorPart.Hair, hairColour);
        int hairPreset = AthleteAppearance.HairPreset(b, rng.Next(AthleteAppearance.HairPresets(b)));
        int beardPreset = -1;
        if (AthleteAppearance.Beards(b) > 1) beardPreset = rng.NextDouble() < 0.4 ? AthleteAppearance.BeardPreset(b, rng.Next(AthleteAppearance.Beards(b))) : -1;

        string key = bake ? "umpire|" + b + "|" + hairPreset + "|" + beardPreset : null;
        if (key != null && CharacterBakeCache.TryUse(body, key)) {
            body.SetBodyColor(BodyColorPart.Skin, skinColour);
            body.SetBodyColor(BodyColorPart.Hair, hairColour);
            return;
        }

        body.SetElementByIndex(CharacterElementType.Head, 0);
        body.SetElementByIndex(CharacterElementType.Hair, hairPreset);
        if (AthleteAppearance.Beards(b) > 1) body.SetElementByIndex(CharacterElementType.Beard, beardPreset);

        var shirt = PresetNamed(body.Settings.shirtsPresets, UmpireShirt[b]);
        var pants = PresetNamed(body.Settings.pantsPresets, UmpirePants[b]);
        if (shirt != null) body.SetElementByPreset(CharacterElementType.Shirt, shirt);
        if (pants != null) body.SetElementByPreset(CharacterElementType.Pants, pants);
        body.SetElementByIndex(CharacterElementType.Shoes, DefaultShoes[b]);
        body.SetElementByIndex(CharacterElementType.Hat, -1);
        body.SetElementByIndex(CharacterElementType.Accessory, -1);
        body.SetElementByIndex(CharacterElementType.Item1, -1);
        // A preset the settings no longer have still comes out black and white: a white shirt over black trousers
        if (shirt == null) TintElement(body, CharacterElementType.Shirt, Color.white);
        // Black trousers whatever the preset's own colours: the woman's Pants Type 10 is blue denim
        TintElement(body, CharacterElementType.Pants, DefaultShoesColour);
        TintElement(body, CharacterElementType.Shoes, DefaultShoesColour);
        HideCovered(body);

        if (key != null) {
            CharacterBakeCache.Store(body, key);
            body.SetBodyColor(BodyColorPart.Skin, skinColour);
            body.SetBodyColor(BodyColorPart.Hair, hairColour);
        }
    }

    // Everyday tops, trousers and shoes for people in the crowd: only APS2's own "Type" presets, not the uniforms (police,
    // doctor, ...) or the netball kits
    static List<CharacterElementsPreset> Everyday(List<CharacterElementsPreset> presets, string prefix) {
        var list = new List<CharacterElementsPreset>();
        if (presets != null) foreach (var p in presets) if (p != null && p.name.StartsWith(prefix)) list.Add(p);
        return list;
    }

    // Colours the fans' tops come in when they aren't wearing their team's
    static readonly Color[] FanColours = {
        new Color(0.85f, 0.85f, 0.82f), new Color(0.12f, 0.13f, 0.16f), new Color(0.2f, 0.3f, 0.55f), new Color(0.3f, 0.45f, 0.3f),
        new Color(0.6f, 0.5f, 0.35f), new Color(0.45f, 0.45f, 0.48f), new Color(0.8f, 0.55f, 0.2f), new Color(0.35f, 0.25f, 0.45f),
    };

    // Fan n's own top colour: every fan a different one, from where the match's seed starts the list
    public static Color FanColour(int n, int seed) {
        int i = (n + (seed & 0x7fffffff)) % FanColours.Length;
        return FanColours[i];
    }
    static readonly Color[] FanTrousers = {
        new Color(0.12f, 0.13f, 0.16f), new Color(0.18f, 0.24f, 0.38f), new Color(0.35f, 0.3f, 0.25f), new Color(0.4f, 0.4f, 0.42f),
    };

    // A person in the crowd: their own skin and hair from rng, in everyday clothes, the top in the colour given (a team's, for
    // a supporter, or FanColour)
    public static void DressFan(CharacterCustomization body, int bodyIndex, System.Random rng, Color top, bool bake = false) {
        int b = AthleteAppearance.ClampBody(bodyIndex);
        int tone = rng.Next(AthleteAppearance.SkinTones);
        int hair = rng.Next(AthleteAppearance.HairColours);
        var skinColour = new Color(AthleteAppearance.SkinR(tone), AthleteAppearance.SkinG(tone), AthleteAppearance.SkinB(tone));
        var hairColour = new Color(AthleteAppearance.HairR(hair), AthleteAppearance.HairG(hair), AthleteAppearance.HairB(hair));
        body.SetBodyColor(BodyColorPart.Skin, skinColour);
        body.SetBodyColor(BodyColorPart.Hair, hairColour);
        int hairPreset = AthleteAppearance.HairPreset(b, rng.Next(AthleteAppearance.HairPresets(b)));
        int beardPreset = -1;
        if (AthleteAppearance.Beards(b) > 1) beardPreset = rng.NextDouble() < 0.4 ? AthleteAppearance.BeardPreset(b, rng.Next(AthleteAppearance.Beards(b))) : -1;

        var shirts = Everyday(body.Settings.shirtsPresets, "Shirt Type");
        var pants = Everyday(body.Settings.pantsPresets, "Pants Type");
        var shoes = Everyday(body.Settings.shoesPresets, "Shoes Type");
        var shirt = shirts.Count > 0 ? shirts[rng.Next(shirts.Count)] : null;
        var pant = pants.Count > 0 ? pants[rng.Next(pants.Count)] : null;
        var shoe = shoes.Count > 0 ? shoes[rng.Next(shoes.Count)] : null;
        Color bottom = FanTrousers[rng.Next(FanTrousers.Length)];

        string key = bake ? "fan|" + b + "|" + hairPreset + "|" + beardPreset + "|" + (shirt != null ? shirt.name : "-") + "|" + (pant != null ? pant.name : "-") + "|" +
            (shoe != null ? shoe.name : "-") + "|" + ColorUtility.ToHtmlStringRGB(top) + ColorUtility.ToHtmlStringRGB(bottom) : null;
        if (key != null && CharacterBakeCache.TryUse(body, key)) {
            body.SetBodyColor(BodyColorPart.Skin, skinColour);
            body.SetBodyColor(BodyColorPart.Hair, hairColour);
            return;
        }

        body.SetElementByIndex(CharacterElementType.Head, 0);
        body.SetElementByIndex(CharacterElementType.Hair, hairPreset);
        if (AthleteAppearance.Beards(b) > 1) body.SetElementByIndex(CharacterElementType.Beard, beardPreset);
        if (shirt != null) body.SetElementByPreset(CharacterElementType.Shirt, shirt);
        if (pant != null) body.SetElementByPreset(CharacterElementType.Pants, pant);
        if (shoe != null) body.SetElementByPreset(CharacterElementType.Shoes, shoe);
        else body.SetElementByIndex(CharacterElementType.Shoes, DefaultShoes[b]);
        body.SetElementByIndex(CharacterElementType.Hat, -1);
        body.SetElementByIndex(CharacterElementType.Accessory, -1);
        body.SetElementByIndex(CharacterElementType.Item1, -1);
        TintElement(body, CharacterElementType.Shirt, top);
        TintElement(body, CharacterElementType.Pants, bottom);
        HideCovered(body);
        Loft(body, CharacterElementType.Shirt);
        Loft(body, CharacterElementType.Pants);

        if (key != null) {
            CharacterBakeCache.Store(body, key);
            body.SetBodyColor(BodyColorPart.Skin, skinColour);
            body.SetBodyColor(BodyColorPart.Hair, hairColour);
        }
    }

    // Tucks the skin a garment covers in under it and cuts it out of the body parts it only half covers (the shoulders and upper arms under a
    // sleeve, the thighs under shorts), so that skin can't poke through the cloth as the athlete moves. A body part
    // can only be hidden whole, which would cut the arm off below a short sleeve, so instead each part gets a copy of
    // its mesh without the triangles that sit under the cloth. A skin point is under the cloth when a ray out along its
    // normal meets a garment facing the same way within Reach (starting Inset behind the skin, for cloth that sinks
    // into it). A triangle goes only when all three corners are under the cloth, so the skin at a hem stays whole.
    // The cut meshes are kept per body mesh and outfit, and the bake combines them like any other part.
    static class ClothCut {
        const float Reach = 0.05f;   // metres out from the skin to the cloth over it
        const float Inset = 0.02f;   // metres behind the skin the ray starts
        const float Tuck = 0.01f;    // metres covered skin moves in under the cloth (was 0.03: that pinched thighs and shins)
        const float Cell = 0.05f;

        // Shoes are not a garment here. Their collars sit against the ankle, so skin tucked in under them pinched the shins to points
        static readonly CharacterElementType[] Garments = { CharacterElementType.Shirt, CharacterElementType.Pants };
        static readonly string[] Skipped = { "HEAD", "HAIR", "BEARD", "HANDS", "COMBINED" };

        static readonly Dictionary<Mesh, Mesh> originals = new Dictionary<Mesh, Mesh>();   // cut copy → body mesh
        static readonly Dictionary<string, Mesh> cuts = new Dictionary<string, Mesh>();

        class Cloth {
            public List<Vector3> a = new List<Vector3>(), b = new List<Vector3>(), c = new List<Vector3>(), n = new List<Vector3>();
            public Dictionary<Vector3Int, List<int>> grid = new Dictionary<Vector3Int, List<int>>();
        }

        public static void Apply(CharacterCustomization body) {
            // The parts wear their own meshes again first, so a re-dressed athlete is cut for the new outfit
            foreach (var part in body.characterParts) {
                if (part == null || part.skinnedMesh == null) continue;
                foreach (var r in part.skinnedMesh) {
                    Mesh original;
                    if (r != null && r.sharedMesh != null && originals.TryGetValue(r.sharedMesh, out original)) r.sharedMesh = original;
                }
            }

            var worn = new List<SkinnedMeshRenderer>();
            var key = new System.Text.StringBuilder();
            foreach (var type in Garments) {
                var anchor = body.GetClothesAnchor(type);
                if (anchor == null) continue;
                foreach (var r in anchor.skinnedMesh) {
                    if (r == null || r.sharedMesh == null || !r.gameObject.activeSelf || !r.sharedMesh.isReadable) continue;
                    worn.Add(r);
                    key.Append(r.sharedMesh.GetHashCode()).Append(',');
                    break;
                }
            }
            if (worn.Count == 0) return;
            Cloth cloth = null;

            foreach (var part in body.characterParts) {
                if (part == null || part.skinnedMesh == null || System.Array.IndexOf(Skipped, part.name.ToUpperInvariant()) >= 0) continue;
                foreach (var r in part.skinnedMesh) {
                    if (r == null || r.sharedMesh == null || !r.enabled || !r.gameObject.activeSelf || !r.sharedMesh.isReadable) continue;
                    string cutKey = r.sharedMesh.GetHashCode() + "|" + key;
                    Mesh cut;
                    if (!cuts.TryGetValue(cutKey, out cut)) {
                        if (cloth == null) cloth = Build(worn);
                        cut = Cut(r, cloth);
                        cuts[cutKey] = cut;
                        if (cut != null) originals[cut] = r.sharedMesh;
                    }
                    if (cut != null) r.sharedMesh = cut;
                }
            }
        }

        // Rest-pose positions in world space: the mesh through its first bone's bind pose, then that bone
        static Matrix4x4 RestToWorld(SkinnedMeshRenderer r) {
            var bones = r.bones;
            var bind = r.sharedMesh.bindposes;
            if (bones == null || bones.Length == 0 || bones[0] == null || bind == null || bind.Length == 0) return r.transform.localToWorldMatrix;
            return bones[0].localToWorldMatrix * bind[0];
        }

        static Cloth Build(List<SkinnedMeshRenderer> worn) {
            var cloth = new Cloth();
            foreach (var r in worn) {
                var m = RestToWorld(r);
                var v = r.sharedMesh.vertices;
                var t = r.sharedMesh.triangles;
                for (int i = 0; i + 2 < t.Length; i += 3) {
                    Vector3 a = m.MultiplyPoint3x4(v[t[i]]), b = m.MultiplyPoint3x4(v[t[i + 1]]), c = m.MultiplyPoint3x4(v[t[i + 2]]);
                    var n = Vector3.Cross(b - a, c - a);
                    if (n.sqrMagnitude < 1e-14f) continue;
                    int index = cloth.a.Count;
                    cloth.a.Add(a); cloth.b.Add(b); cloth.c.Add(c); cloth.n.Add(n.normalized);
                    Vector3Int lo = CellOf(Vector3.Min(a, Vector3.Min(b, c))), hi = CellOf(Vector3.Max(a, Vector3.Max(b, c)));
                    for (int x = lo.x; x <= hi.x; x++)
                        for (int y = lo.y; y <= hi.y; y++)
                            for (int z = lo.z; z <= hi.z; z++) {
                                var cell = new Vector3Int(x, y, z);
                                List<int> list;
                                if (!cloth.grid.TryGetValue(cell, out list)) cloth.grid[cell] = list = new List<int>();
                                list.Add(index);
                            }
                }
            }
            return cloth;
        }

        static Vector3Int CellOf(Vector3 p) {
            return new Vector3Int(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell), Mathf.FloorToInt(p.z / Cell));
        }

        // The body mesh with its covered skin tucked in by Tuck and its fully covered triangles gone, or null when no skin
        // is covered. Corners at one spot (split for flat shading) move together along their averaged normal, so the skin
        // doesn't crack apart where it tucks under a hem
        static Mesh Cut(SkinnedMeshRenderer r, Cloth cloth) {
            var mesh = r.sharedMesh;
            var m = RestToWorld(r);
            var toMesh = m.inverse;
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            if (normals == null || normals.Length != vertices.Length) return null;

            var spots = new Dictionary<Vector3Int, int>();
            var spotOf = new int[vertices.Length];
            var spotNormal = new List<Vector3>();
            var spotPoint = new List<Vector3>();
            for (int i = 0; i < vertices.Length; i++) {
                var p = m.MultiplyPoint3x4(vertices[i]);
                var k = new Vector3Int(Mathf.RoundToInt(p.x * 2000f), Mathf.RoundToInt(p.y * 2000f), Mathf.RoundToInt(p.z * 2000f));
                int spot;
                if (!spots.TryGetValue(k, out spot)) {
                    spot = spotPoint.Count;
                    spots[k] = spot;
                    spotPoint.Add(p);
                    spotNormal.Add(Vector3.zero);
                }
                spotOf[i] = spot;
                spotNormal[spot] += m.MultiplyVector(normals[i]).normalized;
            }
            var spotCovered = new bool[spotPoint.Count];
            int count = 0;
            for (int s = 0; s < spotPoint.Count; s++) {
                var n = spotNormal[s];
                if (n.sqrMagnitude < 1e-12f) continue;
                n.Normalize();
                spotNormal[s] = n;
                if (Covered(cloth, spotPoint[s], n)) { spotCovered[s] = true; count++; }
            }
            if (count == 0) return null;

            var copy = Object.Instantiate(mesh);
            copy.name = mesh.name;
            var moved = (Vector3[])vertices.Clone();
            for (int i = 0; i < vertices.Length; i++) {
                int s = spotOf[i];
                if (spotCovered[s]) moved[i] = toMesh.MultiplyPoint3x4(spotPoint[s] - spotNormal[s] * Tuck);
            }
            copy.vertices = moved;
            for (int s = 0; s < mesh.subMeshCount; s++) {
                var tris = mesh.GetTriangles(s);
                var kept = new List<int>(tris.Length);
                for (int i = 0; i + 2 < tris.Length; i += 3) {
                    if (spotCovered[spotOf[tris[i]]] && spotCovered[spotOf[tris[i + 1]]] && spotCovered[spotOf[tris[i + 2]]]) continue;
                    kept.Add(tris[i]); kept.Add(tris[i + 1]); kept.Add(tris[i + 2]);
                }
                copy.SetTriangles(kept, s, false);
            }
            copy.bounds = mesh.bounds;
            return copy;
        }

        static readonly HashSet<int> seen = new HashSet<int>();

        static bool Covered(Cloth cloth, Vector3 p, Vector3 n) {
            Vector3 from = p - n * Inset, to = p + n * Reach;
            Vector3Int lo = CellOf(Vector3.Min(from, to)), hi = CellOf(Vector3.Max(from, to));
            float length = Inset + Reach;
            seen.Clear();
            for (int x = lo.x; x <= hi.x; x++)
                for (int y = lo.y; y <= hi.y; y++)
                    for (int z = lo.z; z <= hi.z; z++) {
                        List<int> list;
                        if (!cloth.grid.TryGetValue(new Vector3Int(x, y, z), out list)) continue;
                        foreach (int t in list) {
                            if (!seen.Add(t)) continue;
                            // Only cloth facing the same way as the skin: the outside of a shirt beside a bare arm faces the arm
                            if (Vector3.Dot(cloth.n[t], n) < 0.2f) continue;
                            float d;
                            if (Hit(from, n, cloth.a[t], cloth.b[t], cloth.c[t], out d) && d >= 0f && d <= length) return true;
                        }
                    }
            return false;
        }

        // Möller–Trumbore, both faces
        static bool Hit(Vector3 origin, Vector3 dir, Vector3 a, Vector3 b, Vector3 c, out float d) {
            d = 0f;
            Vector3 e1 = b - a, e2 = c - a;
            var h = Vector3.Cross(dir, e2);
            float det = Vector3.Dot(e1, h);
            if (Mathf.Abs(det) < 1e-10f) return false;
            float inv = 1f / det;
            var s = origin - a;
            float u = inv * Vector3.Dot(s, h);
            if (u < 0f || u > 1f) return false;
            var q = Vector3.Cross(s, e1);
            float v = inv * Vector3.Dot(dir, q);
            if (v < 0f || u + v > 1f) return false;
            d = inv * Vector3.Dot(e2, q);
            return true;
        }
    }

    static CharacterElementsPreset PresetNamed(List<CharacterElementsPreset> presets, string name) {
        if (presets == null) return null;
        foreach (var p in presets) if (p != null && p.name == name) return p;
        return null;
    }

    static readonly Color DefaultShortsColour = new Color(0.09f, 0.1f, 0.13f);
    static readonly Color DefaultShoesColour = new Color(0.05f, 0.05f, 0.06f);

    // One slot of a worn item: the item's own CharacterElementsPreset, loaded by CharacterCustomization (which shows and hides the
    // body parts), tinted in the item colour only when the item asks for it
    static void Wear(CharacterCustomization body, int slot, CharacterElementsPreset preset, bool tint, Color colour, List<KeyValuePair<CharacterElementType, Color>> tints, HashSet<CharacterElementType> own) {
        if (slot < 0 || preset == null) return;
        var element = (CharacterElementType)slot;
        body.SetElementByPreset(element, preset);
        if (tint) tints.Add(new KeyValuePair<CharacterElementType, Color>(element, colour));
        else own.Add(element);
    }

    static readonly Dictionary<Color, Material> clothMaterials = new Dictionary<Color, Material>();

    // A piece of APS2 clothing in one flat colour (the kit, or a tinted item)
    static void TintElement(CharacterCustomization body, CharacterElementType element, Color colour) {
        var anchor = body.GetClothesAnchor(element);
        if (anchor == null) return;
        Material material;
        if (!clothMaterials.TryGetValue(colour, out material) || material == null) {
            material = NetballGame.MakeMaterial(colour);
            clothMaterials[colour] = material;
        }
        foreach (var mesh in anchor.skinnedMesh) {
            if (mesh == null || !mesh.gameObject.activeSelf) continue;
            var materials = mesh.sharedMaterials;
            for (int i = 0; i < materials.Length; i++) materials[i] = material;
            mesh.sharedMaterials = materials;
        }
    }

    // Skin tone on a body without APS2: the body and head meshes take the skin colour. Shirts are left alone.
    static void Tint(Transform model, Material skin) {
        if (skin == null) return;
        Color colour = ColourOf(skin);
        foreach (var renderer in model.GetComponentsInChildren<Renderer>()) {
            if (renderer.name.ToLower().Contains("shirt")) continue;
            var materials = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < materials.Length; i++) {
                if (materials[i] == null || !(IsSkin(renderer.name) || IsSkin(materials[i].name))) continue;
                var copy = new Material(materials[i]);
                if (copy.HasProperty("_BaseColor")) copy.SetColor("_BaseColor", colour);
                if (copy.HasProperty("_Color")) copy.SetColor("_Color", colour);
                materials[i] = copy;
                changed = true;
            }
            if (changed) renderer.sharedMaterials = materials;
        }
    }

    static bool IsSkin(string materialName) {
        string n = materialName.ToLower();
        return n.Contains("skin") || n.Contains("body") || n.Contains("face") || n.Contains("head");
    }

    // An item's own model, on the bone named in the database, in the item's colour unless the model has its own materials
    static void Attach(Transform root, ItemDef item, int body) {
        var prefab = ItemDatabase.Model(item.id);
        if (prefab.GetComponentInChildren<SkinnedMeshRenderer>(true) != null) {
            AttachSkinned(root, item, prefab, body);
            return;
        }
        var go = Object.Instantiate(prefab, FindBone(root, ItemDatabase.Bone(item.id)) ?? root, false);
        go.name = item.name;
        if (ItemDatabase.TintModel(item.id)) {
            var material = NetballGame.MakeMaterial(new Color(item.r, item.g, item.b));
            foreach (var r in go.GetComponentsInChildren<Renderer>()) r.sharedMaterial = material;
        }
        foreach (var c in go.GetComponentsInChildren<Collider>()) Object.Destroy(c);
    }

    // A worn model skinned to the APS2 skeleton (gloves, sleeves): the prefab has a "Male" and a "Female" child, each
    // an FBX skinned to the same bone names as the athlete. Its meshes are moved onto the athlete and bound to the
    // athlete's own bones by name, so they bend with the body. The rest of the copy (its own skeleton) is thrown away.
    static void AttachSkinned(Transform root, ItemDef item, GameObject prefab, int body) {
        var source = prefab.transform.Find(AthleteAppearance.ClampBody(body) == 1 ? "Female" : "Male");
        if (source == null) source = prefab.transform;

        var bones = new Dictionary<string, Transform>();
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) {
            if (!bones.ContainsKey(t.name)) bones[t.name] = t;
        }

        var copy = Object.Instantiate(source.gameObject, root, false);
        copy.SetActive(false);
        Material tint = ItemDatabase.TintModel(item.id) ? NetballGame.MakeMaterial(new Color(item.r, item.g, item.b)) : null;
        foreach (var skinned in copy.GetComponentsInChildren<SkinnedMeshRenderer>(true)) {
            var mapped = new Transform[skinned.bones.Length];
            bool ok = skinned.sharedMesh != null;
            for (int i = 0; i < mapped.Length && ok; i++) {
                var bone = skinned.bones[i];
                ok = bone != null && bones.TryGetValue(bone.name, out mapped[i]);
            }
            Transform rootBone = null;
            if (ok && skinned.rootBone != null) bones.TryGetValue(skinned.rootBone.name, out rootBone);
            if (!ok) continue;

            var go = new GameObject(item.name + " " + skinned.name);
            go.transform.SetParent(root, false);
            var worn = go.AddComponent<SkinnedMeshRenderer>();
            worn.sharedMesh = skinned.sharedMesh;
            worn.sharedMaterials = tint != null ? new[] { tint } : skinned.sharedMaterials;
            worn.bones = mapped;
            worn.rootBone = rootBone != null ? rootBone : mapped.Length > 0 ? mapped[0] : root;
            worn.updateWhenOffscreen = true;
            // Sits a touch out from the skin, like the kit (APS2's "Fat" shape on the garment only)
            int fat = worn.sharedMesh.GetBlendShapeIndex("Fat");
            if (fat >= 0) worn.SetBlendShapeWeight(fat, ClothLoft);
        }
        if (Application.isPlaying) Object.Destroy(copy);
        else Object.DestroyImmediate(copy);
    }

    // Items with no APS2 preset and no model: simple shapes, fixed to the body's bones so they move with it
    static void Simple(Transform root, ItemDef item, bool apsBody) {
        var material = NetballGame.MakeMaterial(new Color(item.r, item.g, item.b));
        var animator = root.GetComponentInChildren<Animator>();
        switch (item.kind) {
            case CosmeticKind.Headband:
                OnBone(root, animator, HumanBodyBones.Head, PrimitiveType.Cylinder, "Headband", new Vector3(0f, 0.1f, 0.01f), new Vector3(0.2f, 0.018f, 0.22f), material);
                break;
            case CosmeticKind.Wristband:
                OnBone(root, animator, HumanBodyBones.LeftHand, PrimitiveType.Cylinder, "Wristband", Vector3.zero, new Vector3(0.07f, 0.03f, 0.07f), material);
                OnBone(root, animator, HumanBodyBones.RightHand, PrimitiveType.Cylinder, "Wristband", Vector3.zero, new Vector3(0.07f, 0.03f, 0.07f), material);
                break;
            case CosmeticKind.Socks:
                OnBone(root, animator, HumanBodyBones.LeftFoot, PrimitiveType.Cylinder, "Sock", new Vector3(0f, 0.08f, 0f), new Vector3(0.11f, 0.06f, 0.11f), material);
                OnBone(root, animator, HumanBodyBones.RightFoot, PrimitiveType.Cylinder, "Sock", new Vector3(0f, 0.08f, 0f), new Vector3(0.11f, 0.06f, 0.11f), material);
                break;
            case CosmeticKind.Glasses:
                OnBone(root, animator, HumanBodyBones.Head, PrimitiveType.Cube, "Glasses", new Vector3(0f, 0.07f, 0.1f), new Vector3(0.18f, 0.04f, 0.02f), material);
                break;
            case CosmeticKind.Boots:
                // On an APS2 body the trainers took the colour already
                if (!apsBody) {
                    OnBone(root, animator, HumanBodyBones.LeftFoot, PrimitiveType.Cube, "Boot", new Vector3(0f, -0.04f, 0.05f), new Vector3(0.12f, 0.1f, 0.26f), material);
                    OnBone(root, animator, HumanBodyBones.RightFoot, PrimitiveType.Cube, "Boot", new Vector3(0f, -0.04f, 0.05f), new Vector3(0.12f, 0.1f, 0.26f), material);
                }
                break;
        }
    }

    // A shape placed relative to a bone in the athlete's own axes (up, forward), then fixed to the bone
    static void OnBone(Transform root, Animator animator, HumanBodyBones bone, PrimitiveType type, string name, Vector3 offset, Vector3 scale, Material material) {
        Transform target = animator != null && animator.isHuman ? animator.GetBoneTransform(bone) : null;
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        Object.Destroy(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = material;
        go.transform.rotation = root.rotation;
        go.transform.localScale = scale;
        go.transform.position = (target != null ? target.position : root.position) + root.rotation * offset;
        go.transform.SetParent(target != null ? target : root, true);
    }

    static Transform FindBone(Transform root, string bone) {
        if (string.IsNullOrEmpty(bone)) return null;
        foreach (var t in root.GetComponentsInChildren<Transform>()) {
            if (t.name.ToLower().Contains(bone.ToLower())) return t;
        }
        return null;
    }
}
