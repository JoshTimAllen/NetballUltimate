// What real money buys. The store (Unity IAP or whichever is used) sells these product IDs, and EconomyService grants them
// once per transaction. Prices are for the store to show; they are listed here so the ladder can be checked.
public struct GemPack {
    public string productId;
    public float usd;          // list price, for reference. The store sets the real price per region
    public int gems;           // gems granted
    public int coins;          // coins granted with it (only the starter pack has any)
    public bool oncePerPlayer; // the starter offer. It can be bought once, ever

    public GemPack(string productId, float usd, int gems, int coins = 0, bool oncePerPlayer = false) {
        this.productId = productId;
        this.usd = usd;
        this.gems = gems;
        this.coins = coins;
        this.oncePerPlayer = oncePerPlayer;
    }
}

// The price ladder. Gems per dollar rise with the pack size (100 gems a dollar at the bottom, 140 at the top), so bigger
// packs are better value without any pack being a bargain on its own. Gems only buy time to reach the same training
// ceiling everyone else reaches; they never buy power beyond it.
public static class EconomyCatalog {
    public static readonly GemPack[] Packs = {
        new GemPack("gems_100", 0.99f, 100),
        new GemPack("gems_550", 4.99f, 550),
        new GemPack("gems_1200", 9.99f, 1200),
        new GemPack("gems_2600", 19.99f, 2600),
        new GemPack("gems_7000", 49.99f, 7000),
        new GemPack("starter_pack", 1.99f, 300, 5000, true),
    };

    public static bool TryFind(string productId, out GemPack pack) {
        foreach (var p in Packs) {
            if (p.productId == productId) {
                pack = p;
                return true;
            }
        }
        pack = default(GemPack);
        return false;
    }
}
