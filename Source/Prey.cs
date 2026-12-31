using System.Reflection.Emit;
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
        Hook("Tick", nameof(CanDigest));
        try
        {
            h.Patch(AccessTools.DeclaredMethod(t, "Tick"), transpiler: new HarmonyMethod(typeof(Bodies), nameof(GuardDamage)));
        }
        catch (Exception e) { TraceLog.Error("corpse_damage", e); }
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

    // Big and Small ejects items onto the map while processing its holder.
    // Wait for a real map. A disabled gene must not bypass our recovery code.
    static bool CanDigest(Hediff __instance)
    {
        var p = __instance.pawn;
        if (p?.genes?.GetGene(OS_Absorption) == null && Get(p) == null) return true;
        return p.Spawned && Active(p);
    }

    // BS damages a corpse before calling DestroyCorpse at <20 HP. Preserve
    // the final hit point so a large acid hit cannot bypass that handoff.
    static IEnumerable<CodeInstruction> GuardDamage(IEnumerable<CodeInstruction> instructions)
    {
        var damage = AccessTools.Method(typeof(Thing), nameof(Thing.TakeDamage));
        foreach (var op in instructions)
        {
            if (!op.Calls(damage)) { yield return op; continue; }
            yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(op);
            yield return CodeInstruction.Call(typeof(Bodies), nameof(DamageInside));
        }
    }

    static DamageWorker.DamageResult DamageInside(Thing t, DamageInfo hit, Hediff holder)
    {
        if (t is Corpse && Active(holder.pawn))
        {
            if (t.HitPoints < 20) return new DamageWorker.DamageResult();
            hit.SetAmount(Math.Min(hit.Amount, t.HitPoints - 1));
        }
        return t.TakeDamage(hit);
    }

    internal static bool Unique(Thing t) => Rules.Unique(t.def.defName);

    internal static bool HasCargo(Thing t) =>
        (t is IThingHolder holder && holder.GetDirectlyHeldThings()?.Count > 0) ||
        (t is ThingWithComps c && c.AllComps?.OfType<IThingHolder>().Any(x => x.GetDirectlyHeldThings()?.Count > 0) == true);

    internal static bool Keep(Thing t) => t.questTags?.Count > 0 || !t.def.destroyable || Unique(t) ||
        t is IThingHolder || HasCargo(t) || t.def.IsDrug || t.TryGetComp<CompExplosive>() != null ||
        t.def.defName is "BOR_Neutronium" or "BOR_Tenebrite";

    // Only let BS clear the body and award nutrition once every possession
    // has a destination. Failure returns the original corpse for retrieval.
    static bool Recover(Hediff __instance, Corpse __0)
    {
        var p = __instance.pawn;
        if (!Active(p)) return true;
        if (!p.Spawned || __0?.InnerPawn is not { } v) return false;
        var s = Ensure(p);
        bool Stop(string reason)
        {
            bool released = Inside(p)?.TryDrop(__0, p.Position, p.Map, ThingPlaceMode.Near, out _) == true;
            TraceLog.Event("recovery_blocked", p, $"body={TraceLog.Id(__0)} reason={reason} released={released}");
            if (released) Reject(T("Не удалось извлечь всё содержимое. Слизь выпустила тело.",
                                   "Could not recover all contents. The slime released the corpse."), p);
            return false;
        }
        try
        {
            foreach (var holder in new IThingHolder[] { v.inventory, v.equipment, v.apparel })
            {
                if (holder?.GetDirectlyHeldThings() is not { } inventory) continue;
                foreach (var t in inventory.Cast<Thing>().ToArray())
                {
                    bool queued = !Keep(t) && s.Store(t, t.stackCount, Material.For(t, p));
                    if (!queued && !s.Protect(t)) return Stop("cargo");
                    TraceLog.Event("recovered", p, $"body={TraceLog.Id(__0)} item={TraceLog.Id(t)} queued={queued}");
                }
                if (inventory.Count != 0) return Stop("inventory");
            }
            foreach (var implant in v.health.hediffSet.hediffs.ToArray())
            {
                if (implant.Part == null || v.health.hediffSet.PartIsMissing(implant.Part)) continue;
                if (implant.def.defName == "MechlinkImplant")
                {
                    if (DefDatabase<ThingDef>.GetNamedSilentFail("Mechlink") is not { } def) return Stop("mech_def");
                    var link = (Mechlink)ThingMaker.MakeThing(def);
                    link.sentMechsToPlayer = v.IsColonist || v.IsPrisoner || v.IsSlave || v.IsQuestLodger();
                    if (!s.Protect(link)) { link.Destroy(); return Stop("mechlink"); }
                    v.health.RemoveHediff(implant);
                    TraceLog.Event("implant", p, $"body={TraceLog.Id(__0)} item={TraceLog.Id(link)}");
                }
                if (implant.GetType().Name != "Hediff_NeuralStack") continue;
                var method = AccessTools.Method(implant.GetType(), "SpawnStack");
                if (method?.GetParameters().Length != 6) return Stop("stack_api");
                if (method.Invoke(implant, new object[] { false, ThingPlaceMode.Near, null, false, p.Map, false })
                    is not Thing stack || stack.Destroyed || (!stack.Spawned && stack.holdingOwner == null && !s.Protect(stack)))
                    return Stop("stack");
                TraceLog.Event("implant", p, $"body={TraceLog.Id(__0)} item={TraceLog.Id(stack)}");
            }
            return true;
        }
        catch (Exception ex)
        {
            TraceLog.Error("recover", ex);
            return Stop("exception");
        }
    }
}
