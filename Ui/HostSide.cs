using Meitou.Modding;
using MeitouMiningBlend.Engine;
using MeitouMiningBlend.Sim;

namespace MeitouMiningBlend.Ui;

/// <summary>
/// The host's frame: sends the blend tuning when it changed or a world became ready, keeps the "Active" row and shows the unknown-version or
/// fault notice once.
/// </summary>
sealed class HostSide(MiningBlendSettings settings, BlendLink link, JobTable jobs, Action<string> log)
{
    string? _notice;

    /// <summary>Once a frame.</summary>
    public void Frame(ModFrame frame)
    {
        Step(frame.TitleOpen);
        if (!frame.TitleOpen && Texts.Notice(MiningBlendLayer.State.State) is { } notice && notice != _notice)
        {
            _notice = notice;
            log(notice);
            frame.Notify(notice);
        }
    }

    /// <summary>The part of <see cref="Frame"/> that needs no frame view (the tests' host runs it alone).</summary>
    public void Step(bool titleOpen)
    {
        link.Frame(titleOpen);
        Refresh();
    }

    /// <summary>Writes the "Active" row.</summary>
    public void Refresh() => settings.Shown = Texts.Row(MiningBlendLayer.State, BlendTuning.From(settings), jobs, MiningBlendLayer.Faults);
}

/// <summary>The row's and the notices' texts.</summary>
static class Texts
{
    /// <summary>"MeitouMiningBlend 1.0.0".</summary>
    public static string Mod => "MeitouMiningBlend " + (typeof(Texts).Assembly.GetName().Version?.ToString(3) ?? "?");

    /// <summary>"MeitouMiningBlend 1.0.0, MeitouClient 0.49.1".</summary>
    static string Both => $"{Mod}, MeitouClient {Gate.GameVersion}";

    /// <summary>
    /// The notice for a layer that does not run: the unknown version (both versions, base game, update needed) or the faults; null while it runs.
    /// </summary>
    public static string? Notice(LayerState state) => state switch
    {
        LayerState.Refused when MiningBlendLayer.UnknownVersion =>
            $"{Mod}: off, because MeitouClient {Gate.GameVersion} has not been checked with this version of the mod. Hard labour works as in the "
            + "base game (one skill per job); an updated MeitouMiningBlend is needed. It works by itself; KPAF is not needed.",
        LayerState.Refused => $"{Mod}: off, a patch could not be installed. Hard labour works as in the base game (one skill per job).",
        LayerState.Faulted => $"{Mod}: turned off after {MiningBlendLayer.Faults} faults. Hard labour works as in the base game (one skill per job) "
            + "for the rest of the session.",
        _ => null,
    };

    /// <summary>The longest row: what the Mods page shows of a read-only row without cutting it off.</summary>
    public const int RowWidth = 46;

    /// <summary>
    /// The "Active" row, short enough for the page (<see cref="RowWidth"/>): the mod's version is in the row's label, MeitouClient's in the
    /// notice and the log.
    /// </summary>
    public static string Row((LayerState State, string? Why) layer, BlendTuning tuning, JobTable jobs, long faults)
    {
        float w = Blend.Share(tuning.StrengthShare);
        int blending = (JobTable.Blends(JobKind.Strength, w) ? jobs.StrengthMines.Count : 0)
            + (JobTable.Blends(JobKind.Labouring, w) ? jobs.LabouringMines.Count : 0);
        string faultText = faults > 0 ? $"; {faults} fault{(faults == 1 ? "" : "s")}" : "";
        string text = layer.State switch
        {
            LayerState.Refused when MiningBlendLayer.UnknownVersion => "Off: this MeitouClient version is not checked",
            LayerState.Refused => "Off: a patch could not be installed",
            LayerState.Faulted => $"Off: turned off after {faults} faults",
            LayerState.NotInstalled => "Off: not installed",
            _ when !tuning.On => "Off: switched off",
            _ when jobs.Count == 0 => "Off: no hand mine in the game data",
            _ when blending == 0 => $"Off: at {(int)MathF.Round(w * 100)} % every mine is the game's job",
            _ => $"Active: {blending} hand mine{(blending == 1 ? "" : "s")} blend{faultText}",
        };
        return text.Length <= RowWidth ? text : text[..(RowWidth - 3)] + "...";
    }
}
