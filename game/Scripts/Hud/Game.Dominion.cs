using System;
using CivSim.Game.Ui;
using CivSim.Sim.View;

namespace CivSim.Game;

/// <summary>
/// The Dominion victory in the game shell (docs/MVP/43 §8.1a, M14 WP-E7-4): the public 40% warning, the five-year clock and its end. The simulation owns the rule;
/// this only reads the frame's <see cref="DominionFrame"/> and tells the player when it changes. Industry chapter only.
/// </summary>
public partial class Game
{
    private bool _dominionPrimed;
    private long _dominionLastTick;
    private int _dominionPrevWarning, _dominionPrevClockCiv = -1;

    private static string Pct(int basisPoints) => $"{basisPoints / 100.0:0.#}%";

    private static string DominionWho(MatchFrame frame, int civ) => civ == frame.ViewerCiv ? "Your people" : $"The {UiText.CivName(civ)}";

    /// <summary>Raises an alert when a civilization crosses 40%, when a clock starts and when one breaks. The first frame of a session or a load only records the state.</summary>
    private void UpdateDominionAlerts(MatchFrame frame)
    {
        DominionFrame d = frame.Dominion;
        if (!d.Active) { _dominionPrimed = false; return; }
        if (frame.Tick < _dominionLastTick) _dominionPrimed = false; // a new match or a load replaced the session
        _dominionLastTick = frame.Tick;
        if (!_dominionPrimed)
        {
            _dominionPrimed = true;
            _dominionPrevWarning = d.WarningMask;
            _dominionPrevClockCiv = d.ClockCiv;
            return;
        }

        int risen = d.WarningMask & ~_dominionPrevWarning;
        for (int civ = 0; civ < frame.CivCount; civ++)
        {
            if ((risen & (1 << civ)) == 0) continue;
            int share = frame.CivLandBasisPoints[civ];
            string who = DominionWho(frame, civ);
            ShowAlert(civ == frame.ViewerCiv ? $"Your people hold {Pct(share)} of the world" : $"{who} hold {Pct(share)} of the world",
                civ == frame.ViewerCiv ? ToastKind.Info : ToastKind.Warning,
                $"At {Pct(DominionFrame.QualifyBasisPoints)} of the land, and twice the next-largest realm, a {DominionFrame.WinSeasons / 4}-year clock starts. Whoever holds both for {DominionFrame.WinSeasons / 4} years rules the world, and the match ends for everyone.",
                key: $"dominion-warning-{civ}", type: "dominion");
        }

        if (d.ClockCiv >= 0 && d.ClockCiv != _dominionPrevClockCiv)
        {
            string who = DominionWho(frame, d.ClockCiv);
            ShowAlert($"{who} {(d.ClockCiv == frame.ViewerCiv ? "are" : "is")} on the road to rule the world: {d.YearsLeft} years left",
                ToastKind.Critical, DominionBreakText(d), key: $"dominion-clock-{d.ClockCiv}", type: "dominion");
        }
        else if (d.ClockCiv < 0 && _dominionPrevClockCiv >= 0 && d.Winner < 0)
        {
            ShowAlert($"{DominionWho(frame, _dominionPrevClockCiv)} no longer {(_dominionPrevClockCiv == frame.ViewerCiv ? "hold" : "holds")} the world: the Dominion clock is broken",
                ToastKind.Info, "", key: $"dominion-broken-{_dominionPrevClockCiv}", type: "dominion");
        }
        _dominionPrevWarning = d.WarningMask;
        _dominionPrevClockCiv = d.ClockCiv;
    }

    /// <summary>The two numbers that would break a running clock: the leader under 50%, or the runner-up over half the leader's share.</summary>
    private static string DominionBreakText(DominionFrame d)
        => $"The clock breaks if their land falls under {Pct(DominionFrame.QualifyBasisPoints)} (now {Pct(d.LeaderBasisPoints)}), or if the next-largest realm passes {Pct(d.BreakRunnerUpBasisPoints)} (now {Pct(d.RunnerUpBasisPoints)}).";

    /// <summary>The top-bar line while a clock runs: who, and how long. Null when none runs.</summary>
    private static string? DominionClockLabel(MatchFrame frame)
    {
        DominionFrame d = frame.Dominion;
        if (!d.Active || d.ClockCiv < 0) return null;
        return $"DOMINION · {d.YearsLeft} {(d.YearsLeft == 1 ? "YEAR" : "YEARS")}";
    }

    private static string DominionClockTooltip(MatchFrame frame)
    {
        DominionFrame d = frame.Dominion;
        return $"{DominionWho(frame, d.ClockCiv)} {(d.ClockCiv == frame.ViewerCiv ? "have" : "has")} held half the land, and twice any rival's, for {d.ClockSeasons / 4} years of {DominionFrame.WinSeasons / 4}. {DominionBreakText(d)}";
    }
}
