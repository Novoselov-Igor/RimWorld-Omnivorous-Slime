using System.Reflection;
using System.Reflection.Emit;

namespace OmnivorousSlime;

[StaticConstructorOnStartup]
internal static class SlimePatches
{
    private static readonly GeneDef Growth = DefDatabase<GeneDef>.GetNamedSilentFail("OS_BiomassGrowth");
    private static readonly GeneDef Absorption = DefDatabase<GeneDef>.GetNamedSilentFail("OS_Absorption");
    private static readonly GeneDef Slime = DefDatabase<GeneDef>.GetNamedSilentFail("BS_SlimeResource");
    private static readonly FieldInfo Target = AccessTools.Field(typeof(Gene_Resource), "targetValue");
    private static readonly MethodInfo SlimeHediff;
    private static readonly MethodInfo Refresh;
    private static readonly MethodInfo HealsInner;
    private static bool enabled;

    static SlimePatches()
    {
        if (Growth == null || Slime == null) return;
        try
        {
            var power = Slime.geneClass;
            var engulf = AccessTools.TypeByName("BigAndSmall.EngulfHediff");
            var props = AccessTools.TypeByName("BigAndSmall.CompProperties_AbilityEngluf_Abstract");
            HealsInner = AccessTools.PropertyGetter(engulf, "HealsInner");
            SlimeHediff = AccessTools.PropertyGetter(power, "SlimeHediff");
            Refresh = AccessTools.Method(power, "RefreshCache");
            if (HealsInner == null || Target == null || SlimeHediff == null || Refresh == null || engulf == null || props == null)
                throw new MissingMemberException("Unexpected Big and Small API");

            var h = new Harmony("NovoselovIgor.OmnivorousSlime");
            HarmonyMethod Hook(string name) => new(typeof(SlimePatches), name);
            h.Patch(AccessTools.DeclaredMethod(power, "TickInterval"), transpiler: Hook(nameof(ReplaceExchange)));
            h.Patch(AccessTools.Method(engulf, "ProcessCorpseDestruction"), transpiler: Hook(nameof(ReplaceBodyReward)));
            h.Patch(AccessTools.PropertyGetter(engulf, "FoodFallRate"), postfix: Hook(nameof(NoPassiveMeal)));
            h.Patch(AccessTools.Method(props, "GetSizeThreshold"), postfix: Hook(nameof(PreyLimit)));
            h.Patch(AccessTools.Method(typeof(Thing), nameof(Thing.Ingested)), postfix: Hook(nameof(Meal)));
            enabled = true;
            Controls.Install(h);

            // Work on resolved defs, including those from other mods. No edits to
            // Workshop files or to the gene trackers of existing saved pawns.
            var oldGrowth = DefDatabase<GeneDef>.GetNamedSilentFail("BS_SlimeGrowth");
            if (oldGrowth != null)
                foreach (var xenotype in DefDatabase<XenotypeDef>.AllDefsListForReading)
                    GrowthReplacement.Apply(xenotype.genes, oldGrowth, Growth);

            if (ModsConfig.IsActive("biodivino.core")) Swarm.Install(h);
        }
        catch (Exception ex)
        {
            Log.Error("[Omnivorous Slime] Integration unavailable: " + ex);
        }
    }

    internal static Gene_Resource Reserve(Pawn pawn)
    {
        if (!enabled || pawn?.genes == null || !pawn.genes.HasActiveGene(Growth)) return null;
        return pawn.genes.GetGene(Slime) is Gene_Resource { Active: true } g ? g : null;
    }

    // Retain the native resource tick, timing, maximum calculation and target slider.
    // Replace only the proportional hunger exchange for this gene combination.
    private static IEnumerable<CodeInstruction> ReplaceExchange(IEnumerable<CodeInstruction> instructions,
                                                                  ILGenerator generator)
    {
        var code = instructions.ToList();
        var index = code.FindIndex(i => i.operand is MethodInfo { Name: "RecalculateMax", ReturnType: var t }
                                        && t == typeof(void));
        if (index < 0) throw new MissingMethodException("Slime tick no longer calls RecalculateMax");
        var original = generator.DefineLabel();
        code[index + 1].labels.Add(original);
        code.InsertRange(index + 1, new CodeInstruction[] {
            new(OpCodes.Ldarg_0), CodeInstruction.Call(typeof(SlimePatches), nameof(Exchange)),
            new(OpCodes.Brfalse, original), new(OpCodes.Ret)
        });
        return code;
    }

    private static bool Exchange(Gene_Resource gene)
    {
        if (Reserve(gene.pawn) != gene) return false;
        if (gene.pawn.needs?.food is { } food)
        {
            float rate = food.FoodFallPerTick;
            float floor = 0;
            if (rate > 0 && food.CurLevel <= rate * Metabolism.CheckWindow)
            {
                float nextMeal = Get(gene.pawn)?.NextMealTicks() ?? float.PositiveInfinity;
                floor = Metabolism.EmergencyFloor(food.CurLevel, rate, nextMeal);
            }
            float delta = Transfer(gene, food, 0, floor);
            if (delta > 0) food.CurLevel += delta;
        }
        var hediff = (Hediff)SlimeHediff.Invoke(gene, null);
        float size = Math.Max(0.05f, gene.Value);
        if (hediff != null && Math.Abs(hediff.Severity - size) > 0.00001f)
        {
            hediff.Severity = size;
            Refresh.Invoke(gene, null);
        }
        return true;
    }

    internal static float Limit(Gene_Resource g) => Math.Min(g.Max, Metabolism.MaxReserve / Metabolism.PerSize);
    internal static float Goal(Gene_Resource g)
    {
        float goal = (float)Target.GetValue(g);
        return Math.Clamp(float.IsFinite(goal) ? goal : 1, 0, Limit(g));
    }

    internal static float Deposit(Gene_Resource gene, Need food, float amount) =>
        Transfer(gene, food, amount, 0);

    private static float Transfer(Gene_Resource gene, Need food, float amount, float floor)
    {
        float units = Metabolism.PerSize;
        float target = Goal(gene);
        var result = Metabolism.Allocate(gene.Value * units, target * units, gene.Max * units,
                                         food.CurLevel, food.MaxLevel, amount, floor);
        float before = gene.Value * units;
        gene.Value = result.Reserve / units;
        Overflow.Record(gene.pawn, result.Excess);
        if (amount > 0 || result.ToFood > 0.00001f)
            Transfers.Record(gene.pawn, before, amount, gene.Value * units, food.CurLevel, result.ToFood, result.Excess,
                result.ToFood > Math.Max(0, before + amount - target * units) + .000001f);
        return result.ToFood;
    }

    private static void Meal(Pawn __0, ref float __result)
    {
        // RimWorld adds the returned nutrition to hunger itself.
        if (__result > 0 && Reserve(__0) is { } gene && __0.needs?.food is { } food)
            __result = Deposit(gene, food, __result);
    }

    private static void PreyLimit(Pawn __0, ref float __result)
    {
        // Big and Small compares the 1.4th powers of both body sizes.
        if (enabled && Absorption != null && __0?.genes?.HasActiveGene(Absorption) == true)
            __result = MathF.Pow(0.95f, 1.4f);
    }

    private static void NoPassiveMeal(Hediff __instance, ref float? __result)
    {
        if (Reserve(__instance.pawn) != null && !((bool)HealsInner.Invoke(__instance, null))) __result = 0f;
    }

    // Route just the food credit through our reserve. Keep the original social,
    // ideological and inventory handling, including for all other xenotypes.
    private static IEnumerable<CodeInstruction> ReplaceBodyReward(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var setter = AccessTools.PropertySetter(typeof(Need), nameof(Need.CurLevel));
        var site = code.Single(i => i.Calls(setter));
        var index = code.IndexOf(site);
        code[index] = new CodeInstruction(OpCodes.Ldarg_1).MoveLabelsFrom(site);
        code.Insert(index + 1, new CodeInstruction(OpCodes.Ldarg_2));
        code.Insert(index + 2, CodeInstruction.Call(typeof(SlimePatches), nameof(CreditBody)));
        return code;
    }

    private static void CreditBody(Need food, float original, Pawn eater, Pawn prey)
    {
        if (Reserve(eater) is not { } gene)
        {
            food.CurLevel = original;
            return;
        }
        float amount = Swarm.BodyNutrition(eater, prey);
        food.CurLevel += Deposit(gene, food, amount);
    }
}
