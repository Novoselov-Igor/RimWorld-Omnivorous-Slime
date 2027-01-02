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
        try
        {
            h.Patch(AccessTools.DeclaredMethod(t, "Engulf"), transpiler: new HarmonyMethod(typeof(Bodies), nameof(ShelterNotice)));
        }
        catch (Exception e) { TraceLog.Error("shelter_notice", e); }
        WoundSeal.Install(h);
        Hook("DestroyCorpse", nameof(Recover));
        Hook("Tick", nameof(CanDigest));
        try
        {
            h.Patch(AccessTools.DeclaredMethod(t, "Tick"), transpiler: new HarmonyMethod(typeof(Bodies), nameof(GuardDamage)));
        }
        catch (Exception e) { TraceLog.Error("corpse_damage", e); }
        Hook("TryKill", nameof(Shelter));
        Hook("AttackPossessor", nameof(AllowCounterattack));
        try
        {
            h.Patch(AccessTools.DeclaredMethod(t, "AttackInnerThing"), transpiler: new HarmonyMethod(typeof(Bodies), nameof(GuardDamage)));
        }
        catch (Exception e) { TraceLog.Error("acid_damage", e); }
    }
    // Keep the Big and Small colonist alarm for actual attacks. Match only
    // the test guarding its message, not other IsColonist checks.
    static IEnumerable<CodeInstruction> ShelterNotice(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var colonist = AccessTools.PropertyGetter(typeof(Pawn), nameof(Pawn.IsColonist));
        int i = code.FindIndex(op => op.opcode == OpCodes.Ldstr && op.operand as string == "BS_EngulfedColonist");
        if (i >= 2 && code[i - 2].Calls(colonist) &&
            (code[i - 1].opcode == OpCodes.Brfalse_S || code[i - 1].opcode == OpCodes.Brfalse))
        {
            code[i - 2] = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[i - 2]);
            code.Insert(i - 1, CodeInstruction.Call(typeof(Bodies), nameof(NotifyCapture)));
        }
        return code;
    }
    static bool NotifyCapture(Pawn v, Hediff holder) => v.IsColonist &&
        !(Active(holder.pawn) && holder.pawn.CurJob?.def == OS_Shelter && OS_Shelter != null && Friend(holder.pawn, v));

    static bool Friend(Pawn p, Pawn other) => other != null && p.Faction != null &&
        other.Faction == p.Faction && !other.IsPrisoner && !other.HostileTo(p);
    // A pair of symbionts already fights inside the shared stomach.
    static bool AllowCounterattack(Hediff __instance, Pawn __1) =>
        !Active(__instance.pawn) || Symbiont.Match(__instance.pawn, __1) == null;

    static bool Shelter(Hediff __instance, Pawn __3, ref bool __result)
    {
        var p = __instance.pawn;
        if (!Active(p) || (Get(p)?.Paused != true && !Symbiont.Escaping(p, __3) &&
            Princess.Reason(p, __3) == null)) return true;
        __result = true; // Skip both sides of the attack loop for protected passengers.
        return false;
    }
    static void Heal(Pawn p, float amount)
    {
        if (amount <= 0 || p.Dead) return;
        var wound = p.health.hediffSet.hediffs.OfType<Hediff_Injury>().FirstOrDefault(x => !x.IsPermanent());
        wound?.Heal(Math.Min(amount, wound.Severity));
    }
    internal static void Update(Processor s, int delta)
    {
        var p = s.pawn;
        if (Inside(p) == null) { s.struggles.Clear(); s.damageHeld = 0; return; }
        var live = List(p).OfType<Pawn>().Where(v => !v.Dead).ToArray();
        foreach (int id in s.struggles.Keys.ToArray())
            if (!live.Any(v => v.thingIDNumber == id))
            {
                s.struggles.Remove(id);
                s.blockedLandings.Remove(id);
            }
        if (live.Length == 0) { s.damageHeld = 0; return; }
        int work = ShelterClock.Work(Find.TickManager.TicksGame, s.shelterUntil, delta);
        if (s.Paused || work <= 0)
        {
            foreach (int id in s.struggles.Keys)
                if (s.struggles[id] < 0) s.struggles[id] = 0;
            return;
        }
        foreach (var v in live)
        {
            if (p.Dead || !p.Spawned) break;
            if (Inside(p)?.Contains(v) != true || Princess.Reason(p, v) != null) continue;
            Symbiont.Resist(s, v, delta, work);
        }
    }

    // Big and Small ejects items onto the map while processing its holder.
    // Wait for a real map. A disabled gene must not bypass our recovery code.
    static bool CanDigest(Hediff __instance)
    {
        var p = __instance.pawn;
        var s = Get(p);
        if (p?.genes?.GetGene(OS_Absorption) == null && s == null) return true;
        if (!p.Spawned || !Active(p)) return false;
        RestorePassengers(s);
        return s?.Paused != true;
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
        if (Get(holder.pawn)?.Paused == true) return new DamageWorker.DamageResult();
        if (Active(holder.pawn) && (Princess.Reason(holder.pawn, t) != null ||
            t is Pawn v && Symbiont.Escaping(holder.pawn, v)))
            return new DamageWorker.DamageResult();
        if (t is Corpse body && Active(holder.pawn))
        {
            if (t.HitPoints < 20) return new DamageWorker.DamageResult();
            if (body.GetRotStage() == RotStage.Rotting)
                hit.SetAmount(hit.Amount / Rules.PoorFoodPenalty(Get(holder.pawn)?.Rank("Digest") ?? 0));
            hit.SetAmount(Math.Min(hit.Amount, t.HitPoints - 1));
        }
        if (t is not Pawn || !Active(holder.pawn) || hit.Def == DamageDefOf.Crush)
            return t.TakeDamage(hit);
        var p = holder.pawn;
        hit.SetAmount(hit.Amount * Symbiont.Mod(p, "multDigestao"));
        float rate = Symbiont.Healing(p, "curaDigerindo");
        var result = t.TakeDamage(hit);
        if (rate > 0 && result != null && result.totalDamageDealt > 0)
            Heal(p, rate * result.totalDamageDealt);
        return result;
    }

    internal static bool Unique(Thing t) => Rules.Unique(t.def.defName);

    internal static bool HasCargo(Thing t) =>
        (t is IThingHolder holder && holder.GetDirectlyHeldThings()?.Count > 0) ||
        (t is ThingWithComps c && c.AllComps?.OfType<IThingHolder>().Any(x => x.GetDirectlyHeldThings()?.Count > 0) == true);

    internal static bool Keep(Thing t) => t.questTags?.Count > 0 || !t.def.destroyable || Unique(t) ||
        t is IThingHolder || HasCargo(t) || t.def.IsDrug || t.TryGetComp<CompExplosive>() != null ||
        t.def.defName is "BOR_Neutronium" or "BOR_Tenebrite" or Obsidia.Gel || Obsidia.Heart(t) != null;

    // Only let BS clear the body and award nutrition once every possession
    // has a destination. Failure returns the original corpse for retrieval.
    static bool Recover(Hediff __instance, Corpse __0)
    {
        var p = __instance.pawn;
        if (!Active(p)) return true;
        if (!p.Spawned || __0?.InnerPawn is not { } v || Get(p)?.Paused == true) return false;
        if (Princess.Reason(p, __0) != null) return false;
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
