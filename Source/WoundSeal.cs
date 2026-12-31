using System.Runtime.CompilerServices;

namespace OmnivorousSlime;

// Seal the wound, not the pawn. This leaves severity, missing parts, infection
// risk and medical treatment alone. A later hit merged into a wound reopens it.
internal static class WoundSeal
{
    static readonly ConditionalWeakTable<Hediff_Injury, object> closed = new();

    internal static void Install(Harmony h)
    {
        try
        {
            var t = typeof(Hediff_Injury);
            HarmonyMethod Hook(string name) => new(typeof(WoundSeal), name);
            h.Patch(AccessTools.DeclaredMethod(t, nameof(Hediff_Injury.Heal)), prefix: Hook(nameof(AllowHeal)));
            h.Patch(AccessTools.PropertyGetter(t, nameof(Hediff_Injury.BleedRate)), postfix: Hook(nameof(Bleed)));
            h.Patch(AccessTools.DeclaredMethod(t, nameof(Hediff_Injury.TryMergeWith)), postfix: Hook(nameof(Reopen)));
            h.Patch(AccessTools.DeclaredMethod(t, nameof(Hediff_Injury.ExposeData)), postfix: Hook(nameof(Save)));
        }
        catch (Exception e) { TraceLog.Error("wound_seal", e); }
    }

    static bool AllowHeal(Hediff_Injury __instance)
    {
        var v = __instance.pawn;
        return v?.ParentHolder is not Hediff h || h.pawn == null || Bodies.Holder(h.pawn) != h ||
            Get(h.pawn)?.passengers.ContainsKey(v.thingIDNumber) != true;
    }

    internal static void Close(Pawn p, Pawn v)
    {
        if (v.health?.hediffSet is not { } set || v.Dead) return;
        foreach (var wound in set.hediffs.OfType<Hediff_Injury>().Where(x => x.BleedRate > 0).ToArray())
        {
            closed.GetOrCreateValue(wound);
            v.health.Notify_HediffChanged(wound);
            TraceLog.Event("sealed", p, $"target={TraceLog.Id(v)} injury={wound.def.defName} severity={wound.Severity:R}");
        }
    }

    static void Bleed(Hediff_Injury __instance, ref float __result)
    {
        if (__result > 0 && closed.TryGetValue(__instance, out _)) __result = 0;
    }
    static void Reopen(Hediff_Injury __instance, bool __result)
    {
        if (__result && closed.Remove(__instance)) __instance.pawn?.health?.Notify_HediffChanged(__instance);
    }
    static void Save(Hediff_Injury __instance)
    {
        if (Scribe.mode is not (LoadSaveMode.LoadingVars or LoadSaveMode.Saving)) return;
        bool value = closed.TryGetValue(__instance, out _);
        Scribe_Values.Look(ref value, "os_sealed");
        if (Scribe.mode != LoadSaveMode.LoadingVars) return;
        if (value) closed.GetOrCreateValue(__instance);
        else closed.Remove(__instance);
    }
}
