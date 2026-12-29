using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace OmnivorousSlime;

// Optional. No assembly reference to Divine Bio and no mutation lookup without it.
internal static class Swarm
{
    private sealed class Claim
    {
        public int Killer;
        public float Remaining = 1;
        public bool Claimed;
    }

    private static readonly ConditionalWeakTable<Corpse, Claim> Claims = new();
    private static MethodInfo lookup, effect, remainder;
    private static bool installed;

    internal static void Install(Harmony h)
    {
        try
        {
            var gene = AccessTools.TypeByName("Biodivino.Gene_Enxame");
            var map = AccessTools.TypeByName("Biodivino.MapComponent_Enxame");
            var util = AccessTools.TypeByName("Biodivino.EnxameUtil");
            if (gene == null || map == null || util == null) throw new TypeLoadException("Divine Bio swarm");
            lookup = AccessTools.Method(util, "De", new[] {typeof(Pawn)});
            effect = AccessTools.Method(gene, "Efeito", new[] {typeof(string)});
            remainder = AccessTools.Method(map, "Resto", new[] {typeof(Corpse)});
            if (lookup == null || effect == null || remainder == null) throw new MissingMethodException("Divine Bio");
            HarmonyMethod Hook(string name) => new(typeof(Swarm), name);
            h.Patch(AccessTools.DeclaredMethod(typeof(Corpse), nameof(Corpse.ExposeData)), postfix: Hook(nameof(Save)));
            h.Patch(AccessTools.Method(map, "Gastar", new[] {typeof(Corpse),typeof(float)}), prefix: Hook(nameof(Feast)));
            h.Patch(AccessTools.DeclaredMethod(typeof(Pawn), nameof(Pawn.Kill)),
                    prefix: Hook(nameof(BeforeKill)), postfix: Hook(nameof(AfterKill)));
            installed = true;
        }
        catch (Exception ex)
        {
            Log.Warning("[Omnivorous Slime] Swarm compatibility disabled: " + ex.Message);
        }
    }

    private static bool Fresh(Pawn pawn)
    {
        if (!installed || pawn?.genes == null) return false;
        try
        {
            var colony = lookup.Invoke(null, new object[] { pawn });
            return colony != null && (float)effect.Invoke(colony, new object[] { "carneFresca" }) > 0;
        }
        catch (Exception ex)
        {
            Log.WarningOnce("[Omnivorous Slime] Cannot read Fresh Meat: " + ex.Message, 14476111);
            return false;
        }
    }

    private static void BeforeKill(Pawn __instance, out bool __state) => __state = !__instance.Dead;

    private static void AfterKill(Pawn __instance, DamageInfo? __0, bool __state)
    {
        // Both EngulfHediff.AttackInnerThing and TryKill supply the enclosing
        // pawn as Instigator. Mere presence inside a stomach is never proof.
        if (!__state || !__instance.Dead || __instance.Corpse is not { } body ||
            __0?.Instigator is not Pawn killer || killer == __instance || !Fresh(killer)) return;
        Claims.GetOrCreateValue(body).Killer = killer.thingIDNumber;
    }

    private static void Feast(object __instance, Corpse __0, float __1)
    {
        if (!installed || __0 == null || __1 <= 0) return;
        try
        {
            float before = (float)remainder.Invoke(__instance, new object[] { __0 });
            var claim = Claims.GetOrCreateValue(__0);
            claim.Remaining *= before > 0 ? Math.Clamp(1 - __1 / before, 0, 1) : 0;
        }
        catch (Exception ex)
        {
            Log.WarningOnce("[Omnivorous Slime] Cannot measure Feast: " + ex.Message, 14476112);
        }
    }

    private static void Save(Corpse __instance)
    {
        if (!installed || Scribe.mode is not (LoadSaveMode.LoadingVars or LoadSaveMode.Saving)) return;
        if (!Claims.TryGetValue(__instance, out var state))
        {
            if (Scribe.mode == LoadSaveMode.Saving) return;
            state = new Claim();
        }
        Scribe_Values.Look(ref state.Killer, "os_freshMeatKiller");
        Scribe_Values.Look(ref state.Remaining, "os_remaining", 1f);
        Scribe_Values.Look(ref state.Claimed, "os_bodyClaimed");
        if (Scribe.mode == LoadSaveMode.LoadingVars && (state.Killer != 0 || state.Remaining < 1 || state.Claimed))
            Claims.AddOrUpdate(__instance, state);
    }

    internal static float BodyNutrition(Pawn eater, Pawn prey)
    {
        if (prey.Corpse is not { } body) return 0;
        var claim = Claims.GetOrCreateValue(body);
        if (claim.Claimed) return 0;
        claim.Claimed = true;
        return Metabolism.BodyYield(prey.BodySize, claim.Remaining, Fresh(eater), eater.thingIDNumber, claim.Killer);
    }
}
