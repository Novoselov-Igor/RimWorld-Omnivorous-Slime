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
    private int lost;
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
        Scribe_Values.Look(ref repair, "repair");
        Scribe_Values.Look(ref burning, "burnTicks");
        Scribe_Values.Look(ref damageHeld, "damageHeld");
        Scribe_Values.Look(ref tenebriteHours, "tenebriteHours");
        if (Scribe.mode == LoadSaveMode.PostLoadInit) { memory ??= new(); residues ??= new(); }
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
    internal static bool HasPreview(Thing t) => t is GeneSetHolderBase || t?.def != null &&
        (Device(t) != null || t.def.defName == Obsidia.Gel || Obsidia.Heart(t) != null);

    // Preview one physical item against the current state. Never create a
    // processor or spend samples/charge just because the cursor moved.
    internal static IEnumerable<string> Preview(Pawn p, Thing t, float? condition = null)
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
            float old = s?.part == d ? s.charge : 0;
            float next = Rules.DeviceCharge(t.def.defName, condition ?? Wear.Available(t, default), old);
            yield return $"{Local(d)}   {old:0.#} → {next:0.#} kg";
            if (s?.part != null && s.part != d)
                yield return T("Будет потеряно", "Will lose") + $"   {Local(s.part)}   {s.charge:0.#} kg";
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
        part = device;
        TraceLog.Event("device", pawn, $"item={TraceLog.Id(t)} device={device} condition={condition:R} charge={charge:R}");
    }
    private void AdvanceMemory(int delta)
    {
        residues.RemoveAll(r => Find.TickManager.TicksGame - r.birth >= 60000);
        if (pawn.genes?.GetGene(OS_Assimilation) != null) return;
        if (lost == 0) initialCharge = charge;
        int previous = lost / 60000;
        lost += delta;
        charge = Math.Max(0, charge - initialCharge * delta / 180000f);
        if (charge <= 0 || lost >= 180000) { part = null; charge = 0; }
        for (int i = previous; i < lost / 60000; i++)
            foreach (var k in memory.Keys.ToArray())
                if ((memory[k] = Rules.Decay(memory[k])) == 0) memory.Remove(k);
        if (lost >= 180000) lost = 0;
    }
    private float Tool(Batch b, bool use)
    {
        var current = b.Current;
        if (part == null || !Benefits || (b.Item != null && Device(b.Item) != null) || current.Food || current.Special || b.Item?.TryGetComp<CompExplosive>() != null) return 1;
        float factor = part switch
        {
            "Pulse" when b.M.Kind == "Mixed" || b.Item?.def.costList?.Count > 1 && Obsidia.Heart(b.Item) == null => .75f,
            "Lance" when current.K > 1 => (1 + current.K) / (2 * current.K),
            "Blade" when current.Kind is "Organic" or "Leathery" => .6f,
            "Plasma" when current.Kind == "Metallic" && !Queue.Any(x => x.Danger) => .6f,
            "Hammer" when current.Kind == "Stony" => .6f,
            _ => 1
        };
        float weight = Math.Max(.000001f, current.Weight * b.WorkingShare);
        float portion = Math.Min(charge, weight);
        if (use && factor < 1 && (charge -= portion) <= 0) part = null;
        return 1 - (1 - factor) * portion / weight;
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
                if ((charge -= filter) <= 0) part = null;
            }
            Add("Waste", waste);
        }
        Add("Value", m.Price * m.Benefit);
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
        float beauty = Math.Min(1, Read("Value") / 500f);
        Stat("SocialImpact", 1 + .15f * beauty, true);
        Stat("NegotiationAbility", 1 + .1f * beauty, true);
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
        float dose = CrystalUnits(Find.TickManager.TicksGame);
        if (dose > 0) yield return T("Тенебрит", "Tenebrite") +
            $"   {dose:0.##} / {TenebriteRules.FullDose}   ·   {TenebriteRules.Strength(dose):P0}";
        foreach (var item in memory) yield return $"{Local(item.Key)}   {item.Value}/6   ·   {Rank(item.Key)}/3";
        if (part != null) yield return $"{Local(part)}   {charge:0.0} kg";
        if (lost > 0 && !Study && (memory.Count > 0 || part != null)) yield return T("Распад через ", "Decay in ") + (72 - lost / 2500f).ToString("0.#") + T(" ч", " h");
        foreach (var m in stage?.statOffsets ?? new()) yield return $"{m.stat.LabelCap}   {m.value:+0.###;-0.###}";
        foreach (var m in stage?.statFactors ?? new()) yield return $"{m.stat.LabelCap}   ×{m.value:0.###}";
    }
}
