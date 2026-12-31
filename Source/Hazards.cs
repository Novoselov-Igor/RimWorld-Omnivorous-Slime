namespace OmnivorousSlime;

// Absolute deadlines stay attached to the original neutronium after ejection.
public sealed class Instability : GameComponent
{
    internal Dictionary<Thing, int> deadlines = new();
    public Instability(Game game) { }
    public override void ExposeData()
    {
        if (Scribe.mode == LoadSaveMode.Saving)
            foreach (var t in deadlines.Keys.Where(t => t.Destroyed).ToArray()) deadlines.Remove(t);
        Scribe_Collections.Look(ref deadlines, "os_unstable", LookMode.Reference, LookMode.Value, ref keys, ref times);
        if (Scribe.mode == LoadSaveMode.PostLoadInit) deadlines ??= new();
    }
    List<Thing> keys;
    List<int> times;
    public override void GameComponentTick()
    {
        if (deadlines.Count == 0 || Find.TickManager.TicksGame % 10 != 0) return;
        foreach (var (t, time) in deadlines.ToArray())
        {
            if (t.Destroyed) { deadlines.Remove(t); continue; }
            if (time > Find.TickManager.TicksGame || t.MapHeld == null) continue;
            var map = t.MapHeld;
            var pos = t.PositionHeld;
            float radius = Math.Clamp(9 * MathF.Sqrt(t.stackCount / 5000f), .8f, 9f);
            deadlines.Remove(t);
            t.Destroy(DestroyMode.Vanish);
            GenExplosion.DoExplosion(pos, map, radius, DamageDefOf.Flame, null);
        }
    }
}

internal static class Hazards
{
    static Instability State => Current.Game?.GetComponent<Instability>();
    internal static void Install(Harmony h)
    {
        try
        {
            h.Patch(AccessTools.Method(typeof(Thing), "SplitOff"), postfix: new HarmonyMethod(typeof(Hazards), nameof(Split)));
            h.Patch(AccessTools.Method(typeof(Thing), "CanStackWith"), postfix: new HarmonyMethod(typeof(Hazards), nameof(Merge)));
            h.Patch(AccessTools.Method(typeof(Thing), "ExposeData"), postfix: new HarmonyMethod(typeof(Wear), nameof(Wear.Save)));
            var type = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "BeyondOurReach")?.GetType("BeyondOurReach.TenebralPsychosis");
            if (type != null) h.Patch(AccessTools.Method(type, "UpdatePawn"), prefix: new HarmonyMethod(typeof(Hazards), nameof(Exposure)));
        }
        catch (Exception e) { Log.Warning("[Omnivorous Slime] Danger integration: " + e); }
    }
    static void Split(Thing __instance, Thing __result)
    {
        Wear.Split(__instance, __result);
        if (__instance.def.defName == "BOR_Neutronium" && __result != null && State?.deadlines.TryGetValue(__instance, out var end) == true)
            State.deadlines[__result] = end;
    }
    static void Merge(Thing __instance, Thing __0, ref bool __result)
    {
        if (__result && Wear.Ceiling(__instance) != Wear.Ceiling(__0)) __result = false;
        if (__result && __instance.def.defName == "BOR_Neutronium" && (Armed(__instance) || Armed(__0))) __result = false;
    }
    internal static bool Armed(Thing t) => t != null && (t.TryGetComp<CompExplosive>()?.wickStarted == true ||
        t.def.defName == "BOR_Neutronium" && State?.deadlines.ContainsKey(t) == true);
    internal static int Remaining(Thing t) => State.deadlines.TryGetValue(t, out var end) ? end - Find.TickManager.TicksGame :
        t.TryGetComp<CompExplosive>()?.wickTicksLeft ?? int.MaxValue;
    internal static string Timer(Thing t)
    {
        if (!Armed(t)) return "";
        int ticks = Remaining(t);
        return $"   ⚠ {Math.Max(0, ticks) / 60f:0.0} s";
    }
    internal static void Expose(Pawn p, float hours) { if (Get(p) is { } s) s.tenebriteHours += hours; }
    static void Exposure(Pawn __0, float __1, ref float __2)
    {
        if (__1 <= 0 || Get(__0) is not { tenebriteHours: > 0 } s) return;
        float hours = Math.Min(s.tenebriteHours, __1 * 24);
        s.tenebriteHours -= hours;
        __2 = Math.Max(__2, Math.Min(3, __2 + 3 * hours / (__1 * 24)));
    }
    internal static void Trigger(Processor s)
    {
        bool changed = false;
        foreach (var b in s.Queue.Where(b => !b.ReturnOnly && b.Danger && b.Item != null && !Armed(b.Item)))
        {
            if (b.M.Name == "BOR_Neutronium") State.deadlines[b.Item] = Find.TickManager.TicksGame + 600;
            else b.Item.TryGetComp<CompExplosive>()?.StartWick(s.pawn);
            changed |= Armed(b.Item);
            TraceLog.Event("hazard", s.pawn, $"item={TraceLog.Id(b.Item)} count={b.Count} armed={Armed(b.Item)}");
        }
        if (changed) Messages.Message(T("Опасность взрыва! Выплюньте предмет.", "Explosion imminent! Spit the item out."), s.pawn, MessageTypeDefOf.ThreatBig);
    }
    internal static void Update(Processor s, int ticks)
    {
        s.burning = s.pawn.IsBurning() ? s.burning + ticks : 0;
        if (s.burning >= 180) Trigger(s);
        foreach (var b in s.Queue.ToArray())
        {
            if (b.ReturnOnly) continue;
            if (b.Item?.TryGetComp<CompExplosive>() is not { wickStarted: true } c) continue;
            for (int i = 0; i < ticks && c.wickStarted && !b.Item.Destroyed && s.pawn.Spawned && s.Contents.Contains(b.Item); i++) c.CompTick();
        }
        s.Queue.RemoveAll(b => b.Item != null && b.Item.Destroyed);
    }
}
public sealed partial class Processor
{
    public override void Notify_PawnPostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
    {
        base.Notify_PawnPostApplyDamage(dinfo, totalDamageDealt);
        if (Active(pawn) && pawn.Spawned && Symbiont.Voracious(pawn) && Bodies.List(pawn).Any(t => t is Pawn))
        {
            damageHeld += totalDamageDealt;
            if (damageHeld >= 30 + Symbiont.Mod(pawn, "bonusLimiteRegurgito") && Bodies.Release(pawn, true)) damageHeld = 0;
        }
        if (totalDamageDealt >= 15 && dinfo.HitPart == pawn.RaceProps.body.corePart && pawn.Spawned) Hazards.Trigger(this);
    }
}
