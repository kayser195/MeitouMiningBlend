using System.Text.Json;

namespace MeitouMiningBlend.Tests;

/// <summary>The files the build carries: the .mod header FCS reads, the .info with the Workshop id, the picture, versions, licence.</summary>
static class WorkshopTests
{
    const string Name = "MeitouMiningBlend";

    /// <summary>The mod's Workshop item; with another id (or 0) FCS would not update it.</summary>
    const string WorkshopId = "3863276862";

    /// <summary>The .mod header version of 1.0.0, the first release.</summary>
    const int HeaderVersion = 1;

    /// <summary>The description's own limit, a margin under <see cref="MaxHeaderString"/>.</summary>
    const int MaxDescription = 7700;

    /// <summary>
    /// The longest header string allowed (bytes). FCS reads each header string into one shared 4,096-byte buffer it doubles only once, so a
    /// string over 8,192 bytes crashes it while it opens; 8,000 keeps a margin.
    /// </summary>
    const int MaxHeaderString = 8000;

    public static readonly (string Name, Action<Checks> Run)[] All =
    [
        ("workshop: the .mod is an FCS type 17 header FCS can read: every text under 8,000 bytes, the description under 7,700", ModHeader),
        ("workshop: the description says what it does, what it needs and what it does on unknown versions", Description),
        ("workshop: the .info names the mod, its title and its Workshop id; the picture is there", Info),
        ("workshop: meitou.json, the assembly and the build output agree on 1.0.0 and 0.49.1; MIT licence", Versions),
    ];

    static string Folder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, Name + ".csproj"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("the mod's folder (above " + AppContext.BaseDirectory + ")");
    }

    /// <summary>Every length-prefixed string of a .mod header (type 17), walked as FCS's GameData.readHeader walks it.</summary>
    internal static (int Version, List<(string Name, int Bytes, string Text)> Strings, string? Problem) Header(byte[] d)
    {
        var strings = new List<(string, int, string)>();
        int p = 0, version = 0;
        int I32() { if (p + 4 > d.Length) throw new EndOfStreamException(); int v = BitConverter.ToInt32(d, p); p += 4; return v; }
        int U8() { if (p + 1 > d.Length) throw new EndOfStreamException(); return d[p++]; }
        void Str(string name)
        {
            int n = I32();
            if (n <= 0) { strings.Add((name, 0, "")); return; }
            if (p + n > d.Length) throw new EndOfStreamException();
            strings.Add((name, n, System.Text.Encoding.UTF8.GetString(d, p, n)));
            p += n;
        }
        try
        {
            if (I32() != 17) return (0, strings, "not an FCS type 17 file");
            long end = (uint)I32() + (long)p;
            version = I32();
            Str("author"); Str("description"); Str("dependencies"); Str("references");
            if (p < end)
            {
                I32(); I32(); int merged = U8();
                for (int k = 0; k < merged; k++) { if (I32() > 256) break; p -= 4; Str("merged name"); I32(); I32(); }
            }
            if (p < end)
            {
                int deletes = U8();
                while (deletes-- > 0) { Str("delete-request name"); I32(); Str("delete-request items"); }
            }
            if (p != end) return (version, strings, $"the walk ends at byte {p}, the header says {end}");
            int records = I32();
            return (version, strings, records == 0 && p + 4 == d.Length ? null : $"{records} records, {d.Length - p} bytes after the header");
        }
        catch (EndOfStreamException)
        {
            return (version, strings, "the header ends early");
        }
    }

    static void ModHeader(Checks c)
    {
        foreach (var path in new[] { Path.Combine(Folder(), Name + ".mod"), Path.Combine(Folder(), "bin/Release", Name, Name + ".mod") })
        {
            if (!File.Exists(path)) { c.That(path.Contains("bin/Release") , $"{path} is there"); continue; }
            var (version, strings, problem) = Header(File.ReadAllBytes(path));
            c.That(problem is null, $"{Path.GetRelativePath(Folder(), path)}: the header walks to its end, 0 records", problem);
            c.That(version == HeaderVersion, $"header version {HeaderVersion}", version.ToString());
            c.That(strings.All(s => s.Bytes <= MaxHeaderString), "every header text within 8,000 bytes", string.Join(", ", strings.Select(s => $"{s.Name} {s.Bytes}")));
            var desc = strings.FirstOrDefault(s => s.Name == "description");
            c.That(desc.Bytes > 500 && desc.Bytes <= MaxDescription, $"description {desc.Bytes} bytes, at most {MaxDescription}");
            c.That(strings.FirstOrDefault(s => s.Name == "author").Text == "kayser195", "author kayser195");
        }
        // The check refuses an over-long text: an 8,254-byte description (MeitouPathfinding 2.1.1's first) is caught.
        byte[] longText = new byte[8254];
        Array.Fill(longText, (byte)'x');
        var bad = new List<byte>();
        void Int(int v) => bad.AddRange(BitConverter.GetBytes(v));
        var body = new List<byte>();
        body.AddRange(BitConverter.GetBytes(1)); body.AddRange(BitConverter.GetBytes(9)); body.AddRange("kayser195"u8.ToArray());
        body.AddRange(BitConverter.GetBytes(longText.Length)); body.AddRange(longText); body.AddRange(BitConverter.GetBytes(0)); body.AddRange(BitConverter.GetBytes(0));
        body.AddRange(BitConverter.GetBytes(2)); body.AddRange(BitConverter.GetBytes(0)); body.Add(0); body.Add(0);
        Int(17); Int(body.Count); bad.AddRange(body); Int(0); Int(0);
        var (_, badStrings, _) = Header([.. bad]);
        c.That(badStrings.Any(s => s.Bytes > MaxHeaderString), "an 8,254-byte description is caught");
    }

    static void Description(Checks c)
    {
        var (_, strings, _) = Header(File.ReadAllBytes(Path.Combine(Folder(), Name + ".mod")));
        string d = strings.First(s => s.Name == "description").Text;
        foreach (var must in new[] { "Strength and Labouring together, half and half", "needs no other mod", "Drills and other powered mines", "Hard labor uses strength",
            "Requires MeitouClient 0.49.1", "turns itself off with a notice", "mining works as it does without the mod", "every player needs the mod" })
            c.That(d.Contains(must, StringComparison.Ordinal), $"the description says \"{must}\"");
    }

    static void Info(Checks c)
    {
        string info = File.ReadAllText(Path.Combine(Folder(), "_" + Name + ".info"));
        c.That(info.Contains($"<mod>{Name}</mod>") && info.Contains($"<id>{WorkshopId}</id>"), $"names the mod, Workshop id {WorkshopId}");
        c.That(info.Contains("<title>Strength Mining Blend Meitou</title>"), "the public title");
        var img = File.ReadAllBytes(Path.Combine(Folder(), "_" + Name + ".img"));
        c.That(img.Length > 1000 && img[0] == 0xFF && img[1] == 0xD8, "the picture is a JPEG");
    }

    static void Versions(Checks c)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(Folder(), "meitou.json")));
        var root = json.RootElement;
        string version = typeof(MiningBlendMod).Assembly.GetName().Version!.ToString(3);
        c.That(version == "1.0.0" && root.GetProperty("version").GetString() == version, "meitou.json and the assembly: 1.0.0");
        c.That(root.GetProperty("id").GetString() == Name && root.GetProperty("entry").GetString() == "MeitouMiningBlend.MiningBlendMod"
            && root.GetProperty("assemblies")[0].GetString() == Name + ".dll", "id, entry, assembly");
        c.That(root.GetProperty("gameVersion").GetString() == ">=0.49.1", "gameVersion >=0.49.1");
        string licence = File.ReadAllText(Path.Combine(Folder(), "LICENSE"));
        c.That(licence.StartsWith("MIT License") && licence.Contains("Copyright (c) 2026 kayser195"), "MIT, 2026 kayser195");
    }
}
