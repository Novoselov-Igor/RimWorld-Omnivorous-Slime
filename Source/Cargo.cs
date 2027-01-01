namespace OmnivorousSlime;

public sealed partial class Processor
{
    // ThingOwner can lose or reorder entries while loading (e.g. a removed
    // item def). A stale index must never turn another object into a meal.
    private void RestoreQueue()
    {
        Queue ??= new();
        var cargo = new CargoIndex<Thing>(Contents, t => t.thingIDNumber);
        foreach (var b in Queue.ToArray())
        {
            if (b.Index < 0 && b.ItemId < 0) continue; // Dissolved building material.
            Thing item = cargo.Take(b.ItemId, b.Index);
            if (item == null)
            {
                Queue.Remove(b);
                TraceLog.Event("missing_batch", pawn, $"id={b.ItemId} index={b.Index}");
                continue;
            }
            b.Item = item;
            if (!b.ReturnOnly && b.M.Kind != "Organic" && Obsidia.Heart(item) != null)
            {
                // Older builds stored recipe parts. Keep the processed and paid
                // fractions, switch the remaining work to a single organic core.
                b.Progress = b.UnitProgress;
                b.Phase = 0;
                b.M = Obsidia.Core(item.def.defName, b.M.Weight, Material.Stack(item.def));
            }
            if (!b.ReturnOnly && item is MinifiedThing { InnerThing: Building building })
            {
                if (Corrosion.Source(building) == Rules.BuildingSource.None)
                {
                    // Older queues may have credited a free prop as ore.
                    // Preserve the actual object, wear and occupied mass.
                    b.M = Material.InertBuilding(building.def.defName, b.M.Weight);
                    b.Phase = 0;
                }
                else if (b.Initial < 0 && b.M.Parts == null && b.M.Kind != "NoYield")
                    b.M = b.M with { Nutrition = Corrosion.Parts(building, pawn, true).Sum(x => x.Nutrition) };
            }
        }
        foreach (var item in Contents)
            if (!cargo.Matched(item)) HoldForReturn(item);
    }

    private void HoldForReturn(Thing item)
    {
        // No nutrition, countdown or assimilation for unrecognized cargo.
        float kg = item.def.statBases?.FirstOrDefault(s => s.stat == StatDefOf.Mass)?.value ?? 1;
        var m = new Material(item.def.defName, "ReturnOnly", Math.Max(.001f, kg), 0, 0, 1, 0, 0);
        Queue.Add(new Batch { Item = item, M = m });
        TraceLog.Event("held_for_return", pawn, $"item={TraceLog.Id(item)}");
    }

    internal static bool ReturnItem(Pawn p, Thing t)
    {
        if (t.Spawned || t.Destroyed) return true;
        if (p.MapHeld is { } map && p.PositionHeld.InBounds(map))
        {
            var placement = Obsidia.Placement(t, map);
            bool placed = t.holdingOwner is { } source
                ? source.TryDrop(t, p.PositionHeld, map, ThingPlaceMode.Near, out _, nearPlaceValidator: placement)
                : GenPlace.TryPlaceThing(t, p.PositionHeld, map, ThingPlaceMode.Near, extraValidator: placement);
            if (placed || t.Destroyed || t.Spawned) return true;
        }
        // In transit or surrounded by blocked cells. Keep the actual instance,
        // including wearer data, item condition and the paid biomass mark.
        var inventory = p.inventory?.innerContainer;
        return inventory != null && (inventory.Contains(t) || inventory.TryAddOrTransfer(t, false));
    }

    internal bool Protect(Thing t)
    {
        if (ReturnItem(pawn, t)) return true;
        if (!Contents.TryAddOrTransfer(t, false)) return false;
        HoldForReturn(t);
        return true;
    }

    internal void Empty()
    {
        foreach (var t in Contents.ToArray())
        {
            bool ok = ReturnItem(pawn, t);
            TraceLog.Event("unload", pawn, $"item={TraceLog.Id(t)} returned={ok} inventory={pawn.inventory?.innerContainer.Contains(t) == true}");
        }
        // Dissolved structure portions cannot be returned as free resources.
        Queue.RemoveAll(b => b.Item == null || !Contents.Contains(b.Item));
    }
}
