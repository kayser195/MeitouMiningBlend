using Meitou.Data.Fcs;
using Meitou.Modding;
using Meitou.Simulation;
using MeitouMiningBlend.Engine;
using MeitouMiningBlend.Sim;
using MeitouMiningBlend.Ui;

namespace MeitouMiningBlend;

/// <summary>
/// Hand mining uses and trains Strength and Labouring half and half (the share adjustable), by itself: the base game's hand mines (Labouring)
/// and those a mod puts on Strength (<see cref="JobTable"/>); drills are not hand mines. Two Harmony hooks in the game's production code and an
/// experience filter (<see cref="MiningBlendLayer"/>), which stay on when MeitouClient updates and turn off only the part whose hook no longer
/// fits; the host's settings sent to every player (<see cref="BlendLink"/>).
/// </summary>
public sealed class MiningBlendMod : IMod
{
    /// <summary>The settings, the gate and the patches, the system, the command and the host's frame.</summary>
    public void Initialize(ModContext context)
    {
        var settings = new MiningBlendSettings();
        var group = context.AddSettings(settings);

        MiningBlendLayer.Install(context.Harmony, context.Log);

        JobTable jobs;
        try
        {
            jobs = JobTable.From(context.Data);
        }
        catch (Exception e)
        {
            jobs = JobTable.Empty;
            context.Log($"the hand mines could not be read from the game data, nothing blends: {e.GetType().Name}: {e.Message}");
        }
        MiningBlendLayer.Jobs = jobs;
        var worlds = new WorldCounter();
        context.RegisterCommand("mining-blend", new BlendTuningCodec(), BlendLink.Allow);
        context.AddSystem("mining-blend", _ => new BlendSystem(worlds), SystemAnchor.End);

        var link = new BlendLink(settings, worlds, context.Enqueue, () => context.Tick);
        var host = new HostSide(settings, link, jobs, context.Log);
        host.Refresh();
        context.AddFrame(host.Frame);

        context.Log($"loaded: {BlendTuning.From(settings).Describe()}; hand mines in the data: {jobs.LabouringMines.Count} on Labouring, "
            + $"{jobs.StrengthMines.Count} on Strength; {jobs.Excluded.Count} drill(s) left alone; "
            + $"layer {MiningBlendLayer.State.State}{(MiningBlendLayer.State.Why is { } why ? " (" + why + ")" : "")}.");
        context.Log("hand mines: " + Names(jobs.LabouringMines, "Labouring") + "; " + Names(jobs.StrengthMines, "Strength") + "; left alone: "
            + (jobs.Excluded.Count == 0 ? "none" : string.Join(", ", jobs.Excluded.Select(x => $"{x.Name} ({x.Id})"))));
    }

    static string Names(IReadOnlyDictionary<string, string> mines, string skill) =>
        $"{skill}: " + (mines.Count == 0 ? "none" : string.Join(", ", mines.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Value} ({x.Key})")));
}
