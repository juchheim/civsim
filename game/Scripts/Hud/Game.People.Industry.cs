using System.Collections.Generic;
using System.Text;
using CivSim.Game.Ui;
using CivSim.Sim.View;
using Godot;

namespace CivSim.Game;

/// <summary>
/// The Industry-chapter section of the People sheet's Overview tab (docs/MVP/41 §9, M14 WP-E7-12): how far the viewer is from Electrification, whether trade is in a bust,
/// who leads in Legacy (the balance of power leans against them), and what each of its towns runs and suffers (smoke, unrest and the strike's reason, lines and wires,
/// clean water, institutes). It reads only <see cref="MatchFrame.Industry"/> and is hidden in every other chapter.
/// </summary>
public partial class Game
{
    private PeopleSection? _industrySection;
    private Label? _industryCiv, _industryTowns;

    private PeopleSection BuildIndustrySection()
    {
        PeopleSection section = NewPeopleSection("The age of industry", "IndustrySection", "How far you are from Electrification, and what each town runs and suffers.");
        _industryCiv = UiKit.Text("", "Body", wrap: true);
        _industryTowns = UiKit.Text("", "Caption", wrap: true);
        section.Body.AddChild(_industryCiv);
        section.Body.AddChild(_industryTowns);
        _industrySection = section;
        UiKit.SetVisible(section.Panel, false);
        return section;
    }

    private static string UnrestReason(int why) => why switch
    {
        1 => "the factory's long hours", 2 => "the smoke", 3 => "crowding", 4 => "hunger", 5 => "a loose hold on the town", _ => "",
    };

    private void RefreshIndustrySection(MatchFrame frame)
    {
        if (_industrySection is null || _industryCiv is null || _industryTowns is null) return;
        IndustryFrame d = frame.Industry;
        UiKit.SetVisible(_industrySection.Panel, d.Active);
        if (!d.Active) return;

        var civ = new List<string>();
        int viewer = frame.ViewerCiv;
        if ((uint)viewer < (uint)frame.CivBreadthDone.Length)
            civ.Add($"Electrification: {frame.CivBreadthDone[viewer]} of {frame.CivBreadthNeeded[viewer]} discoveries of the age.");
        if (d.BustYear) civ.Add("Trade is in a bust year: factories run at four fifths and no new factory starts.");
        if (d.LegacyLeader >= 0 && d.LegacyLeader != viewer) civ.Add("The other nations lean against the leader in Legacy.");
        else if (d.LegacyLeader == viewer && viewer >= 0) civ.Add("You lead in Legacy; others with the balance of power lean against you.");
        if (d.FishedCount > 0) civ.Add($"{d.FishedCount} offshore {(d.FishedCount == 1 ? "bank is" : "banks are")} fished out; they recover if left alone.");
        UiKit.SetText(_industryCiv, civ.Count == 0 ? "The age of steam is beginning." : string.Join(" ", civ));

        var towns = new StringBuilder();
        int shown = 0;
        for (int i = 0; i < frame.SettlementCount && i < d.Pollution.Length; i++)
        {
            if (!PeopleInScope(frame, i)) continue;
            var parts = new List<string>();
            if (d.WattEngines[i] > 0) parts.Add($"{d.WattEngines[i]} Watt {(d.WattEngines[i] == 1 ? "engine" : "engines")}");
            if (d.Mills[i] > 0 || d.Converters[i] > 0) parts.Add($"{d.Mills[i]} mills, {d.Converters[i]} converters at work");
            if (d.Generators[i] > 0) parts.Add("generating");
            if (d.Strike[i] != 0) parts.Add($"ON STRIKE (run of {d.StrikeRun[i]})" + (d.UnrestWhy[i] > 0 ? $", mostly from {UnrestReason(d.UnrestWhy[i])}" : ""));
            else if (d.Unrest[i] > 30) parts.Add($"restless ({d.Unrest[i]})" + (d.UnrestWhy[i] > 0 ? $": {UnrestReason(d.UnrestWhy[i])}" : ""));
            if (d.Pollution[i] >= 10) parts.Add($"smoke {d.Pollution[i]}");
            if (d.Rail[i] != 0) parts.Add(d.Rail[i] switch { 2 => "railway running", 3 => "railway cut", _ => "railway idle" });
            if (d.Telegraph[i] != 0) parts.Add(d.Telegraph[i] == 2 ? "telegraph working" : "telegraph unstaffed");
            if (d.Cable[i] != 0) parts.Add(d.Cable[i] == 2 ? "cable working" : "cable station unstaffed");
            if (d.Lit[i] != 0) parts.Add("gaslit streets");
            if (d.Sewer[i] != 0) parts.Add("sewers");
            if (d.Waterworks[i] != 0) parts.Add(d.Waterworks[i] == 2 ? "waterworks pumping" : "waterworks idle");
            if (d.Terrace[i] != 0) parts.Add("terraced housing");
            if (d.Polytechnic[i] != 0) parts.Add(d.Polytechnic[i] == 2 ? "polytechnic teaching" : "polytechnic without teachers");
            if (d.Museum[i] != 0) parts.Add(d.Museum[i] == 2 ? "museum open" : "museum without staff");
            if (parts.Count == 0) continue;
            if (towns.Length > 0) towns.Append('\n');
            towns.Append(SettlementLabel(frame.SettlementIndex[i])).Append(": ").Append(string.Join(", ", parts)).Append('.');
            shown++;
        }
        UiKit.SetText(_industryTowns, shown == 0 ? "No town runs the new works yet." : towns.ToString());
    }
}
