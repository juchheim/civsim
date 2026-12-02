using System;
using CivSim.Sim.Numerics;

namespace CivSim.Sim.Economy;

/// <summary>
/// Steamships, coaling stations and trawlers (SEA-14, SEA-18, HNT-13; docs/MVP/41 §5.2, M14 WP-E7-6 slice 3). A steamship is a ship and not a structure, and voyages are not events
/// in the economy, so the price of steam is a **coaling point** and a small bunker burn: a harbor town (or a station) that holds coal for its ships. A sea route whose two ends are
/// both coaling points of the civilization is a **steam route**: it sails twice as fast and loses half as many ships to the weather (see <c>PoliticsSystem.Voyage</c>); a route with
/// an end outside steam range sails as in the Discovery chapter. A trawler (HNT-13) fishes the offshore banks three times as fast as the E6 fleet, so a bank can be fished out.
/// Everything is inert unless the match plays the Industry chapter, and nothing here is stored: coal is the Discovery coal stock and the stations are structure counts.
/// </summary>
public sealed partial class LivingEconomyModel
{
    /// <summary>Coal a coaling point burns each season for the ships based there (P, e7_power_oracle Part D: 2 L a leg, a few legs a season).</summary>
    private const int SteamBaseCoal = 2;

    /// <summary>HNT-13 steam trawlers fish the offshore banks three times as fast as the E6 fleet (docs/MVP/41 §5.2).</summary>
    private static readonly Fix64 TrawlerRate = Fix64.FromInt(3);

    private Fix64 TrawlerFactor(SettlementState s) => IndustryChain && Done(s.Civilization, "HNT-13") ? TrawlerRate : Fix64.One;

    private int CoalingStationCount(SettlementState s) => IndustryChain ? IronWorksCount(s, IronStructure.CoalingStation) : 0;

    /// <summary>
    /// A settlement where steamships coal: SEA-14 learned, the bunker holding at least a season's burn, and either a coaling station (the way a colony joins steam range) or a
    /// harbor in a home town.
    /// </summary>
    private bool CoalingPointOf(SettlementState s)
        => IndustryChain && Done(s.Civilization, "SEA-14") && Stock(s, DiscoverySlot(DiscoveryGood.Coal)) >= Fix64.FromInt(SteamBaseCoal) &&
           (CoalingStationCount(s) > 0 || IronWorksCount(s, IronStructure.Harbor) > 0 && !IsColony(s));

    /// <summary>Whether the settlement is a coaling point now (the voyage rules in politics read this).</summary>
    internal bool CoalingPoint(int settlementIndex) => (uint)settlementIndex < (uint)_settlements.Count && CoalingPointOf(_settlements[settlementIndex]);

    /// <summary>Season step: a coaling point burns its bunker for the ships based there.</summary>
    private void BurnSteamBase(SettlementState s)
    {
        if (!CoalingPointOf(s)) return;
        AddStock(s, DiscoverySlot(DiscoveryGood.Coal), -Fix64.FromInt(SteamBaseCoal));
    }

    internal bool FixtureCoalingPoint(int settlementIndex) => CoalingPoint(settlementIndex);
    internal void FixtureBurnSteamBase(int settlementIndex) => BurnSteamBase(_settlements[settlementIndex]);
}
