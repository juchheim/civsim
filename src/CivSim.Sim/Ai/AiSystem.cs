using System;
using System.Collections.Generic;
using System.IO;
using CivSim.Sim.Content;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Sim.Ai;

/// <summary>One civilization's seat at the table: its mind and what that mind knows.</summary>
public sealed class AiSeat
{
    internal AiSeat(int civ, CivControl control, DifficultyProfile profile, IBeliefBuilder builder, IResearchSpark spark,
        IStrategist strategist, Belief belief, AiContext context)
    {
        Civ = civ;
        Control = control;
        Profile = profile;
        Builder = builder;
        Spark = spark;
        Strategist = strategist;
        Belief = belief;
        Context = context;
    }

    public int Civ { get; }
    public CivControl Control { get; }
    public DifficultyProfile Profile { get; }
    public IBeliefBuilder Builder { get; }
    public IResearchSpark Spark { get; }
    public IStrategist Strategist { get; }
    public Belief Belief { get; }
    public AiContext Context { get; }
    public OwnView Own => Context.Own;
}

/// <summary>
/// Runs the AI civilizations' minds once a season, after the economy, research and politics have finished theirs
/// (docs/MVP/14 §2): own view, then belief, then the Spark's research plan, then the Strategist's orders. Everything it
/// does goes through <see cref="AiResearchPort"/> and <see cref="AiOrders"/>; the same rules as a player's.
/// </summary>
public sealed class AiSystem
{
    internal const int RouteDecreeRefusalCooldownSeasons = 8;
    private readonly TrueWorld _world;
    private readonly AiSeat?[] _seats;
    private readonly AiLog _log = new();
    private readonly ulong _seed;
    private bool _warlordRaidWithdrawalPolicyEnabled = true;
    private long _tick;

    public AiSystem(LivingEconomyModel economy, ResearchSystem research, PoliticsSystem politics, GeneratedWorld generated,
        ContentPack pack, ulong seed, ReadOnlySpan<CivControl> controls, bool warlordRaidWithdrawalPolicyEnabled = true)
    {
        _world = new TrueWorld(economy, research, politics, generated);
        _seed = seed;
        _warlordRaidWithdrawalPolicyEnabled = warlordRaidWithdrawalPolicyEnabled;
        _seats = new AiSeat?[controls.Length];
        for (int civ = 0; civ < controls.Length; civ++)
        {
            CivControl control = controls[civ];
            if (control.Kind == ControlKind.Council) continue;
            Difficulty level = control.Kind == ControlKind.Ai ? control.Spec.Level : Difficulty.Warlord;
            DifficultyProfile profile = DifficultyProfile.From(pack, level, research.Rules.IsFief);
            (IBeliefBuilder builder, IResearchSpark spark, IStrategist strategist) = AiMinds.Create(control, profile, research.Catalog);
            var map = new MapKnowledge(generated.Tiles.ToArray(), generated.Width, generated.Height);
            var belief = new Belief(civ, controls.Length, research.Catalog.Count, map, economy.FiefChain);
            var context = new AiContext
            {
                Civ = civ, MatchSeed = seed, Spec = control.Spec, Profile = profile, Own = new OwnView(), Belief = belief, Intent = new StrategicIntent(),
                Research = new AiResearchPort(research, civ), Orders = new AiOrders(politics, civ), Catalog = research.Catalog, Log = _log,
            };
            _seats[civ] = new AiSeat(civ, control, profile, builder, spark, strategist, belief, context);
            research.SetAiControlled(civ, true);
            if (strategist.ActsOnPolitics)
            {
                politics.SetExternalMind(civ, true);
                if (control.Kind == ControlKind.Ai) politics.SetDecreePolicy(civ,
                    new StrategistDecreePolicy(_log, belief, context.Intent, research.Catalog));
            }
        }
    }

    public int CivCount => _seats.Length;

    /// <summary>
    /// Hands a civilization back to its player (a developer aid for the game's skip-ahead): its seat is dropped, so the AI makes no further decision for it, and research and
    /// politics are told it is no longer AI-controlled. Nothing else about the match changes; a seat that was never AI-controlled is left alone.
    /// </summary>
    public void ReleaseSeat(int civ, ResearchSystem research, PoliticsSystem politics)
    {
        if ((uint)civ >= (uint)_seats.Length || _seats[civ] is null) return;
        _seats[civ] = null;
        research.SetAiControlled(civ, false);
        politics.SetExternalMind(civ, true);
    }
    public AiSeat? SeatOf(int civ) => _seats[civ];
    public AiLog Log => _log;
    public TrueWorld World => _world;

    /// <summary>
    /// Event-driven research steering (docs/MVP/14 §9.2: Warlord and Legend re-plan "each season + events"): after every
    /// research step, a Spark that listens may react to what just happened, such as a keystone becoming ready. Call after
    /// <see cref="ResearchSystem.Step"/>. It reads only the seat's own research through its port.
    /// </summary>
    public void AfterResearchStep(long tick)
    {
        if ((tick + 1) % ResearchSystem.StepTicks != 0) return;
        foreach (AiSeat? seat in _seats)
        {
            if (seat is null || seat.Profile.Replan != ReplanCadence.SeasonAndEvents) continue;
            if (seat.Spark is not IResearchStepListener listener) continue;
            seat.Context.Tick = tick;
            listener.OnResearchStep(seat.Context);
        }
    }

    /// <summary>Call after <see cref="PoliticsSystem.OnSeasonEnd"/>.</summary>
    public void OnSeasonEnd(long tick)
    {
        _tick = tick;
        for (int civ = 0; civ < _seats.Length; civ++)
            UpdateSeat(civ, tick);
    }

    /// <summary>Runs the production season-end pipeline for one seat without invoking other seats.</summary>
    internal void UpdateSeatForTesting(int civ, long tick)
    {
        _tick = tick;
        UpdateSeat(civ, tick);
    }

    private void UpdateSeat(int civ, long tick)
    {
        AiSeat? seat = _seats[civ];
        if (seat is null) return;
        AiContext ctx = seat.Context;
        ctx.Tick = tick;
        ctx.Season = _world.Politics.Season;
        OwnViewBuilder.Build(ctx.Own, civ, tick, _world.Economy, _world.Research, _world.Politics);
        ObserveRouteDecreeOutcome(ctx.Intent, civ, ctx.Season, tick, ctx.Own.Bronze.Mandate,
            ctx.Own.Bronze.MandateCap, _world.Politics.Events);
        seat.Builder.Update(seat.Belief, _world, seat.Profile);
        // Replan cadence (docs/MVP/14 §9.2): the Settler thinks once a year.
        if (seat.Profile.Replan == ReplanCadence.Yearly && ctx.Season % 4 != 0) return;
        // The Strategist decides first: its threat and war readings tell the Spark what research is urgent.
        seat.Strategist.Decide(ctx);
        if (_warlordRaidWithdrawalPolicyEnabled)
            RaidWithdrawalPolicy.Decide(seat, _world.Politics, _seed, ctx.Season);
        seat.Spark.Decide(ctx);
    }

    internal static void ObserveRouteDecreeOutcome(StrategicIntent intent, int civ, int season, long tick,
        int mandate, int mandateCap, IReadOnlyList<PoliticsEvent> events)
    {
        if (intent.PendingRouteDecreeKind >= 0 && intent.PendingRouteDecreeSeason == season)
        {
            bool refusedForRouteOrDonor = false;
            foreach (PoliticsEvent ev in events)
                if (ev.Tick == tick && ev.Civ == civ && ev.Kind == PoliticsEventKind.DecreeRefused &&
                    ev.A == intent.PendingRouteDecreeKind &&
                    (ev.B == (int)OrderRefusalReason.OutOfReach || ev.B == (int)OrderRefusalReason.NoDonor))
                {
                    refusedForRouteOrDonor = true;
                    break;
                }

            if (refusedForRouteOrDonor && mandate >= mandateCap)
                intent.RouteDecreeRetryAfterSeason = season + RouteDecreeRefusalCooldownSeasons;
            intent.PendingRouteDecreeKind = -1;
            intent.PendingRouteDecreeSeason = -1;
        }

        if (intent.RouteDecreeRetryAfterSeason >= 0 && season >= intent.RouteDecreeRetryAfterSeason)
            intent.RouteDecreeRetryAfterSeason = -1;
    }

    public void Hash(ref StateHasher h)
    {
        if (_warlordRaidWithdrawalPolicyEnabled) h.Add(0x5241494457495448UL);
        foreach (AiSeat? seat in _seats)
        {
            if (seat is null) { h.Add(0); continue; }
            h.Add(1);
            seat.Belief.Hash(ref h);
            seat.Context.Intent.Hash(ref h);
            seat.Builder.Hash(ref h);
            seat.Spark.Hash(ref h);
            seat.Strategist.Hash(ref h);
        }
    }

    public void Write(BinaryWriter w)
    {
        w.Write(_warlordRaidWithdrawalPolicyEnabled);
        w.Write(_tick);
        foreach (AiSeat? seat in _seats)
        {
            if (seat is null) continue;
            seat.Belief.Write(w);
            seat.Context.Intent.Write(w);
            seat.Builder.Write(w);
            seat.Spark.Write(w);
            seat.Strategist.Write(w);
        }
    }

    public void Read(BinaryReader r)
    {
        _warlordRaidWithdrawalPolicyEnabled = r.ReadBoolean();
        _tick = r.ReadInt64();
        foreach (AiSeat? seat in _seats)
        {
            if (seat is null) continue;
            seat.Belief.Read(r);
            seat.Context.Intent.Read(r);
            seat.Builder.Read(r);
            seat.Spark.Read(r);
            seat.Strategist.Read(r);
        }
        _log.Clear();
    }
}

/// <summary>Creates the parts of a mind for a kind of control. The smart AI's parts are the real classes; the bots are scripts that use the same interfaces.</summary>
internal static class AiMinds
{
    public static (IBeliefBuilder, IResearchSpark, IStrategist) Create(CivControl control, DifficultyProfile profile, ResearchCatalog catalog)
    {
        if (control.Kind == ControlKind.Ai)
            return (new BeliefBuilder(), new ResearchSpark(control.Spec, profile), new Strategist(control.Spec, profile));
        return BotFactory.Create(control.Bot, catalog, control.Policy);
    }
}
