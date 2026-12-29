using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using OmnivorousSlime;

static void Require(bool ok, string description)
{
    if (!ok) throw new Exception(description);
}

static void Equal(float actual, float expected)
{
    Require(Math.Abs(actual - expected) < 0.00001f, $"Expected {expected}, got {actual}");
}

var native = new object();
var custom = new object();
var other = new object();
var thirdParty = new List<object> { other, native, other };
GrowthReplacement.Apply(thirdParty, native, custom);
GrowthReplacement.Apply(thirdParty, native, custom);
Require(thirdParty.SequenceEqual(new[]{other, custom, other}), "Replace just the growth gene once");
var mixed = new List<object> { native, other, custom, native };
GrowthReplacement.Apply(mixed, native, custom);
Require(mixed.SequenceEqual(new[]{other,custom}), "Avoid duplicates even when both were present");
var unrelated = new List<object> { other };
GrowthReplacement.Apply(unrelated, native, custom);
Require(unrelated.SequenceEqual(new[]{other}), "Unrelated xenotypes stay untouched");
GrowthReplacement.Apply(null, native, custom);

const string oldGrowth = "BS_SlimeGrowth", newGrowth = "OS_BiomassGrowth";
var pink = new[] { "BS_SmallFrame", "BS_SlimeResource", "BS_SlimeCoagulate" };
var healer = pink.ToList();
GrowthReplacement.Apply(healer, oldGrowth, newGrowth);
Require(healer.SequenceEqual(pink), "Pink Slime keeps its own size and healing genes");
Equal(Metabolism.Allocate(7.5f,24,7.5f,1,1,1).Reserve,7.5f);

var big = Metabolism.Allocate(6,6,24,19.8f,20,0.9f);
Equal(big.ToFood,0.2f);
Equal(big.Reserve,6.7f);
foreach (float stomach in new float[] { 1, 20 })
{
    var part = Metabolism.Allocate(6.4f,6,24,0.5f,stomach,0);
    Equal(part.ToFood,0.4f);
    Equal(part.Reserve,6);
    Equal(Metabolism.Allocate(6,12,24,stomach,stomach,0).Reserve,6);
}
var cap = Metabolism.Allocate(24,24,24,20,20,0.9f);
Equal(cap.Reserve,24);
Equal(cap.Excess,0.9f);
Equal(Metabolism.Allocate(2,6,24,0,20,0).ToFood,0.3f);
Equal(Metabolism.Allocate(0,6,24,0,20,0).ToFood,0);
var random = new Random(17);
for(int i=0; i<10000; i++)
{
    float reserve = random.NextSingle()*24, target = random.NextSingle()*24;
    float capacity = 0.05f+random.NextSingle()*24, food = random.NextSingle()*capacity;
    float input = random.NextSingle()*12;
    var a = Metabolism.Allocate(reserve,target,24,food,capacity,input);
    Equal(a.Reserve + a.ToFood + a.Excess, reserve + input);
    Require(a.Reserve is >= 0 and <= 24 && a.ToFood >= 0 && a.ToFood <= capacity-food, "Capacity");
}

var own = new BodyClaim { Killer = 17 };
Equal(own.Consume(1,true,17),12);
Equal(own.Consume(1,true,17),0);
Equal(new BodyClaim{Killer=17}.Consume(1,false,17),6);
Equal(new BodyClaim{Killer=19}.Consume(1,true,17),6);
Equal(new BodyClaim().Consume(1,true,17),6);
var feast = new BodyClaim { Killer=17 };
feast.Spend(48,12);
feast.Spend(36,12);
Equal(feast.Consume(1,true,17),6);
var empty = new BodyClaim();
empty.Spend(24,24);
Equal(empty.Consume(1,false,17),0);

var about = XDocument.Load("About/About.xml").Root;
Require(about.Element("supportedVersions").Elements().Select(n=>n.Value).SequenceEqual(new[]{"1.7"}), "Version");
var deps = about.Element("modDependencies").Elements().Select(n=>n.Element("packageId").Value).ToHashSet();
Require(deps.SetEquals(new[]{"Ludeon.RimWorld.Biotech","brrainz.harmony","RedMattis.BetterPrerequisites","RedMattis.BigSmall.Core","RedMattis.BSSlimes"}), "Dependencies");
var defs = XDocument.Load("1.7/Defs/OmnivorousSlime.xml").Root;
var growth = defs.Elements("GeneDef").Single(x => (string)x.Element("defName") == newGrowth);
Equal((float)growth.Descendants("resourceMaxOffset").Single(), 2.75f);
if (args.Length == 1)
{
    // Optional integration check against an installed copy of Big and Small - Slimes.
    var slimeDefs = XDocument.Load(System.IO.Path.Combine(args[0],"GeneDefs","SlimeGenes.xml")).Root;
    float Offset(string name) => (float)slimeDefs.Elements("GeneDef").Single(x =>
        (string)x.Element("defName") == name).Descendants("resourceMaxOffset").Single();
    Equal(1 + Offset("BS_SlimeResource"), 1.25f);
    Equal(Offset(oldGrowth), 2.75f);
    var types = XDocument.Load(System.IO.Path.Combine(args[0],"Xenotypes","SlimeXenotypes.xml")).Root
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
var genes = defs.Element("XenotypeDef").Element("genes").Elements().Select(n=>n.Value).ToList();
Require(genes.Distinct().Count()==genes.Count && genes.Contains("OS_BiomassGrowth") &&
        genes.Contains("OS_Absorption") && !genes.Contains("BS_SlimeGrowth"), "Growth and engulfing are independent");
Console.WriteLine("OK: gene replacement, 10,000 mass balance cases, Fresh Meat, Feast, version and dependencies");
