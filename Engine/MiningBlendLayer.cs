using System.Reflection;
using HarmonyLib;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Production;
using MeitouMiningBlend.Sim;

namespace MeitouMiningBlend.Engine;

/// <summary>The layer's state: Active (at least one part runs, following the world's tuning), Refused (no part could be installed), Faulted (every
/// part turned off while running).</summary>
public enum LayerState
{
    NotInstalled,
    Active,
    Refused,
    Faulted,
}

/// <summary>One part of the blend, on or off by itself (1.1.0): the speed, or the experience.</summary>
public sealed class BlendPart(string name)
{
    volatile bool _on;
    long _faults;

    /// <summary>"mining speed" or "experience split", as the notice names it.</summary>
    public string Name { get; } = name;

    /// <summary>Whether the part runs.</summary>
    public bool On => _on;

    /// <summary>Why it does not run, or null.</summary>
    public string? Why { get; private set; }

    /// <summary>Whether it ran and was turned off by faults (else it was left out at start).</summary>
    public bool Faulted { get; private set; }

    /// <summary>Its faults so far.</summary>
    public long Faults => Interlocked.Read(ref _faults);

    internal void Start() => (_on, Why, Faulted) = (true, null, false);

    internal void LeaveOut(string why) => (_on, Why, Faulted) = (false, why, false);

    internal void TurnOff(string why) => (_on, Why, Faulted) = (false, why, true);

    internal void Pause(bool on) => _on = on;

    internal long Count() => Interlocked.Increment(ref _faults);

    internal void ClearFaults() => Interlocked.Exchange(ref _faults, 0);
}

/// <summary>
/// The blend: hand mining works at the blended skill and its experience is split between Strength and Labouring. A hand-mining job uses one
/// skill in the data, the job's own (<see cref="JobTable"/>: Labouring in the base game, Strength where a mod puts it there); the other skill is
/// the one the blend adds. Two parts, each installed, checked and turned off by itself:
/// <list type="bullet">
/// <item><b>Speed</b>: a prefix of ProductionSystem.WorkStep notes a hand-mining step of a world whose tuning blends that job (thread-static); a
/// prefix of ProduceStep, which the work step calls with its speed, gives the speed of the blended skill (Strength share x Strength + the rest x
/// Labouring) in place of the game's for the job's own skill. When the speed handed in is not the one the blend expects (the game's formula
/// changed, or another mod changed it), it is multiplied by blended speed / own speed instead, so whatever was added to it stays.</item>
/// <item><b>Experience</b>: the work step's postfix marks the worker; when the game's own gain for the job's own skill then reaches the experience
/// filter (<see cref="BlendSystem"/>), it is scaled to its share, and only then is the game's operating experience (ProductionSystem.OperatingXp) run
/// once more for the added skill, scaled to its share. If the game's own gain never comes, nothing is added: the blend cannot give more
/// experience than the game does. Each mark is used once, for that worker, skill and tick only.</item>
/// </list>
/// Every hook does nothing until a world's tuning blends. A new MeitouClient version stays on (1.1.0): a part is left out only when a method it
/// hooks or a member it uses is gone or no longer fits, or a hook cannot be installed, and turned off only after <see cref="FaultLimit"/> faults.
/// </summary>
public static class MiningBlendLayer
{
    /// <summary>Faults that turn a part off for the session.</summary>
    public const int FaultLimit = 3;

    /// <summary>Blended steps without one split gain after which the log says the experience is the game's own.</summary>
    const long SplitPatience = 2000;

    /// <summary>The speed part.</summary>
    public static BlendPart Speed { get; } = new("mining speed");

    /// <summary>The experience part.</summary>
    public static BlendPart Xp { get; } = new("experience split");

    /// <summary>Both parts.</summary>
    public static IReadOnlyList<BlendPart> Parts { get; } = [Speed, Xp];

    static bool s_installed;
    static Action<string> s_log = _ => { };
    static long s_steps, s_splits, s_rescaled;
    static int s_faultLogged, s_rescaleLogged, s_splitLogged;
    static string? s_lastFault;

    static Action<ProductionSystem, World, CharacterCold, int, float>? s_operatingXp;

    /// <summary>Where the hooks' values are among the arguments of the game's methods (found by type, so other parameters may come and go).</summary>
    static int s_world, s_slot, s_cold, s_machine, s_dt, s_stepMachine, s_speed;

    /// <summary>The state and why it is not Active: one part running is Active.</summary>
    public static (LayerState State, string? Why) State
    {
        get
        {
            if (!s_installed) return (LayerState.NotInstalled, null);
            if (Running) return (LayerState.Active, null);
            string why = string.Join("; ", Parts.Select(p => $"{p.Name}: {p.Why}"));
            return (Parts.Any(p => p.Faulted) ? LayerState.Faulted : LayerState.Refused, why);
        }
    }

    /// <summary>Whether any part runs.</summary>
    public static bool Running => Speed.On || Xp.On;

    /// <summary>The look-ups made at install.</summary>
    public static IReadOnlyList<TargetCheck> Checks { get; private set; } = [];

    /// <summary>Faults so far, of both parts.</summary>
    public static long Faults => Speed.Faults + Xp.Faults;

    /// <summary>Hand-mining steps blended so far.</summary>
    public static long Steps => Interlocked.Read(ref s_steps);

    /// <summary>Steps whose own gain came and was split so far.</summary>
    public static long Splits => Interlocked.Read(ref s_splits);

    /// <summary>Steps whose speed was not the one expected, and was multiplied instead.</summary>
    public static long Rescaled => Interlocked.Read(ref s_rescaled);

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
        public long Tick;
        public float Dt;
    }

    [ThreadStatic] static Step? t_step;

    /// <summary>The step whose own gain, given by the game right after it, is to be split.</summary>
    [ThreadStatic] static Step? t_pending;

    /// <summary>The step whose added gain runs now on this thread.</summary>
    [ThreadStatic] static Step? t_adding;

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
    /// Installs the parts whose methods and members the running MeitouClient has. <paramref name="targets"/>: other look-ups (tests).
    /// </summary>
    public static void Install(Harmony harmony, Action<string>? log = null, IReadOnlyDictionary<TargetSpec, TargetSpec>? targets = null)
    {
        if (log is not null) s_log = log;
        if (s_installed) return;
        s_installed = true;
        try
        {
            InstallParts(harmony, targets);
        }
        catch (Exception e)
        {
            foreach (var part in Parts) part.LeaveOut($"could not be installed: {e.GetType().Name}: {e.Message}");
        }

        foreach (var part in Parts.Where(p => !p.On)) s_log($"{part.Name} left out, the game's own is used this session: {part.Why}");
        if (!Running) return;
        IReadOnlyList<string> changed;
        try { changed = Targets.Changed(Checks); } catch (Exception e) { changed = ["unreadable: " + e.GetType().Name]; }
        s_log($"installed on MeitouClient {Gate.GameVersion}: {string.Join(" and ", Parts.Where(p => p.On).Select(p => p.Name))}; "
            + (changed.Count == 0 ? $"the game code it hooks is as on {KnownPrints.Version}" : $"the game code it hooks changed since {KnownPrints.Version} ({string.Join(", ", changed)}), and it stays on")
            + ". It acts when the world's tuning blends.");
    }

    static void InstallParts(Harmony harmony, IReadOnlyDictionary<TargetSpec, TargetSpec>? targets)
    {
        TargetCheck Look(TargetSpec s) => Targets.Check(targets?.GetValueOrDefault(s) ?? s);
        TargetCheck work = Look(Targets.WorkStep), produce = Look(Targets.ProduceStep), xp = Look(Targets.OperatingXp);
        Checks = [work, produce, xp];
        string? both = work.Problem ?? (Gate.MissingMembers(typeof(MiningBlendLayer), typeof(JobTable), typeof(Blend), typeof(BlendSystem)) is { } gone
            ? "this MeitouClient lacks something the blend uses: " + gone : null);
        string? speedWhy = both ?? produce.Problem, xpWhy = both ?? xp.Problem;
        if (speedWhy is not null) Speed.LeaveOut(speedWhy);
        if (xpWhy is not null) Xp.LeaveOut(xpWhy);
        if (speedWhy is not null && xpWhy is not null) return;

        var step = work.Method!;
        (s_world, s_slot, s_cold, s_machine, s_dt) = (Targets.IndexOf(step, typeof(World)), Targets.IndexOf(step, typeof(int)),
            Targets.IndexOf(step, typeof(CharacterCold)), Targets.IndexOf(step, typeof(Machine)), Targets.IndexOf(step, typeof(float)));
        try
        {
            harmony.Patch(step, prefix: Hook(nameof(WorkStepPrefix)), postfix: Hook(nameof(WorkStepPostfix)), finalizer: Hook(nameof(WorkStepFinalizer)));
        }
        catch (Exception e)
        {
            Undo(harmony, step);
            string why = $"the hook could not be installed: {e.GetType().Name}: {e.Message}";
            Speed.LeaveOut(speedWhy ?? why);
            Xp.LeaveOut(xpWhy ?? why);
            return;
        }

        if (speedWhy is null)
            try
            {
                var made = produce.Method!;
                (s_stepMachine, s_speed) = (Targets.IndexOf(made, typeof(Machine)), Targets.IndexOf(made, typeof(float)));
                harmony.Patch(made, prefix: Hook(nameof(ProduceStepPrefix)));
                Speed.Start();
            }
            catch (Exception e)
            {
                Undo(harmony, produce.Method!);
                Speed.LeaveOut($"the hook could not be installed: {e.GetType().Name}: {e.Message}");
            }
        if (xpWhy is null)
            try
            {
                s_operatingXp = xp.Method!.CreateDelegate<Action<ProductionSystem, World, CharacterCold, int, float>>();
                Xp.Start();
            }
            catch (Exception e)
            {
                Xp.LeaveOut($"the game's operating experience cannot be called: {e.GetType().Name}: {e.Message}");
            }
        if (!Running) Undo(harmony, step);
    }

    static void Undo(Harmony harmony, MethodInfo method)
    {
        try { harmony.Unpatch(method, HarmonyPatchType.All, harmony.Id); } catch { /* nothing more to do */ }
    }

    static HarmonyMethod Hook(string name) => new(typeof(MiningBlendLayer).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!);

    /// <summary>Counts a fault of <paramref name="part"/>; the first is logged; the third turns that part off for the session. The game's own value
    /// stays where it happened.</summary>
    public static void Fault(BlendPart part, string where, string what)
    {
        long n = part.Count();
        s_lastFault = $"{where}: {what}";
        if (Interlocked.Exchange(ref s_faultLogged, 1) == 0) s_log($"fault in {where}: {what} (the game's own value was kept)");
        if (n >= FaultLimit) TurnOff(part, $"{n} faults, the last in {where}");
    }

    static void TurnOff(BlendPart part, string why)
    {
        if (part.On) s_log($"{part.Name} turned off for the session: {why}");
        part.TurnOff(why);
    }

    // ---- the hooks ----

    /// <summary>Notes a hand-mining step of a world whose tuning blends.</summary>
    static void WorkStepPrefix(ProductionSystem __instance, object[] __args)
    {
        t_step = null;
        t_pending = null;
        if (!Speed.On && !Xp.On) return;
        try
        {
            if (__args[s_machine] is not Machine m || __args[s_world] is not World world || __args[s_cold] is not CharacterCold cold) return;
            var kind = Jobs.Of(m.Data);
            if (kind == JobKind.None) return;
            var tuning = BlendSystem.TuningOf(world);
            float w = Blend.Share(tuning.StrengthShare);
            if (!tuning.On || !JobTable.Blends(kind, w)) return;
            var own = kind == JobKind.Strength ? StatsEnumerated.Strength : StatsEnumerated.Labouring;
            t_step = new Step(__instance, world, cold, m, world.Characters.IdOf((int)__args[s_slot]), w, own) { Tick = world.Tick, Dt = (float)__args[s_dt] };
            Interlocked.Increment(ref s_steps);
            Ran("WorkStep.prefix");
        }
        catch (Exception e)
        {
            t_step = null;
            foreach (var part in Parts.Where(p => p.On)) Fault(part, "the work step", e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>The speed of the blended skill in place of the game's single-skill speed (<see cref="Blended"/>).</summary>
    static void ProduceStepPrefix(object[] __args)
    {
        var step = t_step;
        if (step is null || !Speed.On || !ReferenceEquals(step.Machine, __args[s_stepMachine])) return;
        try
        {
            Ran("ProduceStep.prefix");
            float s = (float)__args[s_speed];
            float strength = Skill(step.Cold, StatsEnumerated.Strength), labouring = Skill(step.Cold, StatsEnumerated.Labouring);
            float blended = Blended(s, step.Own == StatsEnumerated.Strength ? strength : labouring, Blend.Skill(strength, labouring, step.W), out bool expected);
            if (!float.IsFinite(blended))
            {
                Fault(Speed, "the blended speed", $"{s:R} became {blended:R}");
                return;
            }
            if (!expected)
            {
                Interlocked.Increment(ref s_rescaled);
                if (Interlocked.Exchange(ref s_rescaleLogged, 1) == 0)
                    s_log($"the work speed {s:R} is not the game's own for that skill as the blend knows it (another mod, or a changed formula): it is multiplied by blended / own speed.");
            }
            __args[s_speed] = blended;
        }
        catch (Exception e)
        {
            Fault(Speed, "the producer step", e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>
    /// The speed to work at when the game hands in <paramref name="s"/>: the blended skill's own speed when <paramref name="s"/> is bit for bit the
    /// single-skill speed (<paramref name="expected"/>), else <paramref name="s"/> times blended speed / own speed.
    /// </summary>
    internal static float Blended(float s, float own, float skill, out bool expected)
    {
        float ownSpeed = Blend.Speed(own), speed = Blend.Speed(skill);
        expected = BitConverter.SingleToInt32Bits(ownSpeed) == BitConverter.SingleToInt32Bits(s);
        return expected ? speed : s * (speed / ownSpeed);
    }

    /// <summary>A stat's level with its medical multiplier, as the game reads it for work (ProductionSystem.Effective).</summary>
    static float Skill(CharacterCold cold, StatsEnumerated stat) => (cold.Stats?[stat] ?? 0) * (cold.Medical?.StatMultiplier(stat) ?? 1);

    /// <summary>Marks the worker's own gain, which the game gives right after the work step, to be split.</summary>
    static void WorkStepPostfix()
    {
        var step = t_step;
        t_step = null;
        if (step is null || !Xp.On) return;
        Ran("WorkStep.postfix");
        t_pending = step;
        if (Splits == 0 && Steps > SplitPatience && Interlocked.Exchange(ref s_splitLogged, 1) == 0)
            s_log($"{Steps} hand-mining steps and the game's own experience for them never came: hand mining trains only the job's own skill, as in the game.");
    }

    /// <summary>Clears the step whatever happened (the exception, if any, goes on as it came).</summary>
    static void WorkStepFinalizer() => t_step = null;

    /// <summary>
    /// The experience filter's answer (<see cref="BlendSystem.Gain"/>): a blended step's own gain at its share, after which the added skill's gain
    /// is run at its share; any other gain as it came. Reads the thread's own marks, set on this thread by the work step that makes the gain.
    /// </summary>
    public static float Scale(in ExperienceGain gain)
    {
        if (gain.Source != ExperienceSource.Work) return gain.Amount;
        if (t_adding is { } adding)
        {
            if (gain.Skill != adding.Added || gain.Character != adding.Who) return gain.Amount;
            t_adding = null;
            Ran("filter.added");
            return Blend.Part(gain.Amount, adding.W, strength: gain.Skill == StatsEnumerated.Strength);
        }
        if (t_pending is { } own && gain.Skill == own.Own && gain.Character == own.Who && gain.Tick == own.Tick)
        {
            t_pending = null;
            if (!Xp.On) return gain.Amount;
            Ran("filter.own");
            return Add(own) ? Blend.Part(gain.Amount, own.W, strength: gain.Skill == StatsEnumerated.Strength) : gain.Amount;
        }
        return gain.Amount;
    }

    /// <summary>
    /// Runs the game's operating experience for the added skill. False when it failed: the own gain then stays whole. A gain that raised the skill
    /// without passing the filter was not scaled, so the part is turned off at once.
    /// </summary>
    static bool Add(Step step)
    {
        t_adding = step;
        try
        {
            float before = step.Cold.Stats?.Stored(step.Added) ?? 0;
            s_operatingXp!(step.Production, step.World, step.Cold, (int)step.Added, step.Dt);
            bool unscaled = t_adding is not null && (step.Cold.Stats?.Stored(step.Added) ?? 0) > before;
            // The own skill is the one in use, as the game marked it before its gain.
            step.Cold.UseSkill(step.Own, step.Tick);
            if (unscaled)
            {
                Xp.Count();
                TurnOff(Xp, "the added experience did not pass the experience filter");
                return true;
            }
            Interlocked.Increment(ref s_splits);
            return true;
        }
        catch (Exception e)
        {
            Fault(Xp, "the added experience", e.GetType().Name + ": " + e.Message);
            return false;
        }
        finally
        {
            t_adding = null;
        }
    }

    // ---- tests (Debug builds only) ----

#if DEBUG

    /// <summary>Tests only: lets <see cref="Install"/> run again (after taking the hooks of <paramref name="harmony"/> off).</summary>
    internal static void ResetInstallForTests(Harmony? harmony = null)
    {
        foreach (var check in Checks)
            if (harmony is not null && check.Method is { } m) Undo(harmony, m);
        s_installed = false;
        s_operatingXp = null;
        foreach (var part in Parts) part.LeaveOut("not installed");
        ResetCountersForTests();
    }

    /// <summary>Tests only: clears the faults and turns the installed parts back on.</summary>
    internal static void ResetFaultsForTests()
    {
        ResetCountersForTests();
        foreach (var part in Parts.Where(p => p.Faulted)) part.Start();
    }

    static void ResetCountersForTests()
    {
        foreach (var part in Parts) part.ClearFaults();
        (s_rescaled, s_steps, s_splits, s_faultLogged, s_rescaleLogged, s_splitLogged, s_lastFault) = (0, 0, 0, 0, 0, 0, null);
    }

    /// <summary>Tests only: switches the installed parts off and on (off: each gives the game's value).</summary>
    internal static bool OnForTests
    {
        get => Running;
        set
        {
            foreach (var part in Parts.Where(p => p.Why is null)) part.Pause(value);
        }
    }
#endif
}
