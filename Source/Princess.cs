using System.Reflection;

namespace OmnivorousSlime;

// Divine Bio owns the incubation clock and the saved list of births. Its
// MapComponent can only complete either transformation on a spawned target.
internal static class Princess
{
    static Type hediff;
    static MethodInfo pending;
    static Func<bool> enabled;
    static bool reported;

    internal static void Install()
    {
        hediff = AccessTools.TypeByName("Biodivino.Hediff_Princesa");
        if (hediff == null) return;
        try
        {
            var util = AccessTools.TypeByName("Biodivino.EnxameUtil");
            var map = AccessTools.TypeByName("Biodivino.MapComponent_Enxame");
            enabled = AccessTools.PropertyGetter(util, "Ligado")?.CreateDelegate<Func<bool>>();
            pending = AccessTools.Method(map, "TemPrincesa", new[] { typeof(Pawn) });
            if (pending?.ReturnType != typeof(bool) || enabled == null)
                throw new MissingMemberException("Divine Bio princess API");
        }
        catch (Exception ex) { pending = null; TraceLog.Error("princess_install", ex); }
    }

    static Hediff Infection(Pawn v)
    {
        if (v?.health?.hediffSet?.hediffs is { } list)
            foreach (var h in list)
                if (hediff.IsInstanceOfType(h)) return h;
        return null;
    }

    static bool Queued(Map map, Pawn dead) => map?.components != null &&
        map.GetComponent(pending.DeclaringType) is { } swarm && (bool)pending.Invoke(swarm, new object[] { dead });

    // A surviving hediff alone cannot prove a birth is pending. Divine Bio
    // cancels on fire or desiccation and can reject a destroyed core.
    internal static string Reason(Pawn p, Thing t, bool preview = false)
    {
        if (pending == null) return null;
        try
        {
            if (t is Pawn { Dead: false } v && Infection(v) is { } h && enabled())
                return Rules.PrincessReady(h.Severity) ? "princess_host" : preview ? "princess_growing" : null;
            if (t is Corpse { Destroyed: false, InnerPawn: { } dead } && p.Map is { } map)
            {
                if (Queued(map, dead)) return "princess_body";
                // An older save can arrive with a body from another loaded map.
                if (Infection(dead) != null)
                    foreach (var other in Find.Maps)
                        if (other != map && Queued(other, dead)) return "princess_body";
            }
        }
        catch (Exception ex)
        {
            if (!reported) { TraceLog.Error("princess_check", ex); reported = true; }
            if (Infection(Bodies.PassengerPawn(t)) != null) return "princess_unknown";
        }
        return null;
    }

    internal static string Notice(Pawn p, Thing t, bool preview = false)
    {
        return Reason(p, t, preview) switch
        {
            "princess_growing" => T("Принцесса роя. При созревании слизь выпустит носителя.",
                                    "Swarm princess. The host will be released at maturity."),
            "princess_host" => T("Принцесса роя созрела. Носитель должен остаться на карте.",
                                 "Mature swarm princess. The host must stay on the map."),
            "princess_body" => T("Рой ждёт рождения королевы из этого тела.",
                                 "The swarm is waiting for a queen to emerge from this corpse."),
            "princess_unknown" => T("Не удалось проверить состояние принцессы роя.",
                                    "Could not check the swarm princess."),
            _ => null
        };
    }

    // Never mutate BS's container during its attack loop. Try again on the
    // next processor interval if no landing cell was available.
    internal static void ReleaseReady(Pawn p)
    {
        if (pending == null || !p.Spawned || Bodies.Inside(p) is not { Count: > 0 } holder) return;
        for (int i = holder.Count - 1; i >= 0; i--)
        {
            var t = holder[i];
            if (Reason(p, t) is { } reason) Bodies.Drop(p, t, reason);
        }
    }
}
