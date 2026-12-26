using System.Globalization;
using HarmonyLib;
using MeitouMiningBlend.Engine;
using MeitouMiningBlend.Tests;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

// "print-known <file>": writes Engine/KnownPrints.cs from the running MeitouClient (0.49.1).
if (args.Length == 2 && args[0] == "print-known")
{
    File.WriteAllText(args[1], KnownWriter.Write());
    Console.WriteLine($"wrote {args[1]} for MeitouClient {Gate.GameVersion}");
    return 0;
}

var checks = new Checks();

// The refusal tests run first, while nothing is patched; then the layer is installed for the rest, as the game does at start.
foreach (var (name, run) in GateTests.BeforeInstall) Run(name, run);
MiningBlendLayer.ResetInstallForTests();
MiningBlendLayer.Install(new Harmony("MeitouMiningBlend.Tests"), s => Console.WriteLine("  [mod] " + s));
checks.Begin("install: the layer installs on this MeitouClient");
checks.That(MiningBlendLayer.Running, $"the layer runs on MeitouClient {Gate.GameVersion}", MiningBlendLayer.State.Why);
// The hand mines of the rig's data, as the mod reads them from the game's data at start.
MiningBlendLayer.Jobs = JobTable.From(GameRig.Database());

foreach (var (name, run) in BlendMathTests.All.Concat(SettingsTests.All).Concat(WorkshopTests.All).Concat(GameTests.All).Concat(JobTests.All).Concat(GateTests.AfterInstall))
    Run(name, run);

Console.WriteLine($"{checks.Tests} tests, {checks.Passed} checks passed, {checks.Failed} failed (MeitouClient {Gate.GameVersion})");
return checks.Failed;

void Run(string name, Action<Checks> run)
{
    checks.Begin(name);
    try
    {
        run(checks);
    }
    catch (Exception e)
    {
        checks.Fail("threw " + e);
    }
}

namespace MeitouMiningBlend.Tests
{
    /// <summary>The runner's checks: each failure is printed with its test's name.</summary>
    sealed class Checks
    {
        string _test = "";

        public int Tests { get; private set; }

        public int Passed { get; private set; }

        public int Failed { get; private set; }

        public void Begin(string name)
        {
            _test = name;
            Tests++;
        }

        public void That(bool condition, string what, string? actual = null)
        {
            if (condition)
            {
                Passed++;
                return;
            }

            Fail(what + (actual is null ? "" : " (got " + actual + ")"));
        }

        /// <summary>Bit-for-bit equality of two floats.</summary>
        public void Same(float expected, float actual, string what) =>
            That(BitConverter.SingleToInt32Bits(expected) == BitConverter.SingleToInt32Bits(actual), $"{what}: {expected:R}", actual.ToString("R"));

        public void Fail(string what)
        {
            Failed++;
            Console.WriteLine($"FAIL {_test}: {what}");
        }
    }
}
