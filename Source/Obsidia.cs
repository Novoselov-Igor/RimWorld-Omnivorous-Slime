namespace OmnivorousSlime;

// Optional Obsidia Expansion and Nanomorph support. Both items stay in their
// original Thing instances. The hatcher and resource effect own their state.
internal static class Obsidia
{
    internal const string Gel = "OE_Nanomorph_Nanogel";
    const string Nanogenic = "OE_Nanomorph_Nanogenic";
    static readonly System.Reflection.FieldInfo Progress = AccessTools.Field(typeof(CompHatcher), "gestateProgress");

    internal static void Install(Harmony h)
    {
        if (!DefDatabase<ThingDef>.AllDefsListForReading.Any(d => Rules.SlimeHeartName(d.defName))) return;
        try
        {
            foreach (var method in new[] { "CompTick", "Hatch" })
                h.Patch(AccessTools.DeclaredMethod(typeof(CompHatcher), method),
                    prefix: new HarmonyMethod(typeof(Obsidia), nameof(AllowHatching)));
        }
        catch (Exception e) { Log.Warning("[Omnivorous Slime] Obsidia hearts: " + e); }
    }

    internal static CompHatcher Heart(Thing t) => Rules.SlimeHeartName(t?.def?.defName) ? t.TryGetComp<CompHatcher>() : null;
    static bool AllowHatching(CompHatcher __instance) =>
        __instance.parent?.ParentHolder is not Processor || !Rules.SlimeHeartName(__instance.parent.def.defName);

    internal static Material Core(string name, float kg, int stack) =>
        new(name, "Organic", Rules.UnitMass(kg, stack), Rules.Yield(kg, stack, true),
            Rules.Hours("Organic") * Rules.UnitMass(kg, stack) / 93.75f, 1, 1, 0);

    // CompHatcher.PreAbsorbStack averages the progress of merged stacks.
    // Avoid merging on ejection without changing normal map stacking.
    internal static Predicate<IntVec3> Placement(Thing t, Map map) => Heart(t) == null ? null :
        cell => !cell.GetThingList(map).Any(other => other.def == t.def);

    internal static float? Gestation(CompHatcher h) => h == null ? null : Progress?.GetValue(h) as float?;
    internal static Gene_Resource Reserve(Pawn p)
    {
        var def = DefDatabase<GeneDef>.GetNamedSilentFail(Nanogenic);
        return def != null ? p.genes?.GetGene(def) as Gene_Resource : null;
    }

    internal static IEnumerable<string> Preview(Pawn p, Thing t)
    {
        if (Heart(t) is { } h)
        {
            yield return T("Органическое ядро · без продукции слизи", "Organic core · no slime products");
            yield return T("Внутри вылупление остановлено", "Hatching paused inside") +
                (Gestation(h) is float stage ? $" · {stage:P1}" : "");
            yield break;
        }
        if (Reserve(p) is not { } gene)
        {
            yield return T("Нет гена Nanogenic · только питание", "No Nanogenic gene · nutrition only");
            yield break;
        }
        yield return $"Nanogenic   {gene.Value:0.##} / {gene.Max:0.##}";
        var effect = t.def.ingestible?.outcomeDoers?.FirstOrDefault(d =>
            d.GetType().FullName == "EBSGFramework.IngestionOutcomeDoer_OffsetResource");
        if (effect != null && AccessTools.Field(effect.GetType(), "offset")?.GetValue(effect) is float amount)
            yield return T("За порцию до ", "Per dose up to ") + $"+{amount:0.##}" +
                T(" после переваривания", " after digestion");
    }
}
