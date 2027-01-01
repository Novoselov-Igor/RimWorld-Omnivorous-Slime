using RimWorld.Planet;
using UnityEngine;

namespace OmnivorousSlime;

internal static class Travel
{
    internal static void Install(Harmony h)
    {
        try
        {
            // The generic overload and transferables both forward to ThingCount.
            // Never patch MassUtility.InventoryMass: on-map hauling uses that too.
            foreach (var list in new[] { typeof(List<ThingCount>), typeof(ThingOwner) })
            {
                var method = AccessTools.DeclaredMethod(typeof(CollectionsMassCalculator), "MassUsage",
                    new[] { list, typeof(IgnorePawnsInventoryMode), typeof(bool), typeof(bool) });
                h.Patch(method, postfix: new HarmonyMethod(typeof(Travel),
                    list == typeof(ThingOwner) ? nameof(OwnerMass) : nameof(ListMass)));
            }
            h.Patch(AccessTools.DeclaredMethod(typeof(Caravan), "GetGizmos"),
                postfix: new HarmonyMethod(typeof(Travel), nameof(Status)));
        }
        catch (Exception e) { Log.Warning("[Omnivorous Slime] Caravan: " + e); }
    }

    // Use real item stats for transport. The 0.1 kg cutoff and the symbiont's
    // extra capacity only affect the digester. Dissolved portions have no Thing.
    internal static float Cargo(Pawn p)
    {
        if (Get(p) is not { } s) return 0;
        float kg = Bodies.Measure(p).gross;
        foreach (var t in s.Contents)
            kg += Math.Max(0, t.GetStatValue(StatDefOf.Mass)) * t.stackCount;
        foreach (var b in s.Queue)
            if (b.Item == null) kg += b.Weight;
        return kg;
    }

    static void ListMass(List<ThingCount> __0, ref float __result)
    {
        foreach (var entry in __0)
            if (entry.Count > 0 && entry.Thing is Pawn p) __result += Cargo(p);
    }

    static void OwnerMass(ThingOwner __0, ref float __result)
    {
        for (int i = 0; i < __0.Count; i++)
            if (__0[i] is Pawn p) __result += Cargo(p);
    }

    // The caravan may try again before the previous portion has been digested.
    // Do not empty the caravan larder or queue a second dose in that interval.
    internal static bool Waiting(Processor s, Thing t)
    {
        if (s == null) return false;
        if (s.Paused) return true;
        return s.Queue.Any(b => b.M.Food && (t.def.IsDrug
            ? b.Item?.def == t.def : b.M.Nutrition > 0 && b.Item?.def.IsDrug != true));
    }

    internal static void Refresh(Pawn p)
    {
        if (!p.Spawned) p.GetCaravan()?.RecacheInventory();
    }

    // Bind confirmation to one physical stack, including its count and fuse.
    // Re-evaluate the priority when accepting, never substitute a new target.
    internal readonly record struct Discard(Processor Owner, Thing Item, int Count, int End);

    internal static Discard? NextDiscard(Caravan caravan)
    {
        if (!caravan.IsPlayerControlled) return null;
        Discard? first = null;
        foreach (var p in caravan.PawnsListForReading)
        {
            if (p.Spawned || p.Dead || p.GetCaravan() != caravan || Get(p) is not { } s) continue;
            foreach (var b in s.Queue)
            {
                var t = b.Item;
                if (t is null or Pawn or Corpse || t.Destroyed || t.ParentHolder != s ||
                    !Hazards.Armed(t) || !t.def.destroyable || t.stackCount < 1) continue;
                int left = Hazards.Remaining(t);
                if (left <= 0) continue;
                int end = Find.TickManager.TicksGame + left;
                if (first == null || end < first.Value.End)
                    first = new Discard(s, t, t.stackCount, end);
            }
        }
        return first;
    }

    internal static bool Jettison(Caravan caravan, Discard selected)
    {
        if (selected.End <= Find.TickManager.TicksGame || NextDiscard(caravan) != selected)
            return false;
        var (s, item, count, end) = selected;
        if (!s.Contents.Contains(item) || item.MapHeld != null) return false;
        string id = TraceLog.Id(item);
        // No map placement, inventory transfer, digestion or material rewards.
        if (!Hazards.DiscardStack(item)) return false;
        s.Queue.RemoveAll(b => b.Item == item);
        caravan.RecacheInventory();
        TraceLog.Event("caravan_discard", s.pawn, $"item={id} count={count} until={end}");
        return true;
    }

    static Command_Action DiscardCommand(Caravan caravan, Discard selected)
    {
        string stack = $"{selected.Owner.pawn.LabelShortCap}  ·  {selected.Item.LabelNoCount} × {selected.Count}";
        string warning = T("Караван потеряет всю стопку безвозвратно.", "The caravan will permanently lose the entire stack.");
        void RejectChange() => Messages.Message(selected.End <= Find.TickManager.TicksGame ? Hazards.TooLate :
            T("Груз каравана изменился. Проверьте стопку.", "Caravan cargo changed. Check the stack again."),
            caravan, MessageTypeDefOf.RejectInput, false);
        return new Command_Action
        {
            defaultLabel = T("Сброс ", "Discard ") + Rules.FuseTime(selected.End - Find.TickManager.TicksGame),
            defaultDesc = stack + "\n" + warning,
            icon = selected.Item.def.uiIcon,
            groupable = false,
            action = () =>
            {
                if (NextDiscard(caravan) != selected) { RejectChange(); return; }
                string prompt = stack + "\n" + warning + "\n" +
                    T("Сбросить до срабатывания?", "Discard before detonation?");
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(prompt, () =>
                {
                    if (!Jettison(caravan, selected)) RejectChange();
                }, true));
            }
        };
    }

    static void Status(Caravan __instance, ref IEnumerable<Gizmo> __result)
    {
        var caravan = __instance;
        if (!caravan.IsPlayerControlled) return;
        bool found = false;
        int? fuse = null, shelter = null;
        foreach (var p in caravan.PawnsListForReading)
        {
            if (Get(p) is not { } s) continue;
            found = true;
            if (s.Urgent is { } b) fuse = Math.Min(fuse ?? int.MaxValue, Hazards.Remaining(b.Item));
            if (s.passengers.Count > 0) shelter = Math.Min(shelter ?? int.MaxValue, s.ShelterLeft);
        }
        if (!found) return;
        var label = fuse <= 0 ? T("Взрыв при входе", "Blast on entry") :
            fuse.HasValue ? T("Фитиль ", "Fuse ") + Rules.FuseTime(fuse.Value) :
            shelter.HasValue ? T("Защита ", "Shelter ") + ShelterClock.Display(shelter.Value) :
            T("Переработчики", "Digesters");
        __result = __result.Append(new Command_Action
        {
            defaultLabel = label,
            defaultDesc = T("Масса груза, пассажиры и опасные предметы в пути.", "Cargo, passengers and hazards in transit."),
            icon = ContentFinder<Texture2D>.Get("OmnivorousSlime/Omnivore"),
            groupable = false,
            action = () => Find.WindowStack.Add(new Dialog_MessageBox(Report(caravan)))
        });
        if (fuse.HasValue && NextDiscard(caravan) is { } selected)
            __result = __result.Append(DiscardCommand(caravan, selected));
    }

    static string Report(Caravan caravan)
    {
        var lines = new List<string>();
        foreach (var p in caravan.PawnsListForReading)
        {
            if (Get(p) is not { } s) continue;
            float kg = Cargo(p);
            TraceLog.Event("caravan_status", p,
                $"kg={kg:R} queue={s.Queue.Count} passengers={s.passengers.Count} left={s.ShelterLeft} armed={s.Queue.Count(b => Hazards.Armed(b.Item))}");
            lines.Add($"{p.LabelShortCap}  ·  {kg:0.##} kg  ·  " +
                T("в очереди ", "queued ") + s.Queue.Count);
            if (s.passengers.Count > 0)
                lines.Add(T("Пассажиры ", "Passengers ") + s.passengers.Count +
                    (s.Paused ? "  ·  " + ShelterClock.Display(s.ShelterLeft) :
                    T("  ·  срок истёк!", "  ·  protection expired!")));
            foreach (var b in s.Queue.Where(b => Hazards.Armed(b.Item)))
                lines.Add(b.Item.Label + Hazards.Timer(b.Item));
        }
        lines.Add(T("\n«Сброс» безвозвратно удаляет одну стопку с горящим фитилём. Если фитиль уже догорел, предмет сработает при выходе на карту. Выпустить пассажиров можно только на карте. Время в пути входит в пять часов защиты.",
            "\nDiscard permanently removes one stack with a burning fuse. An expired fuse triggers on map entry. Releasing passengers requires a map. Travel counts towards the five-hour shelter limit."));
        return string.Join("\n", lines);
    }
}
