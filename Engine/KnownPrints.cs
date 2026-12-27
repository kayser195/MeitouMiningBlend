namespace MeitouMiningBlend.Engine;

/// <summary>
/// The fingerprints (<see cref="Gate"/>) of the methods the blend uses, on the MeitouClient it was written on; the same from 0.49.1 to 0.52.0.
/// Only for the log line that says whether their code changed since: a difference turns nothing off (1.1.0).
/// </summary>
public static class KnownPrints
{
    /// <summary>The newest MeitouClient these values were measured on.</summary>
    public const string Version = "0.52.0";

    /// <summary>The oldest MeitouClient the mod runs on (meitou.json).</summary>
    public const string Oldest = "0.49.1";

    /// <summary>The fingerprints, by target.</summary>
    public static readonly IReadOnlyDictionary<string, string> Prints = new Dictionary<string, string>
    {
        ["ProductionSystem.WorkStep"] = "F3EA517347269811",
        ["ProductionSystem.ProduceStep"] = "9872C1FD60590D19",
        ["ProductionSystem.OperatingXp"] = "D2A9CB21AC904458",
    };
}
