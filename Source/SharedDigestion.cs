using System.Reflection;
using System.Reflection.Emit;

namespace OmnivorousSlime;

internal static partial class Symbiont
{
    static MethodInfo feed;
    static PropertyInfo strength, config;
    static FieldInfo yieldPerBody;

    static void InstallDigestion(Harmony h, Type sym, Type cfg, Type tentacle)
    {
        strength = AccessTools.Property(sym, "Multiplicador");
        config = AccessTools.Property(cfg, "Atual");
        yieldPerBody = AccessTools.Field(cfg, "biomassaDigestao");
        feed = AccessTools.Method(sym, "Alimentar", new[] { typeof(float) });
        if (strength == null || config == null || yieldPerBody == null || feed == null)
            Log.Warning("[Omnivorous Slime] Divine Bio digestion API incomplete");
        try
        {
            h.Patch(AccessTools.Method(tentacle, "Golpear"),
                transpiler: new HarmonyMethod(typeof(Symbiont), nameof(CheckBeforePull)));
        }
        catch (Exception e) { TraceLog.Error("tentacle_hook", e); }
    }

    internal static Gene_Resource Resource(Pawn p)
    {
        try { return GeneOf(p) is Gene_Resource { Active: true } g ? g : null; }
        catch (Exception e) { Log.WarningOnce("[Omnivorous Slime] Symbiont: " + e.Message, 713984); return null; }
    }

    internal static float Healing(Pawn p, string key)
    {
        float rate = Mod(p, key);
        if (rate <= 0 || strength == null) return rate;
        try
        {
            if (Resource(p) is { } g && strength.GetValue(g) is float scale && float.IsFinite(scale))
                return rate * Math.Max(0, scale);
        }
        catch (Exception e) { Log.WarningOnce("[Omnivorous Slime] Healing: " + e.Message, 713985); }
        return rate;
    }

    internal static float Digest(Pawn p, Pawn prey, float nutrition, float remaining)
    {
        if (Resource(p) is not { } g) return nutrition;
        if (prey.Corpse is { } body) Sample(p, body);
        float gain = Mod(p, "multGanhoDigestao");
        try
        {
            if (feed == null || yieldPerBody == null || config?.GetValue(null) is not { } cfg)
                return nutrition * gain;
            float perBody = Convert.ToSingle(yieldPerBody.GetValue(cfg));
            float before = g.Value;
            var share = BodyShare.Plan(nutrition, prey.BodySize * remaining, gain, perBody, g.Max - before);
            // Alimentar awards XP, but also fills hunger directly on overflow.
            // Never offer more than the symbiont can accept, even with Fresh Meat.
            if (share.Offered > 0)
            {
                try { feed.Invoke(g, new object[] { share.Offered }); }
                catch (Exception e) { TraceLog.Error("symbiont_feed", e.GetBaseException()); }
            }
            float after = g.Value;
            float received = share.Accepted(before, after);
            float left = share.Left(received);
            TraceLog.Event("body_split", p, $"prey={TraceLog.Id(prey)} fraction={remaining:R} total={share.Total:R} offered={share.Offered:R} before={before:R} after={after:R} accepted={received:R} slime={left:R}");
            return left;
        }
        catch (Exception e) { TraceLog.Error("body_split", e); return nutrition * gain; }
    }

    // Only the swallow branch of Into the Maw. Leave regular hooks and
    // hauling abilities alone, and preserve the original limit on other pawns.
    static IEnumerable<CodeInstruction> CheckBeforePull(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        var code = instructions.ToList();
        var args = original.GetParameters();
        bool Calls(CodeInstruction op, string type, string name) =>
            op.operand is MethodInfo m && m.Name == name && m.DeclaringType?.FullName == "Biodivino." + type;
        int i = code.FindIndex(op => Calls(op, "CompEstomago", "TamanhoMaximo"));
        if (!original.IsStatic || args.Length < 2 || !typeof(Gene).IsAssignableFrom(args[0].ParameterType)
            || args[1].ParameterType != typeof(Pawn) || i < 0 || i + 1 >= code.Count
            || code[i + 1].opcode != OpCodes.Bgt_Un_S && code[i + 1].opcode != OpCodes.Bgt_Un
            || !code.Skip(i + 2).Take(12).Any(op => Calls(op, "CompAbilityEffect_Fisgar", "Puxar"))
            || !code.Skip(i + 2).Take(15).Any(op => Calls(op, "CompEstomago", "Engolir")))
        {
            Log.Warning("[Omnivorous Slime] Unknown Into the Maw sequence, kept original pull.");
            return code;
        }
        code.InsertRange(i + 1, new CodeInstruction[] {
            new(OpCodes.Ldarg_0), new(OpCodes.Ldarg_1), CodeInstruction.Call(typeof(Symbiont), nameof(PullLimit))
        });
        return code;
    }

    internal static float PullLimit(float original, Gene g, Pawn v)
    {
        var p = g?.pawn;
        if (!Active(p)) return original;
        if (g.Active && p.Spawned && v.Spawned && p.Map == v.Map && v.Downed && v.HostileTo(p) && Fits(p, v, 1))
            return v.BodySize;
        TraceLog.Event("pull_blocked", p, $"prey={TraceLog.Id(v)}");
        return -1;
    }
}
