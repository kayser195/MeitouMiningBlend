using System.Text;
using MeitouMiningBlend.Engine;

namespace MeitouMiningBlend.Tests;

/// <summary>Writes Engine/KnownPrints.cs from the running MeitouClient: every target's fingerprint and the reader list.</summary>
static class KnownWriter
{
    public static string Write()
    {
        var sb = new StringBuilder();
        sb.AppendLine("namespace MeitouMiningBlend.Engine;");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// The version gate's known values: each target's canonical fingerprint (<see cref=\"Gate\"/>) and the game's reader list on MeitouClient 0.49.1,");
        sb.AppendLine("/// written by the test runner's \"print-known\" mode on 0.49.1 (do not edit by hand).");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public static class KnownPrints");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>The MeitouClient version these values were measured on.</summary>");
        sb.AppendLine($"    public const string Version = \"{Gate.GameVersion}\";");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>The fingerprints, by target.</summary>");
        sb.AppendLine("    public static readonly IReadOnlyDictionary<string, string> Prints = new Dictionary<string, string>");
        sb.AppendLine("    {");
        foreach (var spec in Targets.AllTargets)
        {
            var m = Targets.Find(spec) ?? throw new InvalidOperationException($"{spec} is not there");
            sb.AppendLine($"        [\"{spec}\"] = \"{Gate.Fingerprint(m)}\",");
        }
        sb.AppendLine("    };");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>The reader list.</summary>");
        sb.AppendLine("    public static readonly IReadOnlyList<string> Readers =");
        sb.AppendLine("    [");
        foreach (var line in Gate.Readers) sb.AppendLine($"        \"{line.Replace("\"", "\\\"")}\",");
        sb.AppendLine("    ];");
        sb.AppendLine("}");
        return sb.ToString();
    }
}
