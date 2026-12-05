using System;
using System.Collections.Generic;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;

namespace CivSim.Sim.View;

public sealed partial class FrameBuilder
{
    // docs/MVP/42 §3.2.3: the E8 rows that prepare a civilization for KEY-10.
    private static readonly string[] ApexPreparationRows =
    {
        "ART-12", "CHM-12", "CHM-13", "COM-15", "INQ-14", "INQ-17", "MET-16",
        "MET-17", "MIN-13", "MIN-14", "NRG-10", "TRN-13", "TRN-15", "WAY-12",
    };

    private void FillModern(MatchModel match, MatchFrame target)
    {
        ModernFrame modern = target.Modern;
        modern.Active = match.Research.Rules.IsModern;
        modern.Charter = 0;
        modern.CharterBenefitsVoided = false;
        modern.NuclearAggressor = false;
        modern.ArmsControlPartnerCiv = -1;
        modern.NuclearWarheadCountRaw = 0;
        modern.CharterPending = false;
        modern.NuclearRetaliation = false;
        modern.ApexPreparationDone = 0;
        modern.ApexReadinessDone = 0;
        modern.ApexReadinessTotal = 0;
        modern.ClimateActive = false;
        modern.ClimateStressPercent = 0;
        modern.AssemblyVotePending = false;
        modern.AssemblyProposerCiv = -1;
        modern.AssemblyTargetCiv = -1;
        modern.AssemblyMotionType = 0;
        modern.AssemblyGood = 0;
        modern.AssemblyMeetingSeason = -1;
        modern.EnsureCivs(target.CivCount);
        Array.Clear(modern.AssemblyWarMandate, 0, target.CivCount);
        modern.GridCoveragePercent = 0;
        modern.CrudeOilLitres = 0;
        modern.RefinedFuelLitres = 0;
        int settlementRows = target.SettlementCount;
        modern.EnsureSettlements(settlementRows);
        Array.Clear(modern.SettlementGridCoveragePercent, 0, settlementRows);
        Array.Clear(modern.SettlementCrudeOilLitres, 0, settlementRows);
        Array.Clear(modern.SettlementRefinedFuelLitres, 0, settlementRows);
        Array.Clear(modern.SettlementEmissions, 0, settlementRows);
        if (!modern.Active) return;
        if (match.Politics.PendingAssemblyMotion is { } motion)
        {
            modern.AssemblyVotePending = true;
            modern.AssemblyProposerCiv = motion.Proposer;
            modern.AssemblyTargetCiv = motion.Target;
            modern.AssemblyMotionType = (byte)motion.Kind;
            modern.AssemblyGood = (byte)motion.Good;
            modern.AssemblyMeetingSeason = motion.MeetingSeason;
        }
        if (_viewer < 0) return;

        ResearchSystem research = match.Research;
        modern.Charter = (byte)match.Politics.CharterOf(_viewer);
        modern.CharterBenefitsVoided = match.Politics.CharterBenefitsVoided(_viewer);
        modern.NuclearAggressor = match.Politics.NuclearAggressorOf(_viewer);
        modern.ArmsControlPartnerCiv = match.Politics.ArmsControlPartnerOf(_viewer);
        modern.NuclearWarheadCountRaw = match.Politics.NuclearWarheadCount(_viewer).Raw;
        modern.NuclearRetaliation = match.Politics.NuclearRetaliationOf(_viewer);
        for (int targetCiv = 0; targetCiv < target.CivCount; targetCiv++)
        {
            byte warFlags = match.Politics.HasAssemblyWarAuthorization(_viewer, targetCiv) ? (byte)1 : (byte)0;
            if (match.Politics.CanEnterCollectiveDefense(_viewer, targetCiv)) warFlags |= 2;
            modern.AssemblyWarMandate[targetCiv] = warFlags;
        }
        int gov17 = research.Catalog.IndexOf("GOV-17");
        modern.CharterPending = modern.Charter == 0 && gov17 >= 0 && research.IsDone(_viewer, gov17);
        modern.ClimateActive = _economy.ModernClimateActive;
        modern.ClimateStressPercent = (_economy.ModernClimateStress * Fix64.FromInt(100)).RoundToInt();
        Fix64 population = Fix64.Zero, coveredPopulation = Fix64.Zero;
        Fix64 crude = Fix64.Zero, refinedFuel = Fix64.Zero;
        for (int settlement = 0; settlement < _economy.SettlementCount; settlement++)
        {
            if (_economy.SettlementLite(settlement).Civilization != _viewer) continue;
            crude += _economy.CrudeOilLitres(settlement);
            refinedFuel += _economy.RefinedFuelLitres(settlement);
            int residents = _economy.Population(settlement);
            if (residents <= 0) continue;
            population += Fix64.FromInt(residents);
            coveredPopulation += Fix64.FromInt(residents) * _economy.ModernGridAt(settlement).Coverage;
        }
        if (population > Fix64.Zero)
            modern.GridCoveragePercent = (coveredPopulation * Fix64.FromInt(100) / population).RoundToInt();
        modern.CrudeOilLitres = crude.RoundToInt();
        modern.RefinedFuelLitres = refinedFuel.RoundToInt();

        for (int row = 0; row < settlementRows; row++)
        {
            SettlementViewFlags flags = (SettlementViewFlags)target.SettlementFlags[row];
            bool ownLive = (flags & (SettlementViewFlags.Own | SettlementViewFlags.Remembered | SettlementViewFlags.FreeFolk)) == SettlementViewFlags.Own;
            if (!ownLive || target.SettlementCiv[row] != _viewer) continue;
            int settlement = target.SettlementIndex[row];
            if ((uint)settlement >= (uint)_economy.SettlementCount) continue;
            modern.SettlementGridCoveragePercent[row] = (byte)Math.Clamp((_economy.ModernGridAt(settlement).Coverage * Fix64.FromInt(100)).RoundToInt(), 0, 100);
            modern.SettlementCrudeOilLitres[row] = _economy.CrudeOilLitres(settlement).RoundToInt();
            modern.SettlementRefinedFuelLitres[row] = _economy.RefinedFuelLitres(settlement).RoundToInt();
            modern.SettlementEmissions[row] = _economy.ModernSettlementEmissions(settlement).RoundToInt();
        }

        foreach (string id in ApexPreparationRows)
        {
            int project = research.Catalog.IndexOf(id);
            if (project >= 0 && research.IsDone(_viewer, project)) modern.ApexPreparationDone++;
        }

        int key10 = research.Catalog.IndexOf("KEY-10");
        if (key10 >= 0)
        {
            var parents = new HashSet<int>();
            foreach (int prerequisite in research.Catalog.Projects[key10].Requires)
            {
                if ((uint)prerequisite >= (uint)research.Catalog.Projects.Count) continue;
                ProjectDef project = research.Catalog.Projects[prerequisite];
                foreach (int parent in project.Requires) parents.Add(parent);
                foreach (int parent in project.RequiresAny) parents.Add(parent);
            }
            modern.ApexReadinessTotal = parents.Count;
            foreach (int parent in parents)
                if (research.IsDone(_viewer, parent)) modern.ApexReadinessDone++;
        }
    }
}
