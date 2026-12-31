using System.Reflection;
namespace OmnivorousSlime;

internal static partial class Bodies
{
    static readonly HediffDef Engulfed = DefDatabase<HediffDef>.GetNamedSilentFail("BS_Engulfed");
    internal static Hediff Holder(Pawn p) => Engulfed == null ? null : p.health?.hediffSet?.GetFirstHediffOfDef(Engulfed);
    internal static ThingOwner Inside(Pawn p) => (Holder(p) as IThingHolder)?.GetDirectlyHeldThings();
    internal static IEnumerable<Thing> List(Pawn p) => Inside(p)?.Cast<Thing>() ?? Enumerable.Empty<Thing>();
    internal static float Mass(Pawn p)
    {
        float live = 0, other = 0;
        foreach (var t in List(p))
            if (t is Pawn) live += t.GetStatValue(StatDefOf.Mass);
            else other += t.GetStatValue(StatDefOf.Mass) * t.stackCount;
        return other + (live > 0 ? Math.Max(0, live - Symbiont.Extra(p)) : 0);
    }
    // A transformation can end with enough free mass but too little room for
    // an individual passenger. Do not eject an unrelated stack in that case.
    internal static bool ReleaseOversized(Pawn p)
    {
        if (Inside(p) is not { } holder) return false;
        float size = p.BodySize;
        var prey = holder.OfType<Pawn>().LastOrDefault(v => !v.Dead && !Rules.FitsBody(size, v.BodySize));
        if (prey == null) return false;
        bool released = holder.TryDrop(prey, p.Position, p.Map, ThingPlaceMode.Near, out _);
        TraceLog.Event("oversized", p, $"prey={TraceLog.Id(prey)} size={size:R} released={released}");
        return true;
    }
    internal static bool Release(Pawn p, bool live)
    {
        var t = List(p).LastOrDefault(t => (t is Pawn) == live);
        bool ok = t != null && p.Spawned && Inside(p).TryDrop(t, p.Position, p.Map, ThingPlaceMode.Near, out _);
        TraceLog.Event("release", p, $"target={TraceLog.Id(t)} live={live} ok={ok}");
        return ok;
    }
    internal static bool Capture(Pawn p, Thing target)
    {
        if (!target.Spawned || p.Map != target.Map || Engulfed == null) return false;
        var h = Holder(p) ?? p.health.AddHediff(Engulfed);
        if (h == null) return false;
        return (bool)AccessTools.Method(h.GetType(), "Engulf").Invoke(h, new object[] { target });
    }
    internal static void Limit(Hediff __instance, Thing __0, ref bool __result)
    {
        if (!Active(__instance.pawn)) return;
        TraceLog.Event("capture", __instance.pawn, $"target={TraceLog.Id(__0)} ok={__result}");
        if (!__result || __0 is not Pawn prey) return;
        Ensure(__instance.pawn);
        var p = __instance.pawn;
        if (p.Spawned && (!Rules.FitsBody(p.BodySize, prey.BodySize) || Load(p) > 1.2f * Capacity(p) + .0001f))
        {
            Inside(p)?.TryDrop(prey, p.Position, p.Map, ThingPlaceMode.Near, out _);
            __result = false;
            Reject(T("Добыча не помещается", "Prey will not fit"), p);
        }
    }
}
