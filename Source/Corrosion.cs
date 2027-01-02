using System.Runtime.CompilerServices;
using System.Reflection.Emit;
namespace OmnivorousSlime;

internal static class Corrosion
{
    internal sealed class Damage
    {
        internal float fraction;
        internal bool generated, free;
        internal Dictionary<string, int> paid;
        internal Pawn eater;
    }
    static readonly ConditionalWeakTable<Building, Damage> records = new();
    [ThreadStatic] static Frame completing;
    [ThreadStatic] static Dictionary<string, int> resources;
    [ThreadStatic] static bool raw;
    internal static Damage Of(Building b) => records.GetOrCreateValue(b);
    static float Eaten(Thing t) => t is Building b && records.TryGetValue(b, out var d) ? d.fraction : 0;
    internal static int Full(Building b)
    {
        try { raw = true; return Math.Max(1, b.MaxHitPoints); }
        finally { raw = false; }
    }
    internal static void Install(Harmony h)
    {
        void Hook(Type t, string name, string fn, int mode = 0, int argc = -1)
        {
            try
            {
                var m = new HarmonyMethod(typeof(Corrosion), fn);
                var target = AccessTools.GetDeclaredMethods(t).Single(x => x.Name == name && (argc < 0 || x.GetParameters().Length == argc));
                h.Patch(target, prefix: mode == 1 ? m : null, postfix: mode == 0 ? m : null, finalizer: mode == 2 ? m : null, transpiler: mode == 3 ? m : null);
            }
            catch (Exception e) { Log.Warning($"[Omnivorous Slime] {fn}: {e.Message}"); }
        }
        Hook(typeof(Building), "ExposeData", nameof(Save));
        Hook(typeof(Building), "SpawnSetup", nameof(Spawn));
        Hook(typeof(Frame), "CompleteConstruction", nameof(FrameStart), 1);
        Hook(typeof(Frame), "CompleteConstruction", nameof(FrameEnd), 2);
        Hook(typeof(Thing), "get_MaxHitPoints", nameof(Maximum));
        Hook(typeof(Thing), "set_HitPoints", nameof(Clamp), 1);
        Hook(typeof(WorkGiver_Repair), "HasJobOnThing", nameof(NoRepair));
        Hook(typeof(Building), "GetInspectStringLowPriority", nameof(Info));
        Hook(typeof(GenLeaving), "DoLeavingsFor", nameof(Remains), 3, 6);
        Hook(typeof(Mineable), "TrySpawnYield", nameof(Mining), 3, 3);
    }
    static void FrameStart(Frame __instance)
    {
        completing = __instance;
        resources = __instance.resourceContainer.Cast<Thing>().GroupBy(t => t.def.defName).ToDictionary(g => g.Key, g => g.Sum(t => t.stackCount));
    }
    static void FrameEnd() { completing = null; resources = null; }
    static void Spawn(Building __instance, Map __0, bool __1)
    {
        if (__1) return;
        if (MapGenerator.mapBeingGenerated == __0 && __instance is not Mineable) Of(__instance).generated = true;
        if (completing != null && completing.def.entityDefToBuild == __instance.def && resources != null)
        {
            var d = Of(__instance);
            if (resources.Count == 0) d.free = true;
            else d.paid = resources;
        }
    }
    static void Save(Building __instance)
    {
        if (Scribe.mode is not (LoadSaveMode.LoadingVars or LoadSaveMode.Saving)) return;
        if (!records.TryGetValue(__instance, out var d))
        {
            if (Scribe.mode == LoadSaveMode.Saving) return;
            d = new();
        }
        Scribe_Values.Look(ref d.fraction, "os_consumed");
        Scribe_Values.Look(ref d.generated, "os_ruin");
        Scribe_Values.Look(ref d.free, "os_free");
        if (d.paid != null || Scribe.mode == LoadSaveMode.LoadingVars)
            Scribe_Collections.Look(ref d.paid, "os_cost", LookMode.Value, LookMode.Value);
        if (d.generated || d.fraction > 0 || d.free || d.paid != null) records.AddOrUpdate(__instance, d);
    }
    static void Maximum(Thing __instance, ref int __result)
    {
        if (!raw && Eaten(__instance) is > 0 and var f) __result = Rules.Limit(__result, f);
    }
    static bool Attached(Building b) => records.TryGetValue(b, out var d) && d.eater?.CurJob is { } job &&
        OS_Dissolve != null && job.def == OS_Dissolve && job.targetA.Thing == b;
    static void Clamp(Thing __instance, ref int __0)
    {
        if (__instance is not Building b || __0 <= b.HitPoints || !records.TryGetValue(b, out var d)) return;
        if (Attached(b)) __0 = b.HitPoints;
        else if (d.fraction > 0) __0 = Math.Min(__0, b.MaxHitPoints);
    }
    static void NoRepair(Thing __1, ref bool __result) { if (__result && __1 is Building b && Attached(b)) __result = false; }
    static void Info(Building __instance, ref string __result)
    {
        float f = Eaten(__instance);
        if (f > 0) __result = (__result ?? "") + T("\nРазъедено ", "\nDissolved ") + f.ToString("P1") + $" · {__instance.HitPoints}/{__instance.MaxHitPoints} HP";
    }
    static IEnumerable<CodeInstruction> Remains(IEnumerable<CodeInstruction> instructions)
    {
        var add = AccessTools.Method(typeof(ThingOwner), "TryAdd", new[] { typeof(Thing), typeof(bool) });
        foreach (var i in instructions)
        {
            if (!i.Calls(add)) { yield return i; continue; }
            yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(i);
            yield return CodeInstruction.Call(typeof(Corrosion), nameof(AddRemaining));
        }
    }
    static bool AddRemaining(ThingOwner owner, Thing item, bool merge, Thing source)
    {
        if (Eaten(source) is > 0 and var f)
        {
            int n = (int)MathF.Floor(item.stackCount * (1 - f) + .0001f);
            if (n <= 0) { item.Destroy(DestroyMode.Vanish); return true; }
            item.stackCount = n;
        }
        return owner.TryAdd(item, merge);
    }
    static IEnumerable<CodeInstruction> Mining(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        foreach (var i in instructions)
        {
            if (i.StoresField(AccessTools.Field(typeof(Thing), "stackCount")))
            {
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(i);
                yield return CodeInstruction.Call(typeof(Corrosion), nameof(ScaleYield));
                // The original evaluation stack contains item, item, count.
                var nonzero = generator.DefineLabel();
                yield return new CodeInstruction(OpCodes.Dup);
                yield return new CodeInstruction(OpCodes.Brtrue, nonzero);
                yield return new CodeInstruction(OpCodes.Pop);
                yield return new CodeInstruction(OpCodes.Pop);
                yield return new CodeInstruction(OpCodes.Pop);
                yield return new CodeInstruction(OpCodes.Ret);
                i.labels.Add(nonzero);
            }
            yield return i;
        }
    }
    static int ScaleYield(int count, Mineable b) => Math.Max(0, (int)Math.Floor(count * (1 - Eaten(b)) + .0001f));
    internal static bool Allowed(Pawn p, Building b) => p.genes.HasActiveGene(OS_Corrosion) && b.def.useHitPoints &&
        b is not Frame && b.HitPoints > 0 && !(b is Building_Bed bed && bed.AnyOccupants) &&
        !(b is IThingHolder holder && holder.GetDirectlyHeldThings()?.Count > 0) &&
        !(b.AllComps?.OfType<IThingHolder>().Any(x => x.GetDirectlyHeldThings()?.Count > 0) ?? false);
    // Divine Bio uses an extension for permanent walls and a component for
    // short-lived cover. Neither proves there were resources in a frame.
    internal static bool Mud(ThingDef d) =>
        Rules.SwarmWall(d.defName) ||
        d.modExtensions?.Any(x => x?.GetType().FullName == "Biodivino.ConstrucaoDeBarro") == true ||
        d.comps?.Any(x => x?.GetType().FullName == "Biodivino.CompProperties_Barro") == true;
    static ThingComp MudComp(Building b) => b.AllComps?.FirstOrDefault(c => c.GetType().FullName == "Biodivino.CompBarro");
    internal static float Speed(ThingDef d, float size) => Rules.DissolveRate(Mud(d), size);

    internal static void Finish(Building b, Pawn p)
    {
        if (Mud(b.def) && MudComp(b) is { } mud)
        {
            // Let the component record the actual breaker for Clinging Mud.
            // PostDestroy checks the destroy mode, distance and mutation itself.
            var final = new DamageInfo(DamageDefOf.Crush, b.HitPoints, 0, -1, p);
            mud.PostPreApplyDamage(ref final, out _);
            TraceLog.Event("mud_destroy", p, $"wall={TraceLog.Id(b)}");
            b.Destroy(DestroyMode.KillFinalize);
        }
        else b.Destroy(DestroyMode.Vanish);
    }

    internal static Rules.BuildingSource Source(Building b)
    {
        var d = b.def;
        var record = Of(b);
        bool recipe = (b.Stuff != null && d.CostStuffCount > 0) ||
            d.CostList?.Any(x => x.thingDef != null && x.count > 0) == true;
        return Rules.SourceOf(free: record.free || Mud(d), paid: record.paid != null, recipe: recipe,
            hasHP: d.useHitPoints, buildable: d.BuildableByPlayer, owned: b.Faction?.IsPlayer == true,
            temporary: d.comps?.Any(x => x is CompProperties_DestroyAfterDelay) == true,
            natural: b is Mineable || d.building?.isNaturalRock == true || d.building?.isResourceRock == true,
            generated: record.generated);
    }

    internal static List<Material> Parts(Building b, Pawn p, bool full = false)
    {
        var d = b.def;
        var result = new List<Material>();
        var damage = Of(b);
        var source = Source(b);
        if (source == Rules.BuildingSource.None) return result;
        void Add(ThingDef m, float n)
        {
            if (m == null || n <= 0) return;
            result.Add(Material.From(m, Math.Max(0, m.BaseMass), p).Scale(n * (full ? 1 : 1 - damage.fraction)));
        }
        if (source == Rules.BuildingSource.Frame)
        {
            foreach (var pair in damage.paid)
                Add(DefDatabase<ThingDef>.GetNamedSilentFail(pair.Key), pair.Value);
            return result;
        }
        if (source == Rules.BuildingSource.Recipe)
        {
            if (b.Stuff != null) Add(b.Stuff, d.CostStuffCount / Math.Max(.001f, b.Stuff.VolumePerUnit));
            if (d.CostList != null) foreach (var x in d.CostList) Add(x.thingDef, x.count);
            return result;
        }
        if (source == Rules.BuildingSource.Rock)
        {
            if (d.building?.mineableThing is not { } rock) return result;
            float n = d.building.mineableDropChance * Math.Max(1, d.building.mineableYield);
            if (rock.butcherProducts?.Count > 0) foreach (var x in rock.butcherProducts) Add(x.thingDef, n * x.count);
            else Add(rock, n);
            return result;
        }
        // Only a permanent map ruin can reach this fallback.
        if (d.killedLeavings != null)
            foreach (var x in d.killedLeavings)
            {
                if (x.thingDef.smeltProducts?.Count > 0) foreach (var y in x.thingDef.smeltProducts) Add(y.thingDef, x.count * y.count);
                else Add(x.thingDef, x.count);
            }
        if (result.Count == 0)
        {
            float kg = 2.5f * b.OccupiedRect().Area * (full ? 1 : 1 - damage.fraction);
            result.Add(new("Ruin", "Unknown", kg, kg * .01f, 40.8f * kg / 93.75f, 1, 1, 0));
        }
        return result;
    }
    internal static bool Penalty(Building b) => b.Faction != null && b.Faction != Faction.OfPlayer && !b.Faction.HostileTo(Faction.OfPlayer);
    internal static string Describe(Pawn p, Building b)
    {
        float ratio = Math.Min(1 - Of(b).fraction, b.HitPoints / (float)Full(b));
        var parts = Parts(b, p, true);
        float kg = parts.Sum(x => x.Weight) * ratio;
        float size = Math.Max(.01f, p.BodySize);
        float work = parts.Sum(x => x.Hours) * ratio / size;
        float rate = Rules.Rate((GrossLoad(p) + .5f * kg) / Capacity(p));
        string info = Mud(b.def) ? T("Земляная стена роя. Разъедание ×2, без биомассы и бонусов.",
            "Swarm mud wall. Dissolves twice as fast, no biomass or bonuses.") +
            (MudComp(b) == null ? "" : T("\nУкрытие временное. Липкая грязь может обездвижить слизь.",
                "\nTemporary cover. Clinging mud can immobilize the slime.")) :
            parts.Count == 0 ? T("Только разрушение. Без биомассы и бонусов материалов.",
            "Destruction only. No biomass or material bonuses.") :
            string.Join(", ", parts.OrderBy(x => x.Priority).Select(x =>
                $"{DefDatabase<ThingDef>.GetNamedSilentFail(x.Name)?.label ?? x.Name} {x.Weight * ratio:0.##} kg"));
        var valueLine = Processor.ValueLine(Material.SumValues(parts).Scale(ratio));
        return b.LabelCap + "\n" + info + $"   ·   +{parts.Sum(x => x.Nutrition) * ratio:0.###} BM" +
          (valueLine == null ? "" : "\n" + valueLine) +
          T("\nРазъедание без пауз ≈ ", "\nDissolving without pauses ≈ ") + $"{b.HitPoints / Speed(b.def, size):0.##} h" +
          (kg == 0 ? "" : T("\nПереваривание материалов ≈ ", "\nMaterial digestion ≈ ") + $"{work * rate:0.##} h") +
          (parts.Any(x => x.Tenebrite) ? Tenebrite.Warning(p, parts.Sum(x => x.TenebriteWork) * ratio, GrossLoad(p) + .5f * kg) : "") +
          (Penalty(b) ? $"\n{b.Faction.Name}  −10" : "") +
          T("\nМаксимальная прочность снизится навсегда. Возможен обвал крыши. Досрочный отрыв стоит 0,3 биомассы.",
            "\nMaximum HP loss is permanent. Roofs may collapse. Detaching costs 0.3 biomass.");
    }
}

public sealed class Dissolve : JobDriver
{
    bool started;
    internal bool Started => started;
    float work;
    List<Material> parts;
    public override void ExposeData() { base.ExposeData(); Scribe_Values.Look(ref started, "os_started"); Scribe_Values.Look(ref work, "os_work"); }
    public override bool TryMakePreToilReservations(bool errorOnFailed) => pawn.Reserve(TargetThingA, job, 1, -1, null, errorOnFailed);
    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedOrNull(TargetIndex.A);
        AddFinishAction(condition =>
        {
            if (TargetThingA is not Building b) return;
            TraceLog.Event("detach", pawn, $"target={TraceLog.Id(b)} result={condition} fraction={Corrosion.Of(b).fraction:R} penalty={started && !b.Destroyed}");
            if (Corrosion.Of(b).eater == pawn) Corrosion.Of(b).eater = null;
            if (started && !b.Destroyed && SlimePatches.Reserve(pawn) is { } gene) gene.Value = Math.Max(0, gene.Value - .05f);
        });
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
        var toil = ToilMaker.MakeToil();
        toil.defaultCompleteMode = ToilCompleteMode.Never;
        toil.tickAction = () =>
        {
            var b = (Building)TargetThingA;
            if (!Active(pawn) || !Corrosion.Allowed(pawn, b) || PipeTank.Occupied(b)) { EndJobWith(JobCondition.Incompletable); return; }
            var d = Corrosion.Of(b); d.eater = pawn;
            if (Get(pawn) is { Paused: true } or { Next.M.Food: true }) return;
            work += Corrosion.Speed(b.def, pawn.BodySize) / 2500f;
            if (work < 1) return;
            parts ??= Corrosion.Parts(b, pawn, true);
            int full = Corrosion.Full(b);
            int hp = Math.Min(b.HitPoints, (int)work);
            float kg = parts.Sum(m => m.Weight) / full;
            if (kg > 0) hp = Rules.Fit(Capacity(pawn) - Load(pawn), kg, hp);
            if (hp <= 0) { work = 1; return; }
            if (!started) TraceLog.Event("attach", pawn, $"target={TraceLog.Id(b)} hp={b.HitPoints} full={full} materials={parts.Count} kgPerHP={kg:R} free={parts.Count == 0} source={Corrosion.Source(b)} mud={Corrosion.Mud(b.def)} generated={d.generated}");
            if (!started && Corrosion.Penalty(b)) b.Faction.TryAffectGoodwillWith(Faction.OfPlayer, -10);
            started = true;
            work -= hp;
            float fraction = Math.Min(1 - d.fraction, (float)hp / full);
            d.fraction += fraction;
            if (parts.Count > 0)
            {
                var s = Ensure(pawn);
                foreach (var m in parts) s.AddMaterial(m.Scale(fraction));
            }
            if (hp >= b.HitPoints)
            {
                started = false;
                Corrosion.Finish(b, pawn);
                ReadyForNextToil();
            }
            else b.HitPoints -= hp;
        };
        yield return toil.FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch);
    }
}
