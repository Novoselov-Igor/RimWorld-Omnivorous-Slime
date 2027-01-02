using RimWorld.Planet;
using UnityEngine;
using System.Runtime.CompilerServices;
namespace OmnivorousSlime;

internal static class Transfers
{
    internal sealed record Entry(float Before, float Input, float After, float Food, float Sent, float Excess, bool Emergency);
    internal static readonly ConditionalWeakTable<Pawn, Entry> Log = new();
    internal static void Record(Pawn p, float before, float input, float after, float food, float sent, float excess, bool emergency)
        => Log.AddOrUpdate(p, new Entry(before, input, after, food, sent, excess, emergency));
}

internal static class Controls
{
    [ThreadStatic] internal static Thing Finishing;
    internal static void Install(Harmony h)
    {
        void Hook(Type t, string name, string fn, bool prefix = false)
        {
            try
            {
                var m = new HarmonyMethod(typeof(Controls), fn);
                h.Patch(AccessTools.Method(t, name), prefix: prefix ? m : null, postfix: prefix ? null : m);
            }
            catch (Exception e) { Verse.Log.Error($"[Omnivorous Slime] {fn}: {e}"); }
        }
        Hook(typeof(Thing), "GetInspectTabs", nameof(Tabs));
        Hook(typeof(Pawn), "GetGizmos", nameof(Actions));
        Hook(typeof(Pawn), "GetChildHolders", nameof(Holders));
        Hook(typeof(Thing), "Ingested", nameof(QueueMeal), true);
        Hook(typeof(JobGiver_GetFood), "GetPriority", nameof(FoodPriority));
        Hook(typeof(JobGiver_GetFood), "TryGiveJob", nameof(CheckMealSize));
        try
        {
            h.Patch(AccessTools.Method(AccessTools.TypeByName("BigAndSmall.EngulfHediff"), "Engulf"),
                prefix: new HarmonyMethod(typeof(Bodies), nameof(Bodies.BeforeCapture)),
                postfix: new HarmonyMethod(typeof(Bodies), nameof(Bodies.Limit)));
        }
        catch (Exception e) { Verse.Log.Error("[Omnivorous Slime] Prey mass check: " + e); }
        Bodies.Install(h);
        Corrosion.Install(h);
        Hazards.Install(h);
        Travel.Install(h);
        Obsidia.Install(h);
    }
    static void Holders(Pawn __instance, List<IThingHolder> __0)
    {
        if (Get(__instance) is { } s && !__0.Contains(s)) __0.Add(s);
    }
    static void Tabs(Thing __instance, ref IEnumerable<InspectTabBase> __result)
    {
        if (__instance is not Pawn p || !Active(p) || p.Faction != Faction.OfPlayer) return;
        var list = __result?.ToList() ?? new List<InspectTabBase>();
        if (list.Any(t => t is DigesterTab)) return;
        int i = list.FindIndex(t => t is ITab_Pawn_Health);
        list.Insert(i < 0 ? list.Count : i + 1, InspectTabManager.GetSharedInstance(typeof(DigesterTab)));
        __result = list;
    }
    static void Actions(Pawn __instance, ref IEnumerable<Gizmo> __result)
    {
        var p = __instance;
        if (!Active(p) || !p.Spawned || p.Faction != Faction.OfPlayer || p.Downed) return;
        string timer = Get(p) is { passengers.Count: > 0 } s ?
            (s.Paused ? " " + ShelterClock.Display(s.ShelterLeft) : " !") : "";
        __result = __result.Append(new Command_Action
        {
            defaultLabel = T("Переработчик", "Digester") + timer,
            defaultDesc = T("Загрузка, очередь, эффекты и точный обмен биомассы.", "Load, digestion queue, effects and exact biomass transfer."),
            icon = ContentFinder<Texture2D>.Get("OmnivorousSlime/Omnivore"),
            action = () => InspectPaneUtility.OpenTab(typeof(DigesterTab))
        }).Append(new Command_Action
        {
            defaultLabel = T("Поглотить", "Swallow"),
            defaultDesc = T("Выберите предмет, труп или постройку.", "Choose an item, corpse or structure."),
            icon = ContentFinder<Texture2D>.Get("OmnivorousSlime/Absorption"),
            action = () => Target(p)
        });
        if (Spit.Command(p) is { } spit) __result = __result.Append(spit);
        if (Get(p) is { Urgent: { } risk } processor)
        {
            bool locked = Hazards.Expired(risk.Item);
            var eject = new Command_Action
            {
                defaultLabel = locked ? T("Сброс закрыт", "Ejection locked") : T("Сброс", "Eject") + Hazards.Timer(risk.Item),
                defaultDesc = risk.Item.Label + "\n" + T(
                    "Выплюнуть одну стопку с ближайшим срабатыванием. Она окажется рядом со слизью. Отсчёт продолжится!",
                    "Eject the stack closest to detonation beside the slime. The fuse will keep burning!"),
                icon = risk.Item.def.uiIcon,
                groupable = false,
                action = () =>
                {
                    if (Get(p) == processor && p.Spawned && processor.Urgent is { } current && !processor.Spit(true))
                        Reject(Hazards.Expired(current.Item) ? Hazards.TooLate : T("Нет места для сброса", "No room to eject"), p);
                }
            };
            if (locked)
            {
                eject.defaultDesc = Hazards.TooLate;
                eject.Disable(Hazards.TooLate);
            }
            __result = __result.Append(eject);
        }
    }
    internal static TargetingParameters Targets(Pawn p) => new()
    {
        canTargetItems = true,
        canTargetCorpses = true,
        canTargetBuildings = p.genes.HasActiveGene(OS_Corrosion),
        canTargetPawns = true,
        canTargetSelf = false,
        canTargetLocations = false,
        mapObjectTargetsMustBeAutoAttackable = false,
        validator = info => info.Thing is { } t && t != p && (Item(t) || t is Pawn or Building)
    };
    internal static void Target(Pawn p)
    {
        TraceLog.Event("targeting", p);
        Find.Targeter.BeginTargeting(Targets(p), x => Order(p, x.Thing), null, null, p,
            onGuiAction: x =>
            {
                if (x.Thing is not { } item) return;
                string tip = item is Pawn or Corpse ? string.Join("\n", BodyRewards.Forecast(p, item)) :
                    ItemTip(p, item);
                if (string.IsNullOrEmpty(tip)) return;
                const float width = 266;
                float height = Text.CalcHeight(tip, width - 16) + 10;
                var pos = GenUI.GetMouseAttachedWindowPos(width, height + 40);
                var rect = new Rect(pos.x, pos.y + 40, width, height);
                Widgets.DrawBoxSolid(rect, new Color(.07f, .10f, .13f, .96f));
                Widgets.Label(rect.ContractedBy(5), tip);
            });
    }
    static void FoodPriority(Pawn __0, ref float __result)
    {
        if (__result <= 0 || !Active(__0)) return;
        var p = __0;
        var food = p.needs?.food;
        if (food == null) return;
        if (Get(p)?.Paused == true || Load(p) >= Capacity(p) || (SlimePatches.Reserve(p) is { } g &&
            g.Value >= SlimePatches.Limit(g) && food.CurLevelPercentage >= .999f))
        {
            __result = 0;
            return;
        }
        // A tiny queued portion should not hide imminent hunger indefinitely.
        if (Get(p) is { } s && s.Queue.Any(b => b.M.Food && b.M.Nutrition > 0))
        {
            float queued = s.Queue.Where(b => b.M.Food).Sum(b => b.RemainingYield);
            if (food.CurLevel + queued >= food.FoodFallPerTick * (s.NextMealTicks() + Metabolism.CheckWindow)) __result = 0;
        }
    }
    // Avoid repeatedly walking to a meal when the remaining free space cannot
    // hold even one unit. Check again at ingestion because capacity may change.
    static void CheckMealSize(Pawn __0, ref Job __result)
    {
        if (__result == null || __result.def != JobDefOf.Ingest || __result.playerForced ||
            !Active(__0) || !__0.Spawned || __result.targetA.Thing is not { } item ||
            item.def.category != ThingCategory.Item || !Material.Meal(item)) return;
        float unit = Math.Max(.001f, item.GetStatValue(StatDefOf.Mass));
        if (item.def.defName != Obsidia.Gel && Rules.FitMeal(Capacity(__0), Load(__0), unit, 1, false) > 0) return;
        JobMaker.ReturnToPool(__result);
        __result = null;
    }
    static bool QueueMeal(Thing __instance, Pawn __0, float __1, ref float __result)
    {
        var t = __instance;
        var p = __0;
        if (t == Finishing || !Active(p) || t.Destroyed || t.def.category != ThingCategory.Item ||
            !Material.Meal(t)) return true;
        var caravan = p.Spawned ? null : p.GetCaravan();
        if (!p.Spawned && (caravan == null || t.GetCaravan() != caravan)) return true;
        if (caravan != null && (t.def.defName == Obsidia.Gel || Travel.Waiting(Get(p), t)))
        {
            __result = 0;
            return false;
        }
        var m = Material.For(t, p);
        int limit = t.def.ingestible.maxNumToIngestAtOnce;
        int count = m.Nutrition > 0 ? Math.Max(1, (int)Math.Ceiling(__1 / m.Nutrition)) : 1;
        count = Math.Min(count, Math.Min(t.stackCount, limit > 0 ? limit : int.MaxValue));
        bool ordered = p.Spawned && p.CurJob?.playerForced == true;
        if (t.def.defName == Obsidia.Gel || caravan != null && t.def.IsDrug) count = 1;
        int n = Rules.FitMeal(Capacity(p), Load(p), m.Weight, count, ordered);
        TraceLog.Event("meal", p, $"item={TraceLog.Id(t)} forced={ordered} requested={count} accepted={n} nutrition={m.Nutrition:R}");
        if (n > 0)
        {
            if (Ensure(p).Store(t, n, m) && caravan != null)
            {
                caravan.RecacheInventory();
                TraceLog.Event("caravan_meal", p, $"item={t.def.defName} count={n} nutrition={m.Nutrition:R}");
            }
        }
        else if (ordered) Reject(T("Переработчик заполнен", "Digester is full"), p);
        __result = 0;
        return false;
    }
    internal static string ItemTip(Pawn p, Thing t)
    {
        if (!Item(t) || t is Corpse or MinifiedThing { InnerThing: null } || Hazards.Armed(t)) return null;
        string tip = Processor.HasPreview(t) ? string.Join("\n", Processor.Preview(p, t)) : null;
        if (t.def.ingestible != null || Obsidia.Heart(t) != null) return tip;
        var m = Material.For(t, p);
        var values = m.Valuables;
        if (values.Strength <= 0) return tip;
        int n = Rules.Fit(1.2f * Capacity(p) - Load(p), m.Weight, t.stackCount);
        if (n <= 0) return tip;
        var line = Processor.ValueLine(values.Scale(n * Wear.Available(t, m)));
        if (line == null) return tip;
        return (string.IsNullOrEmpty(tip) ? "" : tip + "\n") + $"×{n}  " + line;
    }

    internal static bool Item(Thing t) => t is Corpse || (t != null && t.def.category == ThingCategory.Item && t.def.EverHaulable);
    internal static string Blocked(Pawn p, Thing t)
    {
        if (!Active(p) || p.Downed || !p.Spawned || t == null || !t.Spawned || p.Map != t.Map ||
            !p.health.capacities.CapableOf(DefDatabase<PawnCapacityDef>.GetNamed("Eating"))) return T("Недоступно", "Unavailable");
        if (Princess.Notice(p, t) is { } notice) return notice;
        if (t is MinifiedThing mini && (mini.InnerThing is not Building inner || !inner.def.destroyable ||
            inner.questTags?.Count > 0 || PipeTank.Occupied(inner) || (inner is IThingHolder owner && owner.GetDirectlyHeldThings()?.Count > 0) ||
            inner.AllComps?.OfType<IThingHolder>().Any(x => x.GetDirectlyHeldThings()?.Count > 0) == true))
            return T("Проверьте содержимое постройки", "Check the contents first");
        if (t.questTags?.Count > 0 || !t.def.destroyable || t is not Corpse and not MinifiedThing &&
            Bodies.HasCargo(t)) return T("Защищённый объект", "Protected object");
        if (t is Building && !t.def.useHitPoints)
            return T("У постройки нет прочности. Разъесть её нельзя.", "This structure has no hit points to dissolve.");
        if (t is Building b && !Corrosion.Allowed(p, b)) return T("Нельзя разъесть", "Cannot dissolve");
        if (t is Building tank && PipeTank.Occupied(tank))
        {
            if (!PipeTank.TryRead(tank, out var tap)) return T("Сначала опустошите бак", "Empty the tank first");
            if (PipeTank.Fit(p, tap).Count <= 0)
                return T("Нет места для порции", "No room for a portion");
        }
        if (t is not Building && !Item(t)) return T("Неподходящая цель", "Invalid target");
        if (t is not Building && Rules.Fit(1.2f * Capacity(p) - Load(p), Material.For(t, p).Weight, 1) == 0)
            return T("Нет места", "No space");
        if (!p.CanReach(t, PathEndMode.Touch, Danger.Deadly)) return T("Нет пути", "No path");
        return null;
    }
    internal static void Order(Pawn p, Thing t)
    {
        TraceLog.Event("order", p, $"target={TraceLog.Id(t)}");
        if (t is Pawn && Princess.Notice(p, t) is { } notice) { Reject(notice, p); return; }
        if (t is Pawn victim)
        {
            if (Bodies.FriendTarget(p, victim) && Symbiont.Resource(p) != null)
            {
                Bodies.OrderShelter(p, victim);
                return;
            }
            var a = p.abilities?.GetAbility(DefDatabase<AbilityDef>.GetNamed("BS_SlimeEngulf_New"));
            if (a == null || !p.Drafted) { Reject(T("Для захвата живой цели призовите слизь на службу", "Draft the slime to engulf live prey"), p); return; }
            if (a.GizmoDisabled(out var why))
            {
                TraceLog.Event("rejected", p, $"source=Order reason=ability_disabled");
                Messages.Message(why, p, MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (!Symbiont.Fits(p, victim, 1.2f)) { Reject(T("Добыча не помещается", "Prey will not fit"), p); return; }
            if (Symbiont.Mod(p, "engolirAoPuxar") > 0 && victim.Downed && victim.HostileTo(p) && victim.RaceProps.IsFlesh &&
                p.Position.InHorDistOf(victim.Position, 12.9f) && GenSight.LineOfSight(p.Position, victim.Position, p.Map))
            {
                if (!Symbiont.Fits(p, victim, 1))
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(T("Перегруз. Продолжить?", "Overload. Continue?"), () => Bodies.Capture(p, victim), true));
                else Bodies.Capture(p, victim);
                return;
            }
            if (!a.verb.ValidateTarget(victim, true) || !a.CanApplyOn(new LocalTargetInfo(victim))) return;
            if (a.verb.CanHitTarget(victim))
            {
                if (!Symbiont.Fits(p, victim, 1))
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(T("Перегруз. Продолжить?", "Overload. Continue?"), () => a.QueueCastingJob(victim, victim), true));
                else a.QueueCastingJob(victim, victim);
            }
            else Reject(T("Цель недоступна для захвата", "Cannot engulf target"), p);
            return;
        }
        if (Blocked(p, t) is { } reason) { Reject(reason, p); return; }
        bool building = t is Building;
        bool siphon = t is Building tank && PipeTank.Occupied(tank);
        int n = 1;
        void Issue()
        {
            if (Blocked(p, t) is { } msg) { Reject(msg, p); return; }
            if (building && PipeTank.Occupied((Building)t) != siphon)
            {
                Reject(T("Содержимое бака изменилось", "Tank contents changed"), p);
                return;
            }
            var j = JobMaker.MakeJob(siphon ? OS_Siphon : building ? OS_Dissolve : OS_Swallow, t);
            j.count = n;
            p.jobs.TryTakeOrderedJob(j, JobTag.Misc);
            TraceLog.Event("job", p, $"target={TraceLog.Id(t)} count={n} building={building}");
        }
        if (siphon)
        {
            if (!PipeTank.TryRead((Building)t, out var tap)) return;
            tap = PipeTank.Fit(p, tap);
            if (tap.Count <= 0) return;
            n = tap.Count;
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(tap.Describe(p, (Building)t), Issue, true));
            return;
        }
        if (building)
        {
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(Corrosion.Describe(p, (Building)t), Issue, true));
            return;
        }
        var m = Material.For(t, p);
        float cap = Capacity(p), load = Load(p);
        n = Rules.Fit(cap * 1.2f - load, m.Weight, t.def.IsDrug || t.def.defName == Obsidia.Gel ? 1 : t.stackCount);
        bool over = load + n * m.Weight > cap + .0001f;
        bool risk = t.TryGetComp<CompExplosive>() != null || t.def.defName == "BOR_Neutronium";
        bool unique = Bodies.Unique(t);
        if (!over && !risk && !unique && !m.Tenebrite)
        {
            Issue();
            return;
        }
        var text = $"{t.LabelNoCount} × {n}   ·   {n * m.Weight:0.###} kg   ·   +{n * m.Nutrition * Wear.Available(t, m):0.####} BM";
        if (!Hazards.Armed(t) && Processor.ValueLine(m.Valuables.Scale(n * Wear.Available(t, m))) is { } valueLine)
            text += "\n" + valueLine;
        if (over) text += T("\nПерегруз!", "\nOverload!");
        if (risk)
        {
            text += T("\nВзрывоопасно! ", "\nExplosive! ") +
                (t.def.defName == "BOR_Neutronium" ? T("Огонь", "Fire") : t.TryGetComp<CompExplosive>()?.Props.explosiveDamageType?.label);
            if (Hazards.Armed(t))
                text += Hazards.Timer(t) + T("\nПоглощение не остановит отсчёт.", "\nSwallowing will not stop the fuse.");
        }
        if (m.Tenebrite) text += Tenebrite.Warning(p, n * m.TenebriteWork, GrossLoad(p) + .5f * n * m.Weight);
        if (!m.Food && t is not Corpse) text += T("\nВремя на пустой желудок, ч ≈ ", "\nTime if empty, hours ≈ ") + (m.Hours * n * (1 + .25f * n * m.Weight / cap) / p.BodySize).ToString("0.##");
        if (Processor.HasPreview(t)) text += "\n" + string.Join("\n", Processor.Preview(p, t));
        if (unique)
            text += T("\nУникальный предмет и его данные будут уничтожены!", "\nThe unique item and its data will be destroyed!");
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(text, Issue, true));
    }
}

public sealed class SwallowProvider : FloatMenuOptionProvider
{
    protected override bool Drafted => true;
    protected override bool Undrafted => true;
    protected override bool Multiselect => false;
    protected override bool RequiresManipulation => false;
    protected override FloatMenuOption GetSingleOptionFor(Pawn v, FloatMenuContext context)
    {
        var p = context.FirstSelectedPawn;
        if (!Active(p) || !p.Drafted || !Bodies.FriendTarget(p, v) || Symbiont.Resource(p) == null) return null;
        string label = T("Взять под защиту", "Shelter") + " · " + v.LabelShortCap;
        if (Bodies.ShelterReason(p, v, 1.2f) is { } why) return new FloatMenuOption(label + " (" + why + ")", null);
        return new FloatMenuOption(label, () => Bodies.OrderShelter(p, v));
    }

    protected override FloatMenuOption GetSingleOptionFor(Thing t, FloatMenuContext context)
    {
        var p = context.FirstSelectedPawn;
        if (!Active(p) || !(Controls.Item(t) || t is Building && t.def.useHitPoints && p.genes.HasActiveGene(OS_Corrosion))) return null;
        var reason = Controls.Blocked(p, t);
        string action = t switch
        {
            Building tank when PipeTank.Occupied(tank) => T("Поглотить из бака", "Siphon tank"),
            Building => T("Присосаться", "Dissolve"),
            _ => T("Поглотить", "Swallow")
        };
        string label = action + " · " + t.Label;
        if (reason != null) return new FloatMenuOption(label + " (" + reason + ")", null);
        var option = new FloatMenuOption(label, () => Controls.Order(p, t));
        if (t is Corpse) option.tooltip = new TipSignal(string.Join("\n", BodyRewards.Forecast(p, t)));
        else if (Controls.ItemTip(p, t) is { Length: > 0 } tip) option.tooltip = new TipSignal(tip);
        return option;
    }
}

public sealed class Swallow : JobDriver
{
    public override bool TryMakePreToilReservations(bool errorOnFailed) => pawn.Reserve(TargetThingA, job, 1, -1, null, errorOnFailed);
    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedOrNull(TargetIndex.A);
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Wait(60, TargetIndex.A).WithProgressBarToilDelay(TargetIndex.A).FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Do(() =>
        {
            var t = TargetThingA;
            if (job.def == OS_Shelter)
            {
                if (t is not Pawn v) return;
                if (Bodies.ShelterReason(pawn, v, job.count == 120 ? 1.2f : 1) is { } why) { Reject(why, pawn); return; }
                if (!Bodies.Capture(pawn, v)) Reject(T("Не удалось взять под защиту", "Could not shelter pawn"), pawn);
                return;
            }
            if (Controls.Blocked(pawn, t) is { } reason) { Reject(reason, pawn); return; }
            if (job.def == OS_Siphon)
            {
                if (t is not Building b || !PipeTank.Siphon(pawn, b, job.count))
                    Reject(T("Содержимое бака изменилось", "Tank contents changed"), pawn);
                return;
            }
            if (t is Corpse) { Bodies.Capture(pawn, t); return; }
            var m = Material.For(t, pawn);
            int n = Rules.Fit(1.2f * Capacity(pawn) - Load(pawn), m.Weight, Math.Min(job.count, t.stackCount));
            if (n > 0) Ensure(pawn).Store(t, n, m);
        });
    }
}
