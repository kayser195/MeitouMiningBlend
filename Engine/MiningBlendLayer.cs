using System.Reflection;
using HarmonyLib;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Production;
using MeitouMiningBlend.Sim;

namespace MeitouMiningBlend.Engine;

/// <summary>The layer's state: Active (installed, follows the world's tuning), Refused (unknown version or a patch failed), Faulted (3 faults).</summary>
public enum LayerState
{
    NotInstalled,
    Active,
    Refused,
    Faulted,
}

/// <summary>
/// The blend: hand mining works at the blended skill and its experience is split between Strength and Labouring. A hand-mining job uses one
/// skill in the data, the job's own (<see cref="JobTable"/>: Labouring in the base game, Strength with KPAF 0.2.2's "Hard labor uses strength");
/// the other skill is the one the blend adds.
/// <list type="bullet">
/// <item><b>Speed</b>: ProductionSystem.WorkStep's prefix notes a hand-mining step of a world whose tuning blends that job (thread-static); the
/// prefix of ProduceStep, which the work step calls with its speed <c>s</c>, replaces <c>s</c> by the speed of the blended skill (Strength share
/// x Strength + the rest x Labouring), but only when <c>s</c> is bit for bit the game's value for the job's own skill
/// (Lerp(0.5, 1.4, Effective(own) / 100)); otherwise it leaves it and counts a fault.</item>
/// <item><b>Experience</b>: WorkStep's postfix runs the game's own operating experience (ProductionSystem.OperatingXp) for the added skill, its
/// gain scaled to that skill's share by the experience filter (<see cref="BlendSystem"/>); the caller's own operating experience right after
/// the work step (WorkMachine, TownOperate) then gives the job's own skill, scaled to its share. Each mark is used once, for that worker, skill
/// and tick only. OperatingXp itself is not patched: at 70 bytes of IL the JIT may inline it into its callers, which would skip a patch.</item>
/// </list>
/// Every patch does nothing until a world's tuning blends; on an unknown MeitouClient nothing is patched.
/// </summary>
public static class MiningBlendLayer
{
    /// <summary>Faults that turn the layer off for the session.</summary>
    public const int FaultLimit = 3;

    static volatile bool s_on;
    static bool s_installed;
    static LayerState s_state = LayerState.NotInstalled;
    static string? s_why;
    static Action<string> s_log = _ => { };
    static long s_faults, s_steps, s_mismatches;
    static int s_faultLogged;
    static string? s_lastFault;

    static Action<ProductionSystem, World, CharacterCold, int, float>? s_operatingXp;
    static Func<CharacterCold, StatsEnumerated, float>? s_effective;
    static Func<float, float, float, float>? s_lerp;

    /// <summary>The state and why it is not Active.</summary>
    public static (LayerState State, string? Why) State => (s_state, s_why);

    /// <summary>Whether the layer was refused at start because this MeitouClient's methods are not 0.49.1's (the notice's case).</summary>
    public static bool UnknownVersion { get; private set; }

    /// <summary>Whether the layer runs (installed and not faulted).</summary>
    public static bool Running => s_on;

    /// <summary>The checks made at install.</summary>
    public static IReadOnlyList<TargetCheck> Checks { get; private set; } = [];

    /// <summary>Faults so far (patch failures, failed speed checks, exceptions caught in the patches).</summary>
    public static long Faults => Interlocked.Read(ref s_faults);

    /// <summary>Hand-mining steps blended so far.</summary>
    public static long Steps => Interlocked.Read(ref s_steps);

    /// <summary>Speed checks that failed so far (each also a fault).</summary>
    public static long Mismatches => Interlocked.Read(ref s_mismatches);

    /// <summary>The last fault in words, or null.</summary>
    public static string? LastFault => s_lastFault;

    // ---- per-thread state ----

    /// <summary>The hand-mining step running on this thread.</summary>
    sealed class Step(ProductionSystem production, World world, CharacterCold cold, Machine m, CharacterId who, float w, StatsEnumerated own)
    {
        public readonly StatsEnumerated Own = own;
        public StatsEnumerated Added => Own == StatsEnumerated.Strength ? StatsEnumerated.Labouring : StatsEnumerated.Strength;
        public readonly ProductionSystem Production = production;
        public readonly World World = world;
        public readonly CharacterCold Cold = cold;
        public readonly Machine Machine = m;
        public readonly CharacterId Who = who;
        public readonly float W = w;
    }

    [ThreadStatic] static Step? t_step;

    /// <summary>The added skill's gain the postfix runs now on this thread (the Strength share; its skill).</summary>
    [ThreadStatic] static bool t_xpSet;
    [ThreadStatic] static CharacterId t_xpWho;
    [ThreadStatic] static StatsEnumerated t_xpSkill;
    [ThreadStatic] static float t_xpShare;

    /// <summary>The job's own skill's gain that the caller's own operating experience gives right after the work step.</summary>
    [ThreadStatic] static bool t_pendSet;
    [ThreadStatic] static CharacterId t_pendWho;
    [ThreadStatic] static StatsEnumerated t_pendSkill;
    [ThreadStatic] static long t_pendTick;
    [ThreadStatic] static float t_pendShare;

    static JobTable s_jobs = JobTable.Empty;

    /// <summary>The hand mines in the game data (set at the mod's start from the loaded data; empty until then: nothing blends).</summary>
    public static JobTable Jobs
    {
        get => Volatile.Read(ref s_jobs);
        set => Volatile.Write(ref s_jobs, value ?? JobTable.Empty);
    }

    // ---- the tests' proof that every hook runs (Debug builds only: the released DLL carries no test code) ----

#if DEBUG
    /// <summary>Hook runs by name.</summary>
    internal static readonly Dictionary<string, long> HookRuns = [];
    internal static bool CountHooks;
#endif

    [System.Diagnostics.Conditional("DEBUG")]
    static void Ran(string hook)
    {
#if DEBUG
        if (!CountHooks) return;
        lock (HookRuns) HookRuns[hook] = HookRuns.GetValueOrDefault(hook) + 1;
#endif
    }

    // ---- install ----

    /// <summary>
    /// Installs the patches for the session when the running MeitouClient's targets are exactly 0.49.1's (<see cref="Targets.Resolve"/>);
    /// otherwise patches nothing and the layer stays off (a notice in the log and on the settings page).
    /// </summary>
    public static void Install(Harmony harmony, Action<string>? log = null, IReadOnlyDictionary<string, string>? prints = null,
        IReadOnlyList<string>? readers = null)
    {
        if (log is not null) s_log = log;
        if (s_installed) return;
        s_installed = true;

        var (checks, problem) = Targets.Resolve(prints, readers);
        Checks = checks;
        if (problem is not null)
        {
            UnknownVersion = true;
            Refuse(problem);
            return;
        }

        MethodInfo Of(TargetSpec s) => checks.First(c => c.Spec == s).Method!;
        var patched = new List<MethodInfo>();
        try
        {
            s_operatingXp = AccessTools.MethodDelegate<Action<ProductionSystem, World, CharacterCold, int, float>>(Of(Targets.OperatingXp));
            s_effective = AccessTools.MethodDelegate<Func<CharacterCold, StatsEnumerated, float>>(Of(Targets.Effective));
            s_lerp = AccessTools.MethodDelegate<Func<float, float, float, float>>(Of(Targets.Lerp));

            var work = Of(Targets.WorkStep);
            patched.Add(work);
            harmony.Patch(work, prefix: Hook(nameof(WorkStepPrefix)), postfix: Hook(nameof(WorkStepPostfix)), finalizer: Hook(nameof(WorkStepFinalizer)));
            var produce = Of(Targets.ProduceStep);
            patched.Add(produce);
            harmony.Patch(produce, prefix: Hook(nameof(ProduceStepPrefix)));
        }
        catch (Exception e)
        {
            // Take back what was patched: the game runs as without the mod.
            foreach (var m in patched)
                try { harmony.Unpatch(m, HarmonyPatchType.All, harmony.Id); } catch { /* nothing more to do */ }
            Interlocked.Increment(ref s_faults);
            s_lastFault = $"a patch failed: {e.GetType().Name}: {e.Message}";
            Refuse(s_lastFault);
            return;
        }

        (s_state, s_why) = (LayerState.Active, null);
        s_on = true;
        s_log($"installed on MeitouClient {Gate.GameVersion} ({checks.Count} methods and the reader list match {KnownPrints.Version}); "
            + "it acts when the world's tuning blends.");
    }

    static HarmonyMethod Hook(string name) => new(typeof(MiningBlendLayer).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!);

    static void Refuse(string why)
    {
        (s_state, s_why) = (LayerState.Refused, why);
        s_on = false;
        s_log("left out, hand mining uses the one skill its job names this session: " + why);
    }

    /// <summary>Counts a fault; logged once; the third turns the layer off for the session. The game's own value stays where it happened.</summary>
    public static void Fault(string where, string what)
    {
        long n = Interlocked.Increment(ref s_faults);
        s_lastFault = $"{where}: {what}";
        if (Interlocked.Exchange(ref s_faultLogged, 1) == 0) s_log($"fault in {where}: {what} (the game's own value was kept)");
        if (n < FaultLimit) return;
        if (s_on) s_log($"turned off for the session: {n} faults, the last in {where}: {what}");
        s_on = false;
        (s_state, s_why) = (LayerState.Faulted, $"{n} faults, the last in {where}");
    }

    // ---- the patches ----

    /// <summary>Notes a hand-mining step of a world whose tuning blends.</summary>
    static void WorkStepPrefix(ProductionSystem __instance, World world, int i, CharacterCold cold, Machine m)
    {
        t_step = null;
        t_pendSet = false;
        if (!s_on) return;
        try
        {
            var kind = Jobs.Of(m.Data);
            if (kind == JobKind.None) return;
            var tuning = BlendSystem.TuningOf(world);
            float w = Blend.Share(tuning.StrengthShare);
            if (!tuning.On || !JobTable.Blends(kind, w)) return;
            var own = kind == JobKind.Strength ? StatsEnumerated.Strength : StatsEnumerated.Labouring;
            t_step = new Step(__instance, world, cold, m, world.Characters.IdOf(i), w, own);
            Ran("WorkStep.prefix");
        }
        catch (Exception e)
        {
            t_step = null;
            Fault("the work step", e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>
    /// The speed of the blended skill in place of the game's single-skill speed, after checking that the speed handed in is the game's
    /// single-skill value.
    /// </summary>
    static void ProduceStepPrefix(Machine m, ref float s)
    {
        var step = t_step;
        if (step is null || !ReferenceEquals(step.Machine, m)) return;
        try
        {
            Ran("ProduceStep.prefix");
            float own = s_effective!(step.Cold, step.Own);
            float expected = own < 0 ? 1 : s_lerp!(0.5f, 1.4f, own / 100);
            if (BitConverter.SingleToInt32Bits(expected) != BitConverter.SingleToInt32Bits(s))
            {
                // Not the game's value as the blend knows it: leave this step entirely to the game (speed and experience).
                t_step = null;
                Interlocked.Increment(ref s_mismatches);
                Fault("the speed check", $"the work step's speed {s:R} is not the single-skill value {expected:R}");
                return;
            }
            float other = s_effective!(step.Cold, step.Added);
            float skill = step.Own == StatsEnumerated.Strength ? Blend.Skill(own, other, step.W) : Blend.Skill(other, own, step.W);
            s = skill < 0 ? 1 : s_lerp!(0.5f, 1.4f, skill / 100);
        }
        catch (Exception e)
        {
            t_step = null;
            Fault("the producer step", e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>
    /// Runs the game's operating experience for the added skill at that skill's share, and marks the caller's own operating experience that
    /// follows (the job's own skill) for its share.
    /// </summary>
    static void WorkStepPostfix(World world, CharacterCold cold, float dt)
    {
        var step = t_step;
        t_step = null;
        if (step is null || !s_on || !ReferenceEquals(step.Cold, cold)) return;
        try
        {
            Ran("WorkStep.postfix");
            (t_xpWho, t_xpSkill, t_xpShare, t_xpSet) = (step.Who, step.Added, step.W, true);
            s_operatingXp!(step.Production, world, cold, (int)step.Added, dt);
            t_xpSet = false;
            (t_pendWho, t_pendSkill, t_pendTick, t_pendShare, t_pendSet) = (step.Who, step.Own, world.Tick, step.W, true);
            Interlocked.Increment(ref s_steps);
        }
        catch (Exception e)
        {
            t_xpSet = false;
            t_pendSet = false;
            Fault("the added experience", e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>Clears the step whatever happened (the exception, if any, goes on as it came).</summary>
    static void WorkStepFinalizer()
    {
        t_step = null;
        t_xpSet = false;
    }

    /// <summary>
    /// The experience filter's answer (<see cref="BlendSystem.Gain"/>): the two work gains of a blended step, each its skill's share; any other
    /// gain as it came. Reads the thread's own marks, set on this thread by the work step that makes the gain; each mark is used once.
    /// </summary>
    public static float Scale(in ExperienceGain gain)
    {
        if (gain.Source != ExperienceSource.Work) return gain.Amount;
        if (t_xpSet && gain.Skill == t_xpSkill && gain.Character == t_xpWho)
        {
            t_xpSet = false;
            Ran("filter.added");
            return Blend.Part(gain.Amount, t_xpShare, strength: gain.Skill == StatsEnumerated.Strength);
        }
        if (t_pendSet && gain.Skill == t_pendSkill && gain.Character == t_pendWho && gain.Tick == t_pendTick)
        {
            t_pendSet = false;
            Ran("filter.own");
            return Blend.Part(gain.Amount, t_pendShare, strength: gain.Skill == StatsEnumerated.Strength);
        }
        return gain.Amount;
    }

    // ---- tests (Debug builds only) ----

#if DEBUG

    /// <summary>Tests only: lets <see cref="Install"/> run again after a refusal (nothing was patched).</summary>
    internal static void ResetInstallForTests()
    {
        if (s_state == LayerState.Active) return;
        s_installed = false;
        UnknownVersion = false;
        (s_state, s_why) = (LayerState.NotInstalled, null);
    }

    /// <summary>Tests only: clears the faults and turns an installed layer back on.</summary>
    internal static void ResetFaultsForTests()
    {
        s_faults = 0;
        s_mismatches = 0;
        s_faultLogged = 0;
        s_lastFault = null;
        if (s_state is LayerState.Active or LayerState.Faulted && s_operatingXp is not null)
        {
            s_on = true;
            (s_state, s_why) = (LayerState.Active, null);
        }
    }

    /// <summary>Tests only: switches the installed patches off and on (off: each gives the game's value).</summary>
    internal static bool OnForTests
    {
        get => s_on;
        set => s_on = value && s_operatingXp is not null;
    }
#endif
}
