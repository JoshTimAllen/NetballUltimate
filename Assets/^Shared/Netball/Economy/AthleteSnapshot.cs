using System;
using System.IO;

// What another device needs to play an athlete: their stats and how they look. A friend match sends each side's lineup this
// way, so both devices build the same match. The stats are sent as AthleteStats.Compute gives them, so the other device
// doesn't work them out again.
public struct AthleteSnapshot {
    public bool present;     // false for an empty lineup slot: that athlete is rolled as before
    public string name;
    public int body;
    public int skinTone;
    public int kit;
    public int headband;
    public int boots;
    public int nameTag;
    public int hairStyle;
    public int hairColour;
    public int beard;
    public int[] items;      // item ids of everything worn, for the kinds past the four above (wristbands, socks, glasses)
    public float[] stats;    // AthleteStats order: speed, agility, accuracy, height, jump, reach

    public static AthleteSnapshot From(Athlete a) {
        return new AthleteSnapshot {
            present = true,
            name = a.name ?? "",
            body = a.body,
            skinTone = a.skinTone,
            kit = a.kit,
            headband = a.headband,
            boots = a.boots,
            nameTag = a.nameTag,
            hairStyle = a.hairStyle,
            hairColour = a.hairColour,
            beard = a.beard,
            items = WornIds(a),
            stats = AthleteStats.Compute(a),
        };
    }

    // An athlete in a team's colours (see TeamDress.Dress)
    public static AthleteSnapshot From(Athlete a, TeamDress dress) {
        return dress.Dress(From(a));
    }

    static int[] WornIds(Athlete a) {
        if (a.worn == null) return new int[0];
        var ids = new int[a.worn.Count];
        for (int i = 0; i < ids.Length; i++) ids[i] = a.worn[i].itemId;
        return ids;
    }

    public static AthleteSnapshot Empty() {
        return new AthleteSnapshot { present = false, items = new int[0], stats = new float[AthleteStats.Count] };
    }

    public void Write(BinaryWriter writer) {
        writer.Write(present);
        if (!present) return;
        writer.Write(name ?? "");
        writer.Write(body);
        writer.Write(skinTone);
        writer.Write(kit);
        writer.Write(headband);
        writer.Write(boots);
        writer.Write(nameTag);
        writer.Write(hairStyle);
        writer.Write(hairColour);
        writer.Write(beard);
        int[] worn = items ?? new int[0];
        writer.Write(worn.Length);
        foreach (int id in worn) writer.Write(id);
        for (int i = 0; i < AthleteStats.Count; i++) writer.Write(stats[i]);
    }

    public static AthleteSnapshot Read(BinaryReader reader) {
        if (!reader.ReadBoolean()) return Empty();
        var snapshot = new AthleteSnapshot {
            present = true,
            name = reader.ReadString(),
            body = reader.ReadInt32(),
            skinTone = reader.ReadInt32(),
            kit = reader.ReadInt32(),
            headband = reader.ReadInt32(),
            boots = reader.ReadInt32(),
            nameTag = reader.ReadInt32(),
            hairStyle = reader.ReadInt32(),
            hairColour = reader.ReadInt32(),
            beard = reader.ReadInt32(),
            stats = new float[AthleteStats.Count],
        };
        int count = Math.Max(0, Math.Min(32, reader.ReadInt32()));
        snapshot.items = new int[count];
        for (int i = 0; i < count; i++) snapshot.items[i] = reader.ReadInt32();
        for (int i = 0; i < AthleteStats.Count; i++) snapshot.stats[i] = reader.ReadSingle();
        return snapshot;
    }
}

// A side's lineup: one snapshot per position, in PlayerRole order
public static class LineupCodec {
    public static AthleteSnapshot[] FromLineup(Athlete[] lineup) {
        var slots = new AthleteSnapshot[EconomyTuning.LineupSize];
        for (int p = 0; p < slots.Length; p++) {
            slots[p] = lineup != null && p < lineup.Length && lineup[p] != null ? AthleteSnapshot.From(lineup[p]) : AthleteSnapshot.Empty();
        }
        return slots;
    }

    public static void Write(BinaryWriter writer, AthleteSnapshot[] lineup) {
        for (int p = 0; p < EconomyTuning.LineupSize; p++) {
            (lineup != null && p < lineup.Length ? lineup[p] : AthleteSnapshot.Empty()).Write(writer);
        }
    }

    public static AthleteSnapshot[] Read(BinaryReader reader) {
        var slots = new AthleteSnapshot[EconomyTuning.LineupSize];
        for (int p = 0; p < slots.Length; p++) slots[p] = AthleteSnapshot.Read(reader);
        return slots;
    }
}

// How a team looks in a match, and what it is called: the one place a team's kit is decided. It travels with the lineup, so
// both devices of a friend match dress both teams the same way.
//  - teamKit: a kit bought and put on the whole team. It goes over everything below.
//  - an athlete's own kit (worn from their inventory) comes next.
//  - basicKit: the country's own kit, when the team plays as a country. Every athlete without a kit wears it, the
//    athletes filling empty places included.
//  - top and bottom: a custom team's colours, on the plain shirt and shorts (both bodies), when there is no kit at all.
[Serializable]
public struct TeamDress {
    public string name;
    public string country;      // "" for a custom team
    public int teamKit;
    public int basicKit;
    public float topR, topG, topB;
    public float bottomR, bottomG, bottomB;

    // A team playing as a country, in its basic kit (the opposing bots)
    public static TeamDress Country(string country) {
        country = ItemCatalog.CurrentCountry(country);
        var dress = new TeamDress { name = country, country = country, basicKit = ItemCatalog.BasicKit(country) };
        dress.SetColours(TeamColours.DefaultTop, TeamColours.DefaultBottom);
        return dress;
    }

    // A plain team in one colour and dark shorts, for matches with no dress (an old guest)
    public static TeamDress Plain(string name, float r, float g, float b) {
        var dress = new TeamDress { name = name, country = "" };
        dress.topR = r; dress.topG = g; dress.topB = b;
        dress.bottomR = TeamColours.R(TeamColours.DefaultBottom); dress.bottomG = TeamColours.G(TeamColours.DefaultBottom); dress.bottomB = TeamColours.B(TeamColours.DefaultBottom);
        return dress;
    }

    public void SetColours(int top, int bottom) {
        topR = TeamColours.R(top); topG = TeamColours.G(top); topB = TeamColours.B(top);
        bottomR = TeamColours.R(bottom); bottomG = TeamColours.G(bottom); bottomB = TeamColours.B(bottom);
    }

    // An athlete (a roster athlete, or one filling an empty place) in this team's kit
    public AthleteSnapshot Dress(AthleteSnapshot athlete) {
        int kit = Fits(teamKit, athlete.body) ? teamKit : 0;
        if (kit == 0 && WearsKit(athlete)) return athlete;
        if (kit == 0 && Fits(basicKit, athlete.body)) kit = basicKit;
        if (kit == 0) return athlete;
        athlete.kit = kit;
        var ids = new System.Collections.Generic.List<int> { kit };
        if (athlete.items != null) {
            foreach (int id in athlete.items) {
                ItemDef def;
                if (!ItemCatalog.TryFind(id, out def) || def.kind != CosmeticKind.Kit) ids.Add(id);
            }
        }
        athlete.items = ids.ToArray();
        return athlete;
    }

    static bool Fits(int kit, int body) {
        ItemDef def;
        return kit != 0 && ItemCatalog.TryFind(kit, out def) && def.Fits(body);
    }

    static bool WearsKit(AthleteSnapshot athlete) {
        if (athlete.items == null) return false;
        foreach (int id in athlete.items) {
            ItemDef def;
            if (ItemCatalog.TryFind(id, out def) && def.kind == CosmeticKind.Kit) return true;
        }
        return false;
    }

    public void Write(BinaryWriter writer) {
        writer.Write(name ?? "");
        writer.Write(country ?? "");
        writer.Write(teamKit);
        writer.Write(basicKit);
        writer.Write(topR); writer.Write(topG); writer.Write(topB);
        writer.Write(bottomR); writer.Write(bottomG); writer.Write(bottomB);
    }

    public static TeamDress Read(BinaryReader reader) {
        return new TeamDress {
            name = reader.ReadString(),
            country = reader.ReadString(),
            teamKit = reader.ReadInt32(),
            basicKit = reader.ReadInt32(),
            topR = reader.ReadSingle(), topG = reader.ReadSingle(), topB = reader.ReadSingle(),
            bottomR = reader.ReadSingle(), bottomG = reader.ReadSingle(), bottomB = reader.ReadSingle(),
        };
    }
}

// The colours a custom team picks from for its top and bottom
public static class TeamColours {
    public static readonly string[] Names = { "RED", "ORANGE", "YELLOW", "GREEN", "TEAL", "SKY BLUE", "BLUE", "NAVY", "PURPLE", "PINK", "WHITE", "GREY", "BLACK" };
    static readonly float[] Rgb = {
        0.85f, 0.12f, 0.15f,   0.98f, 0.48f, 0.1f,   1f, 0.82f, 0.1f,   0.1f, 0.62f, 0.25f,   0.05f, 0.62f, 0.62f,
        0.35f, 0.72f, 0.98f,   0.1f, 0.32f, 0.85f,   0.08f, 0.12f, 0.3f,   0.48f, 0.2f, 0.75f,   0.95f, 0.4f, 0.7f,
        0.95f, 0.95f, 0.95f,   0.5f, 0.52f, 0.56f,   0.09f, 0.1f, 0.13f,
    };
    public const int DefaultTop = 0;      // red
    public const int DefaultBottom = 12;  // black

    public static int Count { get { return Names.Length; } }
    public static int Clamp(int index) { return ((index % Count) + Count) % Count; }
    public static float R(int index) { return Rgb[Clamp(index) * 3]; }
    public static float G(int index) { return Rgb[Clamp(index) * 3 + 1]; }
    public static float B(int index) { return Rgb[Clamp(index) * 3 + 2]; }
}
