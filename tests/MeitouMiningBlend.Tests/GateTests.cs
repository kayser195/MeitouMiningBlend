using HarmonyLib;
using MeitouMiningBlend.Engine;
using MeitouMiningBlend.Ui;

namespace MeitouMiningBlend.Tests;

/// <summary>
/// The version gate: this MeitouClient is the checked one; an unknown fingerprint or a changed reader list installs nothing, and the notice and
/// the row name both versions; every patched target is too large to inline; the patches are in place after the install.
/// </summary>
static class GateTests
{
    public static readonly (string Name, Action<Checks> Run)[] BeforeInstall =
    [
        ("gate: this MeitouClient's targets and reader list are 0.49.1's", Known),
        ("gate: an unknown fingerprint installs nothing; the notice and the row name both versions and say what to do", UnknownFingerprint),
        ("gate: a changed reader list (a new work path) or a missing method turns the mod off too", ReaderList),
    ];

    public static readonly (string Name, Action<Checks> Run)[] AfterInstall =
    [
        ("gate: both patched methods carry the patches, and the fingerprint is stable", Installed),
    ];

    static void Known(Checks c)
    {
        var (checks, problem) = Targets.Resolve();
        c.That(problem is null, $"MeitouClient {Gate.GameVersion} matches {KnownPrints.Version}", problem);
        c.That(checks.Count == Targets.AllTargets.Length && KnownPrints.Prints.Count == checks.Count && KnownPrints.Readers.Count > 3,
            "every target and the reader list are known", $"{checks.Count} {KnownPrints.Prints.Count} {KnownPrints.Readers.Count}");
        foreach (var check in checks.Where(x => x.Spec.Patched))
            c.That(check.Il > Targets.MaxInlineIl, $"{check.Spec} is too large to inline", check.Il.ToString());
        Console.WriteLine($"  {Gate.Cost()}");
    }

    static void UnknownFingerprint(Checks c)
    {
        var prints = new Dictionary<string, string>(KnownPrints.Prints) { [Targets.WorkStep.ToString()] = "0000000000000000" };
        var log = new List<string>();
        var harmony = new Harmony("MeitouMiningBlend.Tests.refused");
        MiningBlendLayer.ResetInstallForTests();
        MiningBlendLayer.Install(harmony, log.Add, prints);
        c.That(!MiningBlendLayer.Running && MiningBlendLayer.State.State == LayerState.Refused && MiningBlendLayer.UnknownVersion, "refused as unknown");
        c.That(Harmony.GetPatchInfo(Targets.Find(Targets.WorkStep)!) is null && Harmony.GetPatchInfo(Targets.Find(Targets.ProduceStep)!) is null, "nothing patched");
        c.That(log.Any(l => l.Contains("WorkStep") && l.Contains("differs")), "the log names the method", string.Join(" | ", log));

        string version = typeof(MiningBlendMod).Assembly.GetName().Version!.ToString(3);
        var notice = Texts.Notice(MiningBlendLayer.State.State);
        c.That(notice is not null && notice.StartsWith($"MeitouMiningBlend {version}: off, because MeitouClient {Gate.GameVersion} has not been checked")
            && notice.Contains("Hard labour works as in the base game") && notice.Contains("an updated MeitouMiningBlend is needed") && notice.Length <= 260,
            "the notice names both versions, says hard labour is the base game's and an update is needed, briefly", notice);
        c.That(notice!.Contains("works by itself; KPAF is not needed"), "the notice says the mod needs no KPAF", notice);
        string row = Texts.Row(MiningBlendLayer.State, new Sim.BlendTuning(true, 50), JobTable.From(GameRig.Database()), 0);
        c.That(row == "Off: this MeitouClient version is not checked", "the row says so (its label names the mod's version)", row);
        Console.WriteLine("  notice: " + notice);
        MiningBlendLayer.ResetInstallForTests();
    }

    static void ReaderList(Checks c)
    {
        var fewer = KnownPrints.Readers.Skip(1).ToList();
        var (_, problem) = Targets.Resolve(readers: fewer);
        c.That(problem is not null && problem.Contains("1 new"), "a new caller: refused", problem);
        var more = KnownPrints.Readers.Append("Meitou.Simulation.Production.Gone.Work() -> ProductionSystem.WorkStep").ToList();
        (_, problem) = Targets.Resolve(readers: more);
        c.That(problem is not null && problem.Contains("1 gone"), "a caller gone: refused", problem);
        var missing = new TargetSpec(typeof(Meitou.Simulation.Production.ProductionSystem), "WorkStep", ["World"], true);
        c.That(Targets.Check(missing, "x").Problem?.Contains("is not there") == true, "a method that is not there: refused");
    }

    static void Installed(Checks c)
    {
        foreach (var spec in new[] { Targets.WorkStep, Targets.ProduceStep })
        {
            var info = Harmony.GetPatchInfo(Targets.Find(spec)!);
            c.That(info is not null && info.Prefixes.Count == 1, $"{spec}: a prefix");
            if (spec == Targets.WorkStep) c.That(info is not null && info.Postfixes.Count == 1 && info.Finalizers.Count == 1, $"{spec}: a postfix and a finalizer");
        }
        var m = Targets.Find(Targets.WorkStep)!;
        c.That(Gate.Fingerprint(m) == KnownPrints.Prints[Targets.WorkStep.ToString()], "the original body's fingerprint, also after patching");
    }
}
