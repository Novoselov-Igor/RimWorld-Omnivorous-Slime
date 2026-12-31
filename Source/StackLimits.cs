using System.Xml;

namespace OmnivorousSlime;

// Snapshot only names and counts before XML patches. Do not retain the XML
// document or let a storage mod's runtime stack multiplier affect the yield.
internal static class StackLimits
{
    private static Dictionary<string, int> original = new();

    internal static int Capture(XmlDocument document)
    {
        var templates = new Dictionary<string, XmlElement>();
        var items = new List<XmlElement>();
        foreach (XmlNode node in document.DocumentElement.ChildNodes)
        {
            if (node is not XmlElement e || e.Name is not ("ThingDef" or "Verse.ThingDef")) continue;
            if (e.GetAttribute("Name") is { Length: > 0 } key) templates[key] = e;
            if (e["defName"] != null) items.Add(e);
        }
        var values = new Dictionary<string, int>();
        foreach (var item in items)
        {
            var current = item;
            // Bound malformed inheritance chains, including cycles.
            for (int i = 0; i < 64; i++)
            {
                if (int.TryParse(current["stackLimit"]?.InnerText, out int limit) && limit > 0)
                {
                    values[item["defName"].InnerText.Trim()] = limit;
                    break;
                }
                var parent = current.GetAttribute("ParentName");
                if (parent.Length == 0)
                {
                    values[item["defName"].InnerText.Trim()] = 1;
                    break;
                }
                if (!templates.TryGetValue(parent, out current)) break;
            }
        }
        original = values;
        return values.Count;
    }

    internal static int Resolve(string name, int current) =>
        original.TryGetValue(name, out int value) ? value : name switch
        {
            "Silver" or "Gold" => 500,
            "BOR_Neutronium" => 5000,
            "AC_Pearl" => 50,
            "Steel" or "WoodLog" or "Plasteel" or "BOR_Tenebrite" or "BOR_Sunsteel" or
            "BOR_Sunweave" or "BOR_QuasarAlloy" or "BOR_QuasarAlloyWeave" => 75,
            _ => Math.Max(1, current)
        };
}
