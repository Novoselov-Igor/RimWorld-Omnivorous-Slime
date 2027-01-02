using System.Reflection;

namespace OmnivorousSlime;

// Optional. No assembly reference to Divine Bio and no mutation lookup without it.
internal static class Swarm
{
    private static MethodInfo lookup, effect, remainder;
    private static bool installed;

    internal static void Install(Harmony h)
    {
        Symbiont.Install(h);
        Princess.Install();
        try
        {
            var gene = AccessTools.TypeByName("Biodivino.Gene_Enxame");
            var map = AccessTools.TypeByName("Biodivino.MapComponent_Enxame");
            var util = AccessTools.TypeByName("Biodivino.EnxameUtil");
            if (gene == null || map == null || util == null) throw new TypeLoadException("Divine Bio swarm");
            lookup = AccessTools.Method(util, "De", new[] { typeof(Pawn) });
            effect = AccessTools.Method(gene, "Efeito", new[] { typeof(string) });
            remainder = AccessTools.Method(map, "Resto", new[] { typeof(Corpse) });
            if (lookup == null || effect == null || remainder == null) throw new MissingMethodException("Divine Bio");
            HarmonyMethod Hook(string name) => new(typeof(Swarm), name);
            h.Patch(AccessTools.Method(map, "Gastar", new[] { typeof(Corpse), typeof(float) }), prefix: Hook(nameof(Feast)));
            installed = true;
        }
        catch (Exception ex)
        {
            Log.Warning("[Omnivorous Slime] Swarm compatibility disabled: " + ex.Message);
        }
    }

    internal static float Wood(Pawn p) => 1 + Boost(p, "madeiraRende");
    internal static bool Fresh(Pawn p) => Boost(p, "carneFresca") > 0;
    private static float Boost(Pawn pawn, string key)
    {
        if (!installed || pawn?.genes == null) return 0;
        try
        {
            var colony = lookup.Invoke(null, new object[] { pawn });
            return colony == null ? 0 : (float)effect.Invoke(colony, new object[] { key });
        }
        catch (Exception ex)
        {
            Log.WarningOnce("[Omnivorous Slime] Cannot read Fresh Meat: " + ex.Message, 14476111);
            return 0;
        }
    }

    private static void Feast(object __instance, Corpse __0, float __1)
    {
        if (!installed || __0 == null || __1 <= 0) return;
        try
        {
            float before = (float)remainder.Invoke(__instance, new object[] { __0 });
            var claim = BodyRewards.For(__0);
            claim.Spend(before, __1);
        }
        catch (Exception ex)
        {
            Log.WarningOnce("[Omnivorous Slime] Cannot measure Feast: " + ex.Message, 14476112);
        }
    }
}
