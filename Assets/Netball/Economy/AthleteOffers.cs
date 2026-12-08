using System;
using System.Collections.Generic;

// Athletes for sale. A bought athlete comes ready-made: a name, a body, a position, dice already rolled, and two training
// levels in every trainable stat. Each season the shop offers three of them at three positions, so they renew the sink.
// Creating an athlete is always cheaper: it starts at level 0 and takes a fresh roll (EconomyService.CreateAthlete).
public struct AthleteOffer {
    public int id;
    public string name;
    public int position;         // PlayerRole index
    public int body;            // 0 male, 1 female
    public DiceTier heightTier;
    public DiceTier reachTier;
    public int startLevel;      // every trainable stat starts here
    public int coins;           // gems pay EconomyService.GemPriceFor(coins)
    public int season;
}

public static class AthleteOffers {
    // No placeholder offers. Athletes for sale are added here when the roster design is final.
    public const int OffersPerSeason = 0;
    public const int BaseCoins = 18000;
    public const int StartLevel = 2;

    // Offer ids are 3000 + season * 10 + slot, so each id says which season it belongs to
    const int OfferBase = 3000;

    // The offer for a season and slot, pre-customised from those numbers
    static AthleteOffer Make(int season, int slot) {
        int index = season * OffersPerSeason + slot;
        return new AthleteOffer {
            id = OfferBase + season * 10 + slot,
            name = "",
            position = index % EconomyTuning.LineupSize,
            body = (season + slot) % 2,
            heightTier = DiceTier.Good,
            reachTier = slot == 0 ? DiceTier.Elite : DiceTier.Good,
            startLevel = StartLevel,
            coins = (int)Math.Round(BaseCoins * (1.0 + EconomyTuning.TrainingPriceRisePerSeason * season)),
            season = season,
        };
    }

    public static bool TryFind(int id, out AthleteOffer offer) {
        if (id >= OfferBase && id < OfferBase + 10000) {
            int season = (id - OfferBase) / 10;
            int slot = (id - OfferBase) % 10;
            if (slot < OffersPerSeason) {
                offer = Make(season, slot);
                return true;
            }
        }
        offer = default(AthleteOffer);
        return false;
    }

    public static List<AthleteOffer> ForSale(int season) {
        var offers = new List<AthleteOffer>();
        for (int slot = 0; slot < OffersPerSeason; slot++) offers.Add(Make(season, slot));
        return offers;
    }

    public static bool IsForSale(int id, int season) {
        AthleteOffer offer;
        return TryFind(id, out offer) && offer.season == season;
    }
}
