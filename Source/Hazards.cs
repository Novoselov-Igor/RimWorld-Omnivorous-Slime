namespace OmnivorousSlime;

// Absolute game time survives suspended pawn ticks, travel and shelter.
// Native fuses return to RimWorld on ejection. Neutronium has no native wick.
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
    readonly List<Thing> pending = new();
    public override void GameComponentTick()
    {
        if (deadlines.Count == 0) return;
        int now = Find.TickManager.TicksGame;
        // An explosion may kill a carrier, empty another digester or light a new wick.
        pending.Clear();
        pending.AddRange(deadlines.Keys);
        foreach (var t in pending)
        {
            if (!deadlines.TryGetValue(t, out int end)) continue;
            if (t.Destroyed) { deadlines.Remove(t); continue; }
            var owner = t.ParentHolder as Processor;
            if (now == end && t.MapHeld == null)
                TraceLog.Event("fuse_expired_in_transit", owner?.pawn, $"item={TraceLog.Id(t)} until={end}");
            if (t.def.defName != "BOR_Neutronium")
            {
                var wick = t.TryGetComp<CompExplosive>();
                if (t.Spawned || wick is not { wickStarted: true })
                {
                    deadlines.Remove(t);
                    continue;
                }
                // Empty() can transfer the item to an inventory in transit.
                // Keep tracking it there until it actually spawns on a map.
                var step = Rules.WickStep(now, end, wick.wickTicksLeft,
                    t.MapHeld != null && t.SpawnedOrAnyParentSpawned);
                wick.wickTicksLeft = step.ticks;
                if (!step.advance) continue;
                // Vanilla may kill the item before reading PositionHeld for the blast.
                // Keep its fallback cell at the carrier, not the original pickup cell.
                if (step.ticks == 1) t.Position = t.PositionHeld;
                wick.CompTick();
                if (t.Destroyed || !wick.wickStarted)
                {
                    deadlines.Remove(t);
                    if (t.Destroyed) owner?.Queue.RemoveAll(b => b.Item == t);
                    TraceLog.Event("wick_end", owner?.pawn, $"item={TraceLog.Id(t)} consumed={t.Destroyed} until={end}");
                }
                continue;
            }
            if (end > now || t.MapHeld == null || !t.SpawnedOrAnyParentSpawned) continue;
            var map = t.MapHeld;
            var pos = t.PositionHeld;
            float radius = Rules.NeutroniumRadius(t.stackCount);
            deadlines.Remove(t);
            TraceLog.Event("neutronium_end", owner?.pawn, $"item={TraceLog.Id(t)} count={t.stackCount} radius={radius} until={end}");
            t.Destroy(DestroyMode.Vanish);
            owner?.Queue.RemoveAll(b => b.Item == t);
            GenExplosion.DoExplosion(pos, map, radius, DamageDefOf.Flame, null);
        }
        pending.Clear();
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
            Tenebrite.Install(h, type);
        }
        catch (Exception e) { Log.Warning("[Omnivorous Slime] Danger integration: " + e); }
    }
    static void Split(Thing __instance, Thing __result)
    {
        Wear.Split(__instance, __result);
        if (__result == null || __result == __instance || !Armed(__instance) ||
            State?.deadlines?.TryGetValue(__instance, out var end) != true) return;
        if (__instance.TryGetComp<CompExplosive>() is { wickStarted: true } c)
            RestoreWick(__result, c.wickTicksLeft, Source(c));
        State.deadlines[__result] = end;
    }
    static void Merge(Thing __instance, Thing __0, ref bool __result)
    {
        if (__result && Wear.Ceiling(__instance) != Wear.Ceiling(__0)) __result = false;
        // During TryDrop the item may already be detached from its holder.
        if (__result && (__instance.def.defName == "BOR_Neutronium" || __instance is ThingWithComps) &&
            State?.deadlines is { Count: > 0 } active && (active.ContainsKey(__instance) || active.ContainsKey(__0)))
            __result = false;
    }
    internal static bool Armed(Thing t) => t != null && (t.TryGetComp<CompExplosive>()?.wickStarted == true ||
        t.def.defName == "BOR_Neutronium" && State?.deadlines?.ContainsKey(t) == true);
    internal static int Remaining(Thing t) => State?.deadlines?.TryGetValue(t, out var end) == true
        ? end - Find.TickManager.TicksGame : t.TryGetComp<CompExplosive>()?.wickTicksLeft ?? int.MaxValue;
    internal static bool Expired(Thing t) => Armed(t) && Remaining(t) <= 0;
    internal static string TooLate => T("Фитиль догорел. Сброс невозможен.", "Fuse expired. Too late to eject.");
    internal static string Timer(Thing t) => !Armed(t) ? "" :
        Expired(t) ? T("   ⚠ Фитиль догорел", "   ⚠ Fuse expired") : "   ⚠ " + Rules.FuseTime(Remaining(t));

    internal static void Track(Processor s, Thing t)
    {
        if (t?.TryGetComp<CompExplosive>() is not { wickStarted: true } c || State is not { } state) return;
        int end = Find.TickManager.TicksGame + Math.Max(1, c.wickTicksLeft);
        if (state.deadlines?.TryAdd(t, end) == true)
            TraceLog.Event("wick_start", s.pawn, $"item={TraceLog.Id(t)} count={t.stackCount} until={end}");
    }

    // SplitOff despawns the whole stack and PostDeSpawn calls StopWick.
    // Carry the original remaining ticks and instigator across that operation.
    static readonly System.Reflection.FieldInfo Instigator = AccessTools.Field(typeof(CompExplosive), "instigator");
    internal static Thing Source(CompExplosive wick) => Instigator?.GetValue(wick) as Thing;

    internal static void RestoreWick(Thing t, int ticks, Thing instigator)
    {
        if (ticks < 0 || t?.TryGetComp<CompExplosive>() is not { } c) return;
        c.wickStarted = true;
        c.wickTicksLeft = Math.Max(1, ticks);
        Instigator?.SetValue(c, instigator);
    }

    internal static bool DiscardStack(Thing item)
    {
        if (!Armed(item) || Expired(item)) return false;
        var wick = item.TryGetComp<CompExplosive>();
        // Some shells fire on Vanish. Suppress that path on this instance
        // only, and leave the fuse intact if another mod prevents removal.
        if (wick?.Props.explodeOnDestroyed == true)
        {
            var flag = AccessTools.Field(typeof(CompExplosive), "destroyedThroughDetonation");
            if (flag == null) return false;
            var previous = flag.GetValue(wick);
            flag.SetValue(wick, true);
            try { item.Destroy(DestroyMode.Vanish); }
            finally { if (!item.Destroyed) flag.SetValue(wick, previous); }
        }
        else item.Destroy(DestroyMode.Vanish);
        if (!item.Destroyed) return false;
        wick?.StopWick();
        State?.deadlines?.Remove(item);
        return true;
    }

    internal static void Trigger(Processor s)
    {
        bool changed = false;
        foreach (var b in s.Queue.Where(b => !b.ReturnOnly && b.Danger && b.Item != null && !Armed(b.Item)))
        {
            if (b.Item.def.defName == "BOR_Neutronium") State.deadlines[b.Item] = Find.TickManager.TicksGame + 600;
            else
            {
                b.Item.Position = s.pawn.Position;
                b.Item.TryGetComp<CompExplosive>()?.StartWick(s.pawn);
                Track(s, b.Item);
            }
            changed |= Armed(b.Item);
            TraceLog.Event("hazard", s.pawn, $"item={TraceLog.Id(b.Item)} count={b.Count} armed={Armed(b.Item)} left={Remaining(b.Item)}");
        }
        if (changed) Messages.Message(T("Опасность взрыва! Выплюньте предмет.", "Explosion imminent! Spit the item out."), s.pawn, MessageTypeDefOf.ThreatBig);
    }
    internal static void Update(Processor s, int ticks)
    {
        s.burning = s.pawn.IsBurning() ? s.burning + ticks : 0;
        if (s.burning >= 180) Trigger(s);
        // Also pick up a wick started by another mod while the item was held.
        foreach (var b in s.Queue)
            if (b.Danger) Track(s, b.Item);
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
            float threshold = Symbiont.ReleaseThreshold(pawn);
            if (damageHeld >= threshold && Bodies.Release(pawn, true))
            {
                TraceLog.Event("forced_release", pawn, $"damage={damageHeld:R} threshold={threshold:R}");
                damageHeld = 0;
            }
        }
        if (totalDamageDealt >= 15 && dinfo.HitPart == pawn.RaceProps.body.corePart && pawn.Spawned) Hazards.Trigger(this);
    }
}
