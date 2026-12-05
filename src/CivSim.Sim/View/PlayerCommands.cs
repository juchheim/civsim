using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Politics;

namespace CivSim.Sim.View;

/// <summary>
/// Builds the <see cref="Command"/>s a front end sends for a human player (docs/MVP/18 §7). The front end never writes
/// simulation state: it submits these to the <see cref="SimRunner"/> on the sim thread for a tick not yet simulated
/// (usually <c>runner.Tick</c>), and they become part of the replay. The rules decide whether an order takes effect; a
/// refused order does nothing, so the front end should grey out what the frame shows is impossible.
/// </summary>
public static class PlayerCommands
{
    // ---- research (ResearchSystem.Apply) ----
    public static Command SetSlot(long tick, int civ, int slot, int project) => new(tick, (byte)civ, CommandKind.SetSlot, slot, project, 0);
    public static Command ClearSlot(long tick, int civ, int slot) => new(tick, (byte)civ, CommandKind.SetSlot, slot, -1, 0);
    public static Command Enqueue(long tick, int civ, int project) => new(tick, (byte)civ, CommandKind.QueueProject, project, 0, 0);
    public static Command Dequeue(long tick, int civ, int queueIndex) => new(tick, (byte)civ, CommandKind.DequeueProject, queueIndex, 0, 0);
    /// <summary>Theme 0 craft, 1 kin, 2 reach; weight in percent.</summary>
    public static Command SetLeaning(long tick, int civ, int theme, int percent) => new(tick, (byte)civ, CommandKind.SetLeaning, theme, percent, 0);
    public static Command SetCouncil(long tick, int civ, bool on) => new(tick, (byte)civ, CommandKind.SetCouncil, on ? 1 : 0, 0, 0);

    // ---- levers (PoliticsSystem.Step) ----
    public static Command SetPosture(long tick, int civ, Posture posture) => new(tick, (byte)civ, CommandKind.SetPosture, (int)posture, 0, 0);
    /// <summary>Sets the civilization-wide preference used by future autonomous decisions.</summary>
    public static Command SetCivilizationDirection(long tick, int civ, CivilizationDirection direction)
        => new(tick, (byte)civ, CommandKind.SetCivilizationDirection, (int)direction, 0, 0);
    /// <summary>A Beacon on a tile; replace the nearest existing Beacon if at capacity when requested.</summary>
    public static Command PlaceBeacon(long tick, int civ, int tile, int width, bool replaceIfFull = false)
        => new(tick, (byte)civ, CommandKind.PlaceBeacon, tile % width, tile / width, replaceIfFull ? 1 : 0);
    public static Command RemoveBeacon(long tick, int civ, int beaconIndex) => new(tick, (byte)civ, CommandKind.RemoveBeacon, beaconIndex, 0, 0);

    // ---- politics orders (PoliticsSystem.Step, CommandKind 10 to 17 and 21) ----
    /// <summary>Target settlement is optional; -1 keeps the rules' closest-pair destination.</summary>
    public static Command SendGift(long tick, int civ, int toCiv, int targetSettlement = -1)
        => new(tick, (byte)civ, CommandKind.SendGift, toCiv, targetSettlement + 1, 0);
    /// <summary>Target settlement is optional; -1 keeps the rules' closest-pair destination.</summary>
    public static Command SendBarter(long tick, int civ, int withCiv, int targetSettlement = -1)
        => new(tick, (byte)civ, CommandKind.SendBarter, withCiv, targetSettlement + 1, 0);
    public static Command LaunchRaid(long tick, int civ, int targetSettlement, int partySize) => new(tick, (byte)civ, CommandKind.LaunchRaid, targetSettlement, partySize, 0);
    /// <summary>Raid the target civilization's closest settlement, even when no settlement is currently visible.</summary>
    public static Command LaunchRaidAgainst(long tick, int civ, int targetCiv, int partySize)
        => new(tick, (byte)civ, CommandKind.LaunchRaidAgainst, targetCiv, partySize, 0);
    /// <summary>A raid on a visible mining camp; use the stable CampId from the frame.</summary>
    public static Command LaunchMiningCampRaid(long tick, int civ, int campId, int partySize)
        => new(tick, (byte)civ, CommandKind.LaunchMiningCampRaid, campId, partySize, 0);
    /// <summary>Assault a settlement; optionally require it still belongs to the civilization selected by the player.</summary>
    public static Command LaunchAssault(long tick, int civ, int targetSettlement, int expectedOwner = -1)
        => new(tick, (byte)civ, CommandKind.LaunchAssault, targetSettlement, expectedOwner + 1, 0);
    /// <summary>Assault the target civilization's closest campaign target, chosen by the simulation.</summary>
    public static Command LaunchAssaultAgainst(long tick, int civ, int targetCiv)
        => new(tick, (byte)civ, CommandKind.LaunchAssault, -1, targetCiv + 1, 0);
    public static Command DeclareWar(long tick, int civ, int onCiv) => new(tick, (byte)civ, CommandKind.DeclareWar, onCiv, 0, 0);
    public static Command MakePeace(long tick, int civ, int withCiv) => new(tick, (byte)civ, CommandKind.MakePeace, withCiv, 0, 0);
    public static Command FormAlliance(long tick, int civ, int withCiv) => new(tick, (byte)civ, CommandKind.FormAlliance, withCiv, 0, 0);
    public static Command RecallParty(long tick, int civ, int expeditionIndex) => new(tick, (byte)civ, CommandKind.RecallParty, expeditionIndex, 0, 0);
    /// <summary>A raid on a caravan on the road (the frame's PartyId of a Caravan party).</summary>
    public static Command RaidCaravan(long tick, int civ, int caravanId, int partySize) => new(tick, (byte)civ, CommandKind.LaunchRaid, -(caravanId + 1), partySize, 0);

    // ---- Decrees and the Embargo (docs/MVP/22 §4.5; CommandKind 18 and 19) ----
    public static Command FoundVillage(long tick, int civ, int tile) => Decree(tick, civ, DecreeKind.Found, tile, 0);
    public static Command SendExpedition(long tick, int civ, int tile) => Decree(tick, civ, DecreeKind.Expedition, tile, 0);
    public static Command OpenMine(long tick, int civ, int tile) => Decree(tick, civ, DecreeKind.Mine, tile, 0);
    public static Command RaiseLevy(long tick, int civ, int targetSettlement) => Decree(tick, civ, DecreeKind.Levy, targetSettlement, 0);
    /// <summary>Corvée at an own settlement; target is a <c>LivingEconomyModel.CorveeTarget</c> (0: the top public work).</summary>
    public static Command Corvee(long tick, int civ, int settlement, int target = 0) => Decree(tick, civ, DecreeKind.Corvee, settlement, target);
    /// <summary>A compact with a civilization; pass <c>DecreeArgs.FolkParty(settlement)</c> as the partner for a Free Folk village.</summary>
    public static Command ProposeCompact(long tick, int civ, int partner, TradeGood good, bool sell)
        => Decree(tick, civ, DecreeKind.Compact, partner, DecreeArgs.PackCompact(good, sell));
    public static Command InviteVillage(long tick, int civ, int folkSettlement)
        => Decree(tick, civ, DecreeKind.Compact, DecreeArgs.FolkParty(folkSettlement), DecreeArgs.PackCompact(TradeGood.None, false, CompactVariant.Invite));
    public static Command ProposePact(long tick, int civ, int partner, bool treaty = false)
        => Decree(tick, civ, DecreeKind.Compact, partner, DecreeArgs.PackCompact(TradeGood.None, false, treaty ? CompactVariant.Treaty : CompactVariant.Pact));
    public static Command SetEmbargo(long tick, int civ, int onCiv, TradeGood good, bool on)
        => new(tick, (byte)civ, CommandKind.SetEmbargo, onCiv, (int)good, on ? 1 : 0);
    /// <summary>Put sanctions (None) or a single-good embargo against a contacted civilization on the next Modern assembly agenda.</summary>
    public static Command ProposeAssemblyVote(long tick, int civ, int targetCiv, TradeGood good)
        => new(tick, (byte)civ, CommandKind.ProposeAssemblyVote, targetCiv, (int)good, 0);
    /// <summary>Ask the Modern World Assembly to authorize a Concord civilization's next offensive war against the target.</summary>
    public static Command ProposeAssemblyWar(long tick, int civ, int targetCiv)
        => new(tick, (byte)civ, CommandKind.ProposeAssemblyWar, targetCiv, 0, 0);

    /// <summary>Strike a visible enemy settlement while at war, using an owned airfield or enrichment works.</summary>
    public static Command Strike(long tick, int civ, int targetSettlement, int launchSettlement, NuclearDelivery delivery)
        => new(tick, (byte)civ, CommandKind.Strike, targetSettlement, (int)delivery, launchSettlement);
    /// <summary>Air raid a visible enemy settlement while at war, from an operational airfield.</summary>
    public static Command AirRaid(long tick, int civ, int targetSettlement, int launchSettlement)
        => new(tick, (byte)civ, CommandKind.AirRaid, targetSettlement, launchSettlement, 0);
    /// <summary>Set the Modern standing order to retaliate automatically after a nuclear strike.</summary>
    public static Command SetNuclearRetaliation(long tick, int civ, bool enabled)
        => new(tick, (byte)civ, CommandKind.SetNuclearRetaliation, enabled ? 1 : 0, 0, 0);
    /// <summary>Sign an arms-control treaty with a contacted civilization that has also completed DIP-13.</summary>
    public static Command SignArmsControlTreaty(long tick, int civ, int partner)
        => new(tick, (byte)civ, CommandKind.SignArmsControlTreaty, partner, 0, 0);

    // ---- settlement labor policies ----
    public static Command SetScoutPolicy(long tick, int civ, int settlement, ScoutPolicy policy)
        => new(tick, (byte)civ, CommandKind.SetScoutPolicy, settlement, (int)policy, 0);
    public static Command SetRaidResponse(long tick, int civ, int settlement, RaidResponse response)
        => new(tick, (byte)civ, CommandKind.SetRaidResponse, settlement, (int)response, 0);

    // ---- build agency (CommandKind 27, docs/MVP/30) ----
    /// <summary>Ask an own settlement to build a structure next; <paramref name="code"/> is a <c>LivingEconomyModel.FocusCode</c>. Free; refused if the town cannot be asked for it.</summary>
    public static Command SetBuildFocus(long tick, int civ, int settlement, int code) => new(tick, (byte)civ, CommandKind.SetBuildFocus, settlement, code, 0);
    /// <summary>Set a structure aside for now (Iron works and civic buildings): the slot goes to the next wanted one.</summary>
    public static Command SkipBuild(long tick, int civ, int settlement, int code) => new(tick, (byte)civ, CommandKind.SetBuildFocus, settlement, code, 1);
    public static Command ClearBuildFocus(long tick, int civ, int settlement) => new(tick, (byte)civ, CommandKind.SetBuildFocus, settlement, -1, 0);

    // ---- Iron chapter orders (CommandKind 24 to 26) ----
    /// <summary>Station a crewed galley off a rival harbor you have seen; the settlement index comes from the frame.</summary>
    public static Command Blockade(long tick, int civ, int harborSettlement) => new(tick, (byte)civ, CommandKind.Blockade, harborSettlement, 0, 0);
    /// <summary>End a war you are winning on tributary terms.</summary>
    public static Command ImposeTribute(long tick, int civ, int onCiv) => new(tick, (byte)civ, CommandKind.ImposeTribute, onCiv, 0, 0);
    /// <summary>Found a league with an ally, or bring the ally into your league.</summary>
    public static Command FormLeague(long tick, int civ, int withCiv) => new(tick, (byte)civ, CommandKind.FormLeague, withCiv, 0, 0);
    /// <summary>Make the once-per-match Modern Charter choice unlocked by GOV-17.</summary>
    public static Command ChooseWorldCharter(long tick, int civ, Politics.WorldCharter charter)
        => new(tick, (byte)civ, CommandKind.ChooseWorldCharter, (int)charter, 0, 0);
    /// <summary>Leave the civilization's Modern DIP-16 collective-security pact.</summary>
    public static Command LeaveCollectiveSecurity(long tick, int civ)
        => new(tick, (byte)civ, CommandKind.LeaveCollectiveSecurity, 0, 0, 0);

    public static Command Decree(long tick, int civ, DecreeKind kind, int target, int extra)
        => new(tick, (byte)civ, CommandKind.IssueDecree, (int)kind, target, extra);
}
