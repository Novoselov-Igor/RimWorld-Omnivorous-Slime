using System;

namespace OmnivorousSlime;

// Retain both raw values until after fading. A regular unit can displace
// a universal unit even when the latter was digested first.
internal readonly record struct PreciousValue(float Regular, float Universal)
{
    internal const float Limit = 500;
    internal const float UniversalFactor = .75f;
    internal float Strength
    {
        get
        {
            float first = Math.Clamp(Regular, 0, Limit);
            return (first + UniversalFactor * Math.Clamp(Universal, 0, Limit - first)) / Limit;
        }
    }
    internal float Social => .15f * Strength;
    internal float Negotiation => .1f * Strength;
    internal static PreciousValue Raw(string name, float price, float benefit)
    {
        if (name == "BOR_Neutronium" || !float.IsFinite(price) || price <= 0 || benefit <= 0) return default;
        return benefit == UniversalFactor ? new(0, price) : new(price, 0);
    }
    public static PreciousValue operator +(PreciousValue a, PreciousValue b) =>
        new(a.Regular + b.Regular, a.Universal + b.Universal);
    internal PreciousValue Scale(float n) => new(Regular * n, Universal * n);
}
