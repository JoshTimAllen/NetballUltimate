using System;
using System.Collections.Generic;

// Who can wear an item. Mixed items fit any body, and the UI only labels the other two.
public enum ItemGender { Mixed, Male, Female }

public enum ItemRarity { Common, Rare, Epic, Legendary }

// How the shop sells an item. RealMoney items are bought through the store (IAP) with their product ID and granted by
// EconomyService.GrantPurchase. NotSold items exist only as rewards or grants.
public enum PriceType { Coins, Gems, RealMoney, NotSold }

// One kind of item: what it is, who can wear it, what it costs, and the stats it adds at each level. Plain data, so the
// economy can run without Unity. The item editor (Netball > Items > Item Editor) writes these into the ItemDatabase asset.
[Serializable]
public class ItemDef {
    public int id;                          // unique and never reused: saves store this
    public string name = "NEW ITEM";
    public string description = "";
    public CosmeticKind kind = CosmeticKind.Headband;
    public ItemGender gender = ItemGender.Mixed;
    public ItemRarity rarity = ItemRarity.Common;
    public float r = 1f, g = 1f, b = 1f;    // the item's colour, used when it has no model of its own
    public bool teamKit;                    // a kit for the whole team: it stays in the inventory and every athlete in the team wears it
    public bool basicKit;                   // a country's own kit: free, never sold or kept, worn by any team playing as that country
    public string country = "";             // the country a kit belongs to: only a team playing as it can wear it. Empty: any team

    // ----- Shop -----
    public PriceType priceType = PriceType.Coins;
    public int coins = 1000;                // price in coins. Coin items can also be paid in gems at EconomyService.GemPriceFor
    public int gems;                        // price for Gems items
    public string iapProductId = "";        // store product for RealMoney items
    public float usd;                       // list price for RealMoney items, for reference. The store sets the real price
    public bool inShop = true;
    public int shopOrder;                   // lower comes first
    public int season = -1;                 // the only season it is on sale in, or -1 for always
    public int colourOf;                    // the shop card (item id) this item is one colour of: the buyer picks the colour. 0: its own card

    // ----- Look on the APS2 body (Advanced People System 2). apsElement is the clothing slot: -1 for none (the item is drawn from
    // simple shapes in its colour), else a CharacterElementType: 1 Hat, 2 Shirt, 3 Pants, 4 Shoes, 5 Accessory, 8 Item1 (backpack).
    // The CharacterElementsPreset for each body is on the item's ItemDatabase.Entry (male and female); a body with no preset for
    // the slot can't wear the item. apsTint colours the clothing in the item colour; off keeps the preset's own textures.
    // A kit that is a shirt and shorts uses the second slot for the shorts (apsElement2, -1 for none). -----
    public int apsElement = -1;
    public int apsElement2 = -1;
    public bool apsTint;

    // ----- Stats: bonuses as a fraction of the stat (0.02 = +2%), in AthleteStats order -----
    public float[] baseBonus = new float[AthleteStats.Count];
    public float[] bonusPerLevel = new float[AthleteStats.Count];
    public int maxLevel;                    // 0 for an item that can't be upgraded
    public int upgradeBaseCost = 500;       // coins for level 0 -> 1
    public float upgradeCostGrowth = 1.5f;  // each level costs this much more than the one before

    public bool Permanent { get { return season < 0; } }
    public bool IsTeamKit { get { return kind == CosmeticKind.Kit && teamKit && !basicKit; } }
    public bool IsBasicKit { get { return kind == CosmeticKind.Kit && basicKit; } }
    // Whether a kit can be worn by a team playing as a country ("" for a custom team)
    public bool SuitsCountry(string teamCountry) {
        return string.IsNullOrEmpty(country) || country == teamCountry;
    }
    // Balls and team kits are put in use from the inventory, not worn by one athlete
    public bool Wearable { get { return kind != CosmeticKind.Ball && !IsTeamKit; } }

    // Whether a team kit can be put on a team. A male or female kit goes on its own team, or on the mixed team where it
    // dresses only the athletes it fits. An all-bodies kit goes on any team.
    public bool SuitsTeam(TeamGender team) {
        if (gender == ItemGender.Mixed || team == TeamGender.Mixed) return true;
        return (int)gender - 1 == (int)team;
    }

    public bool Fits(int body) {
        if (gender != ItemGender.Mixed && (int)gender - 1 != body) return false;
        return apsElement < 0 || ItemCatalog.HasLook == null || ItemCatalog.HasLook(id, body);
    }

    // The bonus to one stat at a level, as a fraction
    public float Bonus(int stat, int level) {
        float baseValue = baseBonus != null && stat < baseBonus.Length ? baseBonus[stat] : 0f;
        float perLevel = bonusPerLevel != null && stat < bonusPerLevel.Length ? bonusPerLevel[stat] : 0f;
        return baseValue + perLevel * level;
    }

    public bool HasStats {
        get {
            for (int s = 0; s < AthleteStats.Count; s++) if (Bonus(s, maxLevel) != 0f) return true;
            return false;
        }
    }

    public int UpgradeCost(int level) {
        return (int)Math.Round(upgradeBaseCost * Math.Pow(upgradeCostGrowth, level));
    }

    public ItemDef Clone() {
        var copy = (ItemDef)MemberwiseClone();
        copy.baseBonus = (float[])(baseBonus ?? new float[AthleteStats.Count]).Clone();
        copy.bonusPerLevel = (float[])(bonusPerLevel ?? new float[AthleteStats.Count]).Clone();
        return copy;
    }
}

// One owned copy of an item. It sits in the player's inventory, or on one athlete while they wear it.
[Serializable]
public class ItemInstance {
    public int uid;          // unique on this account
    public int itemId;       // ItemDef.id
    public int level;        // upgrade level, 0 to ItemDef.maxLevel
    public int coinsSpent;   // what was paid for it and its upgrades, for the sell price
}

// Every item that exists. The Unity side (ItemDatabase) fills it from the database asset; with no asset, the built-in
// items in Cosmetics are used, so the economy simulator and tests still run. Seasonal kits are made by Cosmetics.
public static class ItemCatalog {
    static readonly Dictionary<int, ItemDef> items = new Dictionary<int, ItemDef>();
    static readonly List<ItemDef> ordered = new List<ItemDef>();
    static bool loaded;

    // Set by ItemDatabase so the catalog can load itself on first use
    public static Func<IEnumerable<ItemDef>> Source;

    // Set by ItemDatabase: whether an item has an APS2 preset for a body (0 male, 1 female)
    public static Func<int, int, bool> HasLook;

    public static void Load(IEnumerable<ItemDef> defs) {
        items.Clear();
        ordered.Clear();
        foreach (var d in defs) {
            if (d == null || d.id <= 0 || items.ContainsKey(d.id)) continue;
            items[d.id] = d;
            ordered.Add(d);
        }
        ordered.Sort((a, b) => a.shopOrder != b.shopOrder ? a.shopOrder.CompareTo(b.shopOrder) : a.id.CompareTo(b.id));
        loaded = true;
    }

    static void EnsureLoaded() {
        if (loaded) return;
        IEnumerable<ItemDef> source = Source != null ? Source() : null;
        Load(source ?? Cosmetics.BuiltIn());
    }

    public static IReadOnlyList<ItemDef> All { get { EnsureLoaded(); return ordered; } }

    public static bool TryFind(int id, out ItemDef def) {
        EnsureLoaded();
        if (Cosmetics.TryFindSeasonal(id, out def)) return true;
        return items.TryGetValue(id, out def);
    }

    // The countries a team can play as: one for each basic kit, in name order
    public static List<string> Countries() {
        EnsureLoaded();
        var names = new List<string>();
        foreach (var d in ordered) if (d.IsBasicKit && !string.IsNullOrEmpty(d.country) && !names.Contains(d.country)) names.Add(d.country);
        names.Sort(CountryOrder);
        return names;
    }

    // The countries offered first, in this order; the rest follow alphabetically
    public static readonly string[] FirstCountries = { "JAMAICA", "AUSTRALIA", "ENGLAND" };
    public static string DefaultCountry { get { return FirstCountries[0]; } }

    // A country name as the game knows it now. Saves from before Nov 25 2026 can hold the old Great Britain team, which
    // was replaced by England (same kit id, 115)
    public static string CurrentCountry(string country) {
        return country == "GREAT BRITAIN" ? "ENGLAND" : country;
    }

    static int CountryOrder(string a, string b) {
        int ia = Array.IndexOf(FirstCountries, a), ib = Array.IndexOf(FirstCountries, b);
        if (ia < 0) ia = int.MaxValue;
        if (ib < 0) ib = int.MaxValue;
        return ia != ib ? ia.CompareTo(ib) : string.CompareOrdinal(a, b);
    }

    // A country's basic kit, or 0 when it has none
    public static int BasicKit(string country) {
        EnsureLoaded();
        if (string.IsNullOrEmpty(country)) return 0;
        foreach (var d in ordered) if (d.IsBasicKit && d.country == country) return d.id;
        return 0;
    }

    public static bool TryFindProduct(string productId, out ItemDef def) {
        EnsureLoaded();
        foreach (var d in ordered) {
            if (d.priceType == PriceType.RealMoney && d.iapProductId == productId) {
                def = d;
                return true;
            }
        }
        def = null;
        return false;
    }
}
