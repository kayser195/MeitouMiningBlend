using System.Reflection;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Production;

namespace MeitouMiningBlend.Engine;

/// <summary>
/// One method the blend depends on: patched (the blend runs inside it) or an anchor (not patched, but the blend relies on what it does: the
/// skill read and the linear blend it copies the work speed from, the operating experience it runs for Labouring, the callers that run the
/// operating experience right after the work step, the experience entry and the stat gain the filter sees).
/// </summary>
public sealed record TargetSpec(Type Type, string Name, string[] Parameters, bool Patched)
{
    /// <summary>The method as "Type.Name(parameters)", the key of its known fingerprint.</summary>
    public override string ToString() => $"{Type.Name}.{Name}({string.Join(", ", Parameters)})";
}

/// <summary>The outcome of checking one <see cref="TargetSpec"/> on the running MeitouClient.</summary>
public sealed record TargetCheck(TargetSpec Spec, MethodInfo? Method, int Il, string Fingerprint, string? Problem)
{
    /// <summary>Whether the method was found exactly as known.</summary>
    public bool Ok => Problem is null;
}

/// <summary>
/// The blend's targets on MeitouClient 0.49.1 and their check at start: each must exist with the expected parameter types and 0.49.1's
/// canonical fingerprint (<see cref="KnownPrints"/>), a patched one must be too large for the JIT to inline (over 100 bytes of IL, not marked
/// AggressiveInlining: the game runs without tiered compilation, so a caller compiled once with the original inlined would never run the patch),
/// and the game's reader list must be 0.49.1's (a new caller of the work step, the producer step, the operating experience or the skill read
/// is a work path the blend does not know).
/// </summary>
public static class Targets
{
    /// <summary>The largest IL body RyuJIT inlines without AggressiveInlining (DEFAULT_MAX_INLINE_SIZE).</summary>
    public const int MaxInlineIl = 100;

    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    static readonly Type P = typeof(ProductionSystem);

    /// <summary>The work step: patched (prefix, postfix, finalizer).</summary>
    public static readonly TargetSpec WorkStep = new(P, "WorkStep", ["World", "Int32", "CharacterCold", "Machine", "Single", "Int32[]"], true);

    /// <summary>The producer step the work step hands its speed to: patched (prefix).</summary>
    public static readonly TargetSpec ProduceStep = new(P, "ProduceStep", ["World", "Machine", "Single", "Single", "Nullable`1"], true);

    /// <summary>The operating experience: run once more by the blend, for Labouring.</summary>
    public static readonly TargetSpec OperatingXp = new(P, "OperatingXp", ["World", "CharacterCold", "Int32", "Single"], false);

    /// <summary>The skill read with its medical multiplier: called by the blend for both stats.</summary>
    public static readonly TargetSpec Effective = new(P, "Effective", ["CharacterCold", "StatsEnumerated"], false);

    /// <summary>The linear blend: called by the blend for the speed.</summary>
    public static readonly TargetSpec Lerp = new(P, "Lerp", ["Single", "Single", "Single"], false);

    /// <summary>
    /// Every target: the two patched, the two the blend calls, and the anchors: the operating experience's amount, the two callers of the work
    /// step (each runs the operating experience right after it, which the Strength half relies on), the experience entry, the stat gain the
    /// filter sees, the skill-in-use mark, the frame time, and the machine data's loader (the job table matches a running machine by the building
/// id, functionality, stat, function and resource it sets).
    /// </summary>
    public static readonly TargetSpec[] AllTargets =
    [
        WorkStep, ProduceStep, OperatingXp, Effective, Lerp,
        new(P, "OperateXp", ["Int32"], false),
        new(P, "WorkMachine", ["World", "Int32", "CharacterHot&", "CharacterCold", "BuildSite", "Machine", "Single", "Int32[]", "Nullable`1"], false),
        new(P, "TownOperate", ["World", "Int32", "CharacterCold", "Machine", "Single"], false),
        new(typeof(XpService), "Continuous", ["CharacterStats", "RaceData", "StatsEnumerated", "Single", "Single", "ExperienceSource"], false),
        new(typeof(CharacterStats), "Gain", ["StatsEnumerated", "Single", "Single", "ExperienceSource"], false),
        new(typeof(CharacterCold), "UseSkill", ["StatsEnumerated", "Int64"], false),
        new(typeof(World), "FrameSeconds", ["Single"], false),
        new(typeof(Meitou.Data.Gameplay.Construction.MachineData), "From", ["GameDatabase", "GameRecord"], false),
    ];

    /// <summary>The method of <paramref name="spec"/> on the running game, or null (none, or more than one).</summary>
    public static MethodInfo? Find(TargetSpec spec)
    {
        var hits = spec.Type.GetMethods(All)
            .Where(m => m.Name == spec.Name && m.GetParameters().Select(p => p.ParameterType.Name).SequenceEqual(spec.Parameters)).ToList();
        return hits.Count == 1 ? hits[0] : null;
    }

    /// <summary>Checks <paramref name="spec"/> against <paramref name="known"/> (its fingerprint on 0.49.1).</summary>
    public static TargetCheck Check(TargetSpec spec, string? known)
    {
        var m = Find(spec);
        if (m is null) return new(spec, null, 0, "missing", $"{spec} is not there");
        int il = m.GetMethodBody()?.GetILAsByteArray()?.Length ?? 0;
        string print = Gate.Fingerprint(m);
        if (print != known) return new(spec, m, il, print, $"{spec} differs (fingerprint {print}, known {known ?? "none"})");
        if (spec.Patched && (il <= MaxInlineIl || m.MethodImplementationFlags.HasFlag(MethodImplAttributes.AggressiveInlining)))
            return new(spec, m, il, print, $"{spec} could be inlined ({il} bytes of IL)");
        return new(spec, m, il, print, null);
    }

    /// <summary>
    /// The gate: every target and the reader list against <paramref name="prints"/> and <paramref name="readers"/> (default: 0.49.1's). Problem:
    /// the first difference and how many checks differ, or null when the running game is the known one.
    /// </summary>
    public static (IReadOnlyList<TargetCheck> Checks, string? Problem) Resolve(IReadOnlyDictionary<string, string>? prints = null,
        IReadOnlyList<string>? readers = null)
    {
        prints ??= KnownPrints.Prints;
        readers ??= KnownPrints.Readers;
        var checks = AllTargets.Select(s => Check(s, prints.GetValueOrDefault(s.ToString()))).ToList();
        string? readerProblem = Gate.ReadersDiffer(readers);
        int bad = checks.Count(c => !c.Ok) + (readerProblem is null ? 0 : 1);
        if (bad == 0) return (checks, null);
        string first = checks.FirstOrDefault(c => !c.Ok)?.Problem ?? readerProblem!;
        return (checks, $"{first} ({bad} of {checks.Count + 1} checks differ from MeitouClient {KnownPrints.Version})");
    }
}
