using System;
using System.Collections.Generic;

// The two biological stats. Dice set them when the athlete is made, and they never change after.
public enum BodyStat { Height, Reach }

// How a dice roll landed. Poor is the bottom quarter of the band and Elite the top 8%.
public enum DiceTier { Poor, Fair, Good, Elite }

// Dice for height and reach. A roll picks a tier by its chance, then a point inside that tier's part of the band.
public static class Dice {
    // Where each tier sits in the band, as a fraction from 0 (bottom) to 1 (top)
    static readonly float[] TierStart = { 0f, 0.25f, 0.75f, 0.92f };
    static readonly float[] TierEnd = { 0.25f, 0.75f, 0.92f, 1f };

    // The offset for a tier at a point f (0 to 1) inside the tier's part of the band. Used for pre-rolled athletes.
    public static float Offset(DiceTier tier, float f) {
        int index = (int)tier;
        float inside = TierStart[index] + f * (TierEnd[index] - TierStart[index]);
        return -EconomyTuning.DiceBand + 2f * EconomyTuning.DiceBand * inside;
    }

    // Rolls one biological stat. Returns the offset in metres from the position's ideal, and the tier it landed in.
    public static float Roll(Random rng, out DiceTier tier) {
        float r = (float)rng.NextDouble();
        float[] chance = EconomyTuning.DiceTierChance;
        int index = chance.Length - 1;
        float cumulative = 0f;
        for (int i = 0; i < chance.Length - 1; i++) {
            cumulative += chance[i];
            if (r < cumulative) {
                index = i;
                break;
            }
        }
        tier = (DiceTier)index;
        float f = TierStart[index] + (float)rng.NextDouble() * (TierEnd[index] - TierStart[index]);
        return -EconomyTuning.DiceBand + 2f * EconomyTuning.DiceBand * f;
    }
}

// The height and reach roll waiting for the next new athlete. It is rolled once, rerolled (for coins) on the new athlete
// screen, and saved, so closing the game doesn't give a free reroll. Making an athlete uses it up and the next one starts
// fresh. Locks keep one stat through rerolls and reset with the roll.
[Serializable]
public class DraftRoll {
    public bool rolled;
    public float heightRoll;
    public float reachRoll;
    public DiceTier heightTier;
    public DiceTier reachTier;
    public bool lockHeight;
    public bool lockReach;
    public int rerolls;              // rerolls paid on this roll

    public bool Locked(BodyStat stat) {
        return stat == BodyStat.Height ? lockHeight : lockReach;
    }
}

// An athlete on the roster. Created with a name, body, look and position. The body, height and reach are set at creation
// and never change. Speed, agility, accuracy and jump come from the position, from training, and from the items worn.
[Serializable]
public class Athlete {
    public int id;
    public string name;               // shown on cards and name tags: first and last name together
    public string firstName;
    public string lastName;
    public int body;                  // 0 male, 1 female. Set at creation, never changed
    public int kit;                   // item id of the kit worn, 0 for the team colour
    public int headband;              // item id of the headband worn, 0 for none
    public int boots;                 // item id of the boots worn, 0 for the default
    public int nameTag;               // item id of the name tag worn, 0 for plain
    public int skinTone;              // AthleteAppearance skin tone, 0 fairest to 5 deepest
    public int hairStyle;             // APS2 hair preset for the body (AthleteAppearance.HairPreset). The last style is none
    public int hairColour;            // AthleteAppearance hair colour
    public int beard;                 // 0 for none, else APS2 beard preset beard - 1. Male body only
    public List<ItemInstance> worn = new List<ItemInstance>();   // the athlete's own inventory: one item per kind at most
    public int position;              // PlayerRole index: 0 GS, 1 GA, 2 WA, 3 C, 4 WD, 5 GD, 6 GK
    public float heightRoll;          // metres from the position's ideal height, from the creation roll
    public float reachRoll;           // metres from the position's ideal reach, from the creation roll
    public DiceTier heightTier;
    public DiceTier reachTier;
    public int[] level = new int[Training.StatCount];     // per TrainableStat
    public int[] points = new int[Training.StatCount];    // TP toward the next level, per TrainableStat

    // The item of a kind this athlete wears, or null
    public ItemInstance Worn(CosmeticKind kind) {
        if (worn == null) return null;
        foreach (var w in worn) {
            ItemDef def;
            if (ItemCatalog.TryFind(w.itemId, out def) && def.kind == kind) return w;
        }
        return null;
    }
}

// What an athlete can do on court. The base values come from the position, and each stat is then changed by dice (height
// and reach) or by training (speed, agility, accuracy and jump). The order matches NetballPlayer.SetAttributes.
public static class AthleteStats {
    public const int Count = 6;

    // Position baselines before dice and training. These are the numbers the match used to roll around.
    // Index order: speed, agility, accuracy, height, jump, reach
    public static float[] Baseline(int position) {
        var t = new float[Count];
        t[0] = 1f;
        t[1] = 1f;
        t[2] = 1f;
        t[3] = 1.78f;
        t[4] = 0.4f;
        t[5] = 0.9f;
        switch (position) {
            case 0: t[3] += 0.03f; t[4] += 0.03f; break;                  // GS
            case 1: t[3] += 0.02f; t[4] += 0.02f; break;                  // GA
            case 2: t[0] += 0.05f; t[1] += 0.05f; break;                  // WA
            case 4: t[0] += 0.03f; break;                                 // WD
            case 5: t[3] += 0.03f; t[4] += 0.02f; break;                  // GD
            case 6: t[3] += 0.06f; t[4] += 0.04f; t[5] += 0.05f; break;   // GK
        }
        return t;
    }

    // The attribute values for an athlete, in SetAttributes order: speed, agility, accuracy, height, jump, reach
    public static float[] Compute(Athlete a) {
        float[] b = Baseline(a.position);
        var values = new float[Count];
        values[0] = Training.Apply(b[0], a.level[(int)TrainableStat.Speed]);
        values[1] = Training.Apply(b[1], a.level[(int)TrainableStat.Agility]);
        values[2] = Training.Apply(b[2], a.level[(int)TrainableStat.Accuracy]);
        values[3] = b[3] + a.heightRoll;
        values[4] = Training.Apply(b[4], a.level[(int)TrainableStat.Jump]);
        values[5] = b[5] + a.reachRoll;
        float[] bonus = ItemBonus(a);
        for (int s = 0; s < Count; s++) values[s] *= 1f + bonus[s];
        return values;
    }

    // The worn items' bonuses per stat, as fractions, each capped at EconomyTuning.MaxItemBonus
    public static float[] ItemBonus(Athlete a) {
        var bonus = new float[Count];
        if (a.worn == null) return bonus;
        foreach (var w in a.worn) {
            ItemDef def;
            if (!ItemCatalog.TryFind(w.itemId, out def)) continue;
            for (int s = 0; s < Count; s++) bonus[s] += def.Bonus(s, w.level);
        }
        for (int s = 0; s < Count; s++) bonus[s] = Math.Max(-EconomyTuning.MaxItemBonus, Math.Min(EconomyTuning.MaxItemBonus, bonus[s]));
        return bonus;
    }
}
