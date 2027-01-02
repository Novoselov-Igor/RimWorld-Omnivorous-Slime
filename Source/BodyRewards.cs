using System.Runtime.CompilerServices;

namespace OmnivorousSlime;

// The original corpse owns the single payout, even across a transfer or a reload.
internal static class BodyRewards
{
    static readonly ConditionalWeakTable<Corpse, BodyClaim> Claims = new();
    internal static BodyClaim For(Corpse body) => Claims.GetOrCreateValue(body);

    internal static void Install(Harmony h)
    {
        HarmonyMethod Hook(string name) => new(typeof(BodyRewards), name);
        h.Patch(AccessTools.DeclaredMethod(typeof(Corpse), nameof(Corpse.ExposeData)), postfix: Hook(nameof(Save)));
        h.Patch(AccessTools.DeclaredMethod(typeof(Pawn), nameof(Pawn.Kill)),
                prefix: Hook(nameof(BeforeKill)), postfix: Hook(nameof(AfterKill)));
    }

    // Check containment before Kill moves the victim into a Corpse. Both Big
    // and Small kill paths pass the digester as the damage instigator.
    static void BeforeKill(Pawn __instance, DamageInfo? __0, out (bool alive, bool inside) __state)
    {
        bool alive = !__instance.Dead;
        __state = (alive, alive && __0?.Instigator is Pawn p && p != __instance &&
            __instance.ParentHolder is Hediff holder && holder.pawn == p &&
            holder == Bodies.Holder(p) && Active(p) && Get(p)?.Paused != true && !Symbiont.Escaping(p, __instance));
    }

    static void AfterKill(Pawn __instance, DamageInfo? __0, (bool alive, bool inside) __state)
    {
        if (!__state.alive || !__instance.Dead || __instance.Corpse is not { } body ||
            __0?.Instigator is not Pawn killer || killer == __instance) return;
        if (__state.inside) For(body).DigestedBy = killer.thingIDNumber;
        if (Swarm.Fresh(killer)) For(body).Killer = killer.thingIDNumber;
    }

    static void Save(Corpse __instance)
    {
        if (Scribe.mode is not (LoadSaveMode.LoadingVars or LoadSaveMode.Saving)) return;
        if (!Claims.TryGetValue(__instance, out var state))
        {
            if (Scribe.mode == LoadSaveMode.Saving) return;
            state = new BodyClaim();
        }
        Scribe_Values.Look(ref state.Killer, "os_freshMeatKiller");
        Scribe_Values.Look(ref state.DigestedBy, "os_digestedBy");
        Scribe_Values.Look(ref state.Remaining, "os_remaining", 1f);
        Scribe_Values.Look(ref state.Claimed, "os_bodyClaimed");
        if (Scribe.mode == LoadSaveMode.LoadingVars && (state.Killer != 0 || state.DigestedBy != 0 || state.Remaining < 1 || state.Claimed))
            Claims.AddOrUpdate(__instance, state);
    }

    // BS skips the food setter entirely for pawns with no hunger need.
    internal static void WithoutFood(Pawn __0, Pawn __1)
    {
        if (__0 != null && __0.needs?.food == null && __1 != null && Active(__0)) Consume(__0, __1, false);
    }

    internal static void Recaptured(Corpse body)
    {
        if (Claims.TryGetValue(body, out var claim)) claim.Recapture();
    }

    static Carcass Inspect(Corpse body)
    {
        var prey = body.InnerPawn;
        var state = body.GetRotStage() switch
        {
            RotStage.Rotting => Decay.Rotting,
            RotStage.Dessicated => Decay.Dry,
            _ => Decay.Fresh
        };
        // RimWorld Mass includes gear even for a corpse. Recalculate after
        // recovery so the same gear cannot contribute here and as cargo.
        float kg = state == Decay.Fresh ? 0 : Carcass.Tissue(
            body.GetStatValue(StatDefOf.Mass, cacheStaleAfterTicks: -1), MassUtility.GearAndInventoryMass(prey));
        return new Carcass(prey.BodySize, state, kg);
    }

    internal static float BaseYield(Pawn eater, Corpse body)
    {
        var meat = Inspect(body);
        return Claims.TryGetValue(body, out var claim)
            ? claim.Estimate(meat, meat.State == Decay.Fresh && claim.Killer == eater.thingIDNumber && Swarm.Fresh(eater), eater.thingIDNumber)
            : meat.Yield(1, false, eater.thingIDNumber, 0);
    }

    internal static float Consume(Pawn eater, Pawn prey, bool biomass)
    {
        if (prey?.Corpse is not { } body || Get(eater)?.Paused == true) return 0;
        bool active = Active(eater);
        if (active && Princess.Reason(eater, body) != null) return 0;
        var claim = For(body);
        if (claim.Claimed) return 0;
        var meat = Inspect(body);
        float value = claim.Consume(meat, meat.State == Decay.Fresh && Swarm.Fresh(eater), eater.thingIDNumber);
        if (meat.State != Decay.Fresh)
            TraceLog.Event("remains", eater, $"body={TraceLog.Id(body)} state={meat.State} size={meat.Size:R} tissue={meat.TissueKg:R} remaining={claim.Remaining:R} bm={value:R}");
        if (active)
        {
            // A broken third-party stat must not prevent BS from clearing the body.
            try { GrantBlood(eater, body, claim); }
            catch (Exception ex) { TraceLog.Error("hemogen", ex); }
        }
        return biomass && active && value > 0 ? Symbiont.Digest(eater, prey, value, claim.Remaining) : value;
    }

    static Feeding Abilities(Pawn p)
    {
        Feeding flags = Feeding.None;
        if (p.abilities == null) return flags;
        foreach (var gene in p.genes.GenesListForReading)
        {
            if (gene.def.abilities == null || !gene.Active) continue;
            foreach (var ability in gene.def.abilities)
            {
                var kind = BloodRules.From(ability?.defName);
                if (kind != Feeding.None && p.abilities.GetAbility(ability) != null) flags |= kind;
            }
        }
        return flags;
    }

    readonly record struct Quote(string Reason, bool Live, float Blood = 0, float Meat = 0,
        float Nutrition = 0, float Remaining = 1, float Gain = 0, Feeding Missing = Feeding.None);

    static Quote Estimate(Pawn eater, Pawn prey, Corpse body, BodyClaim claim)
    {
        bool live = body == null || (!body.Spawned && claim?.KilledInside(eater.thingIDNumber) == true);
        if (body != null && body.GetRotStage() != RotStage.Fresh) return new("rot", live);
        var race = prey.RaceProps;
        if ((!race.Humanlike && !race.Animal) || prey.health?.CanBleed != true || race.meatDef == null)
            return new("bloodless", live);
        float loss = prey.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.BloodLoss)?.Severity ?? 0;
        float blood = float.IsFinite(loss) ? Math.Clamp(1 - loss, 0, 1) : 0;
        if (blood <= 0) return new("bloodless", live);
        var donor = live && race.Humanlike ? prey.genes?.GetFirstGeneOfType<Gene_Hemogen>() : null;
        var required = BloodRules.Required(race.Animal, live, donor != null);
        var missing = required & ~Abilities(eater);
        if (missing != Feeding.None) return new("missing", live, blood, Missing: missing);
        float remaining = claim?.Remaining ?? 1;
        float meat = prey.GetStatValue(StatDefOf.MeatAmount);
        float n = race.meatDef.GetStatValueAbstract(StatDefOf.Nutrition);
        float amount = BloodRules.Yield(meat, n, blood, remaining, live);
        if (donor != null) amount = float.IsFinite(donor.Value) ? Math.Clamp(donor.Value, 0, amount) : 0;
        return new("ok", live, blood, meat, n, remaining, amount);
    }

    internal static IEnumerable<string> Forecast(Pawn eater, Thing target, Processor s = null)
    {
        if (Princess.Notice(eater, target, true) is { } notice) { yield return notice; yield break; }
        if (target is Pawn v && Bodies.FriendTarget(eater, v) && Symbiont.Resource(eater) != null)
        {
            yield return T("Под защитой симбионт останется у носителя", "A sheltered host keeps its symbiont");
            yield break;
        }
        if (Symbiont.Preview(eater, target, s, out bool escaping) is { } risk) yield return risk;
        if (escaping) yield break;
        if (Symbiont.HostForecast(eater, target) is { } host) yield return host;
        if (target is Corpse body)
        {
            string label = body.GetRotStage() switch
            {
                RotStage.Rotting => T("Гниль · плохая органика", "Rotting · poor organic matter"),
                RotStage.Dessicated => T("Высохшие останки", "Dry remains"),
                _ => T("Свежее тело", "Fresh corpse")
            };
            yield return label + T(" · базовый выход ", " · base yield ") + $"{BaseYield(eater, body):0.####} BM";
        }
        if (Preview(eater, target) is { } blood) yield return blood;
    }

    internal static string Preview(Pawn eater, Thing target)
    {
        if (eater.genes?.GetFirstGeneOfType<Gene_Hemogen>() is not { } gene) return null;
        var body = target as Corpse;
        var prey = body?.InnerPawn ?? target as Pawn;
        if (prey == null || prey == eater || body == null && Bodies.FriendTarget(eater, prey)) return null;
        BodyClaim claim = null;
        if (body != null && Claims.TryGetValue(body, out claim) && claim.Claimed) return null;
        Quote q;
        try { q = Estimate(eater, prey, body, claim); }
        catch (Exception ex) { TraceLog.Error("hemogen_preview", ex); return null; }
        string label = T("Гемоген", "Hemogen");
        if (q.Reason != "ok")
        {
            string need = q.Missing switch
            {
                Feeding.Human => "Bloodfeed",
                Feeding.Hemogenic => "Hemofeed / Sanguofeed",
                Feeding.Animal => "Animalfeed",
                Feeding.Corpse => "Corpsefeed",
                Feeding.AnimalCorpse => "WVC Corpsefeed",
                Feeding.Animal | Feeding.AnimalCorpse => "Animalfeed + WVC Corpsefeed",
                _ => null
            };
            return label + " +0" + (need == null ? "" : T(" · нужно ", " · requires ") + need);
        }
        float gain = Math.Clamp(q.Gain * eater.GetStatValue(StatDefOf.HemogenGainFactor), 0, Math.Max(0, gene.Max - gene.Value));
        return $"{label} ≈ +{gain * 100:0.##}" + T(" · мяса ", " · meat ") + $"{q.Meat * q.Remaining:0.#}" +
            T(" · крови ", " · blood ") + q.Blood.ToString("P0");
    }

    static void GrantBlood(Pawn eater, Corpse body, BodyClaim claim)
    {
        if (eater.genes.GetFirstGeneOfType<Gene_Hemogen>() is not { } gene) return;
        var q = Estimate(eater, body.InnerPawn, body, claim);
        float before = gene.Value;
        if (q.Gain > 0 && before < gene.Max) GeneUtility.OffsetHemogen(eater, q.Gain, true);
        TraceLog.Event("hemogen", eater, $"body={TraceLog.Id(body)} live={q.Live} result={q.Reason} missing={q.Missing.ToString().Replace(", ", "+")} meat={q.Meat:R} nutrition={q.Nutrition:R} blood={q.Blood:R} remaining={q.Remaining:R} base={q.Gain:R} before={before:R} after={gene.Value:R} max={gene.Max:R}");
    }
}
