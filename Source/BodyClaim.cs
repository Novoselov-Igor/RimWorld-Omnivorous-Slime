namespace OmnivorousSlime;

// Belongs to one corpse. This survives moving it between map, inventory and stomach.
internal sealed class BodyClaim
{
    internal int Killer;
    internal float Remaining = 1;
    internal bool Claimed;

    internal void Spend(float before, float used)
    {
        if (used > 0) Remaining *= before > 0 ? Math.Clamp(1 - used / before, 0, 1) : 0;
    }

    internal float Consume(float size, bool freshMeat, int eater)
    {
        if (Claimed) return 0;
        Claimed = true;
        return Metabolism.BodyYield(size, Remaining, freshMeat, eater, Killer);
    }
}

// A corpse pays one shared yield. Only the slime gets the Fresh Meat bonus.
internal readonly record struct BodyShare(float Total, float Offered)
{
    internal static BodyShare Plan(float nutrition, float sizeLeft, float gain, float perBody, float room)
    {
        float total = nutrition * gain;
        if (!float.IsFinite(total) || total < 0) return new(Math.Max(0, nutrition), 0);
        float offer = Math.Min(Math.Min(room, total * 100), sizeLeft * gain * perBody);
        return new(total, float.IsFinite(offer) && offer > 0 ? offer : 0);
    }

    internal float Accepted(float before, float after) =>
        float.IsFinite(after - before) ? Math.Clamp(after - before, 0, Offered) : 0;
    internal float Left(float accepted) => Math.Max(0, Total - accepted / 100);
}
