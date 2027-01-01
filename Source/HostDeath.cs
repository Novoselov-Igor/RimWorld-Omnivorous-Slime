using System.Reflection;
using System.Runtime.CompilerServices;

namespace OmnivorousSlime;

internal static partial class Symbiont
{
    // Divine Bio may queue a map exit while Kill runs. Its animal hediff
    // also clears its identity during that call. Hold the original until
    // the death is confirmed, even when the pawn has no Map of its own.
    sealed class Exit(Pawn eater, Gene gene, Hediff parasite, object data)
    {
        internal readonly Pawn Eater = eater;
        internal readonly Gene Gene = gene;
        internal readonly Hediff Parasite = parasite;
        internal object Data = data;
    }

    static readonly ConditionalWeakTable<Pawn, Exit> deaths = new();
    static MethodInfo lifetime, crawl;
    static FieldInfo freeIdentity, freeDeadline, parasiteIdentity;
    const string FreeKind = "BD_SimbionteLivre";

    static void InstallHostDeath(Harmony h, Func<string, Type> type)
    {
        try
        {
            var free = type("CompSimbionteLivre");
            freeIdentity = AccessTools.Field(free, "identidade");
            freeDeadline = AccessTools.Field(free, "tickMorte");
            parasiteIdentity = AccessTools.Field(type("Hediff_AnimalParasitado"), "identidade");
            crawl = AccessTools.Method(type("DormenteUtil"), "Rastejar");
            lifetime = AccessTools.Method(type("DormenteUtil"), "TicksForaDoCorpo");
            if (freeIdentity == null || freeDeadline == null || lifetime == null || parasiteIdentity == null)
                throw new MissingMemberException("Divine Bio symbiont identity");
            HarmonyMethod Hook(string name) => new(typeof(Symbiont), name);
            h.Patch(AccessTools.Method(type("GameComponent_Simbiontes"), "AgendarSaida"), prefix: Hook(nameof(DeferExit)));
            h.Patch(AccessTools.DeclaredMethod(typeof(Pawn), "Kill"),
                prefix: Hook(nameof(BeginDeath)), finalizer: Hook(nameof(FinishDeath)));
        }
        catch (Exception e) { TraceLog.Error("host_install", e); }
    }

    static bool Free(Pawn v) => v.kindDef?.defName == FreeKind;

    internal static string HostForecast(Pawn p, Thing target)
    {
        if (!installed || target is not Pawn v || v == p || v.Dead || Free(v)) return null;
        try
        {
            if (GeneOf(v) is not Gene prey) return null;
            var own = Resource(p);
            if (Struggle.Absorbs(own?.def?.defName, own == null ? 0 : Id(own), Id(prey)))
                return T("Пожиратель поглотит симбионта при гибели носителя",
                         "Voracious will absorb the symbiont on the host's death");
            return T("Симбионт останется в желудке живой добычей",
                     "The symbiont will remain inside as live prey");
        }
        catch (Exception ex) { TraceLog.Error("host_forecast", ex); return null; }
    }

    static void BeginDeath(Pawn __instance, DamageInfo? __0, out Exit __state)
    {
        __state = null;
        var v = __instance;
        if (!installed || v.Dead || Free(v) || v.ParentHolder is not Hediff h ||
            !Active(h.pawn) || h != Bodies.Holder(h.pawn) || Get(h.pawn)?.Paused == true ||
            __0?.Instigator != h.pawn || deaths.TryGetValue(v, out _)) return;
        try
        {
            var p = h.pawn;
            if (Escaping(p, v) || GeneOf(v) is not Gene prey) return;
            var parasite = animal.Invoke(null, new object[] { v }) as Hediff;
            if (parasite == null && v.genes?.GenesListForReading.Contains(prey) != true) return;
            object data = parasite == null ? capture.Invoke(null, new object[] { v, prey }) : parasiteIdentity.GetValue(parasite);
            if (data == null) return;
            __state = new Exit(p, prey, parasite, data);
            deaths.Add(v, __state);
        }
        catch (Exception e) { TraceLog.Error("host_capture", e); }
    }

    static bool DeferExit(Pawn __0, object __1)
    {
        if (__0 == null || __1 == null || !deaths.TryGetValue(__0, out var exit)) return true;
        exit.Data = __1;
        return false;
    }

    static void FinishDeath(Pawn __instance, Exit __state)
    {
        if (__state == null || !deaths.Remove(__instance) || !__instance.Dead) return;
        var p = __state.Eater;
        var v = __instance;
        try
        {
            ResolveHost(p, v, __state.Data);
            if (__state.Parasite is { } parasite)
            {
                if (v.health.hediffSet.hediffs.Contains(parasite)) v.health.RemoveHediff(parasite);
            }
            else if (v.genes?.GenesListForReading.Contains(__state.Gene) == true) v.genes.RemoveGene(__state.Gene);
        }
        catch (Exception e) { TraceLog.Error("host_exit", e); }
    }

    static void ResolveHost(Pawn p, Pawn v, object data)
    {
        var own = Resource(p);
        if (Struggle.Absorbs(own?.def?.defName, own == null ? 0 : Id(own), Id(data)))
        {
            consume.Invoke(null, new[] { p, data });
            TraceLog.Event("symbiont_absorbed", p, $"host={TraceLog.Id(v)}");
            return;
        }

        Pawn child;
        try { child = NewFree(data); }
        catch (Exception e)
        {
            // The death is committed. Restore Divine Bio's map exit when a
            // third-party generator prevents creation inside the stomach.
            TraceLog.Error("host_generate", e);
            if (crawl == null || p.MapHeld == null) throw;
            crawl.Invoke(null, new object[] { v, data, p.MapHeld, p.PositionHeld, null });
            return;
        }

        bool inside = !p.Dead && Bodies.Inside(p)?.TryAdd(child, false) == true;
        if (!inside && p.MapHeld is { } map) GenPlace.TryPlaceThing(child, p.PositionHeld, map, ThingPlaceMode.Near);
        TraceLog.Event("symbiont_free", p, $"host={TraceLog.Id(v)} target={TraceLog.Id(child)} inside={inside} spawned={child.Spawned}");
    }

    static Pawn NewFree(object data)
    {
        // LivreUtil.Soltar normally places a pawn on the map. Build the same
        // free form directly in BS's ThingOwner so it never acts on the map.
        var kind = DefDatabase<PawnKindDef>.GetNamed(FreeKind);
        var faction = AccessTools.Field(data.GetType(), "faccao").GetValue(data) as Faction;
        int deadline = Find.TickManager.TicksGame + (int)lifetime.Invoke(null, new[] { data });
        var child = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind,
            faction?.defeated == false ? faction : null, forceGenerateNewPawn: true));
        var comp = child.AllComps.First(c => freeIdentity.DeclaringType.IsInstanceOfType(c));
        freeIdentity.SetValue(comp, data);
        freeDeadline.SetValue(comp, deadline);
        if (AccessTools.Field(data.GetType(), "nome").GetValue(data) != null &&
            AccessTools.Property(data.GetType(), "NomeCurto").GetValue(data) is string name && !name.NullOrEmpty())
            child.Name = new NameSingle(name);

        return child;
    }
}
