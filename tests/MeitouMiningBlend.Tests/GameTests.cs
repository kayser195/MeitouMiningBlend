using System.Reflection;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Production;
using MeitouMiningBlend.Engine;
using MeitouMiningBlend.Sim;

namespace MeitouMiningBlend.Tests;

/// <summary>
/// The blend in the game's real production code: every hook runs, the speed follows the blend, the experience is split exactly, the NPC and
/// slave path (TownOperate) blends too, other jobs and other experience do not change, the blend off or at 100 % is the game byte for byte,
/// and a failed speed check keeps the game's value.
/// </summary>
static class GameTests
{
    public static readonly (string Name, Action<Checks> Run)[] All =
    [
        ("game: every patch and filter hook actually runs at a hand mine (the test fails if one is never hit)", HooksRun),
        ("game: the work speed follows the blend at 0 %, 50 % and 100 % Strength, for several Strength/Labouring pairs", SpeedFollowsBlend),
        ("game: the experience is split exactly half and half, none created or lost, and each half is exactly its stat's part", ExperienceSplit),
        ("game: at a 30 % share the parts are 30 % and 70 % and still add up exactly", ExperienceAtThirty),
        ("game: NPC workers and slaves (TownOperate) blend speed and experience as player operators do", TownWorkers),
        ("game: jobs that are not hand mining are unchanged, byte for byte", OtherJobsUnchanged),
        ("game: other experience (combat, building, a Strength gain from anything but work) is untouched", OtherExperienceUntouched),
        ("game: the blend off and at 100 % Strength equal the game's own values and world hash, byte for byte", OffIsTheGame),
        ("game: eight workers at eight hand mines: the same world hash on 1 and 4 threads", Threads),
        ("game: a speed handed in that is not the game's single-skill value is multiplied, so what was added to it stays", SpeedCheckKeepsGameValue),
        ("game: no experience is added unless the game's own came first, and never twice", NoOwnGain),
        ("game: three faults turn off only the part that failed, both parts turn the blend off, with a notice", ThreeFaults),
    ];

    static BlendTuning At(float share) => new(true, share);

    /// <summary>A rig at <paramref name="site"/>'s building with a worker of the given levels, operating it; then <paramref name="ticks"/> ticks.</summary>
    static (GameRig Rig, CharacterId Worker) Working(string record, BlendTuning? tuning, float strength, float labouring, int ticks,
        ITickSystem[]? before = null, ITickSystem[]? after = null)
    {
        var rig = new GameRig([record], tuning, before, after);
        var worker = rig.Add(0, strength, labouring);
        rig.Operate(worker, 0);
        rig.World.RunTicks(ticks);
        return (rig, worker);
    }

    static void HooksRun(Checks c)
    {
        lock (MiningBlendLayer.HookRuns) MiningBlendLayer.HookRuns.Clear();
        MiningBlendLayer.CountHooks = true;
        try
        {
            var (rig, _) = Working(GameRig.StrengthMine, At(50), 20, 60, 300);
            using (rig) c.That(rig.Made(0) > 0, "the worker mined", rig.Made(0).ToString("R"));
        }
        finally
        {
            MiningBlendLayer.CountHooks = false;
        }
        Dictionary<string, long> runs;
        lock (MiningBlendLayer.HookRuns) runs = new(MiningBlendLayer.HookRuns);
        foreach (var hook in Hooks)
            c.That(runs.GetValueOrDefault(hook) > 0, $"{hook} ran at a Strength hand mine", runs.GetValueOrDefault(hook).ToString());
        Console.WriteLine("  hook runs (Strength job): " + string.Join(", ", runs.OrderBy(r => r.Key).Select(r => $"{r.Key} {r.Value}")));

        lock (MiningBlendLayer.HookRuns) MiningBlendLayer.HookRuns.Clear();
        MiningBlendLayer.CountHooks = true;
        try
        {
            var (rig, _) = Working(GameRig.OreMine, At(50), 20, 60, 300);
            using (rig) c.That(rig.Made(0) > 0, "the worker mined at the base game's Ore Mine", rig.Made(0).ToString("R"));
        }
        finally
        {
            MiningBlendLayer.CountHooks = false;
        }
        lock (MiningBlendLayer.HookRuns) runs = new(MiningBlendLayer.HookRuns);
        foreach (var hook in Hooks)
            c.That(runs.GetValueOrDefault(hook) > 0, $"{hook} ran at a base-game (Labouring) hand mine", runs.GetValueOrDefault(hook).ToString());
        Console.WriteLine("  hook runs (Labouring job): " + string.Join(", ", runs.OrderBy(r => r.Key).Select(r => $"{r.Key} {r.Value}")));
    }

    static readonly string[] Hooks = ["WorkStep.prefix", "ProduceStep.prefix", "WorkStep.postfix", "filter.added", "filter.own"];

    static void SpeedFollowsBlend(Checks c)
    {
        foreach (var (s, l) in new[] { (20f, 60f), (60f, 20f), (0f, 100f), (45f, 45f), (5f, 90f) })
        {
            var (game, _) = Working(GameRig.StrengthMine, null, s, l, 120);
            float made = game.Made(0);
            game.Dispose();
            c.That(made > 0, $"S {s} L {l}: the game's worker mined");
            foreach (float share in new[] { 0f, 50f, 100f })
            {
                var (rig, _) = Working(GameRig.StrengthMine, At(share), s, l, 120);
                float blended = rig.Made(0);
                rig.Dispose();
                float w = Blend.Share(share);
                float expected = Blend.Speed(Blend.Skill(s, l, w)) / Blend.Speed(s);
                float ratio = blended / made;
                if (share == 100) c.Same(made, blended, $"S {s} L {l} at 100 %: the game's output");
                else c.That(MathF.Abs(ratio - expected) < 2e-3f * expected, $"S {s} L {l} at {share} %: output ratio {expected:0.0000}", ratio.ToString("0.0000"));
            }
        }
        // The speed itself at 20/60: the game's Strength-only 0.68, the blend 0.86, Labouring-only 1.04.
        c.That(MathF.Abs(Blend.Speed(20) - 0.68f) < 1e-6f && MathF.Abs(Blend.Speed(Blend.Skill(20, 60, 0.5f)) - 0.86f) < 1e-6f
            && MathF.Abs(Blend.Speed(60) - 1.04f) < 1e-6f, "20/60: 0.68 Strength only, 0.86 blended, 1.04 Labouring only");
    }

    /// <summary>The work gains a recorder saw for one stat.</summary>
    static List<float> Of(Recorder r, StatsEnumerated skill) => [.. r.Gains.Where(g => g.Skill == skill).Select(g => g.Amount)];

    static void ExperienceSplit(Checks c)
    {
        // Equal levels: both stats are offered the same amount, so the two parts must add up to it exactly.
        var before = new Recorder();
        var after = new Recorder();
        var (rig, worker) = Working(GameRig.StrengthMine, At(50), 30, 30, 200, [before], [after]);
        float sEnd = rig.Cold(worker).Stats!.Stored(StatsEnumerated.Strength), lEnd = rig.Cold(worker).Stats!.Stored(StatsEnumerated.Labouring);
        rig.Dispose();
        var gameRec = new Recorder();
        var (game, gWorker) = Working(GameRig.StrengthMine, null, 30, 30, 200, [gameRec]);
        float gameS = game.Cold(gWorker).Stats!.Stored(StatsEnumerated.Strength), gameL = game.Cold(gWorker).Stats!.Stored(StatsEnumerated.Labouring);
        game.Dispose();

        var bS = Of(before, StatsEnumerated.Strength);
        var bL = Of(before, StatsEnumerated.Labouring);
        var aS = Of(after, StatsEnumerated.Strength);
        var aL = Of(after, StatsEnumerated.Labouring);
        var gS = Of(gameRec, StatsEnumerated.Strength);
        c.That(bS.Count > 50 && bS.Count == bL.Count && aS.Count == bS.Count && aL.Count == bL.Count && gS.Count == bS.Count,
            "every working tick gives one Strength and one Labouring gain, as many as the game's Strength gains", $"{bS.Count} {bL.Count} {aS.Count} {aL.Count} {gS.Count}");
        int n = Math.Min(Math.Min(bS.Count, bL.Count), Math.Min(aS.Count, aL.Count));
        int exactHalf = 0, conserved = 0, sameAsGame = 0;
        for (int k = 0; k < n; k++)
        {
            if (Bits(aS[k]) == Bits(bS[k] * 0.5f) && Bits(aL[k]) == Bits(bL[k] * 0.5f)) exactHalf++;
            if (Bits(bS[k]) == Bits(bL[k]) && Bits(aS[k] + aL[k]) == Bits(bS[k])) conserved++;
            if (k < gS.Count && Bits(bS[k]) == Bits(gS[k])) sameAsGame++;
        }
        c.That(exactHalf == n, $"each part is exactly half its gain ({n} ticks)", exactHalf.ToString());
        c.That(conserved == n, $"Strength part + Labouring part = the game's amount exactly ({n} ticks)", conserved.ToString());
        c.That(sameAsGame == n, $"the amount split is the game's own Strength amount, tick by tick ({n} ticks)", sameAsGame.ToString());
        c.That(Bits(sEnd) == Bits(lEnd) && sEnd > 30 && lEnd > 30, "both stats rose, equally", $"S {sEnd:R} L {lEnd:R}");
        c.That(gameS > sEnd && Bits(gameL) == Bits(30f), "the game's worker trained Strength only, more than the blend's", $"S {gameS:R} L {gameL:R}");
        Console.WriteLine($"  200 ticks at 30/30: blend S {sEnd:R} L {lEnd:R}; game S {gameS:R} L {gameL:R}; first gain {bS.FirstOrDefault():R} -> {aS.FirstOrDefault():R} + {aL.FirstOrDefault():R}");

        // Unequal levels: each part is still exactly half of what that stat is offered.
        var b2 = new Recorder();
        var a2 = new Recorder();
        var (rig2, _) = Working(GameRig.StrengthMine, At(50), 20, 60, 100, [b2], [a2]);
        rig2.Dispose();
        var (bs2, bl2, as2, al2) = (Of(b2, StatsEnumerated.Strength), Of(b2, StatsEnumerated.Labouring), Of(a2, StatsEnumerated.Strength), Of(a2, StatsEnumerated.Labouring));
        bool halves = bs2.Count > 0 && bs2.Count == as2.Count && bl2.Count == al2.Count
            && bs2.Zip(as2).All(p => Bits(p.Second) == Bits(p.First * 0.5f)) && bl2.Zip(al2).All(p => Bits(p.Second) == Bits(p.First * 0.5f));
        c.That(halves, "at 20/60 each part is exactly half its stat's amount", $"{bs2.Count} {as2.Count} {bl2.Count} {al2.Count}");
    }

    static int Bits(float f) => BitConverter.SingleToInt32Bits(f);

    static void ExperienceAtThirty(Checks c)
    {
        var before = new Recorder();
        var after = new Recorder();
        var (rig, _) = Working(GameRig.StrengthMine, At(30), 40, 40, 100, [before], [after]);
        rig.Dispose();
        var (bS, bL, aS, aL) = (Of(before, StatsEnumerated.Strength), Of(before, StatsEnumerated.Labouring), Of(after, StatsEnumerated.Strength), Of(after, StatsEnumerated.Labouring));
        int n = Math.Min(Math.Min(bS.Count, bL.Count), Math.Min(aS.Count, aL.Count));
        int ok = 0;
        for (int k = 0; k < n; k++)
            if (Bits(aS[k]) == Bits(Blend.Part(bS[k], 0.3f, true)) && Bits(aL[k]) == Bits(Blend.Part(bL[k], 0.3f, false)) && Bits(aS[k] + aL[k]) == Bits(bS[k])
                && MathF.Abs(aS[k] / bS[k] - 0.3f) < 1e-5f)
                ok++;
        c.That(n > 20 && ok == n, $"30 % / 70 % parts, adding up exactly ({n} ticks)", ok.ToString());
    }

    static readonly MethodInfo TownOperate = Targets.Check(new TargetSpec(typeof(ProductionSystem), "TownOperate",
        [typeof(World), typeof(int), typeof(CharacterCold), typeof(Machine), typeof(float)], false)).Method!;

    static void TownWorkers(Checks c)
    {
        var before = new Recorder();
        var after = new Recorder();
        float[] made = new float[2];
        float[] strength = new float[2], labouring = new float[2];
        foreach (int run in new[] { 0, 1 })
        {
            var b = run == 1 ? before : new Recorder();
            var a = run == 1 ? after : new Recorder();
            using var rig = new GameRig([GameRig.StrengthMine], run == 1 ? At(50) : null, [b], [a]);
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
                    // The NPC's work step, as the town workers' loop runs it for a worker, a resident or a slave, between two ticks.
                    TownOperate.Invoke(rig.Production, [rig.World, worker.Slot, cold, m, rig.World.TickSeconds]);
                    rig.World.RunTick();
                }
            }
            finally
            {
                MiningBlendLayer.CountHooks = false;
            }
            made[run] = rig.Made(0);
            strength[run] = cold.Stats!.Stored(StatsEnumerated.Strength);
            labouring[run] = cold.Stats!.Stored(StatsEnumerated.Labouring);
            if (run == 1)
            {
                Dictionary<string, long> runs;
                lock (MiningBlendLayer.HookRuns) runs = new(MiningBlendLayer.HookRuns);
                foreach (var hook in Hooks)
                    c.That(runs.GetValueOrDefault(hook) >= 60, $"TownOperate: {hook} ran each step", runs.GetValueOrDefault(hook).ToString());
            }
        }
        float expected = Blend.Speed(Blend.Skill(20, 60, 0.5f)) / Blend.Speed(20);
        c.That(made[0] > 0 && MathF.Abs(made[1] / made[0] - expected) < 2e-3f * expected, $"TownOperate output ratio {expected:0.0000}", (made[1] / made[0]).ToString("0.0000"));
        c.That(labouring[0] == 60 && labouring[1] > 60 && strength[1] > 20 && strength[1] < strength[0], "the NPC's Labouring rises only with the blend, Strength less",
            $"game S {strength[0]:R} L {labouring[0]:R}; blend S {strength[1]:R} L {labouring[1]:R}");
        var (bS, bL, aS, aL) = (Of(before, StatsEnumerated.Strength), Of(before, StatsEnumerated.Labouring), Of(after, StatsEnumerated.Strength), Of(after, StatsEnumerated.Labouring));
        c.That(bS.Count >= 60 && bS.Count == aS.Count && bL.Count == aL.Count && bS.Zip(aS).All(p => Bits(p.Second) == Bits(p.First * 0.5f))
            && bL.Zip(aL).All(p => Bits(p.Second) == Bits(p.First * 0.5f)), "TownOperate: each part exactly half", $"{bS.Count} {aS.Count} {bL.Count} {aL.Count}");
    }

    /// <summary>What a run leaves: the worker's stats, the output, and every work gain, as bits.</summary>
    static string Trace(GameRig rig, CharacterId worker, Recorder rec) =>
        $"S {Bits(rig.Cold(worker).Stats!.Stored(StatsEnumerated.Strength))} L {Bits(rig.Cold(worker).Stats!.Stored(StatsEnumerated.Labouring))} "
        + $"made {Bits(rig.Made(0))} gains {string.Join(",", rec.Gains.Select(g => $"{(int)g.Skill}:{Bits(g.Amount)}"))}";

    static void OtherJobsUnchanged(Checks c)
    {
        lock (MiningBlendLayer.HookRuns) MiningBlendLayer.HookRuns.Clear();
        MiningBlendLayer.CountHooks = true;
        try
        {
            foreach (var job in new[] { GameRig.LabouringMine, GameRig.StrengthNoResource, GameRig.StrengthRefinery })
            {
                var r1 = new Recorder();
                var (game, w1) = Working(job, null, 20, 60, 200, [r1]);
                string a = Trace(game, w1, r1);
                game.Dispose();
                var r2 = new Recorder();
                var (rig, w2) = Working(job, At(50), 20, 60, 200, [r2]);
                string b = Trace(rig, w2, r2);
                rig.Dispose();
                c.That(a == b, $"{job}: the same stats, output and experience as the game's", a.Length > 200 ? a[..200] : a);
            }
        }
        finally
        {
            MiningBlendLayer.CountHooks = false;
        }
        lock (MiningBlendLayer.HookRuns) c.That(MiningBlendLayer.HookRuns.GetValueOrDefault("WorkStep.prefix") == 0, "no other job was taken as hand mining",
            MiningBlendLayer.HookRuns.GetValueOrDefault("WorkStep.prefix").ToString());

        // A Strength mine on iron (a rock, as KPAF's ore mines) does blend.
        var (iron, w) = Working(GameRig.StrengthRock, At(50), 20, 60, 100);
        c.That(iron.Cold(w).Stats!.Stored(StatsEnumerated.Labouring) > 60, "a Strength iron mine trains Labouring too");
        iron.Dispose();
    }

    static void OtherExperienceUntouched(Checks c)
    {
        foreach (var source in Enum.GetValues<ExperienceSource>().Where(s => s != ExperienceSource.Work))
        {
            var gain = new ExperienceGain(1, new CharacterId(0, 0), StatsEnumerated.Strength, 0.25f, source);
            c.Same(0.25f, MiningBlendLayer.Scale(gain), $"a {source} Strength gain");
        }
        // A work gain outside a hand-mining step (another job's Strength or Labouring) is as it came.
        c.Same(0.5f, MiningBlendLayer.Scale(new ExperienceGain(1, new CharacterId(0, 0), StatsEnumerated.Strength, 0.5f, ExperienceSource.Work)), "a work Strength gain of another job");
        c.Same(0.5f, MiningBlendLayer.Scale(new ExperienceGain(1, new CharacterId(0, 0), StatsEnumerated.Labouring, 0.5f, ExperienceSource.Work)), "a work Labouring gain of another job");
    }

    static void OffIsTheGame(Checks c)
    {
        List<ulong> Hashes(string job, BlendTuning? tuning, out string trace)
        {
            var rec = new Recorder();
            using var rig = new GameRig([job], tuning, [rec]);
            var worker = rig.Add(0, 20, 60);
            rig.Operate(worker, 0);
            var list = new List<ulong>();
            for (int k = 0; k < 6; k++)
            {
                rig.World.RunTicks(100);
                list.Add(rig.World.StateHash());
            }
            trace = Trace(rig, worker, rec);
            return list;
        }

        // Each job kind against the game, with the full data in the job table (Strength and Labouring hand mines both): the world hash holds
        // no tuning, so a world whose jobs ran as the game's hashes as the game's whatever else the data holds.
        foreach (var (job, kind) in new[] { (GameRig.StrengthMine, "Strength job"), (GameRig.OreMine, "Labouring job (Ore Mine)") })
        {
            string equalAt = job == GameRig.StrengthMine ? "100" : "0", blendsAt = job == GameRig.StrengthMine ? "0" : "100";
            var game = Hashes(job, null, out string gameTrace);
            var off = Hashes(job, new BlendTuning(false, 50), out string offTrace);
            var equal = Hashes(job, At(float.Parse(equalAt)), out string equalTrace);
            var on = Hashes(job, At(50), out string onTrace);
            var other = Hashes(job, At(float.Parse(blendsAt)), out string otherTrace);
            c.That(game.SequenceEqual(off) && gameTrace == offTrace, $"{kind} switched off: the game's world hash, stats, output and experience");
            c.That(game.SequenceEqual(equal) && gameTrace == equalTrace, $"{kind} at {equalAt} % Strength: the game's world hash, stats, output and experience");
            c.That(!game.SequenceEqual(on) && gameTrace != onTrace, $"{kind} on at 50 %: a different world (the check can fail)");
            c.That(!game.SequenceEqual(other) && gameTrace != otherTrace, $"{kind} at {blendsAt} %: a different world (all the other skill)");
        }
    }

    static void Threads(Checks c)
    {
        List<ulong> Run(int threads)
        {
            var records = Enumerable.Repeat(GameRig.StrengthMine, 8).ToArray();
            using var rig = new GameRig(records, At(50), threads: threads);
            var workers = Enumerable.Range(0, 8).Select(k => rig.Add(k, 10 + 7 * k, 80 - 6 * k)).ToList();
            rig.World.RunTick();
            for (int k = 0; k < 8; k++)
            {
                rig.Production.Ensure(rig.World, rig.World.Buildings.Find(rig.Sites[k])!)!.Yield = 1;
                rig.World.Commands.Enqueue(new OperateOrder([workers[k]], rig.Sites[k]) { Tick = rig.World.Tick });
            }
            var hashes = new List<ulong>();
            for (int t = 0; t < 5; t++)
            {
                rig.World.RunTicks(60);
                hashes.Add(rig.World.StateHash());
            }
            c.That(workers.All(w => rig.Cold(w).Stats!.Stored(StatsEnumerated.Labouring) > 0), $"{threads} threads: every worker trained Labouring");
            return hashes;
        }
        c.That(Run(1).SequenceEqual(Run(4)), "the same hashes on 1 and 4 threads");
    }

    static void SpeedCheckKeepsGameValue(Checks c)
    {
        c.Same(Blend.Speed(40), MiningBlendLayer.Blended(Blend.Speed(20), 20, 40, out bool expected), "the game's own value at 20 becomes the blend's");
        c.That(expected, "as expected");
        float s = Blend.Speed(20) * 1.25f;
        float scaled = MiningBlendLayer.Blended(s, 20, 40, out expected);
        c.That(!expected && MathF.Abs(scaled - Blend.Speed(40) * 1.25f) < 1e-5f, "a speed another mod raised by a quarter: the blend's, still a quarter higher", scaled.ToString("R"));
        c.Same(0f, MiningBlendLayer.Blended(0, 20, 40, out _), "no speed stays none");
        c.That(MiningBlendLayer.Blended(1, 0, 100, out _) < 3 && MiningBlendLayer.Blended(1, 100, 0, out _) > 0.3f, "never more than about three times or less than a third");
    }

    /// <summary>The experience only follows the game's own: without the game's gain after the step, nothing is added; one that comes is split once.</summary>
    static void NoOwnGain(Checks c)
    {
        using var rig = new GameRig([GameRig.StoneMine], At(50));
        var worker = rig.Add(0, 20, 60);
        rig.World.RunTick();
        var cold = rig.Cold(worker);
        var m = rig.Production.Ensure(rig.World, rig.World.Buildings.Find(rig.Sites[0])!)!;
        var step = Targets.Check(Targets.WorkStep).Method!;
        object?[] Args() => [.. step.GetParameters().Select(p => p.ParameterType == typeof(World) ? rig.World : p.ParameterType == typeof(int) ? worker.Slot
            : p.ParameterType == typeof(CharacterCold) ? cold : p.ParameterType == typeof(Machine) ? m : p.ParameterType == typeof(float) ? 0.05f
            : p.ParameterType == typeof(int[]) ? new int[64] : (object?)null)];
        for (int i = 0; i < 50; i++) step.Invoke(rig.Production, Args());
        c.Same(20f, cold.Stats!.Stored(StatsEnumerated.Strength), "50 work steps without the game's own gain: no Strength added");
        c.Same(60f, cold.Stats!.Stored(StatsEnumerated.Labouring), "and no Labouring");
        var own = new ExperienceGain(rig.World.Tick, worker, StatsEnumerated.Labouring, 0.01f, ExperienceSource.Work);
        c.Same(0.005f, MiningBlendLayer.Scale(own), "the game's own gain then comes: its half");
        c.That(cold.Stats!.Stored(StatsEnumerated.Strength) > 20, "and the Strength half is given");
        float once = cold.Stats!.Stored(StatsEnumerated.Strength);
        c.Same(0.01f, MiningBlendLayer.Scale(own), "a second gain is as it came");
        c.Same(once, cold.Stats!.Stored(StatsEnumerated.Strength), "and nothing more is added");
        c.That(cold.SkillInUse == StatsEnumerated.Labouring, "the skill in use is the job's own", cold.SkillInUse.ToString());
    }

    static void ThreeFaults(Checks c)
    {
        MiningBlendLayer.ResetFaultsForTests();
        for (int k = 0; k < MiningBlendLayer.FaultLimit; k++) MiningBlendLayer.Fault(MiningBlendLayer.Xp, "a test", "fault " + k);
        c.That(MiningBlendLayer.Speed.On && !MiningBlendLayer.Xp.On && MiningBlendLayer.Xp.Faulted, "three faults of one part: only that part off");
        var notice = Ui.Texts.Notice(MiningBlendLayer.Parts);
        c.That(notice is not null && notice.Contains("experience split off, because it kept failing"), "the fault notice", notice);
        var (rig, w) = Working(GameRig.StrengthMine, At(50), 20, 60, 60);
        c.That(Bits(rig.Cold(w).Stats!.Stored(StatsEnumerated.Labouring)) == Bits(60f), "no Labouring trained while the experience part is off");
        rig.Dispose();
        for (int k = 0; k < MiningBlendLayer.FaultLimit; k++) MiningBlendLayer.Fault(MiningBlendLayer.Speed, "a test", "fault " + k);
        c.That(!MiningBlendLayer.Running && MiningBlendLayer.State.State == LayerState.Faulted, "both: off", MiningBlendLayer.State.State.ToString());
        string row = Ui.Texts.Row(MiningBlendLayer.State, At(50), MiningBlendLayer.Jobs, MiningBlendLayer.Faults);
        c.That(row == "Off: turned off after 6 faults", "the row says off", row);
        MiningBlendLayer.ResetFaultsForTests();
        c.That(MiningBlendLayer.Speed.On && MiningBlendLayer.Xp.On, "the tests turn it back on");
    }
}
