using System.Reflection;
using System.Linq.Expressions;
namespace OmnivorousSlime;

// Optional runtime bridge to Divine Bio. Mutations stay on the original gene.
internal static class Symbiont
{
    static MethodInfo gene, capture, consume, identity, animal;
    static readonly Dictionary<string, (MethodInfo method, Delegate selector)> selectors = new();
    static bool installed;
    internal static void Install(Harmony h)
    {
        try
        {
            Type TypeOf(string n) => AccessTools.TypeByName("Biodivino." + n) ?? throw new TypeLoadException(n);
            MethodInfo Method(string t, string n) => AccessTools.Method(TypeOf(t), n) ?? throw new MissingMethodException(t, n);
            gene = Method("UtilSimbionte", "GeneDe");
            capture = Method("IdentidadeSimbionte", "Capturar");
            consume = Method("DevorarUtil", "AbsorverDe");
            identity = Method("DevorarUtil", "IdentidadeDe");
            animal = Method("AnimalUtil", "ParasitaDe");
            foreach (string k in new[] { "multGanhoDigestao", "multDigestao", "bonusLimiteRegurgito", "bonusTamanhoEngolir", "curaDigerindo", "curaAliadoEngolido", "engolirAoPuxar" })
            {
                var arg = Expression.Parameter(TypeOf("ModSimbionteDef"));
                var fn = Expression.Lambda(Expression.Field(arg, k), arg).Compile();
                selectors[k] = (Method("MutacaoUtil", k.StartsWith("mult") ? "Mult" : "Soma"), fn);
            }
            h.Patch(Method("CompEstomago", "Engolir"), prefix: new HarmonyMethod(typeof(Symbiont), nameof(Route)));
            h.Patch(AccessTools.DeclaredMethod(typeof(Pawn), "Kill"), prefix: new HarmonyMethod(typeof(Symbiont), nameof(Death)));
            installed = true;
            h.Patch(AccessTools.DeclaredMethod(TypeOf("CompAbilityEffect_Biomassa"), "Apply", new[] { typeof(LocalTargetInfo), typeof(LocalTargetInfo) }), prefix: new HarmonyMethod(typeof(Symbiont), nameof(AbilityRoute)));
            h.Patch(AccessTools.Method(typeof(Ability), "GizmosVisible"), postfix: new HarmonyMethod(typeof(Symbiont), nameof(OneCommand)));
        }
        catch (Exception e) { Log.Warning("[Omnivorous Slime] Divine Bio integration: " + e); }
    }
    static object GeneOf(Pawn p) => installed && p != null ? gene.Invoke(null, new object[] { p }) : null;
    internal static float Mod(Pawn p, string k)
    {
        try
        {
            if (GeneOf(p) is { } g && selectors.TryGetValue(k, out var pair))
                return (float)pair.method.Invoke(null, new[] { g, pair.selector });
        }
        catch (Exception e) { Log.WarningOnce("[Omnivorous Slime] Mutation: " + e.Message, 713966); }
        return k.StartsWith("mult") ? 1 : 0;
    }
    internal static bool Voracious(Pawn p) => installed && (Mod(p, "multDigestao") != 1 || Mod(p, "bonusTamanhoEngolir") > 0 || Mod(p, "curaAliadoEngolido") > 0);
    internal static float Extra(Pawn p) => 60 * Mod(p, "bonusTamanhoEngolir");
    internal static bool Fits(Pawn p, Pawn v, float max)
    {
        if (p == v || v.Dead || !Rules.FitsBody(p.BodySize, v.BodySize)) return false;
        float other = 0, live = v.GetStatValue(StatDefOf.Mass);
        foreach (var x in Bodies.List(p)) if (x is Pawn) live += x.GetStatValue(StatDefOf.Mass);
        else other += x.GetStatValue(StatDefOf.Mass) * x.stackCount;
        return (Get(p)?.Mass ?? 0) + other + Math.Max(0, live - Extra(p)) <= Capacity(p) * max + .0001f;
    }
    static bool Route(ThingComp __instance, Pawn __0, ref bool __result)
    {
        if (!installed || __instance.parent is not Pawn p || !Active(p)) return true;
        __result = __0 != null && Fits(p, __0, 1) && Bodies.Capture(p, __0);
        return false;
    }
    static void OneCommand(Ability __instance, ref bool __result)
    {
        if (__result && __instance.def.defName == "BD_Engolir" && Active(__instance.pawn)) __result = false;
    }
    static bool AbilityRoute(CompAbilityEffect __instance, LocalTargetInfo __0)
    {
        var p = __instance.parent.pawn;
        if (!Active(p) || __instance.parent.def.defName != "BD_Engolir") return true;
        if (__0.Pawn is { } v && Fits(p, v, 1.2f)) Bodies.Capture(p, v);
        return false;
    }
    internal static void Resist(Pawn p, Pawn v, int delta)
    {
        if (!installed) return;
        try
        {
            if (GeneOf(p) is not { } a || GeneOf(v) is not { } b) return;
            int Pure(object g) => (int)AccessTools.Property(g.GetType(), "Pureza").GetValue(g);
            int Level(object g) => (int)AccessTools.Field(g.GetType(), "nivel").GetValue(g);
            int diff = Pure(b) - Pure(a);
            if (diff < -2) return;
            var organ = p.health.hediffSet.GetNotMissingParts().FirstOrDefault(x => x.def.defName is "BS_SlimeBigStomach" or "Stomach") ?? p.RaceProps.body.corePart;
            float hp = p.health.hediffSet.GetPartHealth(organ);
            bool release = diff > 2 && HolderAge(p) >= 180;
            float hit = release ? hp - 1 : Math.Min(hp - 1, (Level(b) - Level(a)) * .2f * delta / 60);
            if (release) Bodies.Inside(p)?.TryDrop(v, p.Position, p.Map, ThingPlaceMode.Near, out _);
            if (hit > 0) p.TakeDamage(new DamageInfo(DamageDefOf.Crush, hit, 999, -1, v, organ));
        }
        catch (Exception e) { Log.WarningOnce("[Omnivorous Slime] Resistance: " + e.Message, 713982); }
    }
    static int HolderAge(Pawn p) => Bodies.Holder(p)?.ageTicks ?? 0;
    static int Id(object g) => (int)(AccessTools.Field(g.GetType(), "idSimbionte")?.GetValue(g) ?? 0);
    static void Death(Pawn __instance, DamageInfo? __0)
    {
        if (!installed || __instance.Dead || __instance.ParentHolder is not Hediff h ||
            !Active(h.pawn) || h != Bodies.Holder(h.pawn) || __0?.Instigator != h.pawn) return;
        try
        {
            var v = __instance;
            var p = h.pawn;
            if (GeneOf(p) is not { } own || GeneOf(v) is not Gene prey || (Id(own) != 0 && Id(own) == Id(prey))) return;
            object id = capture.Invoke(null, new object[] { v, prey });
            if (id == null) return;
            if (animal.Invoke(null, new object[] { v }) is Hediff parasite) v.health.RemoveHediff(parasite);
            else if (v.genes?.GenesListForReading.Contains(prey) == true) v.genes.RemoveGene(prey);
            else return;
            consume.Invoke(null, new[] { p, id });
        }
        catch (Exception e) { Log.WarningOnce("[Omnivorous Slime] Host: " + e, 713968); }
    }
    internal static void Sample(Pawn p, Thing t)
    {
        try
        {
            if (GeneOf(p) is { } own && identity.Invoke(null, new object[] { t }) is { } id && (Id(own) == 0 || Id(own) != Id(id)))
                consume.Invoke(null, new[] { p, id });
        }
        catch (Exception e) { Log.WarningOnce("[Omnivorous Slime] Sample: " + e, 713967); }
    }
    internal static float Digest(Pawn p, Pawn prey, float amount)
    {
        if (prey.Corpse is { } body) Sample(p, body);
        return amount * Mod(p, "multGanhoDigestao");
    }
}
