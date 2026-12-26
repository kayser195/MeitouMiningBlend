using System.Numerics;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Items;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Player;
using Meitou.Simulation.Production;
using Meitou.Simulation.Towns;
using MeitouMiningBlend.Engine;
using MeitouMiningBlend.Sim;

namespace MeitouMiningBlend.Tests;

/// <summary>
/// A small world running the game's real production code (as MeitouClient's own ProductionTests build theirs): a made-up database of mines and
/// one player worker ordered to operate one of them. The jobs: a hand mine as KPAF's "Hard labor uses strength" makes it (a mine using Strength
/// on stone), a Labouring stone mine on a functionality of its own (not a base hand-mining job), a Strength mine on no resource, a Strength
/// refinery and a Strength iron mine; and the base game's three hand-mining jobs under their own ids (Ore mine 1869, Stone mine 1517, copper
/// mine 42251, Labouring) with their hand mines and their drills (which draw power) under the base buildings' ids.
/// </summary>
sealed class GameRig : IDisposable
{
    public const string Stone = "50-t", Iron = "51-t";
    public const string StrengthMine = "60-t", LabouringMine = "61-t", StrengthNoResource = "62-t", StrengthRefinery = "63-t", StrengthRock = "64-t";
    public const string Copper = "52-t";

    /// <summary>A powered stone mine on the Strength job, as KPAF 0.2.2 puts Stone Mine V-VII: a drill, not a hand mine.</summary>
    public const string StrengthDrill = "65-t";
    public const string OreMine = "2056-gamedata.base", StoneMine = "1509-gamedata.base", CopperRock = "42249-gamedata.base";
    public const string OreDrill = "2096-gamedata.base", CopperDrill = "56977-Copper drill.mod", StoneMineV = "2074-gamedata.base";

    /// <summary>The base game's hand mines (Labouring) in the rig.</summary>
    public static readonly string[] BaseMines = [OreMine, StoneMine, CopperRock];

    /// <summary>The drills sharing those jobs in the rig.</summary>
    public static readonly string[] Drills = [OreDrill, CopperDrill, StoneMineV];
    const int PlayerFaction = 2;
    static readonly Vector3 At = new(1000, 300, 2000);

    /// <summary>The game constants used: the editor defaults with production at 2 and the base game's experience multiplier.</summary>
    public static readonly GameConstants Constants = GameConstants.Default with { ProductionSpeed = 2, ExpGainMultiplier = 0.75f };

    static FcsRecord Rec(string id, FcsRecordType type, string name) => new() { StringId = id, Flags = 0x10, Name = name, RecordType = type };

    static FcsRecord Item(string id, string name)
    {
        var r = Rec(id, FcsRecordType.Item, name);
        r.Floats["weight kg"] = 1;
        r.Ints["stackable"] = 100;
        return r;
    }

    static FcsRecord Function(string id, int function, int stat, int resource, string produces)
    {
        var r = Rec(id, FcsRecordType.BuildingFunctionality, id);
        r.Ints["function"] = function;
        r.Ints["stat used"] = stat;
        r.Ints["world resource mining"] = resource;
        r.Floats["production mult"] = 0.05f;
        r.Floats["hunger rate"] = 1.5f;
        r.Ints["max operators"] = 1;
        r.References["produces"] = [new FcsReference(produces, 50, 0, 0)];
        return r;
    }

    static FcsRecord Building(string id, string name, string function, int power = 0)
    {
        var r = Rec(id, FcsRecordType.Building, name);
        r.References["functionality"] = [new FcsReference(function, 0, 0, 0)];
        if (power != 0) r.Ints["power output"] = power;
        return r;
    }

    /// <summary>
    /// The database: one building per job kind, the base game's hand mines and drills; <paramref name="kpaf"/> false leaves out every job that
    /// mines with Strength (the data without KPAF's "Hard labor uses strength").
    /// </summary>
    public static GameDatabase Database(bool kpaf = true)
    {
        var file = new FcsFile();
        file.Records.AddRange([
            Item(Stone, "Building Material"), Item(Iron, "Iron Ore"), Item(Copper, "Copper Ore"),
            Function("81-t", 1, Blend.Labouring, 2, Stone), Building(LabouringMine, "Stone Mine", "81-t"),
            Function("82-t", 1, Blend.Strength, 0, Stone), Building(StrengthNoResource, "Strength Well", "82-t"),
            Function("83-t", 4, Blend.Strength, 1, Iron), Building(StrengthRefinery, "Strength Refinery", "83-t"),
            Function("1869-gamedata.base", 1, Blend.Labouring, 1, Iron), Building(OreMine, "Ore Mine", "1869-gamedata.base"),
            Function("1517-gamedata.base", 1, Blend.Labouring, 2, Stone), Building(StoneMine, "Stone Mine", "1517-gamedata.base"),
            Function("42251-gamedata.base", 1, Blend.Labouring, 3, Copper), Building(CopperRock, "Copper Resource", "42251-gamedata.base"),
            Building(OreDrill, "Ore Drill", "1869-gamedata.base", -20), Building(CopperDrill, "Copper Ore Drill", "42251-gamedata.base", -20),
            Building(StoneMineV, "Stone Mine V", "1517-gamedata.base", -20),
        ]);
        if (kpaf)
            file.Records.AddRange([
                Function("80-t", 1, Blend.Strength, 2, Stone), Building(StrengthMine, "Strength Stone Mine", "80-t"),
                Function("84-t", 1, Blend.Strength, 1, Iron), Building(StrengthRock, "Strength Iron Mine", "84-t"),
                Building(StrengthDrill, "Stone Mine V (Strength)", "80-t", -20),
            ]);
        var db = new GameDatabase();
        db.Apply(file, "test.mod");
        return db;
    }

    static BodyPartTemplate Part(string id, string name, BodyPartType type, int collapse, float skills = 0) => new()
    {
        StringId = id, Name = name, Type = type, Collapses = true, CollapsePart = collapse, AffectsSkills = skills, KoMult = 1,
    };

    /// <summary>A plain race: every stat at multiplier 1, a body with arms that affect skills.</summary>
    public static readonly RaceData Race = new()
    {
        StringId = "17-t",
        Name = "Tester",
        StatMultipliers = RaceData.BuildStatMap([], []),
        Anatomy =
        [
            new AnatomyEntry(Part("31-t", "Right Leg", BodyPartType.Leg, 16), 80, 100),
            new AnatomyEntry(Part("28-t", "Left Arm", BodyPartType.Arm, 4, 0.25f), 80, 100),
            new AnatomyEntry(Part("30-t", "Left Leg", BodyPartType.Leg, 32), 80, 100),
            new AnatomyEntry(Part("32-t", "Head", BodyPartType.Head, 1, 0.6f), 80, 100),
            new AnatomyEntry(Part("100-t", "Stomach", BodyPartType.Torso, 1), 140, 100),
            new AnatomyEntry(Part("29-t", "Right Arm", BodyPartType.Arm, 2, 1), 40, 100),
            new AnatomyEntry(Part("101-t", "Chest", BodyPartType.Torso, 1), 140, 100),
        ],
    };

    public World World { get; }
    public ProductionSystem Production { get; }
    public BlendSystem? System { get; }
    public List<string> Sites { get; } = [];
    int _squad = -1;

    /// <summary>
    /// A world with <paramref name="records"/> (one building each) and the production system; the blend system when <paramref name="tuning"/>
    /// is given (null: the game without the mod's system), and the extra filters (recorders) around it in system order.
    /// </summary>
    public GameRig(string[] records, BlendTuning? tuning, ITickSystem[]? before = null, ITickSystem[]? after = null, int threads = 1)
    {
        var db = Database();
        var items = new ItemFactory(db, Constants);
        var walk = new OpenGroundWalkability((_, _) => 300f);
        Production = new ProductionSystem(db, Constants, BodyOptions.Default, items, null);
        List<ITickSystem> systems = [new PlayerSystem(), new MovementSystem(new PathService(walk, true)), Production, .. before ?? []];
        if (tuning is { } t)
        {
            System = new BlendSystem();
            System.SetForTests(t);
            systems.Add(System);
        }
        systems.AddRange(after ?? []);
        World = new World(new WorldSettings { Seed = 5, Threads = threads, MinPartitionSize = 1 }, walk, systems);
        World.Player.Faction = PlayerFaction;
        for (int i = 0; i < records.Length; i++)
        {
            var p = At + new Vector3(i * 30, 0, 0);
            string id = World.Buildings.NewId(Meitou.Data.World.WorldLayout.ZoneOf(p.X, p.Z));
            World.Buildings.Add(new BuildSite { Id = id, Record = records[i], Position = p, Owner = PlayerFaction, Town = 1, Materials = [], Complete = true });
            Sites.Add(id);
        }
    }

    /// <summary>A player character beside site <paramref name="site"/> with Strength and Labouring at the given levels.</summary>
    public CharacterId Add(int site, float strength, float labouring)
    {
        var stats = new CharacterStats();
        stats[StatsEnumerated.Strength] = strength;
        stats[StatsEnumerated.Labouring] = labouring;
        var cold = new CharacterCold
        {
            Name = "worker" + site, Race = Race, Stats = stats, Medical = MedicalState.Create(Race, 50), Inventory = new Inventory(),
            IsPlayer = true, Faction = PlayerFaction,
        };
        var p = World.Buildings.Find(Sites[site])!.Position + new Vector3(0, 0, 10);
        var squad = World.Squads.Find(_squad);
        if (squad is null)
        {
            squad = new Squad { Id = World.Squads.NextId(), TemplateId = "t", Faction = PlayerFaction };
            World.Squads.Add(squad);
            _squad = squad.Id;
        }
        cold.SquadId = squad.Id;
        var hot = new CharacterHot { Position = p, MaxSpeed = 40, WalkSpeed = 15, Task = (byte)CharacterTask.Idle };
        var id = World.Characters.Spawn(hot, cold, 0);
        squad.Members.Add(id);
        if (squad.Leader.IsNone) squad.Leader = id;
        return id;
    }

    /// <summary>Orders <paramref name="who"/> to operate site <paramref name="site"/>, its machine yielding 1 (a player mine on no map).</summary>
    public void Operate(CharacterId who, int site)
    {
        World.RunTick();
        Production.Ensure(World, World.Buildings.Find(Sites[site])!)!.Yield = 1;
        World.Commands.Enqueue(new OperateOrder([who], Sites[site]) { Tick = World.Tick });
    }

    public Machine Machine(int site) => World.Machines.Find(Sites[site])!;

    public CharacterCold Cold(CharacterId id) => World.Characters.Cold(id.Slot)!;

    /// <summary>The output made so far at <paramref name="site"/> (count and progress).</summary>
    public float Made(int site) => Machine(site).Output is { } o ? o.Count + o.Progress : 0;

    public void Dispose() => World.Dispose();
}

/// <summary>An experience filter that records every work gain it is asked about and changes nothing.</summary>
sealed class Recorder : IExperienceFilter
{
    public readonly List<(long Tick, StatsEnumerated Skill, float Amount)> Gains = [];

    public float Gain(World world, in ExperienceGain gain)
    {
        if (gain.Source == ExperienceSource.Work) lock (Gains) Gains.Add((gain.Tick, gain.Skill, gain.Amount));
        return gain.Amount;
    }
}
