using System.Xml;
using UnityEngine;

namespace OmnivorousSlime;

public sealed class SlimeSettings : ModSettings
{
    internal bool diagnostics = true;
    public override void ExposeData() => Scribe_Values.Look(ref diagnostics, "diagnostics", true);
}

public sealed class SlimeMod : Mod
{
    private readonly SlimeSettings settings;

    public SlimeMod(ModContentPack content) : base(content)
    {
        settings = GetSettings<SlimeSettings>();
        TraceLog.Configure(settings.diagnostics);
        try
        {
            var h = new Harmony("NovoselovIgor.OmnivorousSlime.Stacks");
            h.Patch(AccessTools.Method(typeof(LoadedModManager), "ApplyPatches"),
                prefix: new HarmonyMethod(typeof(SlimeMod), nameof(ReadStacks)) { priority = Priority.First });
        }
        catch (Exception e) { TraceLog.Error("stack_hook", e); }
    }

    private static void ReadStacks(XmlDocument __0)
    {
        try
        {
            int count = StackLimits.Capture(__0);
            TraceLog.Event("stack_limits", null, $"definitions={count}");
        }
        catch (Exception e) { TraceLog.Error("stack_limits", e); }
    }

    public override string SettingsCategory() => "Omnivorous Slime";
    public override void DoSettingsWindowContents(Rect inRect)
    {
        var list = new Listing_Standard();
        list.Begin(inRect);
        bool enabled = settings.diagnostics;
        list.CheckboxLabeled(T("Подробный журнал переработчика", "Detailed digester log"), ref settings.diagnostics);
        if (enabled != settings.diagnostics) TraceLog.Configure(settings.diagnostics);
        list.Gap();
        list.Label(T("Два локальных файла до 4 МБ каждый. Данные никуда не отправляются.",
                     "Two local files up to 4 MB each. No data is sent anywhere."));
        list.Label(TraceLog.FilePath);
        if (settings.diagnostics && Current.Game != null && list.ButtonText(T("Записать состояние слизней", "Record slime status")))
            TraceLog.SnapshotAll();
        list.End();
    }
}
