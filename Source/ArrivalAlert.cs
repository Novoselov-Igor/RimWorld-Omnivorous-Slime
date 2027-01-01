using RimWorld.Planet;

namespace OmnivorousSlime;

// The absolute deadlines are already saved. Rebuild the alert from them so
// loading, moving cargo or splitting a caravan cannot clear the warning.
public sealed class Alert_SlimeArrival : Alert
{
    public override AlertPriority Priority => AlertPriority.Critical;
    public override string GetLabel() => T("Взрыв при выходе на карту", "Explosion on map entry");

    static IEnumerable<(Thing item, Pawn carrier, Caravan caravan)> Pending()
    {
        if (Current.Game?.GetComponent<Instability>()?.deadlines is not { Count: > 0 } active) yield break;
        foreach (var (item, end) in active)
        {
            if (end > Find.TickManager.TicksGame || item.Destroyed || item.MapHeld != null || !Hazards.Expired(item)) continue;
            var pawn = (item.ParentHolder as Processor)?.pawn ?? (item.ParentHolder as Pawn_InventoryTracker)?.pawn;
            var caravan = pawn?.GetCaravan() ?? item.GetCaravan();
            if (caravan?.IsPlayerControlled == true || pawn?.Faction?.IsPlayer == true)
                yield return (item, pawn, caravan);
        }
    }

    public override AlertReport GetReport()
    {
        var entries = Pending().ToList();
        if (entries.Count == 0) return AlertReport.Inactive;
        var caravans = entries.Select(x => x.caravan).Where(c => c != null).Distinct().ToList();
        return caravans.Count > 0 ? AlertReport.CulpritsAre(caravans) : AlertReport.Active;
    }

    public override TaggedString GetExplanation()
    {
        string text = T("Фитиль догорел в пути. Выплюнуть предмет уже нельзя. Он сработает при появлении на карте и может задеть соседних пешек.",
            "The fuse expired in transit. It is too late to eject the item. It will go off on map entry and may hit nearby pawns.");
        foreach (var (item, pawn, caravan) in Pending())
        {
            text += "\n  • ";
            if (caravan != null) text += caravan.LabelCap + "  ·  ";
            if (pawn != null) text += pawn.LabelShortCap + "  ·  ";
            text += item.Label;
        }
        return text;
    }
}
