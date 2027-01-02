namespace OmnivorousSlime;

// Numbers are for one item or one fractional building component at body size 1.
internal record struct Material(string Name, string Kind, float Weight, float Nutrition,
    float Hours, float K, float Benefit, float Price, bool Special = false)
{
    internal bool Organic => Kind is "Woody" or "Fabric" or "Leathery" or "Organic";
    internal bool Food => Kind == "Food";
    internal int Priority => Food ? 0 : Organic ? 1 : 2;
    internal Material[] Parts { get; init; }
    // A flat product can contain both types of ingredient even when its
    // digestion uses a single phase. Old saves only stored Price and Benefit.
    internal float? UniversalPrice { get; init; }
    internal PreciousValue Valuables => Parts != null ? SumValues(Parts) :
        UniversalPrice is { } u ? new PreciousValue(Price, u) : PreciousValue.Raw(Name, Price, Benefit);
    internal static PreciousValue SumValues(IEnumerable<Material> parts)
    {
        PreciousValue result = default;
        foreach (var part in parts) result += part.Valuables;
        return result;
    }
    internal bool Tenebrite => Name == TenebriteRules.Crystal || Parts?.Any(x => x.Name == TenebriteRules.Crystal) == true;
    internal float Share => Parts == null ? 1 : Weight / Math.Max(.000001f, Parts.Sum(x => x.Weight));
    internal float TenebriteWork => Parts == null ? (Tenebrite ? Hours : 0) :
        Parts.Where(x => x.Name == TenebriteRules.Crystal).Sum(x => x.Hours) * Share;
    internal static int Stack(ThingDef d) => StackLimits.Resolve(d.defName, d.stackLimit);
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
        float mass = Rules.UnitMass(kg, stack);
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
            (m.statBases?.Any(x => x.stat.defName == "RoyalFavorValue" && x.value > 0) == true &&
             (s != null || (!m.IsWeapon && !m.IsApparel && m.CostList.NullOrEmpty() && m.CostStuffCount == 0))));
        float price = precious
            ? m.statBases?.FirstOrDefault(x => x.stat.defName == "MarketValue")?.value ?? m.BaseMarketValue : 0;
        return new(name, kind, mass, value, time, k, multi ? PreciousValue.UniversalFactor : 1, price, special > 0);
    }

    internal static bool Meal(Thing t) => t is not (Corpse or MinifiedThing or Building) && t.def.ingestible != null && t.IngestibleNow &&
        (t.def.IsDrug || t.def.ingestible.foodType != FoodTypeFlags.None);
    internal static Material For(Thing t, Pawn p)
    {
        var kg = Math.Max(0, t.GetStatValue(StatDefOf.Mass));
        if (t is Corpse c) return new(t.def.defName, "Organic", kg, 6 * c.InnerPawn.BodySize, 0, 1, 1, 0);
        // The ingredients configure the future creature, not the contents of its heart.
        if (Obsidia.Heart(t) != null) return Obsidia.Core(t.def.defName, kg, Stack(t.def));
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
            if (parts.Count > 0 && remaining > 0) return Combine(b.def.defName, parts, remaining);
            return InertBuilding(b.def.defName, kg);
        }
        if (t.def.defName == "ChunkSlagSteel" && t.def.smeltProducts?.FirstOrDefault() is { } melt)
            return From(melt.thingDef, melt.thingDef.BaseMass, p).Scale(melt.count);
        // The rock is not itself a building material. Use the actual block
        // definition for hardness and type, without also awarding the blocks.
        if (t.def.stuffProps == null && t.def.butcherProducts?.FirstOrDefault(x =>
            x.thingDef?.stuffProps?.categories?.Any(c => c.defName == "Stony") == true) is { } block)
            return From(block.thingDef, kg, p);

        var d = t.def;
        if (kg >= .1f && d.stuffProps == null && !d.IsDrug && t.TryGetComp<CompExplosive>() == null &&
            d.CostList is { Count: > 0 } costs && (costs.Count > 1 || t.Stuff != null ||
            costs[0].thingDef?.defName == TenebriteRules.Crystal))
        {
            var parts = new List<Material>();
            void Add(ThingDef material, float count)
            {
                if (material == null || count <= 0) return;
                parts.Add(From(material, Math.Max(0, material.BaseMass), p).Scale(count));
            }
            if (t.Stuff != null) Add(t.Stuff, d.CostStuffCount / Math.Max(.001f, t.Stuff.VolumePerUnit));
            foreach (var cost in costs) Add(cost.thingDef, cost.count);
            float total = parts.Sum(x => x.Weight);
            // Ingredient ratios estimate composition, not the weight of the consumed recipe.
            if (total > 0 && (parts.Count > 1 || parts[0].Tenebrite))
            {
                float factor = kg / total;
                // A heavy finished item cannot contain more crystals than
                // its recipe. Keep its full load even when the dose is capped.
                return Combine(d.defName, parts.Select(x => x.Tenebrite && factor > 1
                    ? x with { Weight = x.Weight * factor } : x.Scale(factor) with { Price = x.Price }), 1);
            }
        }
        // A single-stuff product is not necessarily one crystal. Match the
        // quantity in the finished mass, capped by any known recipe cost.
        if (t.Stuff is { defName: TenebriteRules.Crystal } crystal && crystal.BaseMass > 0)
        {
            float units = kg / crystal.BaseMass;
            if (d.CostStuffCount > 0) units = Math.Min(units, d.CostStuffCount / Math.Max(.001f, crystal.VolumePerUnit));
            if (units > 0)
                return From(crystal, crystal.BaseMass, p).Scale(units) with { Weight = kg };
        }
        var result = From(d, kg, p, t.Stuff);
        if (d.stuffProps != null || d.IsDrug || d.defName == "BOR_Neutronium") return result;
        // Count paid ingredients independently of the final item's weight,
        // quality and market value. Do not change the digestion phases.
        if (t.Stuff != null && d.CostStuffCount > 0)
            result.Price *= d.CostStuffCount / Math.Max(.001f, t.Stuff.VolumePerUnit);
        if (d.CostList is not { Count: > 0 } list) return result;
        var paid = t.Stuff == null ? default : result.Valuables;
        foreach (var cost in list)
            if (cost.thingDef is { } raw && cost.count > 0)
                paid += From(raw, raw.BaseMass, p).Valuables.Scale(cost.count);
        return result with { Price = paid.Regular, UniversalPrice = paid.Universal };
    }

    internal static Material InertBuilding(string name, float kg) =>
        new(name, "NoYield", Math.Max(.01f, kg), 0, .1f, 1, 0, 0);

    internal static Material Combine(string name, IEnumerable<Material> parts, float remaining)
    {
        var ordered = parts.OrderBy(x => x.Priority).ToArray();
        // Keep full nutrition here. The physical condition is applied exactly once by Batch.
        return new Material(name, "Mixed", ordered.Sum(x => x.Weight) * remaining, ordered.Sum(x => x.Nutrition),
            ordered.Sum(x => x.Hours) * remaining, 1, 1, 0) { Parts = ordered };
    }
    internal Material Scale(float n) => this with
    {
        Weight = Weight * n, Nutrition = Nutrition * n, Hours = Hours * n,
        Price = Price * n, UniversalPrice = UniversalPrice * n
    };
}

internal sealed class Batch : IExposable
{
    internal Thing Item;
    internal int Index = -1, ItemId = -1;
    internal bool ReturnOnly => M.Kind == "ReturnOnly";
    internal float Progress;
    internal Material M;
    internal int Phase;
    internal Material Current => M.Parts == null ? M : M.Parts[Phase];
    internal bool MoreParts => M.Parts != null && Phase + 1 < M.Parts.Length;
    internal float WorkingShare => M.Share;
    internal float RemainingTenebriteWork
    {
        get
        {
            if (!M.Tenebrite) return 0;
            float work = Current.TenebriteWork * Math.Max(0, 1 - Progress);
            if (M.Parts != null)
                for (int i = Phase + 1; i < M.Parts.Length; i++) work += M.Parts[i].TenebriteWork;
            return work * WorkingShare + M.TenebriteWork * (Count - 1);
        }
    }
    internal float UnitProgress
    {
        get
        {
            if (M.Parts == null || M.Nutrition <= 0) return Progress;
            float done = Current.Nutrition * Progress;
            for (int i = 0; i < Phase; i++) done += M.Parts[i].Nutrition;
            return Math.Clamp(done / M.Nutrition, 0, 1);
        }
    }
    internal float Initial = -1, Released;
    internal float Condition => Initial >= 0 ? Initial : Wear.Available(Item, M);
    internal float RemainingYield => M.Nutrition * Math.Max(0, Count * Condition - Released);
    internal int Count => Item?.stackCount ?? 1;
    internal float Weight => Count * M.Weight;
    internal bool Danger => Item?.def.defName == "BOR_Neutronium" || Item?.TryGetComp<CompExplosive>() != null;
    public void ExposeData()
    {
        Scribe_Values.Look(ref Index, "index", -1);
        Scribe_Values.Look(ref ItemId, "itemId", -1);
        Scribe_Values.Look(ref Progress, "progress");
        Scribe_Values.Look(ref Initial, "initialCondition", -1f);
        Scribe_Values.Look(ref Released, "released");
        Scribe_Values.Look(ref Phase, "phase");
        M = ExposeMaterial(M);
        // Keep the ingredient snapshots independent of later recipe or stack patches.
        int count = M.Parts?.Length ?? 0;
        Scribe_Values.Look(ref count, "partCount");
        if (count > 0)
        {
            var parts = M.Parts ?? new Material[count];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!Scribe.EnterNode("ingredient" + i)) continue;
                try { parts[i] = ExposeMaterial(parts[i]); }
                finally { Scribe.ExitNode(); }
            }
            M = M with { Parts = parts };
            Phase = Math.Clamp(Phase, 0, count - 1);
        }
    }

    private static Material ExposeMaterial(Material m)
    {
        var (name, kind, w, n, h, k, b, v, s) = m;
        Scribe_Values.Look(ref name, "material");
        Scribe_Values.Look(ref kind, "category");
        Scribe_Values.Look(ref w, "kg");
        Scribe_Values.Look(ref n, "nutrition");
        Scribe_Values.Look(ref h, "hours");
        Scribe_Values.Look(ref k, "k", 1);
        Scribe_Values.Look(ref b, "benefit", 1);
        Scribe_Values.Look(ref v, "price");
        float extra = m.UniversalPrice ?? -1;
        Scribe_Values.Look(ref extra, "universalPrice", -1f);
        Scribe_Values.Look(ref s, "special");
        return new Material(name, kind, w, n, h, k, b, v, s) { Parts = m.Parts, UniversalPrice = extra < 0 ? null : extra };
    }
}
