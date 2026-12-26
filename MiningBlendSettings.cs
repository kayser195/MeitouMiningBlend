using Meitou.Modding;

namespace MeitouMiningBlend;

/// <summary>
/// The mod's settings on the Settings screen's Mods page (docs/modding.md "Settings"): the switch and the Strength share act at once (the
/// host's, sent to every player as a networked command); the "Active" row shows whether the blend runs and on which versions.
/// </summary>
public sealed class MiningBlendSettings
{
    /// <summary>Whether hand mining blends Strength and Labouring.</summary>
    [Setting("Blend Strength and Labouring for hand mining", Hint = "Hand mining (iron, stone and copper mines and rocks worked by hand; not "
        + "drills) works at a blend of the worker's Strength and Labouring and trains both. Works by itself; KPAF is not needed (with its \"Hard "
        + "labor uses strength\" the same mines blend). Player operators, NPC workers and slaves alike. Off: the game's own single-skill job. In "
        + "multiplayer the host's setting applies. Acts at once.")]
    public bool On { get; set; } = true;

    /// <summary>Strength's share of the blend, in percent.</summary>
    [Setting("Strength share (%)", Hint = "Strength's share of the work speed and of the experience; Labouring gets the rest. 50: half and half. "
        + "0: Labouring only, the base game's job; 100: Strength only. In multiplayer the host's value applies.", Min = 0, Max = 100, Step = 5,
        VisibleWhen = nameof(On))]
    public float StrengthShare { get; set; } = 50;

    /// <summary>Whether the blend is active, and the versions; read-only.</summary>
    [Setting("Status (MeitouMiningBlend " + Version + ")", Hint = "Whether the blend runs, how many hand mines in the game data blend at this "
        + "share, and faults (3 turn it off for the session). The blend is left off when this MeitouClient version has not been checked; the "
        + "notice and the log name it (read-only).", MaxLength = 300)]
    public string ActiveRow
    {
        get => Shown;
        set { }
    }

    /// <summary>The mod's version, as in meitou.json and the assembly (a test keeps them equal).</summary>
    internal const string Version = "1.0.0";

    /// <summary>The "Active" text, replaced whole by the host's frame.</summary>
    internal string Shown { get; set; } = "waiting";
}
