namespace OmnivorousSlime;

internal static class Rules
{
    internal static bool SlimeHeartName(string name) => name?.StartsWith("OE_SlimeHeart_", StringComparison.Ordinal) == true;

    // CompTick subtracts one before testing for detonation. While traveling,
    // leave the component armed at one tick even if its deadline has passed.
    internal static (int ticks, bool advance) WickStep(int now, int end, int current, bool onMap)
    {
        int left = Math.Max(0, end - now);
        if (!onMap || left > 0 && current == left) return (Math.Max(1, left), false);
        return (left + 1, true);
    }

    internal static float NeutroniumRadius(int count) =>
        Math.Clamp(9 * MathF.Sqrt(Math.Max(0, count) / 5000f), .8f, 9f);
    internal static string FuseTime(int ticks) =>
        $"{Math.Ceiling(Math.Max(0, ticks) / 6d) / 10:0.0} s";

    internal static bool SpitRange(int dx, int dz, float range) =>
        (dx != 0 || dz != 0) && range > 0 && dx * dx + dz * dz <= range * range;
    internal static bool CanPay(float reserve, float price) =>
        float.IsFinite(price) && price >= 0 && float.IsFinite(reserve) && reserve >= price;

    // Same threshold as Hediff_Princesa.Passo and MapComponent_Enxame.Orfa.
    internal static bool PrincessReady(float severity) => severity >= .9999f;

    internal static bool SwarmWall(string name) =>
        name is "BD_ParedeDeBarro" or "BD_BarroBaixo" or "BD_BarroBaixoDuro" or "BD_BarroAlto";
    internal static float DissolveRate(bool mud, float size) => (mud ? 300 : 150) * Math.Max(.01f, size);

    // A drop table alone does not establish that the builder paid for anything.
    internal enum BuildingSource { None, Frame, Recipe, Rock, Ruin }
    internal static BuildingSource SourceOf(bool free, bool paid, bool recipe, bool hasHP,
        bool buildable, bool owned, bool temporary, bool natural, bool generated)
    {
        if (free) return BuildingSource.None;
        if (paid) return BuildingSource.Frame;
        if (recipe) return BuildingSource.Recipe;
        if (!hasHP || buildable || owned || temporary) return BuildingSource.None;
        if (natural) return BuildingSource.Rock;
        return generated ? BuildingSource.Ruin : BuildingSource.None;
    }

    // Fractions of the yield of one undamaged unit. Round only the visible HP.
    internal static float Available(int hp, int max, float ceiling) =>
        Math.Clamp(Math.Min(hp / (float)Math.Max(1, max), ceiling), 0, 1);
    internal static float Payout(float initial, float released, float progress, bool durable)
    {
        float earned = progress >= 1 ? initial : durable ? initial * .4f * Math.Max(0, progress) : 0;
        return Math.Max(0, earned - released);
    }
    internal static int WornHP(int hp, int max, float remaining) =>
        Math.Clamp((int)MathF.Ceiling(max * remaining), 1, Math.Max(1, hp));
    internal static float Capacity(float size) => Math.Max(.01f, size) * 75;
    internal static float EstimateSize(float size, float oldOffset, float oldFactor, float nextOffset, float nextFactor) =>
        Math.Max(.01f, (size / Math.Max(.01f, oldFactor) - oldOffset + nextOffset) * nextFactor);
    internal static float ChargedMass(float gross, float livingBody, float allowance) =>
        Math.Max(0, gross - Math.Min(Math.Max(0, livingBody), Math.Max(0, allowance)));
    internal static bool Unique(string name) => name.Contains("NeuralStack") || name.EndsWith("ArchotechStack") ||
        name.EndsWith("Bladelink") || name == "Mechlink";
    // A dead pawn is briefly between its live holder and its corpse.
    // Wait for the corpse rather than trying to spawn a dead pawn.
    internal static string PassengerExit(bool corpse, bool dead, bool friend, bool needsSymbiont, bool hasSymbiont)
    {
        if (corpse) return "passenger_died";
        if (dead) return null;
        if (!friend) return "allegiance";
        return needsSymbiont && !hasSymbiont ? "symbiont_lost" : null;
    }
    internal static bool FitsBody(float size, float prey) => prey <= size * .95f;
    internal static (float cost, int count) Portion(float stored, float cost, int count, int limit, int normal, float ratio)
    {
        if (!float.IsFinite(stored) || stored <= 0 || limit < 1) return default;
        // Exact extraction is on by default in PipeSystem. BOR's tank
        // normally returns (0,0) for its final 1..149 units of neutronium.
        if (ratio == 1 && count == 0 && cost == 0 && stored < normal)
            cost = count = (int)Math.Min(Math.Floor(stored), limit);
        if (count > limit && cost == count) cost = count = limit;
        if (!(cost > 0 && cost <= stored && stored - cost < stored && count > 0 && count <= limit)) return default;
        return (cost, count);
    }
    internal static int FitMeal(float capacity, float load, float unit, int count, bool ordered) =>
        Fit(capacity * (ordered ? 1.2f : 1) - load, unit, count);
    internal static int Fit(float space, float unit, int count) =>
        space <= 0 || !float.IsFinite(unit) || unit <= 0 ? 0 :
        (int)Math.Min(count, Math.Floor(((double)space + 0.00001) / unit));
    internal static float UnitMass(float kg, int stack) => kg < .1f ? Weight(kg, stack) : kg;
    internal static float Weight(float kg, int stack) => Math.Max(kg, 3f / Math.Max(stack, 1));
    internal const float OrganicPerKg = .1f;
    internal static float PoorFoodPenalty(int rank) => rank switch { 0 => 1.5f, 1 => 1.35f, 2 => 1.2f, _ => 1 };
    internal static float Yield(float kg, int stack, bool organic) =>
        kg < .1f ? .03f / Math.Max(1, stack) : kg * (organic ? OrganicPerKg : .01f);
    internal static float Rate(float load) => 1 + .5f * Math.Clamp(load, 0, 1.2f);
    internal static float Slow(float f) => Math.Clamp(f switch
    {
        <= .25f => 0,
        <= .75f => (f - .25f) * .4f,
        <= 1 => .2f + (f - .75f) * .6f,
        _ => .35f + (f - 1) * .5f
    }, 0, .45f);
    internal static float Fade(int age) => Math.Clamp(2 - age / 30000f, 0, 1);
    internal static int AfterSample(int known, bool xenogerm) =>
        xenogerm && known > 0 ? known : Math.Min(6, known + 1);
    internal static float DeviceCharge(string name, float condition, float existing)
    {
        float kg = name switch { "SubcoreBasic" => 25, "SubcoreRegular" => 50, _ => 75 };
        return Math.Min(75, existing + kg * Math.Clamp(condition, 0, 1));
    }
    internal static int Rank(int n) => n >= 6 ? 3 : n >= 3 ? 2 : n >= 1 ? 1 : 0;
    internal static int Decay(int n) => n >= 6 ? 3 : n >= 3 ? 1 : 0;
    internal static int Limit(int hp, float eaten) => Math.Max(1, (int)Math.Round(hp * (1 - eaten)));
    internal static float Hours(string category) => category switch
    {
        "Fabric" => 8,
        "Leathery" => 14,
        "Woody" => 24,
        "Metallic" => 48,
        "Stony" => 56,
        _ => 40.8f
    };
}
