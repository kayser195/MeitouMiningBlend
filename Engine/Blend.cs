namespace MeitouMiningBlend.Engine;

/// <summary>
/// The blend's arithmetic, apart from the game so the tests can pin it: the Strength jobs, the blended skill, the work speed the game makes of a
/// skill, and each stat's part of a work gain.
/// </summary>
public static class Blend
{
    /// <summary>StatsEnumerated.Strength.</summary>
    public const int Strength = 1;

    /// <summary>StatsEnumerated.Labouring.</summary>
    public const int Labouring = 3;

    /// <summary>MachineData.MineFunction and NaturalMineFunction: the functionality's <c>function</c> of a mine and of a natural rock.</summary>
    public const int MineFunction = 1, NaturalMineFunction = 27;

    /// <summary>A mine (or natural rock) that mines iron (1), stone (2) or copper (3) by its <c>world resource mining</c>.</summary>
    public static bool IsMining(int function, int resource) => function is MineFunction or NaturalMineFunction && resource is >= 1 and <= 3;

    /// <summary>
    /// Whether a job is a Strength hand-mining job: a mine (or natural rock) whose functionality uses Strength and mines iron, stone or copper.
    /// No base-game functionality uses Strength; KPAF 0.2.2's "Hard labor uses strength" and the original mod make the hand mines' jobs so. The
    /// base game's own Labouring hand mines are <see cref="JobTable"/>'s.
    /// </summary>
    public static bool IsHandMining(int function, int stat, int resource) => stat == Strength && IsMining(function, resource);

    /// <summary>The Strength share as a fraction of 1 from the setting's percent (0..100, clamped; not a number: 50).</summary>
    public static float Share(float percent) => float.IsNaN(percent) ? 0.5f : Math.Clamp(percent, 0f, 100f) / 100f;

    /// <summary>The blended skill: <paramref name="w"/> x Strength + (1 - <paramref name="w"/>) x Labouring (each with its medical multiplier).</summary>
    public static float Skill(float strength, float labouring, float w) => w * strength + (1f - w) * labouring;

    /// <summary>The game's linear blend (ProductionSystem.Lerp): a + (b - a) x t.</summary>
    public static float Lerp(float a, float b, float t) => a + (b - a) * t;

    /// <summary>The work speed the game makes of a skill (ProductionSystem.WorkStep): Lerp(0.5, 1.4, skill / 100), 1 for a negative skill.</summary>
    public static float Speed(float skill) => skill < 0 ? 1 : Lerp(0.5f, 1.4f, skill / 100);

    /// <summary>
    /// Strength's (<paramref name="strength"/>) or Labouring's part of a work gain of <paramref name="amount"/> at Strength share
    /// <paramref name="w"/>. The stat with the larger share (Strength at exactly half) takes the product, the other the amount less that
    /// product: a product of at least half the amount leaves a difference that is exact (Sterbenz), so when both stats are offered the same
    /// amount their parts add up to it exactly, at every share and for the tiniest amounts (even the smallest float, whose half rounds to 0).
    /// </summary>
    public static float Part(float amount, float w, bool strength)
    {
        if (w >= 0.5f) return strength ? amount * w : amount - amount * w;
        float labouring = amount * (1f - w);
        return strength ? amount - labouring : labouring;
    }
}
