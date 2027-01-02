using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using OmnivorousSlime;
using Source = OmnivorousSlime.Rules.BuildingSource;

static void Require(bool ok, string description)
{
    if (!ok) throw new Exception(description);
}

static void Equal(float actual, float expected)
{
    Require(Math.Abs(actual - expected) < 0.00001f, $"Expected {expected}, got {actual}");
}

Require(!Struggle.Absorbs(null, 0, 42), "Plain slimes get live prey");
Require(!Struggle.Absorbs("BD_Simbionte_Larval", 17, 42), "Other symbionts get live prey");
Require(Struggle.Absorbs("BD_Simbionte_Voraz", 17, 42), "Unupgraded Voracious absorbs a rival");
Require(!Struggle.Absorbs("BD_Simbionte_Voraz", 17, 17), "No self reward");
Require(Struggle.Absorbs("BD_Simbionte_Voraz", 0, 42), "Unassigned ID can absorb a rival");
Console.WriteLine("OK: live symbiont release and Voracious identity rules");
Require(Struggle.Match(5, 2, 20, 1).Forced, "Purer victim escapes");
Require(Struggle.Match(2, 1, 20, 1).Forced, "Biodivine beats a lower strain");
Require(!Struggle.Match(1, 1, 1, 1).Forced, "Equal Biodivine strains");
Equal(Struggle.Match(2, 5, 1, 20).Damage(10, 60), 0);
Equal(Struggle.Match(2, 4, 10, 13).Damage(10, 60), .6f);
Equal(Struggle.Match(4, 2, 13, 10).Damage(10, 60), 0);
Equal(Struggle.Match(4, 2, 10, 13).Damage(10, 30), .3f);
Equal(Struggle.Match(4, 2, 10, 13).Damage(1.2f, 60), .2f);
Equal(Struggle.Match(5, 2, 10, 13).Damage(10, 60), 9);
Equal(Struggle.Match(5, 2, 10, 13).Damage(0, 60), 0);
Equal(Struggle.Advance(-40, 60, 60), 20);
Equal(Struggle.Advance(-40, 60, 10), 10);
Equal(Struggle.Advance(120, 60, 0), 120);
Equal(Struggle.Advance(120, 60, 59), 179);
Equal(Struggle.Advance(179, 60, 60), 180);

var native = new object();
var custom = new object();
var other = new object();
var thirdParty = new List<object> { other, native, other };
GrowthReplacement.Apply(thirdParty, native, custom);
GrowthReplacement.Apply(thirdParty, native, custom);
Require(thirdParty.SequenceEqual(new[] { other, custom, other }), "Replace just the growth gene once");
var mixed = new List<object> { native, other, custom, native };
GrowthReplacement.Apply(mixed, native, custom);
Require(mixed.SequenceEqual(new[] { other, custom }), "Avoid duplicates even when both were present");
var unrelated = new List<object> { other };
GrowthReplacement.Apply(unrelated, native, custom);
Require(unrelated.SequenceEqual(new[] { other }), "Unrelated xenotypes stay untouched");
GrowthReplacement.Apply(null, native, custom);

const string oldGrowth = "BS_SlimeGrowth", newGrowth = "OS_BiomassGrowth";
var pink = new[] { "BS_SmallFrame", "BS_SlimeResource", "BS_SlimeCoagulate" };
var healer = pink.ToList();
GrowthReplacement.Apply(healer, oldGrowth, newGrowth);
Require(healer.SequenceEqual(pink), "Pink Slime keeps its own size and healing genes");
Equal(Metabolism.Allocate(7.5f, 24, 7.5f, 1, 1, 1).Reserve, 7.5f);

var big = Metabolism.Allocate(6, 6, 24, 19.8f, 20, 0.9f);
Equal(big.ToFood, 0.2f);
Equal(big.Reserve, 6.7f);
foreach (float stomach in new float[] { 1, 20 })
{
    var part = Metabolism.Allocate(6.4f, 6, 24, 0.5f, stomach, 0);
    Equal(part.ToFood, 0.4f);
    Equal(part.Reserve, 6);
    Equal(Metabolism.Allocate(6, 12, 24, stomach, stomach, 0).Reserve, 6);
}
var cap = Metabolism.Allocate(24, 24, 24, 20, 20, 0.9f);
Equal(cap.Reserve, 24);
Equal(cap.Excess, 0.9f);
// Full stomach: the slider is a preference. Only 400% is a hard limit.
var full = Metabolism.Allocate(6, 6, 24, 20, 20, .9f);
Equal(full.Reserve, 6.9f);
Equal(full.ToFood, 0);
Equal(full.Excess, 0);
var room = Metabolism.Allocate(full.Reserve, 6, 24, 19.8f, 20, 0);
Equal(room.ToFood, .2f);
Equal(room.Reserve, 6.7f);
Equal(room.Excess, 0);
var drained = Metabolism.Allocate(room.Reserve, 6, 24, 17, 20, 0);
Equal(drained.ToFood, .7f);
Equal(drained.Reserve, 6);
var overflow = Metabolism.Allocate(23.8f, 6, 30, 19.8f, 20, .9f);
Equal(overflow.Reserve, 24);
Equal(overflow.ToFood, .2f);
Equal(overflow.Excess, .5f);
Equal(Metabolism.Allocate(overflow.Reserve, 6, 24, 20, 20, 0).Excess, 0);
Equal(Metabolism.Allocate(24, 24, 24, .1f, 1, .9f).ToFood, .9f);

// Ordinary deposits have no fixed hunger floor. Only the scheduled exchange
// can use the target reserve to keep a pawn from starving.
Equal(Metabolism.Allocate(2, 6, 24, .12f, 20, .9f).ToFood, 0);
Equal(Metabolism.EmergencyFloor(.12f, .00004f, 20000), 0);
Equal(Metabolism.EmergencyFloor(0, 0, 20000), 0);
float floor = Metabolism.EmergencyFloor(.01f, .00004f, float.PositiveInfinity);
Equal(floor, .1f);
Equal(Metabolism.EmergencyFloor(.01f, .00004f, 20), .024f);
Equal(Metabolism.EmergencyFloor(.01f, .00004f, 1200), .048f);
var saved = Metabolism.Allocate(2, 6, 24, .01f, 20, 0, floor);
Equal(saved.ToFood, .09f);
Equal(saved.Reserve, 1.91f);
Equal(Metabolism.Allocate(.02f, 6, 24, 0, 1, 0, floor).ToFood, .02f);
var estimate = new Metabolism.Forecast(6, 1, 6, 24, 1);
estimate.Step(.2f, .9f);
Equal(estimate.Reserve, 6.7f);
Equal(estimate.Food, 1);
estimate.Step(1.5f, .1f);
Equal(estimate.Used, 1.7f);
Equal(estimate.Food, .3f);
Equal(estimate.Reserve, 6);
Equal(estimate.Excess, 0);
var largeBatch = new Metabolism.Forecast(24, 1, 6, 24, 1);
largeBatch.Batch(.2f, .9f, 5000);
Equal(largeBatch.Reserve, 24);
Equal(largeBatch.Excess, .7f);
Equal(largeBatch.Used, .2f);
Equal(Rules.FitMeal(75, 74.9f, .3f, 1, false), 0);
Equal(Rules.FitMeal(75, 74.9f, .3f, 1, true), 1);
Equal(Rules.FitMeal(75, 89.9f, .3f, 1, true), 0);
Equal(Rules.FitMeal(75, 74, .5f, 20, false), 2);
Equal(Rules.EstimateSize(4.25f, 3, 1, 2.5f, 1), 3.75f);
Equal(Rules.EstimateSize(1, 0, 1, 0, .4f), .4f);
Require(Rules.FitsBody(4.25f, 4) && !Rules.FitsBody(4, 4), "Release oversized prey even without mass overload");
Require(Rules.FitsBody(4, 3.8f) && !Rules.FitsBody(4, 3.8001f), "Inclusive 95% limit");
Console.WriteLine("OK: overflow, hunger rate, meal forecast, auto vs manual loading and post-shrink limits");
Equal(Metabolism.Allocate(0, 6, 24, 0, 20, 0).ToFood, 0);
var random = new Random(17);
for (int i = 0; i < 10000; i++)
{
    float reserve = random.NextSingle() * 24, target = random.NextSingle() * 24;
    float capacity = 0.05f + random.NextSingle() * 24, food = random.NextSingle() * capacity;
    float input = random.NextSingle() * 12;
    var a = Metabolism.Allocate(reserve, target, 24, food, capacity, input, random.NextSingle() * .1f);
    Equal(a.Reserve + a.ToFood + a.Excess, reserve + input);
    Require(a.Reserve is >= 0 and <= 24 && a.ToFood >= 0 && a.ToFood <= capacity - food, "Capacity");
}

// Only permissions from the relevant gene abilities count. An animal corpse
// needs both animal feeding and a corpse bite able to handle nonhumans.
var vanillaBite = BloodRules.From("Bloodfeed");
var animalBite = BloodRules.From("VRE_AnimalFeed");
var corpseBite = BloodRules.From("VRE_CorpseFeed");
var organicBite = BloodRules.From("WVC_Corpsefeeder");
Require(BloodRules.From("Unrelated") == Feeding.None && BloodRules.From("Hemogenic") == Feeding.None, "not a bite");
Require(BloodRules.Required(false, true, false) == vanillaBite && vanillaBite != Feeding.None, "human feeding");
Require(BloodRules.Required(false, true, true) == BloodRules.From("WVC_Hemofeeder") &&
        BloodRules.From("VRE_SanguoFeed") == Feeding.Hemogenic, "sanguophage feeding");
Require(BloodRules.Required(true, true, false) == animalBite &&
        BloodRules.From("WVC_Animalfeeder") == animalBite && animalBite != vanillaBite, "animal feeding");
Require(BloodRules.Required(false, false, false) == corpseBite &&
        organicBite.HasFlag(corpseBite) && !vanillaBite.HasFlag(corpseBite), "human corpse feeding");
var animalDead = BloodRules.Required(true, false, false);
Require(!(animalBite | corpseBite).HasFlag(animalDead) && !organicBite.HasFlag(animalDead) &&
        (organicBite | animalBite).HasFlag(animalDead), "animal corpse feeding");
Equal(BloodRules.Yield(140, .05f, 1, 1, true), .2625f);
Equal(BloodRules.Yield(140 * .66f, .05f, 1, 1, true), .17325f);
Equal(BloodRules.Yield(140, .05f, .5f, .75f, false), .04921875f);
Equal(BloodRules.Yield(140, .05f, 0, 1, true), 0);
Equal(BloodRules.Yield(140, .05f, 1, 0, true), 0);
Equal(BloodRules.Yield(float.NaN, .05f, 1, 1, true), 0);
Equal(BloodRules.Yield(10, .1f, 1, 1, true), .0375f);
Console.WriteLine("OK: feeding permissions, meat nutrition, wounds, blood loss and partial yield");

var own = new BodyClaim { Killer = 17, DigestedBy = 17 };
Require(own.KilledInside(17) && !own.KilledInside(19), "only the killer gets live prey credit");
own.Recapture();
Require(!own.KilledInside(17) && !own.KilledInside(0), "re-swallowed corpse requires corpse feeding");
var freshBody = new Carcass(1, Decay.Fresh, 60);
Equal(own.Consume(freshBody, true, 17), 12);
Equal(own.Consume(freshBody, true, 17), 0);
Equal(new BodyClaim { Killer = 17 }.Consume(freshBody, false, 17), 6);
Equal(new BodyClaim { Killer = 19 }.Consume(freshBody, true, 17), 6);
Equal(new BodyClaim().Consume(freshBody, true, 17), 6);
var feast = new BodyClaim { Killer = 17 };
feast.Spend(48, 12);
feast.Spend(36, 12);
Equal(feast.Consume(freshBody, true, 17), 6);
var empty = new BodyClaim();
empty.Spend(24, 24);
Equal(empty.Consume(freshBody, false, 17), 0);

var rottenBody = new Carcass(1, Decay.Rotting, Carcass.Tissue(85, 25));
var remains = new BodyClaim { Killer = 17 };
Equal(remains.Estimate(rottenBody, true, 17), 4.5f);
Equal(remains.Estimate(rottenBody, false, 17), Rules.Yield(60, 1, true) * .75f);
Equal(remains.Estimate(rottenBody with { TissueKg = 200 }, true, 17), 4.5f);
Equal(remains.Estimate(rottenBody with { TissueKg = 30 }, true, 17), 2.25f);
Equal(remains.Estimate(rottenBody with { State = Decay.Dry }, true, 17), .6f);
Equal(Carcass.Tissue(5, 6), 0);
Equal(Carcass.Tissue(float.NaN, 0), 0);
remains.Spend(40, 10);
Equal(remains.Consume(rottenBody, true, 17), 3.375f);
Equal(remains.Consume(rottenBody, false, 17), 0);
Equal(remains.Estimate(freshBody, true, 17), 0);
Equal(Rules.PoorFoodPenalty(0), 1.5f);
Equal(Rules.PoorFoodPenalty(3), 1);
Require(!Rules.PrincessReady(.9998f) && Rules.PrincessReady(.9999f) && Rules.PrincessReady(1),
    "Divine Bio princess maturity threshold");
Console.WriteLine("OK: corpse decay, equipment, Fresh Meat, Feast, single payout and swarm maturity");

foreach (string mud in new[] { "BD_ParedeDeBarro", "BD_BarroBaixo", "BD_BarroBaixoDuro", "BD_BarroAlto" })
    Require(Rules.SwarmWall(mud), "Swarm mud cover and walls");
Require(!Rules.SwarmWall("Wall") && !Rules.SwarmWall("BD_PisoDeBarro"), "Regular walls and floors unchanged");
Equal(195 / Rules.DissolveRate(true, 1), .65f);
Equal(195 / Rules.DissolveRate(true, 4), .1625f);
Equal(195 / Rules.DissolveRate(false, 1), 1.3f);

Source Origin(bool free = false, bool paid = false, bool recipe = false, bool hp = true, bool buildable = false,
    bool owned = false, bool temporary = false, bool natural = false, bool generated = false) =>
    Rules.SourceOf(free, paid, recipe, hp, buildable, owned, temporary, natural, generated);
Require(Origin(hp: false, buildable: true, generated: true) == Source.None, "Graves and crafting spots");
Require(Origin(buildable: true, natural: true, generated: true) == Source.None, "Free mineable walls");
Require(Origin(free: true, recipe: true) == Source.None, "Empty frame overrides recipe");
Require(Origin(paid: true, buildable: true) == Source.Frame, "Frame supplies the actual materials");
Require(Origin(owned: true, recipe: true) == Source.Recipe, "Existing paid wall");
Require(Origin(natural: true) == Source.Rock, "Natural ore deposit");
Require(Origin(generated: true) == Source.Ruin, "Permanent ruin");
Require(Origin(temporary: true, generated: true) == Source.None &&
    Origin(owned: true, generated: true) == Source.None && Origin() == Source.None, "No invented salvage");
Console.WriteLine("OK: free structures, paid frames, mining and map ruins");

Require(Rules.PassengerExit(false, false, true, true, true) == null, "Keep protected passenger");
Require(Rules.PassengerExit(false, false, true, false, false) == null, "Unbound ally does not need Divine Bio");
Require(Rules.PassengerExit(false, false, true, true, false) == "symbiont_lost", "Drop on symbiont loss");
Require(Rules.PassengerExit(false, false, false, true, true) == "allegiance", "Release former ally");
Require(Rules.PassengerExit(false, true, false, true, false) == null, "Wait for corpse");
Require(Rules.PassengerExit(true, true, false, true, false) == "passenger_died", "Protect remains");
Console.WriteLine("OK: passenger release, allegiance, symbiont loss and death");

Require(Rules.WickStep(20, 120, 100, true) == (100, false), "Do not shorten a newly armed fuse");
Require(Rules.WickStep(21, 120, 100, true) == (100, true), "Delegate one tick to CompExplosive");
Require(Rules.WickStep(80, 120, 99, false) == (40, false), "Travel preserves the absolute deadline");
Require(Rules.WickStep(121, 120, 40, false) == (1, false), "Never detonate without a map");
Require(Rules.WickStep(125, 120, 1, true) == (1, true), "Overdue on arrival");
Require(Rules.FuseTime(1) != Rules.FuseTime(0), "Never round away an active warning");
Equal(Rules.NeutroniumRadius(1250), 4.5f);
Equal(Rules.NeutroniumRadius(10000), 9);
Console.WriteLine("OK: native wick, travel, delayed detonation and neutronium limit");
Require(Rules.SpitRange(7, -3, 7.9f) && !Rules.SpitRange(7, 4, 7.9f) &&
    !Rules.SpitRange(0, 0, 7.9f) && !Rules.SpitRange(8, 0, 7.9f), "Spit range includes diagonals and excludes caster");
Require(Rules.CanPay(8, 8) && Rules.CanPay(0, 0) && !Rules.CanPay(7.99f, 8) &&
    !Rules.CanPay(8, -1) && !Rules.CanPay(8, float.NaN), "Divine Bio spit cost");
int until = ShelterClock.Start(123, 0, false);
Require(until == 12623 && ShelterClock.Start(5000, until, true) == until, "One five-hour pause for all allies");
Require(ShelterClock.Display(ShelterClock.Left(123, until)) == "5:00" &&
    ShelterClock.Display(ShelterClock.Left(12622, until)) == "0:01", "Never round away a live warning");
Require(ShelterClock.Left(12623, until) == 0 && ShelterClock.Work(12622, until, 60) == 0 &&
    ShelterClock.Work(12623, until, 60) == 0 && ShelterClock.Work(12636, until, 60) == 13,
    "No work saved up during shelter");
Require(ShelterClock.Start(13000, until, true) == until && ShelterClock.Start(13000, until, false) == 25500,
    "Only a new group restarts the clock");
Console.WriteLine("OK: shared shelter deadline, rounding, partial tick and no extension");

var voracious = BodyShare.Plan(6, 1, 1.495f, 80, 150);
Equal(voracious.Offered, 119.6f);
Equal(voracious.Left(voracious.Accepted(0, 119.6f)), 7.774f);
var partialBody = BodyShare.Plan(6, .5f, 1, 80, 150); // Fresh Meat after Feast
Equal(partialBody.Offered, 40);
Equal(partialBody.Left(partialBody.Accepted(0, 40)), 5.6f);
var limited = BodyShare.Plan(6, 1, 1, 80, 10);
Equal(limited.Offered, 10);
Equal(limited.Left(limited.Accepted(140, 150)), 5.9f);
Equal(limited.Left(limited.Accepted(140, 140)), 6);
Equal(BodyShare.Plan(6, 1, 1, 80, 0).Offered, 0);
Equal(BodyShare.Plan(0, 1, 1, 80, 100).Offered, 0);
for (int i = 0; i < 10000; i++)
{
    float sizeLeft = random.NextSingle() * 4, symRoom = random.NextSingle() * 600;
    var plan = BodyShare.Plan(6 * sizeLeft, sizeLeft, random.NextSingle() * 3, 80, symRoom);
    float got = plan.Accepted(600 - symRoom, 600 - symRoom + plan.Offered * random.NextSingle());
    Require(got >= 0 && got <= symRoom && plan.Left(got) >= 0, "Symbiont cap");
    Equal(plan.Left(got) + got / 100, plan.Total);
}
Console.WriteLine("OK: 10,000 shared body yields, partial Feast and symbiont capacity");

var about = XDocument.Load("About/About.xml").Root;
Require(about.Element("supportedVersions").Elements().Select(n => n.Value).SequenceEqual(new[] { "1.7" }), "Version");
var deps = about.Element("modDependencies").Elements().Select(n => n.Element("packageId").Value).ToHashSet();
Require(deps.SetEquals(new[] { "Ludeon.RimWorld.Biotech", "brrainz.harmony", "RedMattis.BetterPrerequisites", "RedMattis.BigSmall.Core", "RedMattis.BSSlimes" }), "Dependencies");
var defs = XDocument.Load("1.7/Defs/OmnivorousSlime.xml").Root;
var growth = defs.Elements("GeneDef").Single(x => (string)x.Element("defName") == newGrowth);
Equal((float)growth.Descendants("resourceMaxOffset").Single(), 2.75f);
Require(Rules.SlimeHeartName("OE_SlimeHeart_Gold") && !Rules.SlimeHeartName("OE_SlimeHeart") &&
        !Rules.SlimeHeartName("EggChickenFertilized") && !Rules.SlimeHeartName(null), "Obsidia heart names");
Equal(Rules.Yield(2f, 5, true), .2f);
if (args.Length >= 2)
{
    var divine = Path.Combine(args[1], "3853237872", "1.7", "Defs");
    if (Directory.Exists(divine))
    {
        var carrier = XDocument.Load(Path.Combine(divine, "Genes_Hospedeiro.xml")).Root.Elements("GeneDef")
            .Single(d => (string)d.Element("defName") == Struggle.Voracious);
        Require(carrier.Element("abilities").Elements("li").Any(a => a.Value == "BD_Engolir"), "Voracious swallow");
        var free = XDocument.Load(Path.Combine(divine, "SimbionteLivre.xml")).Root;
        var kind = free.Elements("PawnKindDef").Single(d => (string)d.Element("defName") == "BD_SimbionteLivre");
        var race = free.Elements("ThingDef").Single(d => (string)d.Element("defName") == (string)kind.Element("race"));
        Require(race.Descendants("li").Any(c => (string)c.Attribute("Class") == "Biodivino.CompProperties_SimbionteLivre"),
            "Free symbiont must carry its identity");
        var princessPath = Path.Combine(args[1], "3853237872", "Enxame", "Defs", "Princesa.xml");
        if (File.Exists(princessPath))
        {
            var princess = XDocument.Load(princessPath).Root.Elements("HediffDef")
                .Single(d => (string)d.Element("defName") == "BD_PrincesaEnxame");
            Require((string)princess.Element("hediffClass") == "Biodivino.Hediff_Princesa" &&
                Rules.PrincessReady((float)princess.Element("maxSeverity")), "Divine Bio swarm princess definition");
        }
        Console.WriteLine("OK: Divine Bio Voracious and free symbiont definitions");
    }
    var hearts = Directory.EnumerateFiles(Path.Combine(args[1], "2519492373", "1.7"), "*SlimeHearts*.xml",
        SearchOption.AllDirectories).SelectMany(path => XDocument.Load(path).Root.Elements("ThingDef"))
        .Where(d => d.Descendants("li").Any(li => (string)li.Attribute("Class") == "CompProperties_Hatcher"))
        .Select(d => (string)d.Element("defName")).ToList();
    Require(hearts.Contains("OE_SlimeHeart_Gold") && hearts.All(Rules.SlimeHeartName), "Obsidia hatching hearts");
    var gel = XDocument.Load(Path.Combine(args[1], "3539818574", "1.7", "Biotech", "Defs", "ThingDefs_Items",
        "OE_Items_Resource_Nanomorph_Special.xml")).Root.Elements("ThingDef")
        .Single(d => (string)d.Element("defName") == "OE_Nanomorph_Nanogel");
    Equal((float)gel.Element("statBases").Element("Nutrition"), .05f);
    var ingest = gel.Element("ingestible");
    Require((string)ingest.Element("preferability") == "NeverForNutrition" &&
            !(bool)ingest.Element("canAutoSelectAsFoodForCaravan"), "Manual nanogel");
    var effect = ingest.Element("outcomeDoers").Elements("li").Single(d =>
        (string)d.Attribute("Class") == "EBSGFramework.IngestionOutcomeDoer_OffsetResource");
    Require((string)effect.Element("mainResourceGene") == "OE_Nanomorph_Nanogenic", "Nanogel gene");
    Equal((float)effect.Element("offset"), .2f);
    Console.WriteLine($"OK: {hearts.Count} Obsidia heart definitions and Nanomorph nanogel");
}
if (args.Length >= 1)
{
    // Optional integration check against an installed copy of Big and Small - Slimes.
    var slimeDefs = XDocument.Load(System.IO.Path.Combine(args[0], "GeneDefs", "SlimeGenes.xml")).Root;
    float Offset(string name) => (float)slimeDefs.Elements("GeneDef").Single(x =>
        (string)x.Element("defName") == name).Descendants("resourceMaxOffset").Single();
    Equal(1 + Offset("BS_SlimeResource"), 1.25f);
    Equal(Offset(oldGrowth), 2.75f);
    var types = XDocument.Load(System.IO.Path.Combine(args[0], "Xenotypes", "SlimeXenotypes.xml")).Root
        .Elements("XenotypeDef").ToDictionary(x => x.Element("defName").Value,
            x => x.Element("genes").Elements("li").Select(g => g.Value).ToList());
    Require(pink.All(types["BS_PinkSlime"].Contains) && !types["BS_PinkSlime"].Contains(oldGrowth),
        "Check Pink Slime against installed gene list");
    foreach (var (name, list) in types)
    {
        var expected = list.Select(g => g == oldGrowth ? newGrowth : g).ToArray();
        GrowthReplacement.Apply(list, oldGrowth, newGrowth);
        Require(list.SequenceEqual(expected), name);
        Console.WriteLine($"{name} -> {(list.Contains(newGrowth) ? newGrowth : "unchanged")}");
    }
}
var genes = defs.Element("XenotypeDef").Element("genes").Elements().Select(n => n.Value).ToList();
Require(genes.Distinct().Count() == genes.Count && genes.Contains("OS_BiomassGrowth") &&
        genes.Contains("OS_Absorption") && !genes.Contains("BS_SlimeGrowth"), "Growth and engulfing are independent");
Console.WriteLine("OK: gene replacement, 10,000 mass balance cases, Fresh Meat, Feast, version and dependencies");

foreach (float stomach in new float[] { 1, 2, 20 })
{
    float filled = stomach;
    var packet = Metabolism.Allocate(6, 6, 24, filled, stomach, .9f);
    Equal(packet.Reserve / 6, 1.15f);
    var first = Metabolism.Allocate(packet.Reserve, 6.3f, 24, 0, stomach, 0);
    Equal(first.ToFood, .6f);
    var second = Metabolism.Allocate(first.Reserve, 6, 24, first.ToFood, stomach, 0);
    Equal(second.ToFood, .3f);
    Equal(first.ToFood + second.ToFood, .9f);
    Equal(second.Reserve, 6);
}
Equal(Rules.Capacity(4), 300);
Equal(Rules.Capacity(1), 75);
Equal(Rules.Weight(0, 5000) * 5000, 3);
Equal(Rules.Yield(0, 5000, false) * 5000, .03f);
Equal(Rules.Yield(.008f, 500, false) * 500, .03f);
Equal(Rules.Yield(.1f, 75, true), .01f);
Equal(Rules.Fit(90, .5f, 1000), 180);
Equal(Rules.Fit(.49f, .5f, 1000), 0);
Equal(Rules.Hours("Metallic") * .5f * Rules.Rate(.25f) / 1.25f, 21.6f);
Equal(Rules.Hours("Unknown") / Rules.Hours("Metallic"), .85f);
Equal(Rules.Slow(.25f), 0);
Equal(Rules.Slow(.5f), .1f);
Equal(Rules.Slow(1), .35f);
Equal(Rules.Slow(1.2f), .45f);
Equal(Rules.Fade(30000), 1);
Equal(Rules.Fade(45000), .5f);
Equal(Rules.Fade(60000), 0);

var mythril = PreciousValue.Raw("OE_Mythril", 15, 1).Scale(20);
var allStuff = PreciousValue.Raw("AllStuff", 1000, .75f);
Equal(mythril.Social, .09f);
Equal(mythril.Negotiation, .06f);
Equal(mythril.Scale(.5f).Social, .045f);
Equal(allStuff.Social, .1125f);
Equal(allStuff.Negotiation, .075f);
Equal((mythril + allStuff).Social, .135f);
Equal((allStuff + mythril).Negotiation, .09f);
Equal((allStuff + mythril.Scale(2)).Strength, 1);
Equal((mythril.Scale(Rules.Fade(45000)) + allStuff).Strength, .825f);
Equal((mythril.Scale(Rules.Fade(60000)) + allStuff).Strength, .75f);
Equal(PreciousValue.Raw("BOR_Neutronium", 1000, 1).Strength, 0);
Equal(PreciousValue.Raw("Broken", float.NaN, 1).Strength, 0);
Equal(PreciousValue.Raw("Broken", -10, 1).Strength, 0);
Equal(PreciousValue.Raw("AC_Pearl", 25, 1).Scale(20).Strength, 1);
for (int price = 0; price <= 1200; price += 10)
{
    var raw = new PreciousValue(price, 0);
    var universal = new PreciousValue(0, price);
    Equal(universal.Strength, .75f * raw.Strength);
    Equal((raw + universal).Strength, (universal + raw).Strength);
    Equal((raw + universal).Strength, Math.Min(price, 500) / 500f +
        .75f * Math.Min(price, Math.Max(0, 500 - price)) / 500);
}
Console.WriteLine("OK: precious material limits, mixed portions, wear and decay");

Equal(Rules.Decay(Rules.Decay(Rules.Decay(6))), 0);
Equal(Rules.Limit(300, 60f / 300), 240);
Equal(Rules.Limit(300, 60f / 300) - (240 - 60), 60);
var jobs = XDocument.Load("1.7/Defs/Processor.xml").Root;
foreach (var name in new[] { "OS_Assimilation", "OS_Corrosion" })
    Require(genes.Contains(name) && jobs.Elements("GeneDef").Any(x => x.Element("defName").Value == name &&
            x.Element("prerequisite").Value == "OS_Absorption"), name);
Console.WriteLine("OK: 0.9 -> +15 pp -> 0.6 + 0.3, capacity, slowdowns, digestion, decay, repair and prerequisites");

var paths = defs.Elements().Concat(jobs.Elements()).Select(x => x.Element("iconPath")?.Value)
    .Where(v => v != null).ToArray();
Require(paths.Distinct().Count() == 5, "Each gene and xenotype has a distinct texture");
foreach (var path in paths)
{
    var png = File.ReadAllBytes($"1.7/Textures/{path}.png");
    Require(png[0] == 137 && png[1] == 80 && png[25] == 6, $"Check RGBA for {path}");
}
Console.WriteLine("OK: five RGBA textures");

// No HP means no advance, even just before the current unit disappears.
Equal(Rules.Payout(1, 0, .99999f, false), 0);
Equal(Rules.Payout(1, 0, 1, false), 1);
Equal(Rules.Payout(1, 0, .5f, true), .2f);
Equal(Rules.Payout(1, .2f, .5f, true), 0);
Equal(Rules.Payout(1, .2f, .75f, true), .1f);
Equal(Rules.Payout(1, .3f, 1, true), .7f);
Equal(Rules.Available(50, 100, 1), .5f);
Equal(Rules.WornHP(50, 100, .4f), 40);
Equal(Rules.Available(100, 100, .4f), .4f);
Equal(Rules.WornHP(1, 100, .006f), 1);
for (int max = 1; max <= 250; max++)
{
    int hp = random.Next(1, max + 1);
    float start = hp / (float)max, ceiling = 1, paid = 0;
    for (int cycle = 0; cycle < 10; cycle++)
    {
        float initial = Rules.Available(hp, max, ceiling), released = 0;
        for (int step = 1; step <= 7; step++)
        {
            float progress = step / 10f;
            released += Rules.Payout(initial, released, progress, true);
            Equal(Rules.Payout(initial, released, progress, true), 0);
            hp = Rules.WornHP(hp, max, initial - released);
        }
        paid += released;
        ceiling = initial - released;
        Equal(paid + Rules.Available(hp, max, ceiling), start);
        if (cycle % 2 == 0) hp = max;
    }
    Equal(paid + Rules.Payout(Rules.Available(hp, max, ceiling), 0, 1, true), start);
}
Console.WriteLine("OK: single-unit yield, partial digestion, resume, ejection and repair");

var worldDefs = new System.Xml.XmlDocument();
worldDefs.LoadXml("""
<Defs>
  <ThingDef Name="ResourceBase" Abstract="True"><stackLimit>75</stackLimit></ThingDef>
  <ThingDef Name="Ore" ParentName="ResourceBase" Abstract="True"/>
  <ThingDef ParentName="Ore"><defName>OE_Mythril</defName></ThingDef>
  <ThingDef ParentName="ResourceBase"><defName>AC_Pearl</defName><stackLimit>50</stackLimit></ThingDef>
  <ThingDef><defName>Single</defName></ThingDef>
  <ThingDef Name="Cycle" ParentName="Cycle"><defName>Broken</defName></ThingDef>
</Defs>
""");
Require(StackLimits.Capture(worldDefs) == 3, "Only resolvable stack limits");
worldDefs.SelectSingleNode("//stackLimit").InnerText = "900";
Require(StackLimits.Resolve("OE_Mythril", 900) == 75, "Preserve inherited value before warehouse patch");
Require(StackLimits.Resolve("AC_Pearl", 500) == 50, "Explicit local value");
Require(StackLimits.Resolve("Single", 50) == 1, "Implicit default");
Require(StackLimits.Resolve("Broken", 6) == 6, "Use resolved def if template is broken");
Require(StackLimits.Resolve("BOR_Neutronium", 99999) == 5000, "Known fallback");
Equal(Rules.Yield(.01f, StackLimits.Resolve("OE_Mythril", 900), false) * 75, .03f);
Equal(Rules.Yield(18, 1, false), 20 * Rules.Yield(.9f, 75, false));

var scratch = Directory.CreateTempSubdirectory("slime-tests-");
try
{
    var log = Path.Combine(scratch.FullName, "slime.log");
    using (var trace = new TraceFile(log, 256))
        for (int n = 0; n < 100; n++) trace.Write($"event=check seq={n} first\r\nsecond", n % 5 == 0);
    Require(scratch.GetFiles().Length == 2 && scratch.GetFiles().All(f => f.Length <= 256), "Bounded rotation");
    Require(File.ReadAllLines(log).Last().Contains("seq=99") &&
        File.ReadAllLines(log + ".1").All(x => x.Contains("event=check")), "Newest events and one row per entry");
}
finally { scratch.Delete(true); }
Console.WriteLine("OK: stack inheritance before patches, chunk yield, log rotation and flush");

foreach (var (start, goal, hunger) in new[] { (1f, 4f, 20f), (3.9f, 4f, 20f), (1f, 1f, 19f), (4f, 4f, 20f) })
{
    var meter = new Metabolism.Meter();
    float value = start, food = hunger;
    double lost = 0;
    for (int i = 0; i < 5000; i++)
    {
        var move = meter.Move(value, goal, 4, food, 20, .03f / 5000, 0);
        value = move.value;
        food += move.sent;
        lost += move.lost;
    }
    Equal((value - start) * 6 + (food - hunger) + (float)lost, .03f);
    Equal((float)lost, start == 4 ? .03f : 0);
    Equal(meter.Move(value, goal, 4, food, 20, 0, 0).lost, 0);
}
Console.WriteLine("OK: 5000 individual credits to biomass, stomach and overflow");

var survivors = new[] { new { Id = 13 }, new { Id = 10 }, new { Id = 11 } };
var cargo = new CargoIndex<object>(survivors, x => survivors.Single(t => t == x).Id);
Require(cargo.Take(10, 0) == survivors[1], "reordered item");
Require(cargo.Take(10, 1) == null, "a second reference cannot claim an item");
Require(cargo.Take(12, 0) == null, "missing ID never falls back to occupied index");
Require(cargo.Take(-1, 2) == survivors[2], "legacy index");
Require(cargo.Take(-1, 4) == null && !cargo.Matched(survivors[0]), "keep orphan for return");
var ambiguous = new CargoIndex<object>(new object[] { native, other }, _ => 99);
Require(ambiguous.Take(99, 0) == null, "ambiguous ID");
Equal(Rules.ChargedMass(85, 60, 90), 25);
Equal(Rules.ChargedMass(150, 100, 60), 90);
Equal(Rules.ChargedMass(65, 0, 60), 65);
Equal(Rules.ChargedMass(23, 10, 0), 23);
foreach (var id in new[] { "Mechlink", "AC_ActiveArchotechStack", "AC_ActiveNeuralStack", "MeleeWeapon_MonoSwordBladelink" })
    Require(Rules.Unique(id), $"protect {id}");
Require(!Rules.Unique("Steel"), "ordinary resource");
Console.WriteLine("OK: cargo identity and legacy queues, symbiont mass, protected implants");
Require(Rules.AfterSample(0, true) == 1 && Rules.AfterSample(2, true) == 2, "Xenogerm is discovery only");
Require(Rules.AfterSample(2, false) == 3 && Rules.AfterSample(6, false) == 6, "Genepack upgrade and cap");
Equal(DeviceWork.Factor("Pulse", "Mixed", 1, true, false), .75f);
Equal(DeviceWork.Factor("Lance", "Stony", 2, false, false), .75f);
Equal(DeviceWork.Factor("Blade", "Leathery", 1, false, false), .6f);
Equal(DeviceWork.Factor("Plasma", "Metallic", 1, false, true), 1);
Equal(DeviceWork.Factor("Plasma", "Metallic", 1, false, false), .6f);
Equal(DeviceWork.Factor("Hammer", "Metallic", 1, false, false), 1);
Equal(DeviceWork.Factor("Hammer", "Stony", 1, false, false), .6f);
var startWork = DeviceWork.Advance(0, 10, 10, .6f, 2, .6f);
Equal(startWork.Progress, .1f);
Equal(startWork.Spent, 1);
var splitWork = DeviceWork.Advance(startWork.Progress, 10, 10, .6f, 1, 1.6f);
Equal(splitWork.Progress, .3f);
Equal(splitWork.Spent, 1);
Equal(DeviceWork.Advance(0, 10, 10, .6f, 2, 20).Hours, 9.2f);
Equal(DeviceWork.Advance(.75f, 10, 10, .6f, 5, 20).Spent, 2.5f);
Equal(DeviceWork.Advance(.75f, 10, 10, .6f, 0, 20).Hours, 2.5f);
Equal(DeviceWork.Advance(.5f, 10, 0, .6f, 5, 20).Hours, 5);
var randomWork = new Random(1600);
for (int i = 0; i < 10000; i++)
{
    float mass = .01f + randomWork.NextSingle() * 75, available = randomWork.NextSingle() * 75;
    float done = randomWork.NextSingle(), duration = .05f + randomWork.NextSingle() * 48;
    float factor = i % 2 == 0 ? .6f : .75f;
    float kg = Math.Min(available, mass * (1 - done));
    float expected = duration * (1 - done - (1 - factor) * kg / mass);
    var one = DeviceWork.Advance(done, duration, mass, factor, available, expected * randomWork.NextSingle());
    var two = DeviceWork.Advance(one.Progress, duration, mass, factor, available - one.Spent, float.PositiveInfinity);
    Require(one.Spent <= available && one.Progress >= done && two.Progress == 1, "Device bounds");
    Require(Math.Abs(one.Hours + two.Hours - expected) < .00002f, "Split work time");
    Require(Math.Abs(one.Spent + two.Spent - kg) < .00002f, "Split charge conservation");
}
Console.WriteLine("OK: 10,000 device work splits, partial use, mixed items and plasma lockout");
Equal(Rules.DeviceCharge("Gun_ChargeRifle", .5f, 0), 37.5f);
Equal(Rules.DeviceCharge("SubcoreBasic", .5f, 20), 32.5f);
Equal(Rules.DeviceCharge("SubcoreRegular", 1, 50), 75);
Console.WriteLine("OK: assimilation preview and device recharge rules");

float stackWork = 75 * TenebriteRules.HoursPerUnit;
float crystalOne = TenebriteRules.ActiveHours(stackWork, 11.25f / 2, 75, 1);
float crystalFour = TenebriteRules.ActiveHours(stackWork, 11.25f / 2, 300, 4);
Require(Math.Abs(crystalOne - 199.2f) < 1f / 2500, "stack forecast within one tick");
Equal(crystalFour, 48.45f);
Equal(TenebriteRules.Gain(crystalOne, 3, .03f, 1), .747f);
Equal(TenebriteRules.Gain(crystalFour, 3, .03f, 1), .1816875f);
Equal(TenebriteRules.Gain(crystalOne, 3, .03f, .25f), .18675f);
Equal(TenebriteRules.Gain(24, 1, .05f, .25f), .0125f);
Equal(TenebriteRules.Strength(1), .2f);
Equal(TenebriteRules.Strength(6), 1);
Equal(TenebriteRules.Strength(5 * Rules.Fade(45000)), .5f);
Equal(TenebriteRules.Strength(5 * Rules.Fade(60000)), 0);
float pending = .4f;
Equal(TenebriteRules.Combine(2, 3, 1f/30, ref pending), 2.5f);
Equal(pending, 0);
Equal(TenebriteRules.Combine(2, 3, 1f/30, ref pending), 2);
pending = 1.2f;
Equal(TenebriteRules.Combine(0, 3, 0, ref pending), 0);
Equal(TenebriteRules.Combine(0, 3, 1f/30, ref pending), 3);
Equal(pending, .4f);
Equal(TenebriteRules.Combine(0, 3, 1f/30, ref pending), 1.5f);
Equal(pending, 0);
pending = .8f;
Equal(TenebriteRules.Combine(4, 3, 1f/30, ref pending), 4);
Equal(pending, 0);
pending = .8f;
Equal(TenebriteRules.Combine(.5f, 1.5f, 1f/30, ref pending), 1.5f);
Console.WriteLine("OK: tenebrite time, dose, resistance, overlap, carry, no double exposure");

Require(jobs.Elements("JobDef").Single(j => j.Element("defName").Value == "OS_Siphon")
    .Element("driverClass").Value == "OmnivorousSlime.Swallow", "Fuel transfer must never run the dissolve job");
Require(Rules.Portion(199, 150, 150, 5000, 150, 1) == (150f, 150), "normal tank draw");
Require(Rules.Portion(49, 0, 0, 5000, 150, 1) == (49f, 49), "partial 1:1 fuel");
Require(Rules.Portion(.7f, 0, 0, 5000, 150, 1) == default, "no rounding up");
Require(Rules.Portion(49, 0, 0, 5000, 150, 2) == default, "no invented conversion");
Require(Rules.Portion(1_000_000, 1_000_000, 1_000_000, 75, -1, 1) == (75f,75), "one native stack");
Require(Rules.Portion(200, 80, 40, 100, -1, 2) == (80f, 40), "preserve non-unit cost");
Require(Rules.Portion(0, 0, 0, 150, 150, 1) == default && Rules.Portion(2, 3, 3, 150, 150, 1) == default,
        "empty and insufficient tanks");
Equal(Rules.UnitMass(0, 5000) * 150, .09f);
Console.WriteLine("OK: pipe tank amount, original stack, extraction ratios and partial portions");
