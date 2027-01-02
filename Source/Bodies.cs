namespace OmnivorousSlime;

internal static partial class Bodies
{
    static readonly HediffDef Engulfed = DefDatabase<HediffDef>.GetNamedSilentFail("BS_Engulfed");
    internal static Hediff Holder(Pawn p) => Engulfed == null ? null : p.health?.hediffSet?.GetFirstHediffOfDef(Engulfed);
    internal static ThingOwner Inside(Pawn p) => (Holder(p) as IThingHolder)?.GetDirectlyHeldThings();
    internal static IEnumerable<Thing> List(Pawn p) => Inside(p)?.Cast<Thing>() ?? Enumerable.Empty<Thing>();
    internal static (float gross, float charged) Measure(Pawn p, Pawn candidate = null)
    {
        float gross = 0, flesh = 0;
        float? allowance = null;
        void Add(Thing t)
        {
            // RimWorld's Mass already includes clothing, equipment and inventory.
            float kg = t.GetStatValue(StatDefOf.Mass) * t.stackCount;
            gross += kg;
            if (t is Pawn { Dead: false } live && (allowance ??= Symbiont.Extra(p)) > 0)
                flesh += Math.Max(0, kg - MassUtility.GearAndInventoryMass(live));
        }
        foreach (var t in List(p)) Add(t);
        if (candidate != null) Add(candidate);
        return (gross, flesh > 0 ? Rules.ChargedMass(gross, flesh, allowance ?? 0) : gross);
    }
    internal static float Mass(Pawn p) => Measure(p).charged;

    // Check at the point of capture as well as when issuing the order. The
    // target may have picked up gear, or the caster may have shrunk in flight.
    internal static bool BeforeCapture(Hediff __instance, Thing __0, ref bool __result)
    {
        var p = __instance.pawn;
        if (!Active(p)) return true;
        if (Princess.Reason(p, __0) is { } reason)
        {
            TraceLog.Event("capture_blocked", p, $"target={TraceLog.Id(__0)} reason={reason}");
            __result = false;
            return false;
        }
        if (__0 is not Pawn victim || Symbiont.Fits(p, victim, 1.2f)) return true;
        TraceLog.Event("capture_blocked", p, $"target={TraceLog.Id(victim)} body={victim.BodySize:R} size={p.BodySize:R}");
        __result = false;
        return false;
    }

    // A transformation can end with enough free mass but too little room for
    // an individual passenger. Do not eject an unrelated stack in that case.
    internal static bool ReleaseOversized(Pawn p)
    {
        if (Inside(p) is not { } holder) return false;
        float size = p.BodySize;
        var prey = holder.OfType<Pawn>().LastOrDefault(v => !v.Dead && !Rules.FitsBody(size, v.BodySize));
        if (prey == null) return false;
        bool released = Drop(p, prey, "oversized");
        TraceLog.Event("oversized", p, $"prey={TraceLog.Id(prey)} size={size:R} released={released}");
        return true;
    }
    internal static bool Release(Pawn p, bool live)
    {
        var t = List(p).LastOrDefault(t => live ? t is Pawn { Dead: false } : t is not Pawn);
        return Drop(p, t, "automatic");
    }
    internal static void ReleaseAll(Pawn p)
    {
        if (!p.Spawned || Inside(p) is not { } holder) return;
        foreach (var t in holder.Cast<Thing>().ToArray())
        {
            bool ok = Drop(p, t, "gene_lost");
            TraceLog.Event("gene_release", p, $"target={TraceLog.Id(t)} ok={ok}");
        }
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
        if (!__result) return;
        if (__0 is Corpse body)
        {
            BodyRewards.Recaptured(body);
            Ensure(__instance.pawn);
        }
        if (__0 is not Pawn prey) return;
        var p = __instance.pawn;
        var s = Ensure(p);
        s.BeginStruggle(prey);
        s.passengers.Remove(prey.thingIDNumber);
        if (Friend(p, prey)) Track(s, prey);
        if (p.Spawned && (!Rules.FitsBody(p.BodySize, prey.BodySize) || Load(p) > 1.2f * Capacity(p) + .0001f))
        {
            Drop(p, prey, "overload");
            __result = false;
            Reject(T("Добыча не помещается", "Prey will not fit"), p);
        }
    }
}
