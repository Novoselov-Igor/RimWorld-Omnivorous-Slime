using System.Runtime.CompilerServices;

namespace OmnivorousSlime;

// Persist the exact yield left on an ejected item, independently of rounded HP or repairs.
internal static class Wear
{
    private sealed class Mark { internal float left = 1; }
    private static readonly ConditionalWeakTable<Thing, Mark> marks = new();
    internal static float Ceiling(Thing t) => marks.TryGetValue(t, out var m) ? m.left : 1;
    internal static void Split(Thing from, Thing to)
    {
        if (to != null && from != to && marks.TryGetValue(from, out var m))
            marks.GetOrCreateValue(to).left = m.left;
    }
    internal static void Save(Thing __instance)
    {
        if (__instance.def?.useHitPoints != true || __instance.def.category != ThingCategory.Item) return;
        if (Scribe.mode == LoadSaveMode.Saving)
        {
            if (marks.TryGetValue(__instance, out var m)) Scribe_Values.Look(ref m.left, "os_yieldLeft", 1f);
        }
        else if (Scribe.mode == LoadSaveMode.LoadingVars)
        {
            float left = 1;
            Scribe_Values.Look(ref left, "os_yieldLeft", 1f);
            if (left < 1) marks.GetOrCreateValue(__instance).left = Math.Max(0, left);
        }
    }

    internal static Thing Subject(Thing t, Material m)
    {
        if (m.Food || t is null or Corpse) return null;
        if (t is MinifiedThing mini) t = mini.InnerThing;
        return t?.def.useHitPoints == true ? t : null;
    }
    internal static float Available(Thing item, Material m)
    {
        var t = Subject(item, m);
        if (t == null) return 1;
        if (t is Building b)
            return Rules.Available(b.HitPoints, Corrosion.Full(b), 1 - Corrosion.Of(b).fraction);
        return Rules.Available(t.HitPoints, t.MaxHitPoints, Ceiling(t));
    }

    internal static void Apply(Thing t, float remaining, float paid)
    {
        if (t is Building b)
        {
            // Packed furniture keeps the same permanent loss when installed again.
            var damage = Corrosion.Of(b);
            damage.fraction = Math.Min(1, damage.fraction + paid);
            b.HitPoints = Rules.WornHP(b.HitPoints, Corrosion.Full(b), remaining);
            return;
        }
        marks.GetOrCreateValue(t).left = remaining;
        t.HitPoints = Rules.WornHP(t.HitPoints, t.MaxHitPoints, remaining);
    }
}
