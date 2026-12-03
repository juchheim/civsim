namespace CivSim.Sim.Economy;

/// <summary>
/// The Modern chapter's switch on the economy (docs/MVP/42, WP-E8-4). It contains the Industry chain so all E7 systems remain active;
/// E8 systems will gate on this switch and keep their own state in later work packages.
/// </summary>
public sealed partial class LivingEconomyModel
{
    private bool _modernChain;

    /// <summary>True only for Modern-specific systems. Setting it also turns on Industry and every earlier chain.</summary>
    public bool ModernChain
    {
        get => _modernChain;
        init
        {
            _modernChain = value;
            if (value) IndustryChain = true;
        }
    }
}
