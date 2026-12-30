namespace OmnivorousSlime;

// Numbers are for one item or one fractional building component at body size 1.
internal record struct Material(string Name, string Kind, float Weight, float Nutrition,
    float Hours, float K, float Benefit, float Price, bool Special = false)
{
    internal bool Organic => Kind is "Woody" or "Fabric" or "Leathery" or "Organic";
    internal bool Food => Kind == "Food";
    internal int Priority => Food ? 0 : Organic ? 1 : 2;
    internal static int Stack(ThingDef d) => d.defName switch
    {
        "Silver" or "Gold" => 500,
        "BOR_Neutronium" => 5000,
        "Steel" or "WoodLog" or "Plasteel" or "BOR_Tenebrite" or "BOR_Sunsteel" or
        "BOR_Sunweave" or "BOR_QuasarAlloy" or "BOR_QuasarAlloyWeave" => 75,
        _ => Math.Max(1, d.stackLimit)
    };
    internal static Material From(ThingDef d, float kg, Pawn p, ThingDef stuff = null)
    {
        var m = stuff ?? d;
        string name = m.defName;
        var s = m.stuffProps;
        var categories = s?.categories?.Select(x => x.defName).ToList() ?? new List<string>();
        var main = new[] { "Fabric", "Leathery", "Woody", "Metallic", "Stony" };
        var multi = main.All(categories.Contains) && name != "BOR_Tenebrite";
        string kind = name switch
        {
            "AC_Nodule" or "AC_VentZinc" or "AC_IronCore" => "Metallic",
            "AC_Shell" or "AC_ShellGravel" or "Obsidian" => "Stony",
            "OE_Obsidian" or "OE_Mythril" => "Metallic",
            "AB_MushroomWoodLog" or "OE_FungalWoodLog" or "BMT_MushroomLog" => "Woody",
            "BOR_Neutronium" => "Unknown",
            _ => main.Where(categories.Contains).OrderByDescending(Rules.Hours).FirstOrDefault() ??
              (d.IsMeat || d.IsLeather ? "Organic" : "Unknown")
        };
        float Factor(string stat, float fallback = 1) => s?.statFactors?.FirstOrDefault(x => x.stat.defName == stat)?.value ?? fallback;
        float k = Math.Clamp(MathF.Sqrt(Math.Max(0, Factor("MaxHitPoints"))), .75f, 2);
        int stack = Stack(d);
        float mass = kg < .1f ? Rules.Weight(kg, stack) : kg;
        var value = Rules.Yield(kg, stack, kind is "Woody" or "Fabric" or "Leathery" or "Organic");
        if (kind == "Woody" && kg >= .1f) value *= Swarm.Wood(p);
        float special = name switch
        {
            "BOR_Sunweave" => 24,
            "BOR_Sunsteel" or "BOR_QuasarAlloyWeave" => 48,
            "BOR_QuasarAlloy" => 96,
            "BOR_Tenebrite" => 192,
            "BOR_Neutronium" => 72,
            _ => 0
        };
        float time = special > 0 ? special / (name == "BOR_Neutronium" ? 5000 : 75) : Rules.Hours(kind) * mass * k / 93.75f;
        bool precious = name != "BOR_Neutronium" && (Factor("Beauty") >= 2 ||
            name is "Gold" or "Silver" or "AC_Pearl" or "AC_Nacre" or "AC_TideCrystal" or "SC_CoinHoard" ||
            m.statBases?.Any(x => x.stat.defName == "RoyalFavorValue" && x.value > 0) == true);
        return new(name, kind, mass, value, time, k, multi ? .75f : 1, precious ? m.BaseMarketValue : 0, special > 0);
    }

    internal static bool Meal(Thing t) => t is not Corpse && t.def.ingestible != null && t.IngestibleNow &&
        (t.def.IsDrug || t.def.ingestible.foodType != FoodTypeFlags.None);
    internal static Material For(Thing t, Pawn p)
    {
        var kg = Math.Max(0, t.GetStatValue(StatDefOf.Mass));
        if (t is Corpse c) return new(t.def.defName, "Organic", kg, 6 * c.InnerPawn.BodySize, 0, 1, 1, 0);
        if (Meal(t))
        {
            float n = Math.Max(0, FoodUtility.NutritionForEater(p, t));
            float penalty = t.def.ingestible.preferability <= FoodPreferability.RawBad ?
                new[] { 1.5f, 1.35f, 1.2f, 1 }[Get(p)?.Rank("Digest") ?? 0] : 1;
            return new(t.def.defName, "Food", Math.Max(.001f, kg), n, Math.Max(.012f, n * .12f) * penalty, 1, 1, 0);
        }
        var actual = t is MinifiedThing mini ? mini.InnerThing : t;
        if (actual is Building b)
        {
            var parts = Corrosion.Parts(b, p, true);
            float remaining = 1 - Corrosion.Of(b).fraction;
            if (parts.Count > 0) return new(b.def.defName, "Mixed", parts.Sum(x => x.Weight) * remaining,
                parts.Sum(x => x.Nutrition), parts.Sum(x => x.Hours) * remaining, 1, 1, 0);
            return new(b.def.defName, "Unknown", Math.Max(.01f, kg), 0, .1f, 1, 1, 0);
        }
        if (t.def.defName == "ChunkSlagSteel" && t.def.smeltProducts?.FirstOrDefault() is { } melt)
            return From(melt.thingDef, melt.thingDef.BaseMass, p).Scale(melt.count);
        return From(t.def, kg, p, t.Stuff);
    }
    internal Material Scale(float n) => this with { Weight = Weight * n, Nutrition = Nutrition * n, Hours = Hours * n, Price = Price * n };
}

internal sealed class Batch : IExposable
{
    internal Thing Item;
    internal int Index = -1;
    internal float Progress;
    internal Material M;
    internal float Initial = -1, Released;
    internal float Condition => Initial >= 0 ? Initial : Wear.Available(Item, M);
    internal float RemainingYield => M.Nutrition * Math.Max(0, Count * Condition - Released);
    internal int Count => Item?.stackCount ?? 1;
    internal float Weight => Count * M.Weight;
    internal bool Danger => M.Name == "BOR_Neutronium" || Item?.TryGetComp<CompExplosive>() != null;
    public void ExposeData()
    {
        Scribe_Values.Look(ref Index, "index", -1);
        Scribe_Values.Look(ref Progress, "progress");
        Scribe_Values.Look(ref Initial, "initialCondition", -1f);
        Scribe_Values.Look(ref Released, "released");
        var (name, kind, w, n, h, k, b, v, s) = M;
        Scribe_Values.Look(ref name, "material");
        Scribe_Values.Look(ref kind, "category");
        Scribe_Values.Look(ref w, "kg");
        Scribe_Values.Look(ref n, "nutrition");
        Scribe_Values.Look(ref h, "hours");
        Scribe_Values.Look(ref k, "k", 1);
        Scribe_Values.Look(ref b, "benefit", 1);
        Scribe_Values.Look(ref v, "price");
        Scribe_Values.Look(ref s, "special");
        M = new(name, kind, w, n, h, k, b, v, s);
    }
}
