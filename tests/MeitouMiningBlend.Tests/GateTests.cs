using HarmonyLib;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Production;
using MeitouMiningBlend.Engine;
using MeitouMiningBlend.Ui;

namespace MeitouMiningBlend.Tests;

/// <summary>
/// Staying on (1.1.0): the methods are looked up by name and what they take; changed code only fills the log line; a method that is gone, no
/// longer fits or could be inlined leaves out only the part that needs it, with a notice; a member the hooks use that is gone is found before
/// anything is hooked.
/// </summary>
static class GateTests
{
    static readonly Harmony s_harmony = new("MeitouMiningBlend.Tests.partial");

    public static readonly (string Name, Action<Checks> Run)[] BeforeInstall =
    [
        ("stay on: every method the blend uses is found on this MeitouClient, and too large to inline", Found),
        ("stay on: no work speed method: only the speed part is left out, with a notice", NoSpeed),
        ("stay on: no operating experience: only the experience part is left out, and the speed still blends", NoXp),
        ("stay on: no work step: both parts are left out, nothing hooked", NoStep),
        ("stay on: a member that is gone is found by the link check", Link),
    ];

    public static readonly (string Name, Action<Checks> Run)[] AfterInstall =
    [
        ("stay on: the hooks are in, and the version is never a reason in a notice", Installed),
    ];

    static TargetSpec Gone(TargetSpec s) => s with { Name = s.Name + "Renamed" };

    static void Found(Checks c)
    {
        foreach (var spec in Targets.AllTargets)
        {
            var check = Targets.Check(spec);
            c.That(check.Ok, $"{spec} on MeitouClient {Gate.GameVersion}", check.Problem);
        }
        c.That(Gate.MissingMembers(typeof(MiningBlendLayer), typeof(JobTable), typeof(Blend), typeof(Sim.BlendSystem)) is null, "every member the hooks use is there");
        var changed = Targets.Changed([.. Targets.AllTargets.Select(Targets.Check)]);
        Console.WriteLine($"  MeitouClient {Gate.GameVersion}: code changed since {KnownPrints.Version}: {(changed.Count == 0 ? "none" : string.Join(", ", changed))}");
        var small = new TargetSpec(typeof(ProductionSystem), "OperatingXp", [typeof(World)], true);
        c.That(Targets.Check(small).Problem?.Contains("inlined") == true, "a method small enough to be inlined is not hooked", Targets.Check(small).Problem);
        var other = Targets.ProduceStep with { Needs = [typeof(Machine), typeof(DateTime)] };
        c.That(Targets.Check(other).Problem?.Contains("no longer takes") == true, "a method that lost what the hook reads does not fit", Targets.Check(other).Problem);
    }

    static (List<string> Log, float Made, float S, float L) Try(Dictionary<TargetSpec, TargetSpec> targets)
    {
        var log = new List<string>();
        MiningBlendLayer.Jobs = JobTable.From(GameRig.Database());
        MiningBlendLayer.ResetInstallForTests();
        MiningBlendLayer.Install(s_harmony, log.Add, targets);
        using var rig = new GameRig([GameRig.StoneMine], new Sim.BlendTuning(true, 50));
        var worker = rig.Add(0, 20, 60);
        rig.Operate(worker, 0);
        rig.World.RunTicks(120);
        var stats = rig.Cold(worker).Stats!;
        return (log, rig.Made(0), stats.Stored(StatsEnumerated.Strength), stats.Stored(StatsEnumerated.Labouring));
    }

    static (float Made, float S, float L) Game()
    {
        MiningBlendLayer.ResetInstallForTests();
        using var rig = new GameRig([GameRig.StoneMine], null);
        var worker = rig.Add(0, 20, 60);
        rig.Operate(worker, 0);
        rig.World.RunTicks(120);
        var stats = rig.Cold(worker).Stats!;
        return (rig.Made(0), stats.Stored(StatsEnumerated.Strength), stats.Stored(StatsEnumerated.Labouring));
    }

    static void NoSpeed(Checks c)
    {
        var game = Game();
        var (log, made, s, l) = Try(new() { [Targets.ProduceStep] = Gone(Targets.ProduceStep) });
        c.That(!MiningBlendLayer.Speed.On && MiningBlendLayer.Xp.On && MiningBlendLayer.State.State == LayerState.Active, "the speed part out, the experience part on",
            MiningBlendLayer.State.ToString());
        c.That(MathF.Abs(made / game.Made - 1) < 1e-4f, "the game's own output (its Labouring rises a little slower)", $"{made:R} against {game.Made:R}");
        c.That(s > 20 && l > 60 && l < game.L, "the experience is still split", $"S {s:R} L {l:R}, game L {game.L:R}");
        string? notice = Texts.Notice(MiningBlendLayer.Parts);
        c.That(notice is not null && notice.Contains("mining speed off") && notice.Contains("experience is still split") && !notice.Contains("checked"), "the notice", notice);
        c.That(log.Any(x => x.Contains("mining speed left out") && x.Contains("ProduceStepRenamed is not there")), "the log names the method", string.Join(" | ", log));
        c.That(Row() == "Active: 5 hand mines blend (XP only)", "the row", Row());
        Console.WriteLine("  notice: " + notice);
        MiningBlendLayer.ResetInstallForTests(s_harmony);
    }

    static string Row() => Texts.Row(MiningBlendLayer.State, new Sim.BlendTuning(true, 50), MiningBlendLayer.Jobs, 0);

    static void NoXp(Checks c)
    {
        var game = Game();
        var (_, made, s, l) = Try(new() { [Targets.OperatingXp] = Gone(Targets.OperatingXp) });
        c.That(MiningBlendLayer.Speed.On && !MiningBlendLayer.Xp.On && MiningBlendLayer.State.State == LayerState.Active, "the experience part out, the speed on");
        c.That(made > 0 && made < game.Made, "the speed blends", $"{made:R} against {game.Made:R}");
        c.That(s == 20f && l == game.L, "the experience is the game's, byte for byte", $"S {s:R} L {l:R}, game L {game.L:R}");
        string? notice = Texts.Notice(MiningBlendLayer.Parts);
        c.That(notice?.Contains("experience split off") == true && notice.Contains("speed still blends"), "the notice", notice);
        MiningBlendLayer.ResetInstallForTests(s_harmony);
    }

    static void NoStep(Checks c)
    {
        var game = Game();
        var (_, made, s, l) = Try(new() { [Targets.WorkStep] = Gone(Targets.WorkStep) });
        c.That(!MiningBlendLayer.Running && MiningBlendLayer.State.State == LayerState.Refused, "both out", MiningBlendLayer.State.ToString());
        c.That(Harmony.GetPatchInfo(Targets.Check(Targets.WorkStep).Method!)?.Owners.Count is null or 0, "nothing hooked");
        c.That(made == game.Made && s == game.S && l == game.L, "the game, byte for byte");
        string? notice = Texts.Notice(MiningBlendLayer.Parts);
        c.That(notice?.Contains(": off, because") == true && notice.Contains("as in the base game") && notice.Length <= 260, "the notice", notice);
        c.That(Row() == "Off: does not fit this MeitouClient (see log)", "the row", Row());
        Console.WriteLine("  notice: " + notice);
        MiningBlendLayer.ResetInstallForTests(s_harmony);
    }

    static void Link(Checks c)
    {
        // A method whose IL names a token that is not there, as the hooks' would on a MeitouClient that dropped a member.
        var type = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(new("LinkTest"), System.Reflection.Emit.AssemblyBuilderAccess.Run)
            .DefineDynamicModule("m").DefineType("Broken", System.Reflection.TypeAttributes.Public);
        var il = type.DefineMethod("Use", System.Reflection.MethodAttributes.Public | System.Reflection.MethodAttributes.Static).GetILGenerator();
        il.Emit(System.Reflection.Emit.OpCodes.Call, 0x0A00FFFF);
        il.Emit(System.Reflection.Emit.OpCodes.Ret);
        c.That(Gate.MissingMembers(type.CreateType()) is not null, "a member that does not resolve is reported");
    }

    static void Installed(Checks c)
    {
        var step = Harmony.GetPatchInfo(Targets.Check(Targets.WorkStep).Method!);
        c.That(step is { Prefixes.Count: 1, Postfixes.Count: 1, Finalizers.Count: 1 }, "the work step: a prefix, a postfix and a finalizer");
        c.That(Harmony.GetPatchInfo(Targets.Check(Targets.ProduceStep).Method!) is { Prefixes.Count: 1 }, "the producer step: a prefix");
        c.That(Texts.Notice(MiningBlendLayer.Parts) is null && Row() == "Active: 5 hand mines blend", "no notice, the row says active", Row());
    }
}
