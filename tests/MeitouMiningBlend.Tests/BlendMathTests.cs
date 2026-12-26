using MeitouMiningBlend.Engine;

namespace MeitouMiningBlend.Tests;

/// <summary>The blend's arithmetic: speeds at level pairs and ratios, the parts of a gain (rounding, tiny gains, conservation), the jobs.</summary>
static class BlendMathTests
{
    public static readonly (string Name, Action<Checks> Run)[] All =
    [
        ("math: the speed at Strength/Labouring pairs and at 0 %, 50 %, 100 % Strength", Speeds),
        ("math: each part is its share, and the two parts add up to the gain exactly, for every share and the tiniest gains", Parts),
        ("math: which jobs blend", Jobs),
        ("math: the share setting is clamped and 50 % is exactly a half", Shares),
    ];

    static void Speeds(Checks c)
    {
        // (S, L, share) -> the speed: Lerp(0.5, 1.4, (w S + (1 - w) L) / 100).
        foreach (var (s, l, share, speed) in new[]
        {
            (0f, 0f, 50f, 0.5f), (100f, 100f, 50f, 1.4f), (100f, 0f, 50f, 0.95f), (0f, 100f, 50f, 0.95f), (20f, 60f, 50f, 0.86f),
            (20f, 60f, 100f, 0.68f), (20f, 60f, 0f, 1.04f), (60f, 20f, 50f, 0.86f), (37f, 81f, 50f, 1.031f), (50f, 50f, 0f, 0.95f),
        })
        {
            float got = Blend.Speed(Blend.Skill(s, l, Blend.Share(share)));
            c.That(MathF.Abs(got - speed) < 1e-5f, $"S {s} L {l} at {share} %: {speed}", got.ToString("R"));
        }
        // At 100 % the blended skill is Strength itself, bit for bit, and at 0 % Labouring: the game's own speed.
        foreach (float s in new[] { 0f, 1.5f, 20f, 33.333f, 99.99f, 101f })
            foreach (float l in new[] { 0f, 7.25f, 60f, 100f })
            {
                c.Same(s, Blend.Skill(s, l, 1f), $"100 %: Strength {s}");
                c.Same(l, Blend.Skill(s, l, 0f), $"0 %: Labouring {l}");
            }
        c.Same(1f, Blend.Speed(-1), "a negative skill gives the game's 1");
    }

    static void Parts(Checks c)
    {
        float[] amounts = [1f, 0.5f, 3.3333333f, 20f, 1e-3f, 7.5e-5f, 1e-7f, 1e-20f, 1.1754944e-38f, 1e-40f, float.Epsilon, 2 * float.Epsilon, 3 * float.Epsilon];
        float[] shares = [0f, 0.05f, 0.1f, 0.25f, 0.3f, 1f / 3, 0.45f, 0.5f, 0.55f, 0.7f, 0.95f, 1f];
        int pairs = 0, exact = 0;
        foreach (float a in amounts)
            foreach (float w in shares)
            {
                pairs++;
                float s = Blend.Part(a, w, true), l = Blend.Part(a, w, false);
                if (BitConverter.SingleToInt32Bits(s + l) == BitConverter.SingleToInt32Bits(a) && s >= 0 && l >= 0) exact++;
                else c.Fail($"amount {a:R} share {w:R}: {s:R} + {l:R} = {s + l:R}");
            }
        var rng = new Random(7);
        for (int k = 0; k < 200_000; k++)
        {
            float a = (float)Math.Pow(10, rng.NextDouble() * 50 - 45);
            float w = Blend.Share(rng.Next(0, 21) * 5);
            pairs++;
            float s = Blend.Part(a, w, true), l = Blend.Part(a, w, false);
            if (BitConverter.SingleToInt32Bits(s + l) == BitConverter.SingleToInt32Bits(a)) exact++;
        }
        c.That(exact == pairs, $"{pairs} amount/share pairs: the parts add up exactly", exact.ToString());
        // 50 %: each part is exactly half for every amount a float can halve exactly (all but odd multiples of the smallest subnormal).
        foreach (float a in amounts.Where(a => BitConverter.SingleToInt32Bits(a) % 2 == 0))
        {
            c.Same(a * 0.5f, Blend.Part(a, 0.5f, true), $"Strength's half of {a:R}");
            c.Same(a * 0.5f, Blend.Part(a, 0.5f, false), $"Labouring's half of {a:R}");
        }
        c.Same(0f, Blend.Part(0.5f, 0f, true), "share 0: nothing for Strength");
        c.Same(0.5f, Blend.Part(0.5f, 0f, false), "share 0: all for Labouring");
        c.Same(0.5f, Blend.Part(0.5f, 1f, true), "share 1: all for Strength");
        c.Same(0f, Blend.Part(0.5f, 1f, false), "share 1: nothing for Labouring");
        c.Same(float.Epsilon, Blend.Part(float.Epsilon, 0.5f, true) + Blend.Part(float.Epsilon, 0.5f, false), "the smallest gain is not lost at 50 %");
    }

    static void Jobs(Checks c)
    {
        c.That(Blend.IsHandMining(1, 1, 1) && Blend.IsHandMining(1, 1, 2) && Blend.IsHandMining(1, 1, 3) && Blend.IsHandMining(27, 1, 2),
            "a mine or rock using Strength on iron, stone or copper blends");
        c.That(!Blend.IsHandMining(1, 3, 2), "the base game's Labouring mine does not");
        c.That(!Blend.IsHandMining(1, 1, 0) && !Blend.IsHandMining(1, 1, 5) && !Blend.IsHandMining(1, 1, 6), "a Strength machine on no ore, water or the ground does not");
        c.That(!Blend.IsHandMining(4, 1, 1) && !Blend.IsHandMining(3, 1, 2), "a refinery or research bench using Strength does not");
    }

    static void Shares(Checks c)
    {
        c.Same(0.5f, Blend.Share(50), "50 %");
        c.Same(0f, Blend.Share(-5), "below 0");
        c.Same(1f, Blend.Share(250), "above 100");
        c.Same(0.5f, Blend.Share(float.NaN), "not a number: half");
    }
}
