using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Netball > Items > Item Editor: makes and edits every item in Resources/Items/ItemDatabase.asset. Pick an item on the
// left, edit it on the right. Items set to In Shop appear in the game's shop; Real Money items need a store product ID.
public class ItemEditorWindow : EditorWindow {
    const string AssetPath = "Assets/Resources/Items/ItemDatabase.asset";
    static readonly string[] StatNames = { "Speed", "Agility", "Accuracy", "Height", "Jump", "Reach" };

    ItemDatabase db;
    SerializedObject serialized;
    int selected = -1;
    string search = "";
    int kindFilter = -1;          // -1 for all kinds, BasicFilter for the basic kits
    const int BasicFilter = 1000;
    Vector2 listScroll, detailScroll;
    int previewLevel;

    [MenuItem("Netball/Items/Item Editor")]
    static void Open() {
        GetWindow<ItemEditorWindow>("Item Editor").minSize = new Vector2(760, 480);
    }

    void OnEnable() {
        db = AssetDatabase.LoadAssetAtPath<ItemDatabase>(AssetPath);
        serialized = db != null ? new SerializedObject(db) : null;
    }

    void OnGUI() {
        if (db == null) {
            DrawNoDatabase();
            return;
        }
        serialized.Update();
        EditorGUILayout.BeginHorizontal();
        DrawList();
        DrawDetail();
        EditorGUILayout.EndHorizontal();
        if (serialized.ApplyModifiedProperties()) db.Reload();
    }

    void DrawNoDatabase() {
        EditorGUILayout.HelpBox("There is no item database yet. Until there is, the game uses the built-in items.", MessageType.Info);
        if (GUILayout.Button("Create database with the built-in items", GUILayout.Height(30))) CreateDatabase(true);
        if (GUILayout.Button("Create an empty database")) CreateDatabase(false);
    }

    void CreateDatabase(bool withBuiltIn) {
        Directory.CreateDirectory(Path.GetDirectoryName(AssetPath));
        db = CreateInstance<ItemDatabase>();
        if (withBuiltIn) {
            foreach (var def in Cosmetics.BuiltIn()) db.entries.Add(new ItemDatabase.Entry { def = def });
        }
        AssetDatabase.CreateAsset(db, AssetPath);
        AssetDatabase.SaveAssets();
        serialized = new SerializedObject(db);
        db.Reload();
    }

    // ----- Left: the item list -----

    void DrawList() {
        EditorGUILayout.BeginVertical(GUILayout.Width(260));
        search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField);
        var kinds = new List<string> { "All kinds" };
        kinds.AddRange(System.Enum.GetNames(typeof(CosmeticKind)));
        kinds.Add("Basic kits (countries)");
        int pick = kindFilter == BasicFilter ? kinds.Count - 1 : kindFilter + 1;
        pick = EditorGUILayout.Popup(pick, kinds.ToArray());
        kindFilter = pick == kinds.Count - 1 ? BasicFilter : pick - 1;

        listScroll = EditorGUILayout.BeginScrollView(listScroll);
        for (int i = 0; i < db.entries.Count; i++) {
            var e = db.entries[i];
            if (!Matches(e.def)) continue;
            EditorGUILayout.BeginHorizontal(i == selected ? "SelectionRect" : GUIStyle.none);
            Rect swatch = GUILayoutUtility.GetRect(18, 18, GUILayout.Width(18));
            if (e.icon != null) GUI.DrawTexture(swatch, AssetPreview.GetAssetPreview(e.icon) ?? e.icon.texture, ScaleMode.ScaleToFit);
            else EditorGUI.DrawRect(swatch, new Color(e.def.r, e.def.g, e.def.b));
            string label = e.def.id + "  " + e.def.name + "  (" + (e.def.IsBasicKit ? "Basic kit" : e.def.kind.ToString()) + ")" + (e.def.inShop || e.def.IsBasicKit ? "" : "  hidden");
            if (GUILayout.Button(label, EditorStyles.label)) {
                selected = i;
                GUI.FocusControl(null);
            }
            EditorGUILayout.EndHorizontal();
        }
        EditorGUILayout.EndScrollView();

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("New")) AddEntry(kindFilter == BasicFilter
            ? new ItemDef { id = NextId(), kind = CosmeticKind.Kit, basicKit = true, inShop = false, priceType = PriceType.NotSold, apsElement = 2, apsElement2 = 3 }
            : new ItemDef { id = NextId(), kind = kindFilter >= 0 ? (CosmeticKind)kindFilter : CosmeticKind.Headband });
        GUI.enabled = selected >= 0 && selected < db.entries.Count;
        if (GUILayout.Button("Duplicate")) {
            var copy = db.entries[selected].def.Clone();
            copy.id = NextId();
            copy.name += " COPY";
            AddEntry(copy, db.entries[selected]);
        }
        if (GUILayout.Button("Delete") && EditorUtility.DisplayDialog("Delete item",
                "Delete " + db.entries[selected].def.name + "? Saves that own it keep the id, but the item stops showing.", "Delete", "Cancel")) {
            Undo.RecordObject(db, "Delete item");
            db.entries.RemoveAt(selected);
            selected = -1;
            Save();
        }
        GUI.enabled = true;
        EditorGUILayout.EndHorizontal();
        if (GUILayout.Button("Import missing built-in items")) ImportBuiltIn();
        if (GUILayout.Button(new GUIContent("Hide covered body parts (all)", "For every clothing preset, works out which body parts it covers and adds them to its hide parts, so skin can't show through"))) {
            Undo.RecordObject(db, "Hide covered body parts");
            Debug.Log("[Items] " + BodyCover.FillDatabase(db));
            Save();
        }
        EditorGUILayout.EndVertical();
    }

    bool Matches(ItemDef d) {
        if (kindFilter == BasicFilter) { if (!d.IsBasicKit) return false; }
        else if (kindFilter >= 0 && (int)d.kind != kindFilter) return false;
        if (string.IsNullOrEmpty(search)) return true;
        return d.name.ToLower().Contains(search.ToLower()) || d.id.ToString() == search;
    }

    void AddEntry(ItemDef def, ItemDatabase.Entry from = null) {
        Undo.RecordObject(db, "Add item");
        var entry = new ItemDatabase.Entry { def = def };
        if (from != null) {
            entry.icon = from.icon;
            entry.model = from.model;
            entry.attachBone = from.attachBone;
            entry.tintModel = from.tintModel;
        }
        db.entries.Add(entry);
        selected = db.entries.Count - 1;
        search = "";
        Save();
    }

    void ImportBuiltIn() {
        Undo.RecordObject(db, "Import built-in items");
        foreach (var def in Cosmetics.BuiltIn()) {
            if (!db.entries.Any(e => e.def.id == def.id)) db.entries.Add(new ItemDatabase.Entry { def = def });
        }
        Save();
    }

    int NextId() {
        int id = 1;
        foreach (var e in db.entries) id = Mathf.Max(id, e.def.id + 1);
        while (Cosmetics.IsReservedId(id)) id++;
        return id;
    }

    // ----- Right: the selected item -----

    void DrawDetail() {
        EditorGUILayout.BeginVertical();
        if (selected < 0 || selected >= db.entries.Count) {
            EditorGUILayout.HelpBox("Pick an item on the left, or press New.", MessageType.None);
            DrawProblems();
            EditorGUILayout.EndVertical();
            return;
        }
        detailScroll = EditorGUILayout.BeginScrollView(detailScroll);
        SerializedProperty entry = serialized.FindProperty("entries").GetArrayElementAtIndex(selected);
        SerializedProperty def = entry.FindPropertyRelative("def");
        ItemDef d = db.entries[selected].def;

        DrawPreview(db.entries[selected]);

        Header("Item");
        Field(def, "id", "Id (never reuse)");
        Field(def, "name");
        EditorGUILayout.PropertyField(def.FindPropertyRelative("description"), new GUIContent("Description"));
        Field(def, "kind");
        if (d.kind == CosmeticKind.Kit) {
            Field(def, "basicKit", "Basic kit");
            if (d.basicKit) {
                EditorGUILayout.LabelField(" ", "A country's own kit: free, never in the shop or an inventory. Every team playing as the country wears it.", EditorStyles.miniLabel);
            } else {
                Field(def, "teamKit", "Team kit");
                EditorGUILayout.LabelField(" ", d.teamKit ? "Dresses every athlete in a team (7). It goes over the country's basic kit. Price it well above a single kit."
                    : "Off: one athlete wears it.", EditorStyles.miniLabel);
            }
            Field(def, "country", "Country");
            EditorGUILayout.LabelField(" ", d.basicKit ? "The country this kit makes playable (upper case, as shown in the game)."
                : string.IsNullOrEmpty(d.country) ? "Empty: any team can wear it." : "Only a team playing as " + d.country + " can wear it.", EditorStyles.miniLabel);
        }
        // Male, female or all bodies. Kits show the choice by name; a team kit's choice is also which teams can use it.
        SerializedProperty gender = def.FindPropertyRelative("gender");
        gender.enumValueIndex = EditorGUILayout.Popup(d.kind == CosmeticKind.Kit ? "Kit for" : "Who can wear it", gender.enumValueIndex,
            new[] { "All (male and female)", "Male only", "Female only" });
        string genderNote = !d.IsTeamKit ? (d.gender == ItemGender.Mixed ? "Any athlete. The game shows no label." : "")
            : d.gender == ItemGender.Mixed ? "Any team: male, female or mixed."
            : "The " + d.gender.ToString().ToLower() + " team, or the " + d.gender.ToString().ToLower() + " athletes of the mixed team.";
        if (genderNote.Length > 0) EditorGUILayout.LabelField(" ", genderNote, EditorStyles.miniLabel);
        Field(def, "rarity");
        Color colour = EditorGUILayout.ColorField("Colour", new Color(d.r, d.g, d.b));
        def.FindPropertyRelative("r").floatValue = colour.r;
        def.FindPropertyRelative("g").floatValue = colour.g;
        def.FindPropertyRelative("b").floatValue = colour.b;

        Header("Look");
        EditorGUILayout.PropertyField(entry.FindPropertyRelative("icon"), new GUIContent("Icon"));
        EditorGUILayout.PropertyField(entry.FindPropertyRelative("model"), new GUIContent("Worn model", "Empty: drawn from simple shapes in the colour"));
        if (db.entries[selected].model != null) {
            EditorGUILayout.PropertyField(entry.FindPropertyRelative("attachBone"), new GUIContent("Attach to bone", "Part of the bone name: Head, Hand, Foot. Empty: the athlete's root"));
            EditorGUILayout.PropertyField(entry.FindPropertyRelative("tintModel"), new GUIContent("Tint in colour"));
        }

        DrawApsLook(entry, def, d);

        Header("Shop");
        Field(def, "inShop", "In shop");
        Field(def, "priceType", "Sold for");
        switch (d.priceType) {
            case PriceType.Coins:
                Field(def, "coins", "Coins");
                EditorGUILayout.LabelField(" ", "Or " + EconomyService.GemPriceFor(d.coins) + " gems", EditorStyles.miniLabel);
                break;
            case PriceType.Gems:
                Field(def, "gems", "Gems");
                break;
            case PriceType.RealMoney:
                Field(def, "iapProductId", "Store product ID");
                Field(def, "usd", "List price (USD)");
                EditorGUILayout.HelpBox("Add this product ID to the store (Unity IAP / Play / App Store). EconomyService.StoreProductIds() lists every product, and GrantPurchase gives the item when a purchase completes.", MessageType.None);
                break;
        }
        Field(def, "shopOrder", "Shop order (low first)");
        bool seasonal = d.season >= 0;
        bool nowSeasonal = EditorGUILayout.Toggle("Only in one season", seasonal);
        if (nowSeasonal != seasonal) def.FindPropertyRelative("season").intValue = nowSeasonal ? EconomyService.SeasonNumber(System.DateTime.Now) : -1;
        if (nowSeasonal) {
            var season = def.FindPropertyRelative("season");
            season.intValue = Mathf.Max(0, EditorGUILayout.IntField("Season (1 = first)", season.intValue + 1) - 1);
        }
        EditorGUILayout.PropertyField(def.FindPropertyRelative("colourOf"), new GUIContent("Colour of item id", "The shop card this item is one colour of: the shop shows that card, and the buyer picks this colour. 0: its own card"));

        Header("Stats and upgrades");
        Field(def, "maxLevel", "Max level (0 = no upgrades)");
        if (d.maxLevel > 0) {
            Field(def, "upgradeBaseCost", "Coins for level 1");
            Field(def, "upgradeCostGrowth", "Each level costs x");
        }
        EnsureLength(def.FindPropertyRelative("baseBonus"));
        EnsureLength(def.FindPropertyRelative("bonusPerLevel"));
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.LabelField("Stat", EditorStyles.miniBoldLabel, GUILayout.Width(80));
        EditorGUILayout.LabelField("Base %", EditorStyles.miniBoldLabel, GUILayout.Width(70));
        if (d.maxLevel > 0) EditorGUILayout.LabelField("Per level %", EditorStyles.miniBoldLabel, GUILayout.Width(80));
        EditorGUILayout.LabelField("At max", EditorStyles.miniBoldLabel);
        EditorGUILayout.EndHorizontal();
        for (int s = 0; s < AthleteStats.Count; s++) {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(StatNames[s], GUILayout.Width(80));
            Percent(def.FindPropertyRelative("baseBonus").GetArrayElementAtIndex(s), 70);
            if (d.maxLevel > 0) Percent(def.FindPropertyRelative("bonusPerLevel").GetArrayElementAtIndex(s), 80);
            float max = d.Bonus(s, d.maxLevel);
            EditorGUILayout.LabelField(max == 0f ? "" : (max * 100f).ToString("+0.#;-0.#") + "%" + (Mathf.Abs(max) > EconomyTuning.MaxItemBonus ? "  (capped)" : ""));
            EditorGUILayout.EndHorizontal();
        }
        EditorGUILayout.LabelField("All worn items together add at most " + (EconomyTuning.MaxItemBonus * 100f) + "% to a stat.", EditorStyles.miniLabel);
        if (d.maxLevel > 0) {
            int total = 0;
            for (int l = 0; l < d.maxLevel; l++) total += d.UpgradeCost(l);
            EditorGUILayout.LabelField("Upgrades", "Level 1: " + d.UpgradeCost(0).ToString("N0") + "   all levels: " + total.ToString("N0") + " coins");
        }
        EditorGUILayout.LabelField("Sells for", Mathf.FloorToInt(d.coins * EconomyTuning.ItemSellRefund).ToString("N0") + " coins, plus " +
            Mathf.RoundToInt(EconomyTuning.ItemSellRefund * 100f) + "% of upgrades");

        EditorGUILayout.Space();
        DrawProblems();
        EditorGUILayout.EndScrollView();
        EditorGUILayout.EndVertical();
    }

    void DrawPreview(ItemDatabase.Entry e) {
        EditorGUILayout.BeginHorizontal();
        Rect box = GUILayoutUtility.GetRect(96, 96, GUILayout.Width(96), GUILayout.Height(96));
        EditorGUI.DrawRect(box, new Color(0.15f, 0.15f, 0.15f));
        Texture preview = e.icon != null ? (Texture)(AssetPreview.GetAssetPreview(e.icon) ?? e.icon.texture)
            : e.model != null ? AssetPreview.GetAssetPreview(e.model) : null;
        if (preview != null) GUI.DrawTexture(box, preview, ScaleMode.ScaleToFit);
        else EditorGUI.DrawRect(new Rect(box.x + 24, box.y + 24, 48, 48), new Color(e.def.r, e.def.g, e.def.b));
        EditorGUILayout.BeginVertical();
        GUILayout.Label(e.def.name, EditorStyles.boldLabel);
        GUILayout.Label(e.def.rarity + " " + e.def.kind + (e.def.gender == ItemGender.Mixed ? "" : "  ·  " + e.def.gender.ToString().ToUpper() + " ONLY"));
        GUILayout.Label(PriceText(e.def));
        EditorGUILayout.EndVertical();
        EditorGUILayout.EndHorizontal();
    }

    // ----- The look on the APS2 body: which clothing slot, and which preset on each body -----

    static readonly string[] ApsSlotNames = { "None (simple shapes in the colour)", "Hat", "Shirt", "Pants / shorts", "Shoes", "Accessory", "Backpack" };
    static readonly int[] ApsSlotElements = { -1, 1, 2, 3, 4, 5, 8 };   // CharacterElementType values
    static AdvancedPeopleSystem.CharacterSettings maleSettings, femaleSettings;

    static string[] PresetNames(AdvancedPeopleSystem.CharacterSettings settings, int element, string none) {
        var names = new List<string> { none };
        if (settings != null) {
            List<AdvancedPeopleSystem.CharacterElementsPreset> presets = null;
            switch (element) {
                case 1: presets = settings.hatsPresets; break;
                case 2: presets = settings.shirtsPresets; break;
                case 3: presets = settings.pantsPresets; break;
                case 4: presets = settings.shoesPresets; break;
                case 5: presets = settings.accessoryPresets; break;
                case 8: presets = settings.item1Presets; break;
            }
            if (presets != null) for (int i = 0; i < presets.Count; i++) names.Add(i + "  " + presets[i].name);
        }
        return names.ToArray();
    }

    // One body's preset for one slot: the CharacterElementsPreset itself, and a list to copy one from APS2's settings
    void DrawPresetSlot(SerializedProperty preset, AdvancedPeopleSystem.CharacterSettings settings, int element, string label, string none, System.Func<ItemDatabase.ApsLook, AdvancedPeopleSystem.CharacterElementsPreset> get, bool female) {
        EditorGUILayout.PropertyField(preset, new GUIContent(label), true);
        int pick = EditorGUILayout.Popup("   Copy from the pack", 0, PresetNames(settings, element, "Pick a preset to copy"));
        if (pick <= 0 || settings == null) return;
        var list = element == 1 ? settings.hatsPresets : element == 2 ? settings.shirtsPresets : element == 3 ? settings.pantsPresets :
            element == 4 ? settings.shoesPresets : element == 5 ? settings.accessoryPresets : settings.item1Presets;
        var source = list[pick - 1];
        serialized.ApplyModifiedProperties();
        var target = get(female ? db.entries[selected].female : db.entries[selected].male);
        target.name = source.name;
        target.Icon = source.Icon;
        target.mesh = (Mesh[])source.mesh.Clone();
        target.hideParts = source.hideParts != null ? (string[])source.hideParts.Clone() : new string[0];
        target.mats = source.mats != null ? (Material[])source.mats.Clone() : new Material[0];
        EditorUtility.SetDirty(db);
        db.Reload();
        serialized.Update();
        GUIUtility.ExitGUI();
    }

    void DrawApsLook(SerializedProperty entry, SerializedProperty def, ItemDef d) {
        if (maleSettings == null) maleSettings = AssetDatabase.LoadAssetAtPath<AdvancedPeopleSystem.CharacterSettings>("Assets/AdvancedPeopleSystem2/Settings/MaleSettings.asset");
        if (femaleSettings == null) femaleSettings = AssetDatabase.LoadAssetAtPath<AdvancedPeopleSystem.CharacterSettings>("Assets/AdvancedPeopleSystem2/Settings/FemaleSettings.asset");

        Header("Look on the athlete (Advanced People System 2)");
        var element = def.FindPropertyRelative("apsElement");
        int slot = Mathf.Max(0, System.Array.IndexOf(ApsSlotElements, element.intValue));
        slot = EditorGUILayout.Popup("Clothing slot", slot, ApsSlotNames);
        element.intValue = ApsSlotElements[slot];
        if (element.intValue < 0) {
            EditorGUILayout.LabelField(" ", "Wristbands and socks are drawn on the body's bones. Boots colour the trainers.", EditorStyles.miniLabel);
            return;
        }
        EditorGUILayout.LabelField(" ", "Each body wears its own CharacterElementsPreset. CharacterCustomization loads it and hides the body parts it lists.", EditorStyles.miniLabel);
        if (GUILayout.Button(new GUIContent("Hide the body parts it covers", "Adds every body part this item's presets cover to their hide parts, so skin can't show through"))) {
            Undo.RecordObject(db, "Hide covered body parts");
            Debug.Log("[Items] " + BodyCover.FillEntry(db.entries[selected]));
            Save();
            GUIUtility.ExitGUI();
        }
        var male = entry.FindPropertyRelative("male");
        var female = entry.FindPropertyRelative("female");
        DrawPresetSlot(male.FindPropertyRelative("main"), maleSettings, element.intValue, "Male preset", "", l => l.main, false);
        DrawPresetSlot(female.FindPropertyRelative("main"), femaleSettings, element.intValue, "Female preset", "", l => l.main, true);
        EditorGUILayout.PropertyField(def.FindPropertyRelative("apsTint"), new GUIContent("Tint in the item colour", "Off: the preset's own textures"));
        var e = db.entries[selected];
        if (e.male.Slot(0) == null && e.female.Slot(0) == null) EditorGUILayout.HelpBox("Give at least one body a preset (with a mesh), or no athlete can wear this.", MessageType.Warning);
        else if (e.male.Slot(0) == null || e.female.Slot(0) == null) EditorGUILayout.LabelField(" ", "Only one body has a preset, so only that body can wear it.", EditorStyles.miniLabel);

        // A shirt and shorts kit: the second slot is the shorts
        var element2 = def.FindPropertyRelative("apsElement2");
        int slot2 = Mathf.Max(0, System.Array.IndexOf(ApsSlotElements, element2.intValue));
        slot2 = EditorGUILayout.Popup("Second slot", slot2, ApsSlotNames);
        element2.intValue = ApsSlotElements[slot2];
        if (element2.intValue < 0) return;
        DrawPresetSlot(male.FindPropertyRelative("second"), maleSettings, element2.intValue, "Male preset 2", "", l => l.second, false);
        DrawPresetSlot(female.FindPropertyRelative("second"), femaleSettings, element2.intValue, "Female preset 2", "", l => l.second, true);
    }

    static string PriceText(ItemDef d) {
        switch (d.priceType) {
            case PriceType.Coins: return d.coins.ToString("N0") + " coins";
            case PriceType.Gems: return d.gems + " gems";
            case PriceType.RealMoney: return "$" + d.usd.ToString("0.00") + "  (" + d.iapProductId + ")";
            default: return "Not sold";
        }
    }

    // Mistakes that would break saves or the store
    void DrawProblems() {
        var problems = new List<string>();
        var ids = new HashSet<int>();
        var products = new HashSet<string>();
        foreach (var e in db.entries) {
            var d = e.def;
            if (d.id <= 0) problems.Add(d.name + ": the id must be above 0");
            else if (Cosmetics.IsReservedId(d.id)) problems.Add(d.name + ": ids 1000 to 10999 are seasonal kits");
            else if (!ids.Add(d.id)) problems.Add(d.name + ": id " + d.id + " is used twice");
            if (d.priceType == PriceType.RealMoney) {
                if (string.IsNullOrEmpty(d.iapProductId)) problems.Add(d.name + ": a real money item needs a store product ID");
                else if (!products.Add(d.iapProductId) || EconomyCatalog.Packs.Any(p => p.productId == d.iapProductId)) problems.Add(d.name + ": product ID " + d.iapProductId + " is used twice");
            }
            if (d.kind == CosmeticKind.Ball && d.HasStats) problems.Add(d.name + ": balls aren't worn, so their stats do nothing");
            if (d.IsTeamKit && d.HasStats) problems.Add(d.name + ": a team kit changes looks only, so its stats do nothing");
            if (d.IsBasicKit && string.IsNullOrEmpty(d.country)) problems.Add(d.name + ": a basic kit needs its country");
            if (d.IsBasicKit && d.inShop) problems.Add(d.name + ": basic kits are free, so they aren't sold in the shop");
        }
        foreach (string p in problems) EditorGUILayout.HelpBox(p, MessageType.Warning);
    }

    static void Header(string title) {
        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
    }

    static void Field(SerializedProperty parent, string name, string label = null) {
        var p = parent.FindPropertyRelative(name);
        EditorGUILayout.PropertyField(p, new GUIContent(label ?? ObjectNames.NicifyVariableName(name)));
    }

    static void EnsureLength(SerializedProperty array) {
        if (array.arraySize != AthleteStats.Count) array.arraySize = AthleteStats.Count;
    }

    // Shown and typed as a percentage, stored as a fraction
    static void Percent(SerializedProperty p, float width) {
        p.floatValue = EditorGUILayout.FloatField(p.floatValue * 100f, GUILayout.Width(width)) / 100f;
    }

    void Save() {
        EditorUtility.SetDirty(db);
        AssetDatabase.SaveAssets();
        serialized = new SerializedObject(db);
        db.Reload();
    }
}

// Works out which APS2 body parts a clothing preset covers, and adds them to the preset's hide parts. CharacterCustomization
// hides a preset's hide parts while it is worn, so the body's skin under the cloth can't show through it as the athlete
// moves. A part counts as covered when nearly all of its skin has the cloth close over it. Parts already listed stay listed.
public static class BodyCover {
    const string MaleBody = "Assets/Netball/AthleteMale.prefab";
    const string FemaleBody = "Assets/Netball/AthleteFemale.prefab";
    const float Reach = 0.045f;     // metres from the skin out to the cloth over it
    const float Covered = 0.9f;     // share of a part's skin the cloth must be over for the part to be hidden
    const float BodyHeight = 1.75f; // metres, to turn the meshes' own units into metres

    // The body parts a preset may hide, by APS2 part name, and how hide parts spell them
    static readonly Dictionary<string, string> Hideable = new Dictionary<string, string> {
        { "CHEST", "Chest" }, { "STOMACH", "Stomach" }, { "SHOULDERS", "Shoulders" }, { "ARMS", "Arms" }, { "HANDS", "Hands" },
        { "HIP", "Hip" }, { "LEGS", "Legs" }, { "SHINUPPER", "ShinUpper" }, { "SHINLOWER", "ShinLower" }, { "FOOT", "Foot" },
    };

    class Part { public string name; public Vector3[] skin; }
    class Body { public List<Part> parts = new List<Part>(); public float unitsPerMetre = 1f; }

    static readonly Dictionary<int, Body> bodies = new Dictionary<int, Body>();

    public static string FillDatabase(ItemDatabase db) {
        bodies.Clear();
        var report = new System.Text.StringBuilder();
        report.Append(Fill(db.defaultMale, 0, "default outfit", 2, 3));
        report.Append(Fill(db.defaultFemale, 1, "default outfit", 2, 3));
        foreach (var e in db.entries) if (e != null && e.def != null && e.def.apsElement >= 0) report.Append(FillEntry(e));
        EditorUtility.SetDirty(db);
        return report.Length > 0 ? "Hide parts added:\n" + report : "Every preset already hides the parts it covers";
    }

    public static string FillEntry(ItemDatabase.Entry e) {
        string name = e.def != null ? e.def.name : "item";
        int first = e.def != null ? e.def.apsElement : -1, second = e.def != null ? e.def.apsElement2 : -1;
        return Fill(e.male, 0, name, first, second) + Fill(e.female, 1, name, first, second);
    }

    static string Fill(ItemDatabase.ApsLook look, int body, string name, int firstSlot, int secondSlot) {
        if (look == null) return "";
        return Fill(look.Slot(0), body, name, firstSlot) + Fill(look.Slot(1), body, name, secondSlot);
    }

    // Parts a garment in a slot always hides, however much of them it measures as covered: the chest and stomach under a
    // top, the hips under shorts, the feet in shoes. Not the shoulders: that part runs down the upper arm, so hiding it
    // leaves the arm cut off below a short sleeve
    static string[] AlwaysHidden(int slot) {
        switch ((AdvancedPeopleSystem.CharacterElementType)slot) {
            case AdvancedPeopleSystem.CharacterElementType.Shirt: return new[] { "Chest", "Stomach" };
            case AdvancedPeopleSystem.CharacterElementType.Pants: return new[] { "Hip" };
            case AdvancedPeopleSystem.CharacterElementType.Shoes: return new[] { "Foot" };
        }
        return new string[0];
    }

    static string Fill(AdvancedPeopleSystem.CharacterElementsPreset preset, int bodyIndex, string name, int slot) {
        if (preset == null || preset.mesh == null || preset.mesh.Length == 0 || preset.mesh[0] == null) return "";
        var hide = new List<string>(preset.hideParts ?? new string[0]);
        var added = new List<string>();
        foreach (var label in AlwaysHidden(slot)) {
            if (hide.Exists(h => string.Equals(h, label, System.StringComparison.OrdinalIgnoreCase))) continue;
            hide.Add(label);
            added.Add(label);
        }
        if (added.Count > 0) preset.hideParts = hide.ToArray();
        Body body = BodyFor(bodyIndex);
        if (body == null) return "  " + name + ": no APS2 body to measure against\n";
        float reach = body.unitsPerMetre * Reach;
        var grid = ClothGrid(preset.mesh[0], reach);
        if (grid == null) return "  " + name + ": couldn't read the mesh " + preset.mesh[0].name + "\n";
        foreach (var part in body.parts) {
            string label = Hideable[part.name];
            if (hide.Exists(h => string.Equals(h, label, System.StringComparison.OrdinalIgnoreCase))) continue;
            int covered = 0;
            foreach (var v in part.skin) if (Near(grid, v, reach)) covered++;
            if (part.skin.Length > 0 && covered >= part.skin.Length * Covered) {
                hide.Add(label);
                added.Add(label);
            }
        }
        if (added.Count == 0) return "";
        preset.hideParts = hide.ToArray();
        return "  " + name + (bodyIndex == 1 ? " (female) " : " (male) ") + preset.name + ": " + string.Join(", ", added) + "\n";
    }

    // The body's hideable parts, as skin points in the space of the skeleton's first bone (which every APS2 mesh shares)
    static Body BodyFor(int bodyIndex) {
        Body body;
        if (bodies.TryGetValue(bodyIndex, out body)) return body;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(bodyIndex == 1 ? FemaleBody : MaleBody);
        var custom = prefab != null ? prefab.GetComponentInChildren<AdvancedPeopleSystem.CharacterCustomization>(true) : null;
        if (custom == null) return null;
        body = new Body();
        var all = new List<Vector3>();
        foreach (var cp in custom.characterParts) {
            if (cp == null || cp.skinnedMesh == null || cp.skinnedMesh.Count == 0 || cp.skinnedMesh[0] == null) continue;
            Vector3[] skin = BoneSpace(cp.skinnedMesh[0].sharedMesh);
            if (skin == null) continue;
            all.AddRange(skin);
            string key = cp.name.ToUpperInvariant();
            if (Hideable.ContainsKey(key)) body.parts.Add(new Part { name = key, skin = skin });
        }
        if (all.Count == 0) return null;
        // The skeleton may stand along any axis of the bone's space: the body's longest extent is its height
        Vector3 min = all[0], max = all[0];
        foreach (var v in all) { min = Vector3.Min(min, v); max = Vector3.Max(max, v); }
        Vector3 size = max - min;
        body.unitsPerMetre = Mathf.Max(size.x, Mathf.Max(size.y, size.z)) / BodyHeight;
        bodies[bodyIndex] = body;
        return body;
    }

    static Vector3[] BoneSpace(Mesh mesh) {
        if (mesh == null) return null;
        Vector3[] vertices = mesh.vertices;
        Matrix4x4[] bind = mesh.bindposes;
        if (vertices == null || vertices.Length == 0 || bind == null || bind.Length == 0) return null;
        var points = new Vector3[vertices.Length];
        for (int i = 0; i < vertices.Length; i++) points[i] = bind[0].MultiplyPoint3x4(vertices[i]);
        return points;
    }

    // The cloth's surface as points no further apart than half the reach, in a grid of reach-sized cells
    static Dictionary<Vector3Int, List<Vector3>> ClothGrid(Mesh cloth, float reach) {
        Vector3[] points = BoneSpace(cloth);
        if (points == null) return null;
        int[] triangles = cloth.triangles;
        var grid = new Dictionary<Vector3Int, List<Vector3>>();
        float step = reach * 0.5f;
        for (int t = 0; t + 2 < triangles.Length; t += 3) {
            Vector3 a = points[triangles[t]], b = points[triangles[t + 1]], c = points[triangles[t + 2]];
            float edge = Mathf.Max((b - a).magnitude, Mathf.Max((c - b).magnitude, (a - c).magnitude));
            int n = Mathf.Clamp(Mathf.CeilToInt(edge / step), 1, 40);
            for (int i = 0; i <= n; i++) {
                for (int j = 0; i + j <= n; j++) {
                    Vector3 p = a + (b - a) * (i / (float)n) + (c - a) * (j / (float)n);
                    var cell = Cell(p, reach);
                    List<Vector3> list;
                    if (!grid.TryGetValue(cell, out list)) grid[cell] = list = new List<Vector3>();
                    list.Add(p);
                }
            }
        }
        return grid;
    }

    static Vector3Int Cell(Vector3 p, float size) {
        return new Vector3Int(Mathf.FloorToInt(p.x / size), Mathf.FloorToInt(p.y / size), Mathf.FloorToInt(p.z / size));
    }

    static bool Near(Dictionary<Vector3Int, List<Vector3>> grid, Vector3 p, float reach) {
        Vector3Int cell = Cell(p, reach);
        float limit = reach * reach;
        for (int x = -1; x <= 1; x++)
            for (int y = -1; y <= 1; y++)
                for (int z = -1; z <= 1; z++) {
                    List<Vector3> list;
                    if (!grid.TryGetValue(new Vector3Int(cell.x + x, cell.y + y, cell.z + z), out list)) continue;
                    foreach (var q in list) if ((q - p).sqrMagnitude <= limit) return true;
                }
        return false;
    }
}
