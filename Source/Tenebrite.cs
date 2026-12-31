namespace OmnivorousSlime;

// Optional Beyond Our Reach bridge. BOR is the only writer of psychosis.
internal static class Tenebrite
{
    static Func<Pawn, float> resistance;
    static float ceiling = 3, gain = .03f;
    static bool installed;

    internal static void Install(Harmony h, Type type)
    {
        if (type == null) return;
        try
        {
            var update = AccessTools.Method(type, "UpdatePawn", new[] { typeof(Pawn), typeof(float), typeof(float) });
            h.Patch(update, prefix: new HarmonyMethod(typeof(Tenebrite), nameof(Exposure)));
            installed = true;
        }
        catch (Exception ex)
        {
            TraceLog.Error("tenebrite_hook", ex);
            Log.Warning("[Omnivorous Slime] Could not register Beyond Our Reach exposure.");
            return;
        }
        try
        {
            resistance = AccessTools.Method(type, "ResistanceFactor", new[] { typeof(Pawn) }).CreateDelegate<Func<Pawn, float>>();
            var settings = AccessTools.PropertyGetter(type, "Settings").Invoke(null, null);
            float Read(string key) => (float)AccessTools.Field(settings.GetType(), key).GetValue(settings);
            ceiling = Read("maxEmission");
            gain = Read("exposureGainPerDay");
        }
        catch (Exception ex) { TraceLog.Error("tenebrite_settings", ex); }
        TraceLog.Event("tenebrite_ready", null, $"cap={ceiling:R} gain={gain:R} resistance={resistance != null}");
    }

    static void Exposure(Pawn __0, float __1, ref float __2)
    {
        if (__1 <= 0 || Get(__0) is not { tenebriteHours: > 0 } s) return;
        float before = s.tenebriteHours, ambient = __2;
        __2 = TenebriteRules.Combine(ambient, ceiling, __1, ref s.tenebriteHours);
        TraceLog.Event("tenebrite", __0, $"days={__1:R} activeHours={before - s.tenebriteHours:R} pending={s.tenebriteHours:R} ambient={ambient:R} combined={__2:R} cap={ceiling:R}");
    }

    internal static bool Applies(Pawn p) => installed && p.RaceProps.Humanlike;

    internal static string Forecast(Pawn p, float hours)
    {
        if (!installed) return T("Прогноз психоза недоступен", "Psychosis forecast unavailable");
        if (!p.RaceProps.Humanlike) return T("Психоз не применяется", "Psychosis does not apply");
        if (resistance == null) return T("Сопротивление неизвестно", "Resistance unknown");
        try
        {
            float factor = resistance(p);
            float points = TenebriteRules.Gain(hours, ceiling, gain, factor) * 100;
            return T("Психоз от тенебрита ≈ +", "Tenebrite psychosis ≈ +") +
                points.ToString("0.##") + T(" п. п.", " pp") + (factor == 1 ? "" : $"  (×{factor:0.##})");
        }
        catch (Exception ex)
        {
            resistance = null;
            TraceLog.Error("tenebrite_preview", ex);
            return T("Прогноз психоза недоступен", "Psychosis forecast unavailable");
        }
    }

    internal static string Warning(Pawn p, float work, float load)
    {
        float hours = TenebriteRules.ActiveHours(work, load, Capacity(p), p.BodySize);
        TraceLog.Event("tenebrite_estimate", p, $"work={work:R} hours={hours:R} size={p.BodySize:R} load={load:R}");
        return "\n" + Forecast(p, hours) + T("\nПри текущем размере, без других источников и спада.",
            "\nAt current size, excluding other sources and decay.");
    }
}
