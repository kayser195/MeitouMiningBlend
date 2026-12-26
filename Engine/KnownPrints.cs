namespace MeitouMiningBlend.Engine;

/// <summary>
/// The version gate's known values: each target's canonical fingerprint (<see cref="Gate"/>) and the game's reader list on MeitouClient 0.49.1,
/// written by the test runner's "print-known" mode on 0.49.1 (do not edit by hand).
/// </summary>
public static class KnownPrints
{
    /// <summary>The MeitouClient version these values were measured on.</summary>
    public const string Version = "0.49.1";

    /// <summary>The fingerprints, by target.</summary>
    public static readonly IReadOnlyDictionary<string, string> Prints = new Dictionary<string, string>
    {
        ["ProductionSystem.WorkStep(World, Int32, CharacterCold, Machine, Single, Int32[])"] = "F3EA517347269811",
        ["ProductionSystem.ProduceStep(World, Machine, Single, Single, Nullable`1)"] = "9872C1FD60590D19",
        ["ProductionSystem.OperatingXp(World, CharacterCold, Int32, Single)"] = "D2A9CB21AC904458",
        ["ProductionSystem.Effective(CharacterCold, StatsEnumerated)"] = "6E794F2D288D44C3",
        ["ProductionSystem.Lerp(Single, Single, Single)"] = "7BF377ADAC301091",
        ["ProductionSystem.OperateXp(Int32)"] = "DC62AC1CAFC51598",
        ["ProductionSystem.WorkMachine(World, Int32, CharacterHot&, CharacterCold, BuildSite, Machine, Single, Int32[], Nullable`1)"] = "0B366BADD6AE1B5B",
        ["ProductionSystem.TownOperate(World, Int32, CharacterCold, Machine, Single)"] = "6404EFA6F22CA0C0",
        ["XpService.Continuous(CharacterStats, RaceData, StatsEnumerated, Single, Single, ExperienceSource)"] = "0966B4C0B15F447F",
        ["CharacterStats.Gain(StatsEnumerated, Single, Single, ExperienceSource)"] = "C97E0B54E2B2B75B",
        ["CharacterCold.UseSkill(StatsEnumerated, Int64)"] = "50A9C6075EA9E720",
        ["World.FrameSeconds(Single)"] = "853B5BDD85F1941F",
        ["MachineData.From(GameDatabase, GameRecord)"] = "535623C3FC9F1E85",
    };

    /// <summary>The reader list.</summary>
    public static readonly IReadOnlyList<string> Readers =
    [
        "Meitou.Simulation.Movement.AnimationSystem.OperateRateOf(Meitou.Simulation.Movement.CharacterTask,Meitou.Simulation.CharacterCold) -> ProductionSystem.Effective",
        "Meitou.Simulation.Production.ProductionSystem.HomePretenders(Meitou.Simulation.World,System.Single) -> ProductionSystem.OperatingXp",
        "Meitou.Simulation.Production.ProductionSystem.StepMachine(Meitou.Simulation.World,Meitou.Simulation.Production.Machine,System.Single) -> ProductionSystem.ProduceStep",
        "Meitou.Simulation.Production.ProductionSystem.TownOperate(Meitou.Simulation.World,System.Int32,Meitou.Simulation.CharacterCold,Meitou.Simulation.Production.Machine,System.Single) -> ProductionSystem.OperatingXp",
        "Meitou.Simulation.Production.ProductionSystem.TownOperate(Meitou.Simulation.World,System.Int32,Meitou.Simulation.CharacterCold,Meitou.Simulation.Production.Machine,System.Single) -> ProductionSystem.WorkStep",
        "Meitou.Simulation.Production.ProductionSystem.UseSpecial(Meitou.Simulation.World,System.Int32,Meitou.Simulation.CharacterHot&,Meitou.Simulation.CharacterCold,Meitou.Simulation.Construction.BuildSite,Meitou.Simulation.Production.Machine,System.Single,System.Nullable`1<Meitou.Simulation.Production.ProductionSystem+WorkSpot>) -> ProductionSystem.OperatingXp",
        "Meitou.Simulation.Production.ProductionSystem.WorkMachine(Meitou.Simulation.World,System.Int32,Meitou.Simulation.CharacterHot&,Meitou.Simulation.CharacterCold,Meitou.Simulation.Construction.BuildSite,Meitou.Simulation.Production.Machine,System.Single,System.Int32[],System.Nullable`1<Meitou.Simulation.Production.ProductionSystem+WorkSpot>) -> ProductionSystem.OperatingXp",
        "Meitou.Simulation.Production.ProductionSystem.WorkMachine(Meitou.Simulation.World,System.Int32,Meitou.Simulation.CharacterHot&,Meitou.Simulation.CharacterCold,Meitou.Simulation.Construction.BuildSite,Meitou.Simulation.Production.Machine,System.Single,System.Int32[],System.Nullable`1<Meitou.Simulation.Production.ProductionSystem+WorkSpot>) -> ProductionSystem.WorkStep",
        "Meitou.Simulation.Production.ProductionSystem.WorkStep(Meitou.Simulation.World,System.Int32,Meitou.Simulation.CharacterCold,Meitou.Simulation.Production.Machine,System.Single,System.Int32[]) -> ProductionSystem.Effective",
        "Meitou.Simulation.Production.ProductionSystem.WorkStep(Meitou.Simulation.World,System.Int32,Meitou.Simulation.CharacterCold,Meitou.Simulation.Production.Machine,System.Single,System.Int32[]) -> ProductionSystem.ProduceStep",
    ];
}
