using System;

namespace CivSim.Sim.View;

/// <summary>
/// Read-only Industry-chapter presentation data (docs/MVP/41 §9; M14 WP-E7-12 slice 1). Per-settlement values are aligned with the MatchFrame settlement block and filled only for
/// the viewer's own towns; the civilization block is the viewer's own (public facts such as the Dominion clock live in <see cref="DominionFrame"/>, and KEY-8's N/20 breadth is
/// <see cref="MatchFrame.CivBreadthDone"/> against <see cref="MatchFrame.CivBreadthNeeded"/>). Inactive outside an Industry match.
/// </summary>
public sealed class IndustryFrame
{
    public bool Active;
    /// <summary>Pollution on the town's tile, 0 to 100 (a brown-grey haze near industry draws from it), and the unrest reading of a factory town, 0 to 100.</summary>
    public byte[] Pollution = Array.Empty<byte>(), Unrest = Array.Empty<byte>();
    /// <summary>1 while the town's factory and mills are idle in a strike (an idle factory with figures outside), and the run of recent strikes.</summary>
    public byte[] Strike = Array.Empty<byte>(), StrikeRun = Array.Empty<byte>();
    /// <summary>What presses hardest on a restless factory town (the strike's reason): 0 nothing, 1 the factory's hands, 2 smoke, 3 crowding, 4 hunger, 5 a loose hold.</summary>
    public byte[] UnrestWhy = Array.Empty<byte>();
    /// <summary>The railway to the capital: 0 none, 1 standing but idle (no coal), 2 running, 3 cut. The telegraph and the cable station: 0 none, 1 standing but not staffed, 2 working.</summary>
    public byte[] Rail = Array.Empty<byte>(), Telegraph = Array.Empty<byte>(), Cable = Array.Empty<byte>();
    /// <summary>1 where a gaslit City shows its lamps at night; 1 where a sewer stands; 1 where terraces stand.</summary>
    public byte[] Lit = Array.Empty<byte>(), Sewer = Array.Empty<byte>(), Terrace = Array.Empty<byte>();
    /// <summary>The pump house, the polytechnic and the museum: 0 none, 1 standing but not working or staffed, 2 working.</summary>
    public byte[] Waterworks = Array.Empty<byte>(), Polytechnic = Array.Empty<byte>(), Museum = Array.Empty<byte>();
    /// <summary>Works at work in the town: Watt engines, puddling mills, converters, generator houses, and its teachers in post.</summary>
    public byte[] WattEngines = Array.Empty<byte>(), Mills = Array.Empty<byte>(), Converters = Array.Empty<byte>(), Generators = Array.Empty<byte>(), Teachers = Array.Empty<byte>();

    /// <summary>
    /// What anyone in sight can see of a town's industry from outside: one bit per kind of works at work (<see cref="ChimneyWatt"/>, <see cref="ChimneyMill"/>, <see cref="ChimneyConverter"/>, <see cref="ChimneyGenerator"/>)
    /// and <see cref="ChimneyLit"/> for lamps. Filled for every town the viewer sees now, its own or a rival's; never for one it only remembers. Carries no counts, pollution, unrest or strike.
    /// </summary>
    public const byte ChimneyWatt = 1, ChimneyMill = 2, ChimneyConverter = 4, ChimneyGenerator = 8, ChimneyLit = 16;
    public byte[] Chimneys = Array.Empty<byte>();

    /// <summary>The viewer's civilization: a bust year is on (TRD-12), and the civilization that leads in Legacy (DIP-10's balance of power leans against it; -1 when none leads alone).</summary>
    public bool BustYear;
    public int LegacyLeader = -1;
    /// <summary>Offshore banks the viewer's fleets have fished out (a visible marker; they recover if left alone), in ascending tile order.</summary>
    public const int MaxFishedBanks = 32;
    public int FishedCount;
    public int[] FishedTile = new int[MaxFishedBanks];

    internal void EnsureSettlements(int n)
    {
        if (Pollution.Length >= n) return;
        int size = Math.Max(n, Math.Max(4, Pollution.Length * 2));
        UnrestWhy = new byte[size]; Chimneys = new byte[size];
        Pollution = new byte[size]; Unrest = new byte[size]; Strike = new byte[size]; StrikeRun = new byte[size];
        Rail = new byte[size]; Telegraph = new byte[size]; Cable = new byte[size]; Lit = new byte[size]; Sewer = new byte[size]; Terrace = new byte[size];
        Waterworks = new byte[size]; Polytechnic = new byte[size]; Museum = new byte[size];
        WattEngines = new byte[size]; Mills = new byte[size]; Converters = new byte[size]; Generators = new byte[size]; Teachers = new byte[size];
    }
}
