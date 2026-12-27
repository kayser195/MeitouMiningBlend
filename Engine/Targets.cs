using System.Reflection;
using Meitou.Simulation;
using Meitou.Simulation.Production;

namespace MeitouMiningBlend.Engine;

/// <summary>
/// One method of the game the blend hooks or calls, looked up by name and by what it must take (1.1.0): <see cref="Needs"/> are the parameter
/// types it must have, whatever their order and whatever else it takes. <see cref="Patched"/>: a hook runs in it, so it must be too large for the
/// JIT to inline.
/// </summary>
public sealed record TargetSpec(Type Type, string Name, Type[] Needs, bool Patched)
{
    /// <summary>"Type.Name", as the log names it.</summary>
    public override string ToString() => $"{Type.Name}.{Name}";
}

/// <summary>The outcome of looking up one <see cref="TargetSpec"/>: the method, or why the blend cannot use it.</summary>
public sealed record TargetCheck(TargetSpec Spec, MethodInfo? Method, string? Problem)
{
    /// <summary>Whether the blend can use the method.</summary>
    public bool Ok => Problem is null;
}

/// <summary>
/// The game methods the blend uses. A new MeitouClient version or changed code inside them is no reason to stay off (1.1.0; 1.0.0 compared
/// whole method bodies): only a method that is gone, no longer takes what the hook reads, or is small enough to be inlined is, and only for the
/// part of the blend that needs it. Whether their code is the code this version was written on is written to the log (<see cref="Changed"/>).
/// </summary>
public static class Targets
{
    /// <summary>The largest IL body RyuJIT inlines without AggressiveInlining (DEFAULT_MAX_INLINE_SIZE): the game runs without tiered compilation, so
    /// a caller compiled with the original inlined would never run the hook.</summary>
    public const int MaxInlineIl = 100;

    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    static readonly Type P = typeof(ProductionSystem);

    /// <summary>The work step (both parts): which worker, at which machine, for how long.</summary>
    public static readonly TargetSpec WorkStep = new(P, "WorkStep", [typeof(World), typeof(int), typeof(CharacterCold), typeof(Machine), typeof(float)], true);

    /// <summary>The producer step the work step hands its speed to (the speed part).</summary>
    public static readonly TargetSpec ProduceStep = new(P, "ProduceStep", [typeof(Machine), typeof(float)], true);

    /// <summary>The operating experience, run once more for the added skill (the experience part).</summary>
    public static readonly TargetSpec OperatingXp = new(P, "OperatingXp", [typeof(World), typeof(CharacterCold), typeof(int), typeof(float)], false);

    /// <summary>Every target.</summary>
    public static readonly TargetSpec[] AllTargets = [WorkStep, ProduceStep, OperatingXp];

    /// <summary>
    /// Looks <paramref name="spec"/> up: the one method of its name that takes everything it needs. The operating experience is called by the
    /// blend, so it must take exactly what it needs, in that order.
    /// </summary>
    public static TargetCheck Check(TargetSpec spec)
    {
        var named = spec.Type.GetMethods(All).Where(m => m.Name == spec.Name).ToList();
        if (named.Count == 0) return new(spec, null, $"{spec} is not there");
        var fit = named.Where(m => spec.Patched ? Fits(m, spec.Needs) : Exactly(m, spec.Needs)).ToList();
        if (fit.Count != 1) return new(spec, null, fit.Count == 0 ? $"{spec} no longer takes what the blend needs" : $"{spec}: {fit.Count} methods fit");
        var method = fit[0];
        if (spec.Patched && (method.GetMethodBody()?.GetILAsByteArray()?.Length is not (> MaxInlineIl)
            || method.MethodImplementationFlags.HasFlag(MethodImplAttributes.AggressiveInlining)))
            return new(spec, null, $"{spec} is small enough to be inlined, so a hook in it might not run");
        return new(spec, method, null);
    }

    static bool Exactly(MethodInfo m, Type[] needs) => !m.IsStatic && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(needs);

    static bool Fits(MethodInfo m, Type[] needs) => !m.IsGenericMethodDefinition && needs.All(t => IndexOf(m, t) >= 0);

    /// <summary>The first parameter of type <paramref name="type"/> in <paramref name="m"/>, or -1.</summary>
    public static int IndexOf(MethodBase m, Type type) => Array.FindIndex(m.GetParameters(), p => p.ParameterType == type);

    /// <summary>The targets found whose code is not the code this version was written on (<see cref="KnownPrints"/>): for the log only.</summary>
    public static IReadOnlyList<string> Changed(IEnumerable<TargetCheck> checks) =>
        [.. checks.Where(c => c.Method is not null && Gate.Fingerprint(c.Method) != KnownPrints.Prints.GetValueOrDefault(c.Spec.ToString())).Select(c => c.Spec.ToString())];
}
