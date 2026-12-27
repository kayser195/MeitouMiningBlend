using Meitou.Modding;
using MeitouMiningBlend.Engine;
using MeitouMiningBlend.Sim;

namespace MeitouMiningBlend.Ui;

/// <summary>
/// The host's frame: sends the blend tuning when it changed or a world became ready, keeps the "Active" row and shows a notice
/// once for a part that does not run.
/// </summary>
sealed class HostSide(MiningBlendSettings settings, BlendLink link, JobTable jobs, Action<string> log)
{
    string? _notice;

    /// <summary>Once a frame.</summary>
    public void Frame(ModFrame frame)
    {
        Step(frame.TitleOpen);
        if (!frame.TitleOpen && Texts.Notice(MiningBlendLayer.Parts) is { } notice && notice != _notice)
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

    /// <summary>
    /// The notice for the parts that do not run, or null while both do: which, whether left out at start or turned off by faults, and what the
    /// game does instead.
    /// </summary>
    public static string? Notice(IReadOnlyList<BlendPart> parts)
    {
        var off = parts.Where(p => !p.On && p.Why is not null).ToList();
        if (off.Count == 0) return null;
        string what = off.Count == parts.Count ? "off" : off[0].Name + " off";
        string why = off.Any(p => p.Faulted) ? "it kept failing" : $"MeitouClient {Gate.GameVersion} no longer has what it hooks into";
        string rest = off.Count == parts.Count ? "Hard labour works as in the base game (one skill per job)"
            : off[0] == MiningBlendLayer.Speed ? "Hand mining goes at the game's own speed; its experience is still split"
            : "Hand mining trains one skill, as in the base game; its speed still blends";
        return $"{Mod}: {what}, because {why}. {rest}. The log says more.";
    }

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
        string partOff = layer.State != LayerState.Active || MiningBlendLayer.Parts.All(p => p.Why is null) ? ""
            : MiningBlendLayer.Speed.Why is null ? " (speed only)" : " (XP only)";
        string text = layer.State switch
        {
            LayerState.Refused => "Off: does not fit this MeitouClient (see log)",
            LayerState.Faulted => $"Off: turned off after {faults} faults",
            LayerState.NotInstalled => "Off: not installed",
            _ when !tuning.On => "Off: switched off",
            _ when jobs.Count == 0 => "Off: no hand mine in the game data",
            _ when blending == 0 => $"Off: at {(int)MathF.Round(w * 100)} % every mine is the game's job",
            _ => $"Active: {blending} hand mine{(blending == 1 ? "" : "s")} blend{partOff}{faultText}",
        };
        return text.Length <= RowWidth ? text : text[..(RowWidth - 3)] + "...";
    }
}
