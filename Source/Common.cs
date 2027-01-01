global using System;
global using System.Collections.Generic;
global using System.Linq;
global using RimWorld;
global using Verse;
global using Verse.AI;
global using HarmonyLib;
global using static OmnivorousSlime.OS;

namespace OmnivorousSlime;

[DefOf]
public static class OS
{
    public static HediffDef OS_Processor;
    public static GeneDef OS_Absorption, OS_Assimilation, OS_Corrosion;
    public static JobDef OS_Swallow, OS_Dissolve, OS_Siphon, OS_Shelter, OS_Spit;
    static OS() => DefOfHelper.EnsureInitializedInCtor(typeof(OS));
    internal static string T(string ru, string en) =>
        LanguageDatabase.activeLanguage?.folderName?.StartsWith("Russian", StringComparison.OrdinalIgnoreCase) == true ? ru : en;
    internal static bool Active(Pawn p) => p?.health != null && OS_Absorption != null && p.genes?.HasActiveGene(OS_Absorption) == true && !p.Dead;
    internal static Processor Get(Pawn p) => OS_Processor == null ? null : p?.health?.hediffSet?.GetFirstHediffOfDef(OS_Processor) as Processor;
    internal static Processor Ensure(Pawn p) => Get(p) ?? (Processor)p.health.AddHediff(OS_Processor);
    internal static float Capacity(Pawn p) => Rules.Capacity(p.BodySize);
    internal static float GrossLoad(Pawn p) => (Get(p)?.Mass ?? 0) + Bodies.Measure(p).gross;
    internal static float Load(Pawn p) => (Get(p)?.Mass ?? 0) + Bodies.Mass(p);
    internal static void Reject(string msg, Pawn p, [System.Runtime.CompilerServices.CallerMemberName] string source = null)
    {
        TraceLog.Event("rejected", p, $"source={source} reason={msg}");
        Messages.Message(msg, p, MessageTypeDefOf.RejectInput, false);
    }
}
