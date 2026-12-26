using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Construction;

namespace MeitouMiningBlend.Engine;

/// <summary>Which skill a hand-mining job uses in the data: none (not hand mining), Strength or Labouring.</summary>
public enum JobKind
{
    None,
    Strength,
    Labouring,
}

/// <summary>
/// The hand mines in the game data, read once at start from the BUILDING records and their first functionality (the one the game's machine
/// data takes):
/// <list type="bullet">
/// <item><b>Strength jobs</b> (<see cref="Blend.IsHandMining"/>): a mine or rock whose functionality uses Strength and mines iron, stone or
/// copper, as KPAF 0.2.2's "Hard labor uses strength" and the original mod make them, that draws no power and has operators (KPAF also puts
/// the powered Stone Mines V-VII on Strength: drills, not hand mines). No base-game functionality uses Strength.</item>
/// <item><b>Labouring jobs</b>: a building whose functionality is one of the base game's three hand-mining jobs (Ore mine 1869, Stone mine
/// 1517, copper mine 42251), still on Labouring, that draws no power and has operators. The drills share these jobs (Ore Drill I-III, the
/// built-in Copper Ore Drills I-III, Stone Mine V-VII) and are told apart by their building: each draws power. Another Labouring job that mines
/// ore (a mod's own functionality) is not a hand mine.</item>
/// </list>
/// A job is one kind or none, so no job blends twice. At run time a machine's job is matched by its building id and its own functionality,
/// stat and resource (<see cref="Of"/>).
/// </summary>
public sealed class JobTable
{
    /// <summary>The base game's hand-mining functionalities: Ore mine (iron), Stone mine, copper mine.</summary>
    public static readonly IReadOnlySet<string> BaseJobs = new HashSet<string>(StringComparer.Ordinal)
    {
        "1869-gamedata.base", "1517-gamedata.base", "42251-gamedata.base",
    };

    /// <summary>No data read: nothing blends (until the mod's start or a test sets the table).</summary>
    public static JobTable Empty { get; } = new([], [], []);

    JobTable(Dictionary<string, string> strength, Dictionary<string, string> labouring, List<(string Id, string Name, string Why)> excluded)
    {
        StrengthMines = strength;
        LabouringMines = labouring;
        Excluded = excluded;
    }

    /// <summary>The buildings whose job uses Strength on iron, stone or copper (id to name).</summary>
    public IReadOnlyDictionary<string, string> StrengthMines { get; }

    /// <summary>The buildings that are base-game hand mines on Labouring (id to name).</summary>
    public IReadOnlyDictionary<string, string> LabouringMines { get; }

    /// <summary>The buildings with a hand-mining job (either kind) that are not hand mines, and why (drills: they draw power).</summary>
    public IReadOnlyList<(string Id, string Name, string Why)> Excluded { get; }

    /// <summary>All hand mines.</summary>
    public int Count => StrengthMines.Count + LabouringMines.Count;

    /// <summary>Reads the hand mines from <paramref name="db"/>.</summary>
    public static JobTable From(GameDatabase db)
    {
        var strength = new Dictionary<string, string>(StringComparer.Ordinal);
        var labouring = new Dictionary<string, string>(StringComparer.Ordinal);
        var excluded = new List<(string, string, string)>();
        foreach (var building in db.OfType(FcsRecordType.Building))
        {
            var refs = building.GetReferences("functionality");
            if (!refs.Any() || db.Find(refs.First().TargetStringId) is not { Type: FcsRecordType.BuildingFunctionality } f) continue;
            int function = f.GetInt("function", -1), stat = f.GetInt("stat used"), resource = f.GetInt("world resource mining");
            bool isStrength = Blend.IsHandMining(function, stat, resource);
            bool isLabouring = !isStrength && BaseJobs.Contains(f.StringId) && stat == Blend.Labouring && Blend.IsMining(function, resource);
            if (!isStrength && !isLabouring) continue;
            // The same building test for both kinds: a drill (it draws power) or a machine nobody works is not a hand mine.
            int power = building.GetInt("power output");
            int operators = building.GetInt("max operators", -1);
            if (operators < 0) operators = f.GetInt("max operators", 1);
            string skill = isStrength ? "Strength" : "Labouring";
            if (power != 0) excluded.Add((building.StringId, building.Name, $"draws power ({power}): a drill ({skill} job)"));
            else if (operators <= 0) excluded.Add((building.StringId, building.Name, $"no operators ({skill} job)"));
            else (isStrength ? strength : labouring)[building.StringId] = building.Name;
        }
        return new JobTable(strength, labouring, excluded);
    }

    /// <summary>The kind of a running machine's job.</summary>
    public JobKind Of(MachineData data)
    {
        if (Blend.IsHandMining(data.Function, data.Stat, data.Resource)) return StrengthMines.ContainsKey(data.Id) ? JobKind.Strength : JobKind.None;
        if (data.Stat == Blend.Labouring && Blend.IsMining(data.Function, data.Resource) && data.Functionality is { } f && BaseJobs.Contains(f)
            && LabouringMines.ContainsKey(data.Id))
            return JobKind.Labouring;
        return JobKind.None;
    }

    /// <summary>Whether a job of <paramref name="kind"/> blends at Strength share <paramref name="w"/>: a Labouring job is the game's own at 0 %, a
    /// Strength job at 100 %.</summary>
    public static bool Blends(JobKind kind, float w) => kind switch
    {
        JobKind.Strength => w < 1f,
        JobKind.Labouring => w > 0f,
        _ => false,
    };

    /// <summary>Whether any job in the data blends at Strength share <paramref name="w"/> (else the world is the game's own).</summary>
    public bool AnyBlends(float w) => (StrengthMines.Count > 0 && Blends(JobKind.Strength, w)) || (LabouringMines.Count > 0 && Blends(JobKind.Labouring, w));
}
