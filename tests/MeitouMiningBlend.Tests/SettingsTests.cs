using MeitouMiningBlend.Engine;
using MeitouMiningBlend.Sim;
using MeitouMiningBlend.Ui;
using Meitou.Modding;
using Meitou.Simulation;

namespace MeitouMiningBlend.Tests;

/// <summary>The settings, the host's command and the "Active" row.</summary>
static class SettingsTests
{
    public static readonly (string Name, Action<Checks> Run)[] All =
    [
        ("settings: the game's own settings reader takes the settings (as AddSettings does)", GameReadsThem),
        ("settings: on by default at 50 %, and the tuning follows them", Defaults),
        ("settings: the host's command goes over the wire and back, is sent once per world and per change, and only the host's is taken", Command),
        ("settings: the Active row and the hash for each state", Row),
    ];

    static void GameReadsThem(Checks c)
    {
        // The constructor AddSettings uses: it reads every [Setting] and throws on one the game refuses (e.g. a Header without a SubGroup).
        var ctor = typeof(ModSettingsGroup).GetConstructor(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, [typeof(string), typeof(string), typeof(object)]);
        c.That(ctor is not null, "the game's settings reader is there");
        if (ctor is null) return;
        try
        {
            var group = (ModSettingsGroup)ctor.Invoke(["MeitouMiningBlend", "MeitouMiningBlend", new MiningBlendSettings()]);
            c.That(group is not null, "the settings are taken");
        }
        catch (System.Reflection.TargetInvocationException e)
        {
            c.Fail("the game refuses the settings: " + e.InnerException?.Message);
        }
    }

    static void Defaults(Checks c)
    {
        var s = new MiningBlendSettings();
        c.That(s.On && s.StrengthShare == 50, "on, 50 %");
        var t = BlendTuning.From(s);
        var jobs = JobTable.From(GameRig.Database());
        var noKpaf = JobTable.From(GameRig.Database(kpaf: false));
        c.That(t.Acts(jobs) && t.Describe() == "Strength 50 % / Labouring 50 %", "acts, described", t.Describe());
        c.That(!new BlendTuning(false, 50).Acts(jobs) && !BlendTuning.Vanilla.Acts(jobs), "off and no command: nothing blends");
        c.That(new BlendTuning(true, 100).Acts(jobs) && new BlendTuning(true, 0).Acts(jobs), "with both kinds of hand mine, 0 % and 100 % each blend one kind");
        c.That(!new BlendTuning(true, 0).Acts(noKpaf) && new BlendTuning(true, 100).Acts(noKpaf), "without KPAF: 0 % is the game's own job, 100 % blends");
        c.That(!new BlendTuning(true, 50).Acts(JobTable.Empty), "no hand mine in the data: nothing blends");
        var attributes = typeof(MiningBlendSettings).GetProperties().Select(p => (p.Name, A: p.GetCustomAttributes(typeof(SettingAttribute), false).Cast<SettingAttribute>().SingleOrDefault())).ToList();
        c.That(attributes.Where(a => a.A is not null).Select(a => a.Name).SequenceEqual(["On", "StrengthShare", "ActiveRow"]), "three settings: the switch, the share, the row");
        var share = attributes.Single(a => a.Name == "StrengthShare").A!;
        c.That(share.Min == 0 && share.Max == 100 && share.Step == 5, "the share runs 0..100 in steps of 5");
    }

    static void Command(Checks c)
    {
        var codec = new BlendTuningCodec();
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true)) codec.Write(w, new BlendTuningCommand(new BlendTuning(true, 35)) { Tick = 1 });
        ms.Position = 0;
        using var r = new BinaryReader(ms);
        var back = codec.Read(r, 42);
        c.That(back.Tuning == new BlendTuning(true, 35) && back.Tick == 42, "round trip");

        var settings = new MiningBlendSettings();
        var worlds = new WorldCounter();
        var sent = new List<SimCommand>();
        var link = new BlendLink(settings, worlds, sent.Add, () => 7);
        c.That(link.Frame(false) && !link.Frame(false), "sent once");
        settings.StrengthShare = 70;
        c.That(link.Frame(false), "sent again on a change");
        worlds.Next();
        c.That(link.Frame(false), "sent again for a new world");
        c.That(!link.Frame(true) && link.Sent is null, "nothing on the title screen");
        c.That(sent.Count == 3 && sent.Cast<BlendTuningCommand>().Last().Tuning == new BlendTuning(true, 70), "the last one carries the change");

        c.That(BlendLink.Allow(null!, new BlendTuningCommand(BlendTuning.Vanilla) { Tick = 1, Seat = 0 }), "the host's command is taken");
        c.That(!BlendLink.Allow(null!, new BlendTuningCommand(BlendTuning.Vanilla) { Tick = 1, Seat = 1 }), "a joined player's is not");
    }

    static void Row(Checks c)
    {
        string version = typeof(MiningBlendSettings).Assembly.GetName().Version!.ToString(3);
        var jobs = JobTable.From(GameRig.Database());          // 2 Strength + 3 Labouring hand mines
        var noKpaf = JobTable.From(GameRig.Database(kpaf: false));
        var active = (LayerState.Active, (string?)null);
        string Row(BlendTuning t, JobTable j, long faults = 0) => Texts.Row(active, t, j, faults);
        c.That(Row(new BlendTuning(true, 50), jobs) == "Active: 5 hand mines blend", "active", Row(new BlendTuning(true, 50), jobs));
        c.That(Row(new BlendTuning(true, 50), noKpaf) == "Active: 3 hand mines blend", "active without KPAF", Row(new BlendTuning(true, 50), noKpaf));
        c.That(Row(new BlendTuning(true, 0), jobs) == "Active: 2 hand mines blend", "0 %: only the Strength mines blend", Row(new BlendTuning(true, 0), jobs));
        c.That(Row(new BlendTuning(true, 0), noKpaf) == "Off: at 0 % every mine is the game's job", "0 % without KPAF", Row(new BlendTuning(true, 0), noKpaf));
        c.That(Row(new BlendTuning(true, 50), JobTable.Empty) == "Off: no hand mine in the game data", "no hand mine");
        c.That(Row(new BlendTuning(false, 50), jobs) == "Off: switched off", "off");
        c.That(Row(new BlendTuning(true, 50), jobs, 2) == "Active: 5 hand mines blend; 2 faults", "faults shown", Row(new BlendTuning(true, 50), jobs, 2));
        var label = typeof(MiningBlendSettings).GetProperty(nameof(MiningBlendSettings.ActiveRow))!.GetCustomAttributes(typeof(SettingAttribute), false).Cast<SettingAttribute>().Single().Label;
        c.That(label == $"Status (MeitouMiningBlend {version})", "the row's label names the mod's version", label);
        // Every text the row can show fits the page without being cut off.
        var states = new (LayerState, string?)[] { (LayerState.Active, null), (LayerState.Refused, "x"), (LayerState.Faulted, "x"), (LayerState.NotInstalled, null) };
        int longest = 0;
        foreach (var s in states)
            foreach (var t in new[] { new BlendTuning(true, 50), new BlendTuning(true, 0), new BlendTuning(true, 100), new BlendTuning(false, 50) })
                foreach (var j in new[] { jobs, noKpaf, JobTable.Empty })
                    longest = Math.Max(longest, Texts.Row(s, t, j, 999).Length);
        c.That(longest <= Texts.RowWidth && Texts.RowWidth <= 46, $"every row at most {Texts.RowWidth} characters", longest.ToString());
        c.That("Off: this MeitouClient version is not checked".Length <= Texts.RowWidth, "the unknown-version row fits");
    }
}
