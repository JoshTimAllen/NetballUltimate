using System.Collections.Generic;
using AdvancedPeopleSystem;
using UnityEngine;

// Every item in the game, as one asset: Resources/Items/ItemDatabase.asset. Edit it with Netball > Items > Item Editor.
// The economy reads the plain ItemDef data through ItemCatalog; the Unity-only parts (icon, model) are looked up here.
// With no asset, ItemCatalog uses the built-in items in Cosmetics.
[CreateAssetMenu(menuName = "Netball/Item Database", fileName = "ItemDatabase")]
public class ItemDatabase : ScriptableObject {
    public const string ResourcePath = "Items/ItemDatabase";

    [System.Serializable]
    public class Entry {
        public ItemDef def = new ItemDef();
        public Sprite icon;               // shown in the shop and inventory
        public GameObject model;          // worn model. None: the item is drawn from simple shapes in its colour
        public string attachBone = "";    // bone the model goes on, by part of its name (Head, Hand, Foot). Empty: the root
        public bool tintModel = true;     // colour the model's renderers in the item colour
        public ApsLook male = new ApsLook();      // the APS2 presets worn on the male body
        public ApsLook female = new ApsLook();    // and on the female body
    }

    // What an item puts on one APS2 body: a CharacterElementsPreset for the item's clothing slot (ItemDef.apsElement) and one
    // for the second slot (ItemDef.apsElement2, the shorts of a kit). An empty preset (no mesh) means no preset for that slot.
    // CharacterCustomization.SetElementByPreset loads it and hides the body parts the preset covers.
    [System.Serializable]
    public class ApsLook {
        public CharacterElementsPreset main = new CharacterElementsPreset();
        public CharacterElementsPreset second = new CharacterElementsPreset();

        public CharacterElementsPreset Slot(int slot) {
            var preset = slot == 0 ? main : second;
            return preset != null && preset.mesh != null && preset.mesh.Length > 0 && preset.mesh[0] != null ? preset : null;
        }
    }

    public List<Entry> entries = new List<Entry>();

    // The netball outfit before any items, on each body: the top (main) and the shorts (second). The top takes the team
    // colour. An empty preset falls back to the APS2 preset index in AthleteLook.
    public ApsLook defaultMale = new ApsLook();
    public ApsLook defaultFemale = new ApsLook();

    static ItemDatabase instance;
    static Dictionary<int, Entry> byId;

    public static ItemDatabase Instance {
        get {
            if (instance == null) instance = Resources.Load<ItemDatabase>(ResourcePath);
            return instance;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Register() {
        instance = null;
        byId = null;
        ItemCatalog.Source = Defs;
        ItemCatalog.HasLook = (id, body) => Preset(id, body, 0) != null;
    }

#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoadMethod]
    static void RegisterInEditor() {
        Register();
    }
#endif

    static IEnumerable<ItemDef> Defs() {
        var db = Instance;
        if (db == null) return null;
        var defs = new List<ItemDef>();
        foreach (var e in db.entries) if (e != null && e.def != null) defs.Add(e.def);
        return defs;
    }

    // Call after editing entries, so the catalog and lookups see the change
    public void Reload() {
        instance = this;
        byId = null;
        ItemCatalog.Load(Defs());
    }

    static Entry Find(int id) {
        if (byId == null) {
            byId = new Dictionary<int, Entry>();
            var db = Instance;
            if (db != null) {
                foreach (var e in db.entries) {
                    if (e != null && e.def != null && !byId.ContainsKey(e.def.id)) byId[e.def.id] = e;
                }
            }
        }
        Entry found;
        return byId.TryGetValue(id, out found) ? found : null;
    }

    public static Sprite Icon(int id) { var e = Find(id); return e != null ? e.icon : null; }
    public static GameObject Model(int id) { var e = Find(id); return e != null ? e.model : null; }
    // The APS2 preset an item wears in slot 0 (its clothing slot) or 1 (the second slot) on a body, or null
    public static CharacterElementsPreset Preset(int id, int body, int slot) {
        var e = Find(id);
        if (e == null) return null;
        return (body == 1 ? e.female : e.male).Slot(slot);
    }

    // The default outfit's preset in slot 0 (top) or 1 (shorts) on a body, or null
    public static CharacterElementsPreset DefaultPreset(int body, int slot) {
        var db = Instance;
        if (db == null) return null;
        var look = body == 1 ? db.defaultFemale : db.defaultMale;
        return look != null ? look.Slot(slot) : null;
    }

    public static string Bone(int id) { var e = Find(id); return e != null ? e.attachBone : ""; }
    public static bool TintModel(int id) { var e = Find(id); return e == null || e.tintModel; }
}
