using System.Reflection;
using System.Runtime.CompilerServices;

namespace OmnivorousSlime;

internal static partial class Symbiont
{
    static AbilityDef spit, swallow;
    static AbilityCompProperties spitProps;
    static MethodInfo inhibited, spend, affinity;
    static PropertyInfo cost;
    static float damage;
    static readonly ConditionalWeakTable<Pawn, AbilityComp> prices = new();

    internal static void InstallSpit()
    {
        spit = DefDatabase<AbilityDef>.GetNamedSilentFail("BD_Cuspir");
        swallow = DefDatabase<AbilityDef>.GetNamedSilentFail("BD_Engolir");
        var props = spit?.comps?.FirstOrDefault(c => c.compClass?.Name == "CompAbilityEffect_Cuspir");
        if (props == null || swallow == null || spit.verbProperties == null) return;
        inhibited = AccessTools.Method("Biodivino.AntiSimbionte:Inibido");
        spend = AccessTools.Method("Biodivino.Gene_Simbionte:Gastar", new[] { typeof(float) });
        affinity = AccessTools.Method("Biodivino.HibridoUtil:FatorPoder");
        cost = AccessTools.Property(props.compClass, "Custo");
        damage = Convert.ToSingle(AccessTools.Field(props.GetType(), "dano").GetValue(props));
        if (inhibited != null && spend != null && cost != null && strength != null) spitProps = props;
    }

    internal static AbilityDef SpitDef(Pawn p) => spitProps != null &&
        p.abilities?.GetAbility(swallow) != null && Resource(p) != null ? spit : null;

    // Ask Divine Bio for the effective price, including its settings and mutations.
    // The proxy never enters the ability tracker or the native stomach.
    internal static string Quote(Pawn p, out float price)
    {
        price = 0;
        try
        {
            if (SpitDef(p) == null || Resource(p) is not { } g || (bool)inhibited.Invoke(null, new object[] { p }))
                return T("Симбионт недоступен", "Symbiont unavailable");
            var effect = prices.GetValue(p, static owner =>
            {
                var proxy = (AbilityComp)Activator.CreateInstance(spitProps.compClass);
                proxy.parent = new Ability { pawn = owner, def = spit };
                proxy.props = spitProps;
                return proxy;
            });
            price = (float)cost.GetValue(effect);
            if (!Rules.CanPay(g.Value, price)) return T("Мало биомассы симбионта", "Insufficient symbiont biomass");
            if (Get(p)?.spitUntil > Find.TickManager.TicksGame) return T("Перезарядка", "On cooldown");
            return null;
        }
        catch (Exception e)
        {
            Log.WarningOnce("[Omnivorous Slime] Spit: " + e, 714021);
            return T("Способность недоступна", "Spit unavailable");
        }
    }

    internal static void Launch(Pawn p, Pawn v, IntVec3 cell, float price)
    {
        var g = Resource(p);
        var s = Get(p);
        if (g == null || s == null || v.Dead || !Rules.CanPay(g.Value, price)) return;
        bool hit = !s.passengers.ContainsKey(v.thingIDNumber) && v.HostileTo(p);
        if (!Bodies.DropAt(p, v, "spit", cell, ThingPlaceMode.Direct))
        {
            Reject(T("Не удалось высадить пешку", "Could not land pawn"), p);
            return;
        }
        s.spitUntil = Find.TickManager.TicksGame + spit.cooldownTicksRange.RandomInRange;
        try
        {
            float paid = (float)spend.Invoke(g, new object[] { price });
            TraceLog.Event("spit", p, $"target={TraceLog.Id(v)} cell={cell.x},{cell.z} cost={price} paid={paid} until={s.spitUntil} hostile={hit}");
            if (!hit || v.Dead || !v.Spawned) return;
            float factor = (float)(affinity?.Invoke(null, new object[] { g, spit }) ?? 1f);
            float amount = damage * (float)strength.GetValue(g) * factor;
            v.stances?.stunner?.StunFor(180, p, false, true, false);
            if (amount > 0) v.TakeDamage(new DamageInfo(DamageDefOf.Blunt, amount, 0, -1, p));
        }
        catch (Exception e) { TraceLog.Error("spit_effect", e); }
    }
}

public sealed class Spit : JobDriver
{
    internal static Command_Action Command(Pawn p)
    {
        if (Symbiont.SpitDef(p) is not { } def || !Bodies.List(p).Any(t => t is Pawn { Dead: false })) return null;
        var reason = Symbiont.Quote(p, out float price);
        var cmd = new Command_Action
        {
            defaultLabel = T("Выплюнуть", "Spit"),
            defaultDesc = T("Выберите живую пешку и свободную клетку. Враги получают урон и оглушение. Расход биомассы симбионта ",
                "Choose one living pawn and a clear cell. Enemies take damage and are stunned. Symbiont biomass cost ") +
                $"{price:0.##}" + T(". Дальность ", ". Range ") + $"{def.verbProperties.range:0.##}",
            icon = def.uiIcon,
            groupable = false,
            action = () => Bodies.SelectLive(p, v => Aim(p, v, def))
        };
        if (reason != null) cmd.Disable(reason);
        return cmd;
    }

    static bool Clear(Pawn p, IntVec3 cell, AbilityDef def)
    {
        if (def == null || !p.Spawned || !cell.InBounds(p.Map)) return false;
        var delta = cell - p.Position;
        var verb = def.verbProperties;
        return Rules.SpitRange(delta.x, delta.z, verb.range) && cell.Standable(p.Map) &&
            cell.GetFirstPawn(p.Map) == null && !cell.Fogged(p.Map) && !cell.ContainsStaticFire(p.Map) &&
            (!verb.requireLineOfSight || GenSight.LineOfSight(p.Position, cell, p.Map));
    }

    static void Aim(Pawn p, Pawn v, AbilityDef def)
    {
        var map = p.Map;
        var targets = new TargetingParameters
        {
            canTargetLocations = true, canTargetPawns = false, canTargetBuildings = false,
            validator = t => p.Map == map && Clear(p, t.Cell, def)
        };
        Find.Targeter.BeginTargeting(targets, t =>
        {
            if (!p.Spawned || p.Map != map) return;
            var order = JobMaker.MakeJob(OS_Spit, t.Cell);
            // The pawn is despawned. Store only its ID so an interrupted job cannot
            // claim ownership, reserve it, or throw a different occupant after load.
            order.count = v.thingIDNumber;
            p.jobs.TryTakeOrderedJob(order, JobTag.Misc);
        }, null, t => t.IsValid && p.Map == map && Clear(p, t.Cell, def), p, onUpdateAction: _ =>
        {
            if (p.Spawned && p.Map == map) GenDraw.DrawRadiusRing(p.Position, def.verbProperties.range);
        });
    }

    public override bool TryMakePreToilReservations(bool errorOnFailed) => true;
    protected override IEnumerable<Toil> MakeNewToils()
    {
        if (Symbiont.SpitDef(pawn) is not { } def) yield break;
        int delay = Math.Max(1, (int)Math.Round(def.verbProperties.warmupTime * 60));
        yield return Toils_General.Wait(delay, TargetIndex.A).WithProgressBarToilDelay(TargetIndex.A);
        yield return Toils_General.Do(() => Finish(pawn, job.count, job.targetA.Cell));
    }

    internal static void Finish(Pawn p, int id, IntVec3 cell)
    {
        if (!Active(p) || p.Downed || !p.Spawned) return;
        var v = Bodies.List(p).OfType<Pawn>().FirstOrDefault(x => !x.Dead && x.thingIDNumber == id);
        if (v == null) { Reject(T("Выбранной пешки уже нет внутри", "Selected pawn no longer inside"), p); return; }
        if (Symbiont.Quote(p, out float price) is { } why) { Reject(why, p); return; }
        if (!Clear(p, cell, Symbiont.SpitDef(p)))
        { Reject(T("Клетка для высадки недоступна", "Landing cell unavailable"), p); return; }
        Symbiont.Launch(p, v, cell, price);
    }
}
