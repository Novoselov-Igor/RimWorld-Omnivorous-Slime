using System.Runtime.CompilerServices;

namespace OmnivorousSlime;

// Notifications only. A loss is never a spendable resource.
internal sealed class Overflow
{
    internal const int Lifetime = 2500;
    private static readonly ConditionalWeakTable<Pawn, Overflow> recent = new();
    private int lastTick;
    private float total;

    internal static void Record(Pawn pawn, float amount)
    {
        if (amount <= .000001f) return;
        int now = Find.TickManager.TicksGame;
        var entry = recent.GetOrCreateValue(pawn);
        if (now - entry.lastTick >= Lifetime) entry.total = 0;
        entry.total += amount;
        entry.lastTick = now;
    }

    internal static float Recent(Pawn pawn) =>
        recent.TryGetValue(pawn, out var entry) && Find.TickManager.TicksGame - entry.lastTick < Lifetime
            ? entry.total : 0;
}

public sealed class Alert_BiomassOverflow : Alert
{
    public override AlertPriority Priority => AlertPriority.Medium;
    public override string GetLabel() => T("Избыток биомассы", "Excess biomass");
    private static List<Pawn> Affected() =>
        PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_OfPlayerFaction
            .Where(p => Overflow.Recent(p) > 0).ToList();

    public override AlertReport GetReport()
    {
        var pawns = Affected();
        return pawns.Count == 0 ? AlertReport.Inactive : AlertReport.CulpritsAre(pawns);
    }

    public override TaggedString GetExplanation()
    {
        var text = T("Желудок и запас биомассы заполнились. Избыток пропал. Потери за серию переполнений",
                     "Both the stomach and biomass reserve filled up. Biomass lost during this overflow");
        foreach (var p in Affected())
            text += $"\n  • {p.LabelShortCap}   −{Overflow.Recent(p):0.#####} BM";
        return text;
    }
}
