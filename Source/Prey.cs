namespace OmnivorousSlime;

internal static partial class Bodies
{
    internal static void Install(Harmony h)
    {
        var t = Engulfed?.hediffClass;
        if (t == null) return;
        void Hook(string method, string fn, bool after = false)
        {
            try
            {
                var m = new HarmonyMethod(typeof(Bodies), fn);
                h.Patch(AccessTools.Method(t, method), prefix: after ? null : m, postfix: after ? m : null);
            }
            catch (Exception e) { Log.Warning($"[Omnivorous Slime] {fn}: {e.Message}"); }
        }
        Hook("DestroyCorpse", nameof(Recover));
        Hook("TryKill", nameof(Shelter));
        Hook("AttackInnerThing", nameof(Acid));
        Hook("AttackInnerThing", nameof(RecoverHealth), true);
    }
    static bool Friend(Pawn p, Pawn other) => other != null && p.Faction != null &&
        other.Faction == p.Faction && !other.IsPrisoner && !other.HostileTo(p);
    static bool Shelter(Hediff __instance, Pawn __3, ref bool __result)
    {
        if (!Active(__instance.pawn) || !Friend(__instance.pawn, __3)) return true;
        __result = true; // Skip both sides of the attack loop for protected passengers.
        return false;
    }
    static void Heal(Pawn p, float amount)
    {
        if (amount <= 0 || p.Dead) return;
        var wound = p.health.hediffSet.hediffs.OfType<Hediff_Injury>().FirstOrDefault(x => !x.IsPermanent());
        wound?.Heal(Math.Min(amount, wound.Severity));
    }
    static void Acid(Hediff __instance, ref float __0, Thing __2, out float __state)
    {
        __state = -1;
        if (!Active(__instance.pawn) || __2 is not Pawn v) return;
        __0 *= Symbiont.Mod(__instance.pawn, "multDigestao");
        if (Symbiont.Mod(__instance.pawn, "curaDigerindo") > 0)
            __state = v.health.hediffSet.hediffs.OfType<Hediff_Injury>().Sum(w => w.Severity);
    }
    static void RecoverHealth(Hediff __instance, Thing __2, float __state)
    {
        if (__state < 0 || __2 is not Pawn v || v.Destroyed) return;
        float inflicted = v.health.hediffSet.hediffs.OfType<Hediff_Injury>().Sum(w => w.Severity) - __state;
        Heal(__instance.pawn, inflicted * Symbiont.Mod(__instance.pawn, "curaDigerindo"));
    }
    internal static void Update(Processor s, int delta)
    {
        var p = s.pawn;
        if (Inside(p) == null) { s.damageHeld = 0; return; }
        foreach (var v in List(p).OfType<Pawn>().ToArray())
        {
            if (Friend(p, v)) Heal(v, Symbiont.Mod(p, "curaAliadoEngolido") * delta / 60);
            else Symbiont.Resist(p, v, delta);
        }
    }

    // Move actual possessions out before Big and Small disposes of the corpse.
    static void Recover(Hediff __instance, Corpse __0)
    {
        var p = __instance.pawn;
        if (!Active(p) || __0?.InnerPawn is not { } v || !p.Spawned) return;
        var s = Ensure(p);
        foreach (var holder in new IThingHolder[] { v.inventory, v.equipment, v.apparel })
        {
            if (holder?.GetDirectlyHeldThings() is not { } inventory) continue;
            foreach (var t in inventory.Cast<Thing>().ToArray())
            {
                if (t.questTags?.Count > 0 || !t.def.destroyable || t.def.defName.EndsWith("Bladelink") ||
                    t.def.defName is "AC_ActiveNeuralStack" or "AC_ArchotechStack" or "Mechlink" ||
                    t is IThingHolder || t.def.IsDrug || t.TryGetComp<CompExplosive>() != null)
                {
                    inventory.TryDrop(t, p.Position, p.Map, ThingPlaceMode.Near, out _);
                    continue;
                }
                s.Store(t, t.stackCount, Material.For(t, p));
            }
        }
        foreach (var implant in v.health.hediffSet.hediffs.ToArray())
        {
            if (implant.Part == null || v.health.hediffSet.PartIsMissing(implant.Part)) continue;
            if (implant.def.defName == "MechlinkImplant" && DefDatabase<ThingDef>.GetNamedSilentFail("Mechlink") is { } mech)
            {
                if (GenPlace.TryPlaceThing(ThingMaker.MakeThing(mech), p.Position, p.Map, ThingPlaceMode.Near))
                    v.health.RemoveHediff(implant);
            }
            if (implant.GetType().Name != "Hediff_NeuralStack") continue;
            try
            {
                var method = AccessTools.Method(implant.GetType(), "SpawnStack");
                if (method?.GetParameters().Length == 6)
                    method.Invoke(implant, new object[] { false, ThingPlaceMode.Near, null, false, p.Map, false });
            }
            catch (Exception e) { Log.WarningOnce("[Omnivorous Slime] Neural stack: " + e.Message, 713983); }
        }
    }
}
