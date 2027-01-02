namespace OmnivorousSlime;

internal sealed class Residual : IExposable
{
    internal int birth;
    internal string key;
    internal float amount;
    public void ExposeData()
    {
        Scribe_Values.Look(ref birth, "birth");
        Scribe_Values.Look(ref key, "stat");
        Scribe_Values.Look(ref amount, "amount");
    }
}
public sealed partial class Processor
{
    private Dictionary<string, int> memory = new();
    private List<Residual> residues = new();
    private int lost, deviceLost;
    private const int Day = 60000, DeviceLife = 3 * Day;
    private string part;
    private float charge, initialCharge, dirt, repair;
    private HediffStage stage = new();
    public override HediffStage CurStage => stage ?? base.CurStage;
    private bool Study => pawn.genes?.HasActiveGene(OS_Assimilation) == true;
    private bool Benefits => Active(pawn) && (Study || pawn.genes.GetGene(OS_Assimilation) == null);
    internal int Rank(string name) => Benefits && memory.TryGetValue(name, out var n) ? Rules.Rank(n) : 0;
    private void State()
    {
        Scribe_Collections.Look(ref memory, "samples", LookMode.Value, LookMode.Value);
        Scribe_Collections.Look(ref residues, "residue", LookMode.Deep);
        Scribe_Values.Look(ref part, "device");
        Scribe_Values.Look(ref charge, "charge");
        Scribe_Values.Look(ref initialCharge, "initialCharge");
        Scribe_Values.Look(ref dirt, "dirt");
        Scribe_Values.Look(ref lost, "lostTicks");
        Scribe_Values.Look(ref deviceLost, "deviceLostTicks", -1);
        Scribe_Values.Look(ref repair, "repair");
        Scribe_Values.Look(ref burning, "burnTicks");
        Scribe_Values.Look(ref damageHeld, "damageHeld");
        Scribe_Values.Look(ref tenebriteHours, "tenebriteHours");
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            memory ??= new();
            residues ??= new();
            // Before 0.2.16 a single clock covered devices and adaptations.
            if (deviceLost < 0) deviceLost = part == null ? 0 : Math.Clamp(lost, 0, DeviceLife);
            lost = memory.Count == 0 ? 0 : Math.Max(0, lost) % Day;
        }
    }
    private static string Device(Thing t) => t.def.defName switch
    {
        "Gun_ChargeRifle" => "Pulse",
        "Gun_ChargeLance" => "Lance",
        "MeleeWeapon_MonoSword" => "Blade",
        "MeleeWeapon_PlasmaSword" => "Plasma",
        "MeleeWeapon_Zeushammer" => "Hammer",
        "SubcoreBasic" or "SubcoreRegular" or "SubcoreHigh" => "Core",
        _ => null
    };
    private static IEnumerable<string> Samples(Thing t)
    {
        if (t is not GeneSetHolderBase set || set.GeneSet == null) yield break;
        foreach (var g in set.GeneSet.GenesListForReading)
        {
            string key = g.defName switch
            {
                "FireResistant" => "Fire",
                "MoveSpeed_Fast" or "MoveSpeed_VeryQuick" => "Speed",
                "StrongStomach" or "RobustDigestion" => "Digest",
                "MinTemp_SmallDecrease" or "MinTemp_LargeDecrease" => "Cold",
                "MaxTemp_SmallIncrease" or "MaxTemp_LargeIncrease" => "Heat",
                "WoundHealing_Fast" or "WoundHealing_SuperFast" => "Heal",
                _ => null
            };
            if (key != null) yield return key;
        }
    }
    static string Local(string key) => key switch
    {
        "Fire" => T("Огонь", "Fire"),
        "Speed" => T("Скорость", "Speed"),
        "Digest" => T("Пищеварение", "Digestion"),
        "Heat" => T("Жара", "Heat"),
        "Cold" => T("Холод", "Cold"),
        "Heal" => T("Заживление", "Healing"),
        "Core" => T("Фильтр", "Filter"),
        "Hammer" => T("Дробилка", "Hammer"),
        "Blade" => T("Лезвие", "Blade"),
        "Pulse" => T("Импульс", "Pulse"),
        "Lance" => T("Копьё", "Lance"),
        "Plasma" => T("Плазма", "Plasma"),
        _ => key
    };
    static string DeviceEffect(string key) => key switch
    {
        "Pulse" => T("Время для составных предметов ×0,75", "Mixed item time ×0.75"),
        "Lance" => T("Вдвое снижает задержку от прочности", "Halves the extra time from hardness"),
        "Blade" => T("Время для плотной органики и кожи ×0,6", "Dense organics and leather time ×0.6"),
        "Plasma" => T("Время для металла ×0,6 без взрывчатки", "Metal time ×0.6 without explosives"),
        "Hammer" => T("Время для камня ×0,6", "Stone time ×0.6"),
        "Core" => T("Вдвое меньше грязи от неорганики", "Halves inorganic waste"),
        _ => key
    };
    internal static bool HasPreview(Thing t) => t is GeneSetHolderBase || t?.def != null &&
        (Device(t) != null || t.def.defName == Obsidia.Gel || Obsidia.Heart(t) != null);

    // Preview one physical item against the current state. Never create a
    // processor or spend samples/charge just because the cursor moved.
    internal static IEnumerable<string> Preview(Pawn p, Thing t, float? condition = null) =>
        PreviewAt(p, t, condition, Get(p)?.CurrentDevice ?? default);

    internal static IEnumerable<string> PreviewAt(Pawn p, Thing t, float? condition, DeviceState device)
    {
        if (t.def.defName == Obsidia.Gel || Obsidia.Heart(t) != null)
        {
            foreach (var line in Obsidia.Preview(p, t)) yield return line;
            yield break;
        }
        if (!p.genes.HasActiveGene(OS_Assimilation))
        {
            yield return T("Ассимиляция неактивна", "Assimilation inactive");
            yield break;
        }
        var s = Get(p);
        if (Device(t) is { } d)
        {
            float old = device.Part == d ? device.Charge : 0;
            float next = Rules.DeviceCharge(t.def.defName, condition ?? Wear.Available(t, default), old);
            yield return $"{Local(d)}   {old:0.#} → {next:0.#} kg";
            yield return DeviceEffect(d);
            if (device.Part != null && device.Part != d)
                yield return T("Будет потеряно", "Will lose") + $"   {Local(device.Part)}   {device.Charge:0.#} kg";
            yield break;
        }
        bool found = false;
        foreach (var key in Samples(t).Distinct())
        {
            found = true;
            int n = s?.memory.GetValueOrDefault(key) ?? 0;
            int next = Rules.AfterSample(n, t is Xenogerm);
            string label = Local(key);
            if (n >= 6) yield return label + T(" · максимум", " · max");
            else if (n == next) yield return label + T(" · нужен генпак", " · genepack required");
            else
            {
                yield return $"{label}   {n} → {next}/6" +
                    (Rules.Rank(next) > Rules.Rank(n) ? T(" · ур. ", " · lv. ") + Rules.Rank(next) : "");
            }
        }
        if (!found) yield return T("Нет известной адаптации", "No known adaptation");
    }
    private void Learn(Thing t, float condition)
    {
        if (!Study) return;
        foreach (string key in Samples(t).Distinct())
        {
            memory.TryGetValue(key, out int n);
            memory[key] = Rules.AfterSample(n, t is Xenogerm);
            TraceLog.Event("assimilation", pawn, $"item={TraceLog.Id(t)} group={key} before={n} after={memory[key]}");
        }
        if (Device(t) is not { } device) return;
        charge = Rules.DeviceCharge(t.def.defName, condition, part == device ? charge : 0);
        if (part != device) deviceLost = 0;
        part = device;
        initialCharge = 0;
        TraceLog.Event("device", pawn, $"item={TraceLog.Id(t)} device={device} condition={condition:R} charge={charge:R}");
    }
    private void AdvanceMemory(int delta)
    {
        residues.RemoveAll(r => Find.TickManager.TicksGame - r.birth >= 60000);
        if (pawn.genes?.GetGene(OS_Assimilation) != null) return;
        if (part != null)
        {
            if (deviceLost == 0 || initialCharge <= 0) initialCharge = charge;
            int ticks = Math.Min(delta, DeviceLife - deviceLost);
            deviceLost += ticks;
            SpendDevice(deviceLost >= DeviceLife ? charge : initialCharge * ticks / DeviceLife);
        }
        // Never start the loss clock on a slime that hasn't learned anything.
        if (memory.Count == 0) { lost = 0; return; }
        lost += delta;
        while (lost >= Day && memory.Count > 0)
        {
            lost -= Day;
            foreach (var k in memory.Keys.ToArray())
            {
                int before = memory[k], after = Rules.Decay(before);
                if (after > 0) memory[k] = after;
                else memory.Remove(k);
                TraceLog.Event("adaptation_decay", pawn, $"group={k} before={before} after={after}");
            }
            if (!memory.ContainsKey("Heal")) repair = 0;
        }
        if (memory.Count == 0) lost = 0;
    }
    private void Residue(Material m)
    {
        if (m.Weight <= 0) return;
        var tick = Find.TickManager.TicksGame;
        void Add(string key, float amount)
        {
            if (amount == 0) return;
            var r = residues.LastOrDefault(x => x.key == key && tick - x.birth < 250);
            if (r == null) residues.Add(new Residual { birth = tick, key = key, amount = amount });
            else r.amount += amount;
        }
        float weight = m.Weight / Capacity(pawn) * 4 * m.K;
        float effect = weight * m.Benefit;
        if (!m.Organic)
        {
            float waste = weight;
            if (part == "Core" && Benefits)
            {
                float filter = Math.Min(charge, m.Weight);
                waste *= 1 - .5f * filter / m.Weight;
                SpendDevice(filter);
            }
            Add("Waste", waste);
        }
        var paid = m.Valuables;
        Add("Value", paid.Regular);
        Add("UniversalValue", paid.Universal);
        if (m.Name == TenebriteRules.Crystal)
        {
            // Keep each portion's original age and cap only the current sum.
            float units = m.Hours / TenebriteRules.HoursPerUnit;
            Add("Tenebrite", units);
            TraceLog.Event("crystal_digested", pawn, $"units={units:R} kg={m.Weight:R}");
            return;
        }
        switch (m.Kind)
        {
            case "Woody": Add("ArmorRating_Blunt", .02f * effect); break;
            case "Leathery": Add("ArmorRating_Sharp", .02f * effect); break;
            case "Metallic": Add("ArmorRating_Sharp", .05f * effect); break;
            case "Stony": Add("ArmorRating_Blunt", .05f * effect); break;
            case "Fabric": Add("ComfyTemperatureMin", -2 * effect); break;
        }
        if (!m.Special || m.Name == "BOR_Neutronium") return;
        float power = m.Hours / (m.Name switch { "BOR_QuasarAlloy" => 96, "BOR_Sunweave" => 24, _ => 48 });
        Add("ArmorRating_Heat", .1f * power);
        Add("ComfyTemperatureMax", 5 * power);
        if (m.Name != "BOR_Sunsteel") Add("ComfyTemperatureMin", -5 * power);
        if (m.Name == "BOR_Sunsteel") Add("ConstructionSpeed", .2f * power);
        if (m.Name != "BOR_QuasarAlloyWeave") Add("ArmorRating_Sharp", .1f * power);
        if (m.Name is "BOR_QuasarAlloy" or "BOR_QuasarAlloyWeave") Add("ArmorRating_Blunt", .1f * power);
        if (m.Name == "BOR_QuasarAlloy") { Add("WorkSpeedGlobal", .15f * power); Add("MeleeHitChance", .1f * power); }
    }
    private float CrystalUnits(int now) => residues.Where(r => r.key == "Tenebrite").Sum(r => r.amount * Rules.Fade(now - r.birth));

    internal PreciousValue CurrentValuables
    {
        get
        {
            int now = Find.TickManager.TicksGame;
            PreciousValue total = default;
            foreach (var r in residues)
                if (r.key is "Value" or "UniversalValue")
                    total += new PreciousValue(r.key == "Value" ? r.amount : 0,
                        r.key == "UniversalValue" ? r.amount : 0).Scale(Rules.Fade(now - r.birth));
            return total;
        }
    }

    internal static string ValueLine(PreciousValue value, bool current = false)
    {
        if (value.Strength <= 0) return null;
        static string Pct(float x) => x < .00005f ? "<0.01%" : $"+{x * 100:0.##}%";
        return (current ? T("Сейчас", "Active") : T("Порция отдельно", "Portion alone")) +
            T(" · влияние ", " · impact ") + Pct(value.Social) +
            T(" · переговоры ", " · negotiation ") + Pct(value.Negotiation);
    }

    private void UpdateStats(int delta)
    {
        int now = Find.TickManager.TicksGame;
        var values = residues.GroupBy(r => r.key).ToDictionary(g => g.Key, g => g.Sum(r => r.amount * Rules.Fade(now - r.birth)));
        float Read(string k) => values.TryGetValue(k, out var v) ? v : 0;
        var next = new HediffStage { statOffsets = new(), statFactors = new() };
        void Stat(string key, float v, bool factor = false)
        {
            if (v == (factor ? 1 : 0) || DefDatabase<StatDef>.GetNamedSilentFail(key) is not { } stat) return;
            (factor ? next.statFactors : next.statOffsets).Add(new StatModifier { stat = stat, value = v });
        }
        float load = Rules.Slow(GrossLoad(pawn) / Capacity(pawn)) * (1 - .2f * Rank("Speed"));
        float waste = Read("Waste");
        Stat("MoveSpeed", (1 - load) * (1 - Math.Min(.1f, .04f * waste)), true);
        dirt += waste * delta / 10000f;
        if (dirt >= 1 && pawn.Spawned) { FilthMaker.TryMakeFilth(pawn.Position, pawn.Map, ThingDefOf.Filth_Dirt); dirt -= 1; }
        float tenebrite = TenebriteRules.Strength(Read("Tenebrite"));
        foreach (string stat in new[] { "ArmorRating_Sharp", "ArmorRating_Blunt", "ArmorRating_Heat" })
            Stat(stat, Math.Min(.1f, Read(stat) + .1f * tenebrite));
        int[] thermal = { 0, 3, 6, 10 };
        Stat("ComfyTemperatureMin", Math.Max(-5, Read("ComfyTemperatureMin") - 5 * tenebrite) - thermal[Rank("Cold")]);
        Stat("ComfyTemperatureMax", Math.Min(5, Read("ComfyTemperatureMax") + 5 * tenebrite) + thermal[Rank("Heat")]);
        Stat("ConstructionSpeed", 1 + Math.Min(.25f, Read("ConstructionSpeed")), true);
        Stat("MeleeHitChance", 1 + Math.Min(.25f, Read("MeleeHitChance")), true);
        Stat("MeleeDamageFactor", 1 + .1f * tenebrite, true);
        Stat("WorkSpeedGlobal", 1 + Math.Min(.25f, Read("WorkSpeedGlobal") + .1f * tenebrite), true);
        Stat("ResearchSpeed", 1 + Math.Min(.25f, Read("ResearchSpeed") + .15f * tenebrite), true);
        var value = new PreciousValue(Read("Value"), Read("UniversalValue"));
        Stat("SocialImpact", 1 + value.Social, true);
        Stat("NegotiationAbility", 1 + value.Negotiation, true);
        if (Rank("Fire") > 0 && pawn.genes.HasActiveGene(DefDatabase<GeneDef>.GetNamed("FireWeakness")))
            next.damageFactors = new() { new DamageFactor { damageDef = DamageDefOf.Flame, factor = 1 - .25f * Rank("Fire") } };
        stage = next;
        if (Rank("Heal") > 0 && SlimePatches.Reserve(pawn) is { } g && (g.Value - SlimePatches.Goal(g)) * 6 >= .1f &&
           pawn.health.hediffSet.hediffs.OfType<Hediff_Injury>().FirstOrDefault(h => h.Part == pawn.RaceProps.body.corePart) is { } wound)
        {
            repair += delta * Rank("Heal") / 60000f;
            if (repair >= 1) { repair--; g.Value -= .1f / 6; wound.Heal(1); }
        }
    }
    internal IEnumerable<string> Details()
    {
        if (ValueLine(CurrentValuables, true) is { } line) yield return line;
        float dose = CrystalUnits(Find.TickManager.TicksGame);
        if (dose > 0) yield return T("Тенебрит", "Tenebrite") +
            $"   {dose:0.##} / {TenebriteRules.FullDose}   ·   {TenebriteRules.Strength(dose):P0}";
        foreach (var item in memory)
            yield return $"{Local(item.Key)}   {item.Value}/6   ·   {Rules.Rank(item.Value)}/3";
        if (part != null)
        {
            yield return $"{Local(part)}   {charge:0.###} kg";
            yield return DeviceEffect(part);
            if (part == "Plasma" && Queue.Any(x => x.Danger))
                yield return T("Нагрев отключён из-за взрывчатки", "Heating paused by explosives");
        }
        if (memory.Count > 0 || part != null)
        {
            if (!Benefits) yield return T("Ассимиляция приостановлена", "Assimilation paused");
            else if (!Study)
            {
                if (memory.Count > 0)
                    yield return T("До потери ступени ≈ ", "Next rank loss in ≈ ") +
                        ((Day - lost) / 2500f).ToString("0.##") + T(" ч", " h");
                if (part != null)
                {
                    float left = DeviceLife - deviceLost;
                    if (initialCharge > 0) left = Math.Min(left, DeviceLife * charge / initialCharge);
                    yield return T("Деталь без работы растворится через ≈ ", "Idle device expires in ≈ ") +
                        (left / 2500f).ToString("0.##") + T(" ч", " h");
                }
            }
        }
        foreach (var m in stage?.statOffsets ?? new()) yield return $"{m.stat.LabelCap}   {m.value:+0.###;-0.###}";
        foreach (var m in stage?.statFactors ?? new())
            if (m.stat.defName is not ("SocialImpact" or "NegotiationAbility")) yield return $"{m.stat.LabelCap}   ×{m.value:0.###}";
    }
}
