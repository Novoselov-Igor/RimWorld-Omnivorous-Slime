namespace OmnivorousSlime;

// Estimate a stage change without temporarily changing genes or invalidating
// BS caches. Final ejection always uses the pawn's actual current BodySize.
internal static class SizePreview
{
    internal static string Warning(Pawn pawn, float reserve)
    {
        var live = Bodies.List(pawn).OfType<Pawn>().Where(v => !v.Dead).ToList();
        float load = Load(pawn);
        if (load <= 0 && live.Count == 0) return "";
        var def = DefDatabase<HediffDef>.GetNamedSilentFail("BS_SlimeMetabolism");
        if (def?.stages == null || pawn.health.hediffSet.GetFirstHediffOfDef(def) is not { } current) return "";
        var next = def.stages.LastOrDefault(s => s.minSeverity <= Math.Max(.05f, reserve));
        if (next == null || current.CurStage == next) return "";
        static float Offset(HediffStage s) =>
            s?.statOffsets?.FirstOrDefault(m => m.stat.defName == "SM_BodySizeOffset")?.value ?? 0;
        static float Factor(HediffStage s) =>
            s?.statFactors?.FirstOrDefault(m => m.stat.defName == "SM_BodySizeMultiplier")?.value ?? 1;
        float size = Rules.EstimateSize(pawn.BodySize, Offset(current.CurStage), Factor(current.CurStage),
            Offset(next), Factor(next));
        if (size >= pawn.BodySize) return "";
        int count = live.Count(v => !Rules.FitsBody(size, v.BodySize));
        float limit = Rules.Capacity(size) * 1.2f;
        bool over = load > limit + .0001f;
        if (!over && count == 0) return "";
        string text = T("При уменьшении размера до ≈ ", "At an estimated body size of ") + size.ToString("0.##") +
            T(" предел загрузки составит ", " the load limit will be ") + $"{limit:0.##} kg.";
        if (count > 0) text += T("\nПридётся выпустить живых целей — ", "\nLive targets to release — ") + count;
        if (over) text += T("\nСлизь может выплюнуть часть содержимого.", "\nThe slime may eject some contents.");
        return text;
    }

    internal static void ApplyGoal(Pawn pawn, Gene_Resource g, float goal)
    {
        void Apply()
        {
            if (SlimePatches.Reserve(pawn) == g && g.Max > 0)
            {
                g.SetTargetValuePct(Math.Clamp(goal / g.Max, 0, 1));
                TraceLog.State(pawn, "goal_changed");
            }
        }
        // A full stomach delays the size change until it has room again.
        string warning = goal < SlimePatches.Goal(g) && goal < g.Value ? Warning(pawn, goal) : "";
        if (warning.Length == 0) Apply();
        else Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
            T("Снизить цель до ", "Lower the target to ") + goal.ToString("P1") + "?\n" + warning, Apply));
    }
}
