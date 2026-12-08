using System;
using System.Collections.Generic;

// Kits colour an athlete's shirt and body in matches. Balls colour the match ball. Items come from ItemCatalog (the item
// editor's database), and some add stats when worn (see ItemDef). Permanent items are always on sale. Seasonal kits are made from the season number and are only on
// sale during their season, so the shop always has something new to buy. That's the renewable sink for coins.
// Kit, Ball, Headband, Boots and NameTag keep their numbers: saves and the match wire format use them.
public enum CosmeticKind { Kit, Ball, Headband, Boots, NameTag, Wristband, Socks, Glasses, Hat, Shorts, Backpack }

public static class Cosmetics {
    // Id 0 is the free default: the team's own colour for a kit, the cream ball for a ball
    public const int DefaultKit = 0;
    public const int DefaultBall = 0;

    // Seasonal kit ids are 1000 + season * 10 + slot, so each id says which season it belongs to
    const int SeasonalBase = 1000;

    // No built-in items: the shop is filled in the Item Editor (Netball > Items > Item Editor), which saves them to
    // Resources/Items/ItemDatabase.asset. Until a database exists, the shop is empty.
    static readonly ItemDef[] PermanentItems = { };

    static readonly string[] SeasonalNames = { "CORAL", "AMBER", "LIME", "TEAL", "SKY", "INDIGO", "PLUM", "ROSE", "MINT", "BRONZE", "SLATE", "CRIMSON" };

    static ItemDef Permanent(int id, CosmeticKind kind, string name, float r, float g, float b, int coins) {
        return new ItemDef { id = id, kind = kind, name = name, r = r, g = g, b = b, coins = coins, season = -1, shopOrder = id };
    }

    public static IEnumerable<ItemDef> BuiltIn() {
        yield break;
    }

    // A seasonal kit. Each season and slot lands on a colour far from the ones before it (golden-angle spacing), and the
    // price rises with the season like the training prices do.
    static ItemDef SeasonalKit(int season, int slot) {
        double hue = (season * 0.618034 + slot * 0.5) % 1.0;
        float r, g, b;
        HsvToRgb((float)hue, 0.7f, 0.92f, out r, out g, out b);
        int nameIndex = Math.Min(SeasonalNames.Length - 1, (int)(hue * SeasonalNames.Length));
        return new ItemDef {
            id = SeasonalBase + season * 10 + slot,
            kind = CosmeticKind.Kit,
            name = "S" + (season + 1) + " " + SeasonalNames[nameIndex],
            r = r, g = g, b = b,
            coins = (int)Math.Round(EconomyTuning.SeasonalKitCost * (1.0 + EconomyTuning.TrainingPriceRisePerSeason * season)),
            season = season,
            shopOrder = -100 + slot,
        };
    }

    // A seasonal kit by id. False for any other id.
    public static bool TryFindSeasonal(int id, out ItemDef item) {
        if (id >= SeasonalBase && id < SeasonalBase + 10000) {
            int season = (id - SeasonalBase) / 10;
            int slot = (id - SeasonalBase) % 10;
            if (slot < EconomyTuning.SeasonalKitsPerSeason) {
                item = SeasonalKit(season, slot);
                return true;
            }
        }
        item = null;
        return false;
    }

    // The item for an id, whether or not it's on sale now. False for an unknown id.
    public static bool TryFind(int id, out ItemDef item) {
        return ItemCatalog.TryFind(id, out item);
    }

    // Everything in the shop in `season`: this season's kits, then the catalog's items that are on sale
    public static List<ItemDef> ForSale(int season) {
        var items = new List<ItemDef>();
        for (int slot = 0; slot < EconomyTuning.SeasonalKitsPerSeason; slot++) {
            items.Add(SeasonalKit(season, slot));
        }
        // An item that is one colour of another is sold through that item's card
        foreach (var d in ItemCatalog.All) {
            if (d.colourOf == 0 && d.inShop && d.priceType != PriceType.NotSold && (d.Permanent || d.season == season)) items.Add(d);
        }
        return items;
    }

    // The colours on sale for a shop card, in shop order. Empty for an item sold as it is.
    public static List<ItemDef> ColoursFor(int id, int season) {
        var colours = new List<ItemDef>();
        foreach (var d in ItemCatalog.All) {
            if (d.colourOf == id && IsForSale(d.id, season)) colours.Add(d);
        }
        return colours;
    }

    public static bool IsForSale(int id, int season) {
        ItemDef item;
        if (TryFindSeasonal(id, out item)) return item.season == season;
        if (!TryFind(id, out item)) return false;
        return item.inShop && item.priceType != PriceType.NotSold && (item.Permanent || item.season == season);
    }

    // Seasonal kit ids are taken: database items can't use them
    public static bool IsReservedId(int id) {
        return id >= SeasonalBase && id < SeasonalBase + 10000;
    }

    // The name shown in menus. The default kit is the team's colour.
    public static string KitName(int kit) {
        ItemDef item;
        return kit != DefaultKit && TryFind(kit, out item) ? item.name : "TEAM";
    }

    static void HsvToRgb(float h, float s, float v, out float r, out float g, out float b) {
        float c = v * s;
        float x = c * (1f - Math.Abs((h * 6f) % 2f - 1f));
        float m = v - c;
        float r1, g1, b1;
        int sector = (int)(h * 6f) % 6;
        switch (sector) {
            case 0: r1 = c; g1 = x; b1 = 0f; break;
            case 1: r1 = x; g1 = c; b1 = 0f; break;
            case 2: r1 = 0f; g1 = c; b1 = x; break;
            case 3: r1 = 0f; g1 = x; b1 = c; break;
            case 4: r1 = x; g1 = 0f; b1 = c; break;
            default: r1 = c; g1 = 0f; b1 = x; break;
        }
        r = r1 + m;
        g = g1 + m;
        b = b1 + m;
    }
}
