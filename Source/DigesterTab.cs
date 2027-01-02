using UnityEngine;
namespace OmnivorousSlime;

public sealed class DigesterTab : ITab
{
    Vector2 scroll;
    private Gene_Resource editing;
    private float proposed;
    public override void OnOpen() { base.OnOpen(); editing = null; }
    private static Color Teal => new(.20f, .61f, .52f);
    private static Color Gold => new(.78f, .52f, .22f);
    public DigesterTab() { labelKey = "OS_Tab"; size = new Vector2(510, 488); }
    public override bool IsVisible => SelThing is Pawn p && Active(p);
    private static void Bar(float y, string text, float f, Color color)
    {
        Widgets.Label(new Rect(16, y, 478, 24), text);
        Widgets.DrawBoxSolid(new Rect(16, y + 25, 478, 5), new Color(.19f, .22f, .24f));
        Widgets.DrawBoxSolid(new Rect(16, y + 25, 478 * Math.Clamp(f, 0, 1), 5), color);
    }
    protected override void FillTab()
    {
        if (SelThing is not Pawn p || !Active(p)) return;
        var s = Get(p);
        var held = Bodies.Measure(p);
        float cap = Capacity(p), kg = (s?.Mass ?? 0) + held.charged;
        var g = SlimePatches.Reserve(p);
        var f = p.needs?.food;
        float max = g == null ? 0 : SlimePatches.Limit(g);
        var bodies = Bodies.List(p).ToList();
        string load = T("Загрузка", "Load"), limit = T("предел", "limit"), food = T("Сытость", "Food"), mass = T("Биомасса", "Biomass");
        Bar(10, $"{load}   {kg:0.##} / {cap:0.##} kg   ·   {kg / cap:P0}     {limit} {cap * 1.2f:0.##} kg", kg / cap, kg > cap ? Gold : Teal);
        if (f != null) Bar(48, $"{food}   {f.CurLevel:0.000} / {f.MaxLevel:0.000}", f.CurLevelPercentage, Gold);
        if (editing != g) editing = null;
        if (g != null && max > 0)
        {
            Bar(86, $"{mass}   {g.Value * 6:0.000} / {max * 6:0.00}   ·   {g.Value:P1} / {max:P0}", g.Value / max, Teal);
            float goal = editing != null ? proposed : SlimePatches.Goal(g);
            Widgets.Label(new Rect(16, 123, 164, 26), T("Цель ", "Target ") + goal.ToString("P1"));
            float choice = Widgets.HorizontalSlider(new Rect(173, 125, 320, 24), goal, 0, max, true);
            if (Math.Abs(choice - goal) > .0001f) { editing = g; proposed = choice; }
            if (editing != null && !Input.GetMouseButton(0))
            {
                editing = null;
                SizePreview.ApplyGoal(p, g, proposed);
            }
        }
        else Widgets.Label(new Rect(16, 98, 478, 40), T("Новый ген роста неактивен.", "Biomass growth is inactive."));
        string trace = T("100% биомассы = 6 ед. питания. Последнего обмена ещё нет.", "100% biomass = 6 nutrition. No transfer yet.");
        if (Transfers.Log.TryGetValue(p, out var x))
            trace = $"{(x.Emergency ? T("От голода", "Emergency") : mass)}   {x.Before:0.000} + {x.Input:0.000} → {x.After:0.000}\n{food}   {x.Food:0.000} + {x.Sent:0.000} → {x.Food + x.Sent:0.000}   " + (x.Excess > 0 ? T("Потери ", "Lost ") + x.Excess.ToString("0.000") : "");
        Widgets.Label(new Rect(16, 151, 478, 48), trace);
        if (p.CurJob?.def == OS_Dissolve)
        {
            if (Widgets.ButtonText(new Rect(16, 203, 146, 32), T("Оторваться", "Detach")))
            {
                var job = p.CurJob;
                bool started = p.jobs.curDriver is Dissolve { Started: true };
                string warning = started && g != null ? SizePreview.Warning(p, g.Value - .05f) : "";
                string message = T("После первого укуса отрыв стоит 0,3 биомассы. Продолжить?",
                    "Detaching after a bite costs 0.3 biomass. Continue?");
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    warning == "" ? message : message + "\n" + warning,
                    () => { if (p.CurJob == job) p.jobs.EndCurrentJob(JobCondition.InterruptForced); }, true));
            }
        }
        else if (Widgets.ButtonText(new Rect(16, 203, 146, 32), T("Поглотить", "Swallow"))) Controls.Target(p);
        var ejectRect = new Rect(168, 203, 157, 32);
        var urgent = s?.Urgent;
        if (Hazards.Expired(urgent?.Item))
        {
            Widgets.Label(ejectRect, T("Сброс закрыт", "Ejection locked"));
            TooltipHandler.TipRegion(ejectRect, Hazards.TooLate);
        }
        else if (Widgets.ButtonText(ejectRect, T("Выплюнуть вещь", "Spit out item")))
        {
            bool item = s?.Queue.Any(b => b.Item != null) == true;
            if (!item && !bodies.Any(t => t is not Pawn)) Reject(T("Нет целых предметов", "No intact items"), p);
            else if (!(item ? s.Spit() : Bodies.Release(p, false))) Reject(T("Нет места для предмета", "No room to drop the item"), p);
        }
        if (Widgets.ButtonText(new Rect(331, 203, 163, 32), T("Выпустить живого", "Release live prey")))
        {
            Bodies.ReleaseMenu(p);
        }
        var rows = new List<string>();
        if (urgent != null)
            rows.Add(Hazards.Expired(urgent.Item) ? Hazards.TooLate :
                T("Сначала выйдет ", "First to eject ") + urgent.Item.Label + Hazards.Timer(urgent.Item));
        if (s is { passengers.Count: > 0 })
        {
            rows.Add(s.Paused ? T("Пауза пищеварения  ·  осталось ", "Digestion paused  ·  time left ") +
                ShelterClock.Display(s.ShelterLeft) : T("Опасность! Слизь переваривает союзников.", "Danger! Allies are being digested."));
            if (s.Paused) rows.Add(T("Закрытие ран без регенерации. Выпустите союзников!", "Wounds seal without healing. Release allies!"));
        }
        if (Symbiont.Resource(p) is { } sym)
        {
            rows.Add(T("Биомасса симбионта", "Symbiont biomass") + $"   {sym.Value:0.##} / {sym.Max:0.##}");
            if (Symbiont.Voracious(p))
            {
                rows.Add(T("Кислота", "Acid") + $" ×{Symbiont.Mod(p, "multDigestao"):0.###}   ·   " +
                    T("Выход с тела", "Body yield") + $" ×{Symbiont.Mod(p, "multGanhoDigestao"):0.###}");
                if (bodies.Any(t => t is Pawn))
                    rows.Add(T("Урон до выпуска", "Damage toward release") +
                        $"   {s?.damageHeld ?? 0:0.#} / {Symbiont.ReleaseThreshold(p):0.#}");
            }
        }
        if (held.gross > held.charged)
            rows.Add(T("Льгота симбионта", "Symbiont allowance") + $"  −{held.gross - held.charged:0.##} kg  ·  " +
                T("Фактическая масса", "Actual load") + $"  {kg + held.gross - held.charged:0.##} kg");
        foreach (var t in bodies)
        {
            string status = Bodies.Protected(p, t) ? T("Под защитой", "Sheltered") :
                t is Pawn ? (s?.Paused == true ? T("Добыча, пауза", "Prey, paused") : T("Добыча", "Prey")) : "";
            if (Bodies.PassengerPawn(t) is { } passenger && s?.blockedLandings.Contains(passenger.thingIDNumber) == true)
                status = T("Нет места для высадки", "No room to release");
            rows.Add($"• {t.LabelCap}   ·   {t.GetStatValue(StatDefOf.Mass):0.##} kg" + (status.Length > 0 ? $"   ·   {status}" : ""));
            if (!Bodies.Protected(p, t))
                foreach (string line in BodyRewards.Forecast(p, t, s)) rows.Add("    " + line);
            else if (Princess.Notice(p, t, true) is { } notice) rows.Add("    " + notice);
        }
        if (s != null)
        {
            var next = s.Next;
            var timing = new Processor.QueueTiming(s);
            float remainingLoad = (s?.Mass ?? 0) + held.gross;
            float wait = s.ShelterLeft / 2500f;
            float crystalHours = s.tenebriteHours;
            float hourly = (f?.FoodFallPerTick ?? 0) * 2500;
            var forecast = g == null || f == null ? default :
                new Metabolism.Forecast(g.Value * 6, f.CurLevel, SlimePatches.Goal(g) * 6, max * 6, f.MaxLevel);
            if (wait > 0 && g != null && f != null) forecast.Step(wait * hourly, 0);
            int header = rows.Count;
            bool blocked = false;
            if (next != null)
            {
                float expected = s.Queue.Where(b => !Hazards.Armed(b.Item)).Sum(b => b.RemainingYield);
                string total = T("В очереди", "Queued");
                rows.Add($"{total}  ·  +{expected:0.####} BM  ·  +{expected / 6:P2}");
            }
            foreach (var b in s.Queue.OrderBy(b => b.Current.Priority))
            {
                string label = b.Item?.Label ?? DefDatabase<ThingDef>.GetNamedSilentFail(b.M.Name)?.label ?? b.M.Name;
                if (b.ReturnOnly)
                {
                    rows.Add("• " + label + T(" · ожидает возврата", " · pending return"));
                    continue;
                }
                string prefix = (b == next && !s.Paused ? "▶ " : "• ") + (b.Danger ? "⚠ " : "");
                rows.Add(prefix + label + "   " + (b == next && !Hazards.Armed(b.Item) ? b.UnitProgress.ToString("P0") : "") + Hazards.Timer(b.Item));
                if (Hazards.Armed(b.Item))
                {
                    rows.Add(Hazards.Expired(b.Item) ? "    " + Hazards.TooLate :
                        T("    Опасность! После сброса отсчёт продолжится.", "    Danger! Ejection will not stop the fuse."));
                    blocked = true;
                    continue;
                }
                if (b.Item is { } item && Processor.HasPreview(item))
                    foreach (string line in Processor.PreviewAt(p, item, b.Condition, timing.DeviceNow)) rows.Add("    " + line);
                if (Processor.ValueLine(b.M.Valuables.Scale(b.Count * b.Condition)) is { } valueLine)
                    rows.Add("    " + valueLine);
                if (b.M.Parts != null)
                {
                    var current = b.Current;
                    var material = DefDatabase<ThingDef>.GetNamedSilentFail(current.Name)?.label ?? current.Name;
                    rows.Add($"    {b.Phase + 1}/{b.M.Parts.Length}   ·   {material}   {b.Progress:P0}");
                }
                float hours = timing.RemainingHours(b, remainingLoad, cap);
                if (!blocked && timing.Usage != null) rows.Add("    " + timing.Usage);
                if (b.M.Tenebrite)
                    crystalHours += TenebriteRules.ActiveHours(b.RemainingTenebriteWork, remainingLoad - .5f * b.Weight, cap, p.BodySize);
                if (!blocked && g != null && f != null) forecast.Batch(hours * hourly, b.RemainingYield, b.Count);
                wait += hours;
                remainingLoad -= b.Weight;
                rows.Add($"    {b.Weight:0.###} kg    +{b.RemainingYield:0.####} BM" +
                    (blocked ? "" : $"    ≈ {wait:0.##} " + T("ч до конца", "h to finish")));
            }
            if (crystalHours > 0 && !blocked)
                rows.Insert(header, Tenebrite.Forecast(p, crystalHours));
            if (next != null && !blocked && g != null && f != null)
            {
                float meal = s.NextMealTicks() / 2500;
                var summary = new List<string>();
                if (float.IsFinite(meal))
                    summary.Add(T("До порции еды ≈ ", "Next meal in ≈ ") + meal.ToString("0.##") + T(" ч", " h"));
                summary.Add(T("К концу очереди ≈ ", "Queue end ≈ ") + $"{forecast.Reserve:0.###} BM  ·  " +
                    T("сытость ", "food ") + forecast.Food.ToString("0.###"));
                summary.Add(T("Расход на голод ≈ ", "Hunger cost ≈ ") + forecast.Used.ToString("0.###") +
                    (forecast.Excess > .00001f ? T("  ·  потери ≈ ", "  ·  loss ≈ ") + forecast.Excess.ToString("0.####") : ""));
                rows.InsertRange(header + (crystalHours > 0 ? 2 : 1), summary);
            }
            if (rows.Count == 0) rows.Add(T("Переработчик пуст.", "Digester empty."));
            rows.AddRange(s.Details());
        }
        if (s == null && bodies.Count == 0) rows.Add(T("Переработчик пуст.", "Digester empty."));
        rows.Add(T("ПКМ по предмету или кнопка «Поглотить».", "Right-click an item or click Swallow."));
        rows.Add(T("Для живой цели призовите слизь на службу.", "Draft the slime to target live prey."));
        var view = new Rect(0, 0, 455, Math.Max(222, rows.Count * 26));
        Widgets.BeginScrollView(new Rect(16, 247, 478, 225), ref scroll, view);
        try { for (int i = 0; i < rows.Count; i++) Widgets.Label(new Rect(0, i * 26, 455, 26), rows[i]); }
        finally { Widgets.EndScrollView(); }
    }
}
