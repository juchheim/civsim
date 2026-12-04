namespace CivSim.Sim.Politics;

public sealed partial class PoliticsSystem
{
    /// <summary>Apply the annual Modern Charter effect after ordinary Relations drift.</summary>
    private void AdvanceWorldCharterYear()
    {
        if (!_economy.ModernChain) return;
        for (int civ = 0; civ < _civs; civ++)
        {
            if (CharterOf(civ) != WorldCharter.Ascendancy) continue;
            for (int other = 0; other < _civs; other++)
            {
                if (other == civ || !_dip.Contacted(civ, other) || _dip.Allied(civ, other)) continue;
                _dip.Shift(civ, other, -1);
            }
        }
    }
}
