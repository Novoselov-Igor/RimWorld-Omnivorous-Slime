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
        lines.Add(T("\nВыпуск возможен только на карте. Время в пути входит в пять часов защиты. Если фитиль догорит в дороге, сброс станет невозможен. Предмет сработает при выходе на карту.",
            "\nRelease requires a map. Travel counts towards the five-hour shelter limit. An expired fuse locks ejection and triggers on map entry."));
        return string.Join("\n", lines);
    }
}
