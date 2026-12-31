using System.Reflection;
namespace OmnivorousSlime;

// Use one manual portion from the local tank. A slime can also consume
// whole units left below the tank's normal minimum for 1:1 fuels.
internal static class PipeTank
{
    static readonly Type Storage = AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(a => a.GetName().Name == "PipeSystem")?.GetType("PipeSystem.CompResourceStorage");
    static readonly PropertyInfo Amount = Storage?.GetProperty("AmountStored");
    static readonly MethodInfo Portion = Storage?.GetMethod("CurrentManualExtractAmount", Type.EmptyTypes);
    static readonly MethodInfo Draw = Storage?.GetMethod("DrawResource", new[] { typeof(float) });

    internal readonly record struct Tap(ThingComp Source, ThingDef Item, float Stored, float Cost, int Count)
    {
        internal float Weight => Rules.UnitMass(Item.BaseMass, Material.Stack(Item)) * Count;
        internal Tap Limit(int capacity)
        {
            if (Count <= capacity) return this;
            return Cost == Count && capacity > 0 ? this with { Count = capacity, Cost = capacity } : default;
        }
        internal string Describe(Pawn p, Building b)
        {
            string load = Load(p) + Weight > Capacity(p) ? T("\nПерегруз!", "\nOverload!") : "";
            float nutrition = Material.From(Item, Item.BaseMass, p).Nutrition * Count;
            return $"{Item.LabelCap} × {Count}   ·   {Weight:0.###} kg   ·   +{nutrition:0.#####} BM" + load +
                T("\nВ баке останется ", "\nLeft in tank ") + $"{Stored - Cost:0.##} / {Stored:0.##}" +
                T("\nВзрывоопасно. Забрать одну порцию? Корпус останется целым.",
                  "\nExplosive. Take one portion? The tank will stay intact.") +
                (Corrosion.Penalty(b) ? $"\n{b.Faction.Name}  −10" : "");
        }
    }

    private static ThingComp FindStorage(Building b)
    {
        if (Storage == null || b.AllComps == null) return null;
        ThingComp empty = null;
        foreach (var c in b.AllComps)
        {
            if (!Storage.IsInstanceOfType(c)) continue;
            if (Amount?.GetValue(c) is not float value || value != 0) return c;
            empty = c;
        }
        return empty;
    }

    internal static bool Occupied(Building b)
    {
        if (FindStorage(b) is not { } source) return false;
        // An armed tank must resolve its own wick even if the network drains it.
        return Amount?.GetValue(source) is not float value || value != 0 || Ignited(b);
    }

    static bool Ignited(Building b) => b.AllComps.Any(c => c.GetType().FullName == "PipeSystem.CompExplosiveContent"
        && c.GetType().GetField("wickStarted")?.GetValue(c) is true);

    internal static bool TryRead(Building b, out Tap tap)
    {
        tap = default;
        if (FindStorage(b) is not { } source || Draw == null || Ignited(b)) return false;
        try
        {
            var options = source.props.GetType().GetField("extractOptions")?.GetValue(source.props);
            if (options?.GetType().GetField("thing")?.GetValue(options) is not ThingDef product ||
                product.defName is not ("BOR_Neutronium" or "Chemfuel" or "VGE_Astrofuel" or "VGE_OxygenCanister" or "VCHE_Deepchem") ||
                Amount?.GetValue(source) is not float stored || stored <= 0 ||
                Portion?.Invoke(source, null) is not ValueTuple<float, int> portion) return false;
            int normal = options.GetType().GetField("extractAmount")?.GetValue(options) is int amount ? amount : 0;
            float ratio = options.GetType().GetField("ratio")?.GetValue(options) is float r ? r : 0;
            int limit = Math.Min(product.stackLimit, Material.Stack(product));
            var (cost, count) = Rules.Portion(stored, portion.Item1, portion.Item2, limit, normal, ratio);
            if (count == 0) return false;
            tap = new Tap(source, product, stored, cost, count);
            return true;
        }
        catch (Exception e) { TraceLog.Error("tank_read", e); return false; }
    }

    internal static Tap Fit(Pawn p, Tap tap)
    {
        float space = Capacity(p) * 1.2f - Load(p);
        return tap.Limit(Rules.Fit(space, tap.Weight / tap.Count, tap.Count));
    }

    internal static bool Transfer(Processor s, Tap tap, Thing item, Material material)
    {
        // Stage an unspawned item first. Only enqueue it if the actual
        // change in this tank matches the quoted conversion.
        if (item.def != tap.Item || item.stackCount != tap.Count || item.Spawned || item.holdingOwner != null ||
            Amount.GetValue(tap.Source) is not float before || before != tap.Stored ||
            !s.Contents.TryAdd(item, false)) return false;
        try
        {
            Draw.Invoke(tap.Source, new object[] { tap.Cost });
        }
        catch (Exception e) { TraceLog.Error("tank_draw", e); }
        float after = (float)Amount.GetValue(tap.Source);
        bool ok = after == before - tap.Cost;
        TraceLog.Event("tank_draw", s.pawn, $"tank={TraceLog.Id(tap.Source.parent)} item={TraceLog.Id(item)} count={tap.Count} before={before:R} cost={tap.Cost:R} after={after:R} ok={ok}");
        if (!ok) { s.Contents.Remove(item); return false; }
        s.Enqueue(item, material);
        return true;
    }

    internal static bool Siphon(Pawn p, Building b, int approved)
    {
        if (!TryRead(b, out var tap)) return false;
        tap = Fit(p, tap).Limit(approved);
        if (tap.Count <= 0) return false;
        var item = ThingMaker.MakeThing(tap.Item);
        item.stackCount = tap.Count;
        try
        {
            var m = Material.For(item, p);
            if (Rules.Fit(1.2f * Capacity(p) - Load(p), m.Weight, tap.Count) != tap.Count ||
                !Transfer(Ensure(p), tap, item, m)) return false;
            if (Corrosion.Penalty(b)) b.Faction.TryAffectGoodwillWith(Faction.OfPlayer, -10);
            return true;
        }
        finally
        {
            if (item.holdingOwner == null && !item.Spawned && !item.Destroyed) item.Destroy();
        }
    }
}
