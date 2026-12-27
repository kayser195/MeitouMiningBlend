using System.Reflection;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Production;
using MeitouMiningBlend.Engine;
using MeitouMiningBlend.Sim;

namespace MeitouMiningBlend.Tests;

/// <summary>
/// The mod by itself: the base game's hand mines (Labouring) blend for all three ores, speed and experience, at 0 %, 50 % and 100 % Strength;
/// drills sharing their jobs and other Labouring jobs are untouched; the data without KPAF blends the base mines; and the real base game's data,
/// as MeitouClient 0.49.1 loads it, gives exactly the expected hand mines and drills.
/// </summary>
static class JobTests
{
    public static readonly (string Name, Action<Checks> Run)[] All =
    [
        ("jobs: base-game hand mines (iron, stone, copper): the speed follows the blend, the game's own at 0 % Strength", BaseSpeed),
        ("jobs: base-game hand mines: the experience is split exactly at 0 %, 50 % and 100 %, none created or lost", BaseExperience),
        ("jobs: drills sharing the base jobs (Ore Drill, Copper Ore Drill, Stone Mine V), a powered Strength mine, and other Labouring jobs are unchanged", DrillsUnchanged),
        ("jobs: no KPAF data (no Strength mining job): the base mines blend by themselves", NoKpaf),
        ("jobs: a job blends at most once (never both kinds)", OneKind),
        ("jobs: the real base game data (MeitouClient 0.49.1's load): 14 hand mines on Labouring, 9 drills left alone", RealBaseData),
    ];

    static BlendTuning At(float share) => new(true, share);

    static int Bits(float f) => BitConverter.SingleToInt32Bits(f);

    static (GameRig Rig, CharacterId Worker) Working(string record, BlendTuning? tuning, float strength, float labouring, int ticks,
        ITickSystem[]? before = null, ITickSystem[]? after = null)
    {
        var rig = new GameRig([record], tuning, before, after);
        var worker = rig.Add(0, strength, labouring);
        rig.Operate(worker, 0);
        rig.World.RunTicks(ticks);
        return (rig, worker);
    }

    static List<float> Of(Recorder r, StatsEnumerated skill) => [.. r.Gains.Where(g => g.Skill == skill).Select(g => g.Amount)];

    static string Trace(GameRig rig, CharacterId worker, Recorder rec) =>
        $"S {Bits(rig.Cold(worker).Stats!.Stored(StatsEnumerated.Strength))} L {Bits(rig.Cold(worker).Stats!.Stored(StatsEnumerated.Labouring))} "
        + $"made {Bits(rig.Made(0))} gains {string.Join(",", rec.Gains.Select(g => $"{(int)g.Skill}:{Bits(g.Amount)}"))}";

    static void BaseSpeed(Checks c)
    {
        foreach (string mine in GameRig.BaseMines)
            foreach (var (s, l) in new[] { (20f, 60f), (60f, 20f), (45f, 45f), (5f, 90f) })
            {
                var (game, _) = Working(mine, null, s, l, 120);
                float made = game.Made(0);
                game.Dispose();
                c.That(made > 0, $"{mine} S {s} L {l}: the game's worker mined");
                foreach (float share in new[] { 0f, 50f, 100f })
                {
                    var (rig, _) = Working(mine, At(share), s, l, 120);
                    float blended = rig.Made(0);
                    rig.Dispose();
                    float expected = Blend.Speed(Blend.Skill(s, l, Blend.Share(share))) / Blend.Speed(l);
                    if (share == 0) c.Same(made, blended, $"{mine} S {s} L {l} at 0 %: the game's output");
                    else c.That(MathF.Abs(blended / made - expected) < 2e-3f * expected, $"{mine} S {s} L {l} at {share} %: output ratio {expected:0.0000}",
                        (blended / made).ToString("0.0000"));
                }
            }
    }

    static void BaseExperience(Checks c)
    {
        foreach (string mine in GameRig.BaseMines)
        {
            // The game: Labouring only, one gain a working tick.
            var gameRec = new Recorder();
            var (game, gw) = Working(mine, null, 30, 30, 200, [gameRec]);
            string gameTrace = Trace(game, gw, gameRec);
            float gameL = game.Cold(gw).Stats!.Stored(StatsEnumerated.Labouring);
            game.Dispose();
            var gL = Of(gameRec, StatsEnumerated.Labouring);
            c.That(gL.Count > 50 && Of(gameRec, StatsEnumerated.Strength).Count == 0, $"{mine}: the game trains Labouring only", gL.Count.ToString());

            // 0 %: the game's own job, byte for byte.
            var zero = new Recorder();
            var (z, zw) = Working(mine, At(0), 30, 30, 200, [zero]);
            c.That(Trace(z, zw, zero) == gameTrace, $"{mine} at 0 %: the game's stats, output and experience");
            z.Dispose();

            foreach (float share in new[] { 50f, 30f, 100f })
            {
                float w = Blend.Share(share);
                var before = new Recorder();
                var after = new Recorder();
                var (rig, worker) = Working(mine, At(share), 30, 30, 200, [before], [after]);
                float sEnd = rig.Cold(worker).Stats!.Stored(StatsEnumerated.Strength), lEnd = rig.Cold(worker).Stats!.Stored(StatsEnumerated.Labouring);
                rig.Dispose();
                var (bS, bL, aS, aL) = (Of(before, StatsEnumerated.Strength), Of(before, StatsEnumerated.Labouring), Of(after, StatsEnumerated.Strength),
                    Of(after, StatsEnumerated.Labouring));
                if (share == 100)
                {
                    // Labouring's part is 0, and the game stops asking later filters once one answers 0: the recorder after sees no Labouring.
                    c.That(bS.Count > 50 && bS.Count == bL.Count && bL.Count == gL.Count && aL.Count == 0 && aS.Count == bS.Count
                        && aS.Zip(bS).All(p => Bits(p.First) == Bits(p.Second)) && bL.Zip(gL).All(p => Bits(p.First) == Bits(p.Second)),
                        $"{mine} at 100 %: all of each gain to Strength, Labouring's call answered 0", $"{bS.Count} {bL.Count} {aS.Count} {aL.Count} {gL.Count}");
                    c.That(Bits(lEnd) == Bits(30f) && sEnd > 30, $"{mine} at 100 %: Strength only, Labouring untouched", $"S {sEnd:R} L {lEnd:R}");
                    continue;
                }
                c.That(bS.Count > 50 && bS.Count == bL.Count && aS.Count == bS.Count && aL.Count == bL.Count && bL.Count == gL.Count,
                    $"{mine} at {share} %: one Strength and one Labouring gain a tick, as many as the game's", $"{bS.Count} {bL.Count} {aS.Count} {aL.Count} {gL.Count}");
                int n = Math.Min(Math.Min(bS.Count, bL.Count), Math.Min(Math.Min(aS.Count, aL.Count), gL.Count));
                int parts = 0, conserved = 0, gameAmount = 0;
                for (int k = 0; k < n; k++)
                {
                    if (Bits(aS[k]) == Bits(Blend.Part(bS[k], w, true)) && Bits(aL[k]) == Bits(Blend.Part(bL[k], w, false))) parts++;
                    if (Bits(bS[k]) == Bits(bL[k]) && Bits(aS[k] + aL[k]) == Bits(bL[k])) conserved++;
                    if (Bits(bL[k]) == Bits(gL[k])) gameAmount++;
                }
                c.That(parts == n, $"{mine} at {share} %: each gain is exactly its skill's share ({n} ticks)", parts.ToString());
                c.That(conserved == n, $"{mine} at {share} %: Strength part + Labouring part = the game's amount exactly ({n} ticks)", conserved.ToString());
                c.That(gameAmount == n, $"{mine} at {share} %: the game's own Labouring call is the amount split, tick by tick", gameAmount.ToString());
                if (share == 50) c.That(Bits(sEnd) == Bits(lEnd) && sEnd > 30, $"{mine} at 50 %: both skills rose equally", $"S {sEnd:R} L {lEnd:R}");
                if (share == 50) Console.WriteLine($"  {mine} 200 ticks at 30/30, 50 %: S {sEnd:R} L {lEnd:R}; game L {gameL:R}; first gain {bL.FirstOrDefault():R} -> {aS.FirstOrDefault():R} + {aL.FirstOrDefault():R}");
            }
        }
    }

    static readonly MethodInfo TownOperate = Targets.Check(new TargetSpec(typeof(ProductionSystem), "TownOperate",
        [typeof(World), typeof(int), typeof(CharacterCold), typeof(Machine), typeof(float)], false)).Method!;

    /// <summary>A worker's 60 work steps at <paramref name="record"/> through TownOperate (which runs the work step whatever the power).</summary>
    static string TownTrace(string record, BlendTuning? tuning, out int noted)
    {
        var rec = new Recorder();
        using var rig = new GameRig([record], tuning, [rec]);
        var worker = rig.Add(0, 20, 60);
        rig.World.RunTick();
        var m = rig.Production.Ensure(rig.World, rig.World.Buildings.Find(rig.Sites[0])!)!;
        m.Yield = 1;
        var cold = rig.Cold(worker);
        lock (MiningBlendLayer.HookRuns) MiningBlendLayer.HookRuns.Clear();
        MiningBlendLayer.CountHooks = true;
        try
        {
            for (int t = 0; t < 60; t++)
            {
                TownOperate.Invoke(rig.Production, [rig.World, worker.Slot, cold, m, rig.World.TickSeconds]);
                rig.World.RunTick();
            }
        }
        finally
        {
            MiningBlendLayer.CountHooks = false;
        }
        lock (MiningBlendLayer.HookRuns) noted = (int)MiningBlendLayer.HookRuns.GetValueOrDefault("WorkStep.prefix");
        return Trace(rig, worker, rec);
    }

    static void DrillsUnchanged(Checks c)
    {
        var jobs = MiningBlendLayer.Jobs;
        foreach (string drill in GameRig.Drills.Append(GameRig.StrengthDrill))
        {
            c.That(jobs.Excluded.Any(x => x.Id == drill && x.Why.Contains("draws power")) && !jobs.LabouringMines.ContainsKey(drill),
                $"{drill}: in the table's drills, not its hand mines");
            using (var rig = new GameRig([drill], At(50)))
            {
                rig.World.RunTick();
                var m = rig.Production.Ensure(rig.World, rig.World.Buildings.Find(rig.Sites[0])!)!;
                c.That(jobs.Of(m.Data) == JobKind.None && (drill == GameRig.StrengthDrill || JobTable.BaseJobs.Contains(m.Data.Functionality!)), $"{drill}: a hand-mining job, but no hand mine at run time");
            }
            string game = TownTrace(drill, null, out _);
            string blend = TownTrace(drill, At(50), out int noted);
            c.That(game == blend && !game.EndsWith("gains "), $"{drill} worked through TownOperate: the game's stats, output and experience", game.Length > 160 ? game[..160] : game);
            c.That(noted == 0, $"{drill}: never taken as hand mining", noted.ToString());
        }
        foreach (string mine in GameRig.BaseMines)
        {
            string game = TownTrace(mine, null, out _);
            string blend = TownTrace(mine, At(50), out int noted);
            c.That(game != blend && noted >= 60, $"{mine} through TownOperate (NPC workers, slaves): blends", noted.ToString());
        }
        // A Labouring job that mines ore on a functionality of its own is not a base hand-mining job.
        var r1 = new Recorder();
        var (g, w1) = Working(GameRig.LabouringMine, null, 20, 60, 200, [r1]);
        string a = Trace(g, w1, r1);
        g.Dispose();
        var r2 = new Recorder();
        var (b, w2) = Working(GameRig.LabouringMine, At(50), 20, 60, 200, [r2]);
        string bt = Trace(b, w2, r2);
        b.Dispose();
        c.That(a == bt, "a Labouring stone mine on another functionality: the game's own job", a.Length > 160 ? a[..160] : a);
    }

    static void NoKpaf(Checks c)
    {
        var saved = MiningBlendLayer.Jobs;
        try
        {
            var jobs = JobTable.From(GameRig.Database(kpaf: false));
            MiningBlendLayer.Jobs = jobs;
            c.That(jobs.StrengthMines.Count == 0 && jobs.LabouringMines.Count == 3 && jobs.Excluded.Count == 3,
                "the data without KPAF: no Strength mining job, 3 base hand mines, 3 drills", $"{jobs.StrengthMines.Count} {jobs.LabouringMines.Count} {jobs.Excluded.Count}");
            foreach (string mine in GameRig.BaseMines)
            {
                var (rig, worker) = Working(mine, At(50), 20, 60, 200);
                float s = rig.Cold(worker).Stats!.Stored(StatsEnumerated.Strength), l = rig.Cold(worker).Stats!.Stored(StatsEnumerated.Labouring);
                rig.Dispose();
                c.That(s > 20 && l > 60, $"{mine} without KPAF: trains both Strength and Labouring", $"S {s:R} L {l:R}");
            }
            c.That(Ui.Texts.Row((LayerState.Active, null), At(50), jobs, 0) == "Active: 3 hand mines blend", "the row without KPAF");
        }
        finally
        {
            MiningBlendLayer.Jobs = saved;
        }
    }

    static void OneKind(Checks c)
    {
        var jobs = MiningBlendLayer.Jobs;
        c.That(!jobs.StrengthMines.Keys.Intersect(jobs.LabouringMines.Keys).Any(), "no building is in both lists");
        // Each working tick of a blended step gives exactly one gain per skill: no step blended twice.
        foreach (string mine in new[] { GameRig.StrengthMine, GameRig.OreMine })
        {
            var rec = new Recorder();
            var (rig, _) = Working(mine, At(50), 30, 30, 100, [rec]);
            rig.Dispose();
            var ticks = rec.Gains.GroupBy(g => (g.Tick, g.Skill)).ToList();
            c.That(ticks.Count > 0 && ticks.All(t => t.Count() == 1), $"{mine}: one gain per skill per tick", ticks.Max(t => t.Count()).ToString());
        }
    }

    static void RealBaseData(Checks c)
    {
        if (GameInstall.Locate() is not { } install)
        {
            c.Fail("no Kenshi install found (set KENSHI_PATH)");
            return;
        }
        var db = GameDatabase.Load(LoadOrder.BaseGame(install));
        var jobs = JobTable.From(db);
        string[] mines =
        [
            "14521-rebirth.mod", "1509-gamedata.base", "2056-gamedata.base", "2071-gamedata.base", "2072-gamedata.base", "2073-gamedata.base",
            "2094-gamedata.base", "42248-gamedata.base", "42249-gamedata.base", "42250-gamedata.base", "47945-Newwworld.mod", "47948-Newwworld.mod",
            "99106-Boneyard Wolf.mod", "99107-Boneyard Wolf.mod",
        ];
        string[] drills =
        [
            "2074-gamedata.base", "2075-gamedata.base", "2076-gamedata.base", "2096-gamedata.base", "2097-gamedata.base", "2098-gamedata.base",
            "56977-Copper drill.mod", "56978-Copper drill.mod", "56979-Copper drill.mod",
        ];
        c.That(jobs.LabouringMines.Keys.Order(StringComparer.Ordinal).SequenceEqual(mines.Order(StringComparer.Ordinal)),
            "the hand mines: the Ore, Stone and Quarry mines and the iron, stone and copper rocks", string.Join(", ", jobs.LabouringMines.Keys.Order(StringComparer.Ordinal)));
        c.That(jobs.Excluded.Select(x => x.Id).Order(StringComparer.Ordinal).SequenceEqual(drills.Order(StringComparer.Ordinal)) && jobs.Excluded.All(x => x.Why.Contains("draws power")),
            "left alone: Ore Drill I-III, the built-in Copper Ore Drills I-III, Stone Mine V-VII (all draw power)", string.Join(", ", jobs.Excluded.Select(x => x.Id)));
        c.That(jobs.StrengthMines.Count == 0, "no Strength mining job in the base game");
        Console.WriteLine($"  base game: {jobs.LabouringMines.Count} hand mines: {string.Join(", ", jobs.LabouringMines.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Value))}; "
            + $"left alone: {string.Join(", ", jobs.Excluded.Select(x => x.Name))}");
    }
}
