namespace OmnivorousSlime;

// Fresh bodies keep Big and Small's size-based yield. For spoiled
// remains both tissue weight and size limit the available nutrition.
internal enum Decay { Fresh, Rotting, Dry }
internal readonly record struct Carcass(float Size, Decay State, float TissueKg)
{
    internal static float Tissue(float gross, float gear) =>
        float.IsFinite(gross) && float.IsFinite(gear) ? Math.Max(0, gross - Math.Max(0, gear)) : 0;

    internal float Yield(float remaining, bool freshMeat, int eater, int killer)
    {
        float fresh = Metabolism.BodyYield(Size, remaining, State == Decay.Fresh && freshMeat, eater, killer);
        if (State == Decay.Fresh) return fresh;
        float wood = TissueKg * Rules.OrganicPerKg * Math.Clamp(remaining, 0, 1);
        return Math.Min(fresh, wood) * (State == Decay.Rotting ? .75f : .1f);
    }
}

// Belongs to one corpse. This survives moving it between map, inventory and stomach.
internal sealed class BodyClaim
{
    internal int Killer, DigestedBy;

    internal bool KilledInside(int eater) => DigestedBy > 0 && DigestedBy == eater;
    internal void Recapture() => DigestedBy = 0;

    internal float Remaining = 1;
    internal bool Claimed;

    internal void Spend(float before, float used)
    {
        if (used > 0) Remaining *= before > 0 ? Math.Clamp(1 - used / before, 0, 1) : 0;
    }

    internal float Estimate(Carcass body, bool freshMeat, int eater) =>
        Claimed ? 0 : body.Yield(Remaining, freshMeat, eater, Killer);

    internal float Consume(Carcass body, bool freshMeat, int eater)
    {
        float value = Estimate(body, freshMeat, eater);
        Claimed = true;
        return value;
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

// Abilities can be supplied by different genes in modded xenotypes.
[Flags]
internal enum Feeding { None = 0, Human = 1, Animal = 2, Corpse = 4, AnimalCorpse = 8, Hemogenic = 16 }

internal static class BloodRules
{
    internal static Feeding From(string ability) => ability switch
    {
        "Bloodfeed" => Feeding.Human,
        "VRE_AnimalFeed" or "WVC_Animalfeeder" => Feeding.Animal,
        "VRE_CorpseFeed" => Feeding.Corpse,
        "WVC_Corpsefeeder" => Feeding.Corpse | Feeding.AnimalCorpse,
        "VRE_SanguoFeed" or "WVC_Hemofeeder" => Feeding.Hemogenic,
        _ => Feeding.None
    };

    internal static Feeding Required(bool animal, bool live, bool hemogenic)
    {
        if (animal) return live ? Feeding.Animal : Feeding.Animal | Feeding.AnimalCorpse;
        if (!live) return Feeding.Corpse;
        return hemogenic ? Feeding.Hemogenic : Feeding.Human;
    }

    // Gene_Hemogen.Notify_IngestedThing scales by meat nutrition. MeatAmount
    // includes body size and missing parts already. Keep fractional meat
    // instead of rolling GenMath.RoundRandom or spawning butcher products.
    internal static float Yield(float meat, float nutrition, float blood, float remaining, bool live)
    {
        if (meat <= 0 || nutrition <= 0 || !float.IsFinite(blood) || !float.IsFinite(remaining)) return 0;
        float gain = meat * nutrition * .0375f * Math.Clamp(blood, 0, 1) * Math.Clamp(remaining, 0, 1);
        return float.IsFinite(gain) ? (live ? gain : gain * .5f) : 0;
    }
}
