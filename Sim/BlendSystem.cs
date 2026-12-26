using System.Runtime.CompilerServices;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Network;
using MeitouMiningBlend.Engine;

namespace MeitouMiningBlend.Sim;

/// <summary>
/// The host's blend settings for the world: on or off and the Strength share in percent. Which jobs blend at a share is the job table's
/// (<see cref="JobTable.Blends"/>): a Labouring job is the game's own at 0 %, a Strength job at 100 %.
/// </summary>
readonly record struct BlendTuning(bool On, float StrengthShare)
{
    /// <summary>No blend (until the host's first command).</summary>
    public static BlendTuning Vanilla => default;

    /// <summary>Whether any job of <paramref name="jobs"/> blends (else the world is the game's own).</summary>
    public bool Acts(JobTable jobs) => On && jobs.AnyBlends(Blend.Share(StrengthShare));

    /// <summary>The tuning of <paramref name="s"/>.</summary>
    public static BlendTuning From(MiningBlendSettings s) => new(s.On, s.StrengthShare);

    /// <summary>The tuning in words.</summary>
    public string Describe()
    {
        if (!On) return "off";
        int strength = (int)MathF.Round(Blend.Share(StrengthShare) * 100);
        return $"Strength {strength} % / Labouring {100 - strength} %";
    }
}

/// <summary>
/// The host's blend settings as a networked command (docs/modding.md "Networked commands"), applied by <see cref="BlendSystem"/> on every machine
/// that runs the world.
/// </summary>
sealed record BlendTuningCommand(BlendTuning Tuning) : SimCommand;

/// <summary>Writes <see cref="BlendTuningCommand"/> for the wire and reads it back.</summary>
sealed class BlendTuningCodec : ICommandCodec<BlendTuningCommand>
{
    /// <inheritdoc/>
    public void Write(BinaryWriter writer, BlendTuningCommand command)
    {
        writer.Write(command.Tuning.On);
        writer.Write(command.Tuning.StrengthShare);
    }

    /// <inheritdoc/>
    public BlendTuningCommand Read(BinaryReader reader, long tick) => new(new BlendTuning(reader.ReadBoolean(), reader.ReadSingle())) { Tick = tick };
}

/// <summary>
/// The host's side of the blend settings: once a frame, sends the settings' <see cref="BlendTuning"/> when it changed or a new world became
/// ready. The world takes only the host's (seat 0), so a joined player's own settings do not apply.
/// </summary>
sealed class BlendLink(MiningBlendSettings settings, WorldCounter worlds, Action<SimCommand> enqueue, Func<long> tick)
{
    int _sentFor = -1;
    BlendTuning? _sent;

    /// <summary>The tuning the running world was sent, or null when none was.</summary>
    public BlendTuning? Sent => _sent;

    /// <summary>Whether a world takes a command received from another machine: only the host's.</summary>
    public static bool Allow(World world, BlendTuningCommand command) => command.Seat == 0;

    /// <summary>Once a frame: sends the tuning when it changed or a world became ready since the last. True when it sent.</summary>
    public bool Frame(bool titleOpen)
    {
        if (titleOpen)
        {
            _sent = null;
            return false;
        }

        var wanted = BlendTuning.From(settings);
        int world = worlds.Value;
        if (world == _sentFor && wanted == _sent) return false;

        enqueue(new BlendTuningCommand(wanted) { Tick = tick() });
        _sentFor = world;
        _sent = wanted;
        return true;
    }
}

/// <summary>Counts the worlds made ready, written by <see cref="BlendSystem"/> and read by the host's frame.</summary>
sealed class WorldCounter
{
    int _count;

    /// <summary>The count as last written.</summary>
    public int Value => Volatile.Read(ref _count);

    /// <summary>One more world ready.</summary>
    public void Next() => Interlocked.Increment(ref _count);
}

/// <summary>
/// The blend's world side: takes the host's <see cref="BlendTuning"/> in the inputs phase (the patches read it per world), and is the experience
/// filter that scales the two halves of a hand-mining step's experience (<see cref="MiningBlendLayer.Scale"/>). The tuning itself is not in the
/// state hash: everything the blend changes (the workers' stats, the output, the skill-in-use mark) is world state the game hashes, so a world
/// whose jobs all ran as the game's (the blend off, a Labouring job at 0 %, a Strength job at 100 %) hashes as the game's, whatever other kind
/// of hand mine the data holds; a player whose tuning differed would differ in that state at the first blended step. Until the host's first command a world
/// runs without the blend.
/// </summary>
sealed class BlendSystem(WorldCounter? worlds = null) : IWorldReady, IExperienceFilter
{
    static readonly ConditionalWeakTable<World, BlendSystem> s_worlds = new();

    BlendTuning _tuning = BlendTuning.Vanilla;

    /// <summary>The tuning in force.</summary>
    public BlendTuning Tuning => _tuning;

    /// <summary>The tuning of <paramref name="world"/> (none: <see cref="BlendTuning.Vanilla"/>).</summary>
    public static BlendTuning TuningOf(World world) => s_worlds.TryGetValue(world, out var system) ? system._tuning : BlendTuning.Vanilla;

    /// <inheritdoc/>
    public void Ready(World world, bool fromSave)
    {
        s_worlds.AddOrUpdate(world, this);
        _tuning = BlendTuning.Vanilla;
        worlds?.Next();
    }

    /// <summary>Takes the last blend command of the tick.</summary>
    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        if (!s_worlds.TryGetValue(world, out var known) || !ReferenceEquals(known, this)) s_worlds.AddOrUpdate(world, this);
        if (commands.OfType<BlendTuningCommand>().LastOrDefault() is { } command) _tuning = command.Tuning;
    }

    /// <inheritdoc/>
    public float Gain(World world, in ExperienceGain gain) => MiningBlendLayer.Scale(gain);

#if DEBUG
    /// <summary>Tests only: sets the tuning as the host's command would.</summary>
    internal void SetForTests(BlendTuning tuning) => _tuning = tuning;
#endif
}
