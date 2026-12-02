using System;
using CivSim.Sim.Numerics;

namespace CivSim.Sim.Economy;

/// <summary>
/// Staffed schooling, polytechnics and museums (WP-E7-9 slice 1, docs/MVP/41 §5.5). Every benefit here exists only while its people are in post. LRN-10 public schooling raises a town's
/// Commons Insight by half (typed <c>school_commons_insight</c> x1.5) only where each of its schools has a teacher; the research side weighs it by the share of people who live in such towns.
/// A polytechnic (LRN-15) takes two teachers, trains the engineers and operatives of its town (engine and factory coverage x1.1, typed) and each teacher adds scholar Insight. A museum
/// (ART-11) takes a scholar and gives its City +2 Cohesion while staffed; an empty one does nothing. Teachers are staffed from the adults of the town like every role. Industry only.
/// </summary>
public sealed partial class LivingEconomyModel
{
    private int SchoolCount(SettlementState s) => s.Civic is { } c ? c.Schools : 0;
    private int PolytechnicCount(SettlementState s) => IndustryChain ? IronWorksCount(s, IronStructure.Polytechnic) : 0;
    private int MuseumCount(SettlementState s) => IndustryChain ? IronWorksCount(s, IronStructure.Museum) : 0;

    /// <summary>Teachers a town asks for: one a school once LRN-10 is learned, and two a polytechnic once LRN-15 is.</summary>
    private int TeachersWanted(SettlementState s)
    {
        if (!IndustryChain) return 0;
        int civ = s.Civilization;
        int n = Done(civ, "LRN-10") ? SchoolCount(s) : 0;
        if (Done(civ, "LRN-15")) n += 2 * PolytechnicCount(s);
        return n;
    }

    private int TeachersHeld(SettlementState s)
    {
        int n = 0;
        foreach (FigureState f in Residents(s.Id)) if (f.Role == Role.Teacher) n++;
        return n;
    }

    /// <summary>Scholar seats a standing museum adds (one each, once ART-11 is learned).</summary>
    private int MuseumSeats(SettlementState s) => Done(s.Civilization, "ART-11") ? MuseumCount(s) : 0;

    /// <summary>Teachers at work across a civilization, for the research side's role Insight (one each).</summary>
    public int TeacherHeads(int civ)
    {
        if (!IndustryChain) return 0;
        int n = 0;
        foreach (FigureState f in _figures) if (f.Role == Role.Teacher && f.Civilization == civ) n++;
        return n;
    }

    /// <summary>Whether the town has a school and a teacher for each one: the only place LRN-10 does anything.</summary>
    private bool SchoolsTaught(SettlementState s)
        => IndustryChain && Done(s.Civilization, "LRN-10") && SchoolCount(s) > 0 && TeachersHeld(s) >= TeachersWanted(s);

    /// <summary>The share of a civilization's people who live in a town whose schools all have their teachers (0 to 1).</summary>
    public Fix64 TaughtShare(int civ)
    {
        if (!IndustryChain) return Fix64.Zero;
        int taught = 0, all = 0;
        foreach (SettlementState s in _settlements)
        {
            if (!IsMember(s, civ)) continue;
            int people = Population(s.Id);
            all += people;
            if (SchoolsTaught(s)) taught += people;
        }
        return all == 0 ? Fix64.Zero : Fix64.FromInt(taught) / all;
    }

    /// <summary>A staffed polytechnic: LRN-15 learned and both teachers in post.</summary>
    private bool PolytechnicStaffed(SettlementState s)
        => PolytechnicCount(s) > 0 && Done(s.Civilization, "LRN-15") && TeachersHeld(s) >= TeachersWanted(s);

    /// <summary>x1.1 on a town's factory coverage while its polytechnic is staffed (typed engine_factory_coverage); 1 elsewhere.</summary>
    private Fix64 PolytechnicCoverageFactor(SettlementState s)
        => PolytechnicStaffed(s) ? Fix64.Max(Fix64.One, Modifier(s.Civilization, "engine_factory_coverage")) : Fix64.One;

    /// <summary>A museum is staffed when every scholar seat of the town is filled (its own among them).</summary>
    private bool MuseumStaffed(SettlementState s)
        => MuseumCount(s) > 0 && Done(s.Civilization, "ART-11") && ScholarsAt(s.Id) >= ScholarSlots(s);

    /// <summary>The civilization holds a microscope (CER-12): at least one in any of its towns' stores (Industry only).</summary>
    public bool MicroscopeHeld(int civ)
    {
        if (!IndustryChain) return false;
        foreach (SettlementState s in _settlements)
            if (IsMember(s, civ) && Stock(s, IndustrySlot(IndustryGood.Microscope)) >= Fix64.One) return true;
        return false;
    }

    /// <summary>MED-11's all-disease cut (typed hazards x0.7 on endemic and epidemic), which germ theory has only with a microscope in the realm; 1 otherwise.</summary>
    private Fix64 GermTheoryFactor(int civ)
    {
        if (!IndustryChain || !Done(civ, "MED-11") || !MicroscopeHeld(civ)) return Fix64.One;
        Fix64 factor = Fix64.One;
        for (int i = 0; i < _content.Effects.Length; i++)
        {
            EconomyEffect e = _content.Effects[i];
            if (e.Kind == "hazard" && e.Cause is "endemic" && e.Mult is { } m && _completedProjects[civ][e.ProjectIndex] && _content.Projects[e.ProjectIndex].Id == "MED-11") factor *= m;
        }
        return factor;
    }

    // ---- fixtures ---------------------------------------------------------------------------------------

    internal int FixtureTeachersWanted(int settlementIndex) => TeachersWanted(_settlements[settlementIndex]);
    internal int FixtureTeachersHeld(int settlementIndex) => TeachersHeld(_settlements[settlementIndex]);
    internal bool FixtureSchoolsTaught(int settlementIndex) => SchoolsTaught(_settlements[settlementIndex]);
    internal bool FixturePolytechnicStaffed(int settlementIndex) => PolytechnicStaffed(_settlements[settlementIndex]);
    internal Fix64 FixturePolytechnicCoverageFactor(int settlementIndex) => PolytechnicCoverageFactor(_settlements[settlementIndex]);
    internal bool FixtureMuseumStaffed(int settlementIndex) => MuseumStaffed(_settlements[settlementIndex]);
    internal Fix64 FixtureGermTheoryFactor(int civ) => GermTheoryFactor(civ);
    internal void FixtureSetSchools(int settlementIndex, int schools) => EnsureCivic(_settlements[settlementIndex]).Schools = schools;
}
