using System;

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
