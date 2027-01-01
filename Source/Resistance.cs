using System.Reflection;
namespace OmnivorousSlime;

internal static partial class Symbiont
{
    static MethodInfo wound;

    internal static Struggle? Match(Pawn p, Pawn v)
    {
        if (!installed || v == null || v == p || v.Dead) return null;
        try
        {
            if (Resource(p) is not { } a || a.def.defName != Struggle.Voracious || GeneOf(v) is not { } b || (Id(a) != 0 && Id(a) == Id(b)))
                return null;
            int Pure(object g) => (int)AccessTools.Property(g.GetType(), "Pureza").GetValue(g);
            int Level(object g) => (int)AccessTools.Field(g.GetType(), "nivel").GetValue(g);
            return Struggle.Match(Pure(a), Pure(b), Level(a), Level(b));
        }
        catch (Exception e) { Log.WarningOnce("[Omnivorous Slime] Resistance: " + e, 713982); return null; }
    }

    internal static bool Escaping(Pawn p, Pawn v) => Match(p, v) is { } fight &&
        (fight.Forced || Get(p)?.struggles.GetValueOrDefault(v.thingIDNumber) == Struggle.Duration);

    internal static string Preview(Pawn p, Thing t, Processor s, out bool escaping)
    {
        escaping = false;
        if (t is not Pawn v || Match(p, v) is not { } fight) return null;
        int time = Math.Max(0, s?.struggles.GetValueOrDefault(v.thingIDNumber) ?? 0);
        escaping = fight.Forced || time >= Struggle.Duration;
        if (time >= Struggle.Duration) return T("Симбионт пытается выбраться", "Symbiont trying to escape");
        if (fight.Forced)
            return T($"Побег через {Struggle.Duration - time} тиков, желудку останется 1 HP",
                     $"Escape in {Struggle.Duration - time} ticks, stomach left at 1 HP");
        if (fight.Bite > 0)
            return T($"Урон желудку за 60 тиков — {fight.Bite:0.##}", $"Stomach damage per 60 ticks — {fight.Bite:0.##}");
        return T("Симбионт не сопротивляется", "No symbiont resistance");
    }

    static BodyPartRecord Stomach(Pawn p)
    {
        BodyPartRecord ordinary = null;
        foreach (var part in p.health.hediffSet.GetNotMissingParts())
        {
            if (part.def.defName == "BS_SlimeBigStomach") return part;
            if (part.def.defName == "Stomach") ordinary = part;
        }
        return ordinary;
    }

    // 1.7 GetPartHealth rounds to whole HP. Capping a fractional Bite using
    // that value alone could leave a previously injured stomach below 1 HP.
    static float Health(Pawn p, BodyPartRecord part)
    {
        if (part == null) return 0;
        var set = p.health.hediffSet;
        float hp = part.def.GetMaxHealth(p);
        foreach (var h in set.hediffs)
            if (h is Hediff_Injury && h.Part == part) hp -= h.Severity;
        return Math.Max(0, hp);
    }

    // Use Divine Bio's fractional injury, bypassing the generic eject-on-damage
    // hook. Never substitute the torso if the stomach has been lost.
    static void Bite(Pawn p, BodyPartRecord part, float amount)
    {
        if (part == null || amount < .01f) return;
        if (wound != null) wound.Invoke(null, new object[] { p, part, amount });
        else
        {
            var injury = HediffMaker.MakeHediff(HediffDefOf.Bite, p, part);
            injury.Severity = amount;
            p.health.AddHediff(injury, part);
        }
    }

    internal static void Resist(Processor s, Pawn v, int interval, int work)
    {
        if (work <= 0) return;
        var p = s.pawn;
        int id = v.thingIDNumber;
        try
        {
            if (Match(p, v) is not { } fight) { s.struggles.Remove(id); return; }
            int time = s.struggles.GetValueOrDefault(id);
            if (fight.Forced && time < Struggle.Duration)
            {
                time = s.struggles[id] = Struggle.Advance(time, interval, work);
                TraceLog.Event("struggle", p, $"target={TraceLog.Id(v)} ticks={time}");
                if (time < Struggle.Duration) return;
            }
            bool pending = time >= Struggle.Duration;
            if (!pending && fight.Bite <= 0) { s.struggles.Remove(id); return; }
            var part = Stomach(p);
            float hp = Health(p, part);
            if (time < 0) work = Struggle.Advance(time, interval, work);
            float hit = pending && !fight.Forced ? 0 : fight.Damage(hp, work);
            if (!pending)
            {
                s.struggles.Remove(id);
                if (part == null) return;
                Bite(p, part, hit);
                TraceLog.Event("struggle_bite", p, $"target={TraceLog.Id(v)} hp={hp:0.####} hit={hit:0.####}");
                if (p.Dead || Health(p, part) > 1.01f) return;
                s.struggles[id] = Struggle.Duration; // Pending safe placement, no more bites.
            }
            if (!Bodies.Drop(p, v, "resistance")) return;
            if (fight.Forced) Bite(p, part, hit);
            TraceLog.Event("escape", p, $"target={TraceLog.Id(v)} forced={fight.Forced} ticks={time} hp={hp:0.####} hit={(fight.Forced ? hit : 0):0.####}");
            if (p.Dead || !p.Spawned) return;
            p.stances?.stunner?.StunFor(90, v, false, true, false);
            NotifyEscape(p, v);
        }
        catch (Exception e) { TraceLog.Error("resistance", e); }
    }

    static void NotifyEscape(Pawn p, Pawn v)
    {
        Messages.Message("BD_RasgouEstomago".Translate(v.Named("ALVO"), p.Named("PAWN")), p,
            p.Faction == Faction.OfPlayer ? MessageTypeDefOf.NegativeEvent : MessageTypeDefOf.PositiveEvent);
    }
}
