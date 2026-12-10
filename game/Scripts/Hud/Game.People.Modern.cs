using System;
using System.Collections.Generic;
using System.Text;
using CivSim.Game.Ui;
using CivSim.Sim.Politics;
using CivSim.Sim.View;
using Godot;

namespace CivSim.Game;

/// <summary>The Modern chapter section of the People sheet: progress, power, fuel, electronics and public world-order status.</summary>
public partial class Game
{
    private PeopleSection? _modernSection;
    private Label? _modernCiv, _modernTowns;

    private PeopleSection BuildModernSection()
    {
        PeopleSection section = NewPeopleSection("Modern systems", "ModernSystems", "Your KEY-9 and Apex preparation, energy supply, electronics, climate, collective-security pact and World Assembly.");
        _modernCiv = UiKit.Text("", "Body", wrap: true);
        _modernTowns = UiKit.Text("", "Caption", wrap: true);
        section.Body.AddChild(_modernCiv);
        section.Body.AddChild(_modernTowns);
        _modernSection = section;
        UiKit.SetVisible(section.Panel, false);
        return section;
    }

    private void RefreshModernSection(MatchFrame frame)
    {
        if (_modernSection is null || _modernCiv is null || _modernTowns is null) return;
        ModernFrame d = frame.Modern;
        UiKit.SetVisible(_modernSection.Panel, d.Active);
        if (!d.Active) return;

        int civ = frame.ViewerCiv;
        var summary = new List<string>();
        if ((uint)civ < (uint)frame.CivBreadthDone.Length && (uint)civ < (uint)frame.CivBreadthNeeded.Length)
            summary.Add($"KEY-9 progress: {Math.Min(frame.CivBreadthDone[civ], frame.CivBreadthNeeded[civ])} of {frame.CivBreadthNeeded[civ]} E8 discoveries.");
        summary.Add($"Apex preparation: {d.ApexPreparationDone}/{d.ApexPreparationTotal} documented projects · readiness {d.ApexReadinessDone}/{d.ApexReadinessTotal} immediate prerequisites.");

        string charter = CharterName(d.Charter);
        if (d.CharterPending) charter = $"choice pending; the Council recommends {CharterName(d.CharterRecommendation)}";
        else if (d.CharterBenefitsVoided) charter += " · benefits voided after nuclear first use";
        summary.Add($"World Charter: {charter}.");

        summary.Add($"Grid: {d.GridCoveragePercent}% of your population covered · {FormatFixed(d.GridDeliveredPowerRaw)} delivered of {FormatFixed(d.GridLoadDemandRaw)} demanded · {FormatFixed(d.GridAvailableCapacityRaw)} available capacity · {FormatFixed(d.GridLineLossRaw)} line loss last season.");
        summary.Add($"Power last season: hydro {FormatFixed(d.GridHydroOutputRaw)} · reactor {FormatFixed(d.GridReactorOutputRaw)} · fossil {FormatFixed(d.GridFossilOutputRaw)}. Fuel burned: {FormatFixed(d.GridCoalFuelUsedRaw)} coal · {FormatFixed(d.GridRefinedFuelUsedRaw)} refined fuel.");
        summary.Add($"Stocks across your settlements: {d.CrudeOilLitres:N0} L crude · {d.RefinedFuelLitres:N0} L refined fuel · {FormatFixed(d.SiliconStockRaw)} silicon · {FormatFixed(d.TransistorStockRaw)} transistors.");
        summary.Add(d.ClimateActive
            ? $"Shared climate stress: {d.ClimateStressPercent}% · it affects drought and flood odds for everyone."
            : "Shared climate effects begin when the first civilization reaches KEY-8.");
        summary.Add(ModernPactSummary(d));
        summary.Add(ModernAssemblySummary(d, frame));
        UiKit.SetText(_modernCiv, string.Join("\n", summary));

        var towns = new StringBuilder();
        int shown = 0, staffedCenters = 0;
        for (int i = 0; i < frame.SettlementCount; i++)
        {
            if (!PeopleInScope(frame, i)) continue;
            bool hasCoverage = i < d.SettlementGridCoveragePercent.Length;
            bool hasCrude = i < d.SettlementCrudeOilLitres.Length;
            bool hasFuel = i < d.SettlementRefinedFuelLitres.Length;
            bool hasGridFuel = i < d.SettlementGridFuelUsedRaw.Length;
            bool hasSilicon = i < d.SettlementSiliconStockRaw.Length;
            bool hasTransistor = i < d.SettlementTransistorStockRaw.Length;
            bool hasCenterBuilt = i < d.SettlementComputingCenterBuilt.Length;
            bool hasEmissions = i < d.SettlementEmissions.Length;
            bool hasOperations = i < d.SettlementOperatingFlags.Length;
            if (!hasCoverage || !hasCrude || !hasFuel || !hasGridFuel || !hasSilicon || !hasTransistor || !hasCenterBuilt || !hasEmissions || !hasOperations) continue;

            bool centerBuilt = d.SettlementComputingCenterBuilt[i] != 0;
            bool centerStaffed = (d.SettlementOperatingFlags[i] & ModernFrame.OperatingComputingCenter) != 0;
            if (centerStaffed) staffedCenters++;
            if (d.SettlementGridCoveragePercent[i] == 0 && d.SettlementCrudeOilLitres[i] == 0 && d.SettlementRefinedFuelLitres[i] == 0 &&
                d.SettlementGridFuelUsedRaw[i] == 0 && d.SettlementSiliconStockRaw[i] == 0 && d.SettlementTransistorStockRaw[i] == 0 &&
                d.SettlementEmissions[i] == 0 && !centerBuilt) continue;

            if (towns.Length > 0) towns.Append('\n');
            towns.Append(SettlementLabel(frame.SettlementIndex[i]))
                .Append(": grid ").Append(d.SettlementGridCoveragePercent[i]).Append('%')
                .Append(" · grid fuel ").Append(FormatFixed(d.SettlementGridFuelUsedRaw[i])).Append(" units burned last season")
                .Append(" · oil ").Append(d.SettlementCrudeOilLitres[i].ToString("N0")).Append(" L crude / ")
                .Append(d.SettlementRefinedFuelLitres[i].ToString("N0")).Append(" L refined")
                .Append(" · silicon ").Append(FormatFixed(d.SettlementSiliconStockRaw[i]))
                .Append(" · transistors ").Append(FormatFixed(d.SettlementTransistorStockRaw[i]))
                .Append(" · emissions ").Append(d.SettlementEmissions[i].ToString("N0")).Append("/season");
            if (centerBuilt) towns.Append(centerStaffed ? " · computing center staffed" : " · computing center unstaffed");
            shown++;
        }
        string heading = $"{staffedCenters} staffed computing {(staffedCenters == 1 ? "center" : "centers")} in the selected settlements.";
        if (shown == 0) heading += " No town has a Modern fuel, grid or electronics stock to report yet.";
        UiKit.SetText(_modernTowns, towns.Length == 0 ? heading : heading + "\n" + towns);
    }

    private string ModernPactSummary(ModernFrame d)
    {
        if (!d.OwnCollectiveSecurityPact || d.OwnCollectiveSecurityMemberCount <= 0)
            return "Collective-security pact: none.";
        var names = new List<string>(d.OwnCollectiveSecurityMemberCount);
        int count = System.Math.Min(d.OwnCollectiveSecurityMemberCount, d.OwnCollectiveSecurityMemberCiv.Length);
        for (int i = 0; i < count; i++) names.Add(UiText.CivName(d.OwnCollectiveSecurityMemberCiv[i]));
        return $"Collective-security pact ({count} members): {string.Join(", ", names)}.";
    }

    private static string ModernAssemblySummary(ModernFrame d, MatchFrame frame)
    {
        if (!d.AssemblyVotePending)
            return "World Assembly: no public motion is awaiting a vote.";

        string proposer = (uint)d.AssemblyProposerCiv < (uint)frame.CivCount
            ? UiText.CivName(d.AssemblyProposerCiv)
            : "An unknown civilization";
        string target = (uint)d.AssemblyTargetCiv < (uint)frame.CivCount
            ? UiText.CivName(d.AssemblyTargetCiv)
            : "an unknown civilization";
        string motion = (WorldAssemblyMotionKind)d.AssemblyMotionType switch
        {
            WorldAssemblyMotionKind.Embargo => $"an embargo of {(TradeGood)d.AssemblyGood}",
            WorldAssemblyMotionKind.Sanctions => "broad sanctions",
            WorldAssemblyMotionKind.WarAuthorization => "a Concord war authorization",
            _ => "a public motion",
        };
        int seasons = Math.Max(0, d.AssemblyMeetingSeason - frame.Season);
        return $"World Assembly: {proposer} proposed {motion} against {target}; the vote is scheduled in {seasons} seasons.";
    }
}
