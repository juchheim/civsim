namespace CivSim.Sim.Politics;

public sealed partial class PoliticsSystem
{
    /// <summary>Apply annual Modern Charter effects after ordinary Relations drift.</summary>
    private void AdvanceWorldCharterYear()
    {
        if (!_economy.ModernChain) return;
        int leader = LegacyLeader();
        for (int civ = 0; civ < _civs; civ++)
        {
            if (CharterOf(civ) == WorldCharter.Ascendancy)
            {
                for (int other = 0; other < _civs; other++)
                {
                    if (other == civ || !_dip.Contacted(civ, other) || _dip.Allied(civ, other)) continue;
                    _dip.Shift(civ, other, -1);
                }
            }

            if (civ != leader || CharterOf(civ) != WorldCharter.Renown || NuclearAggressorOf(civ)) continue;
            for (int other = 0; other < _civs; other++)
            {
                if (other == civ || !_dip.Contacted(civ, other) || _dip.Allied(civ, other) ||
                    !_economy.ModernSoftClaimPressuresCiv(civ, other)) continue;
                _dip.Shift(other, civ, -1);
            }
        }
    }
}
