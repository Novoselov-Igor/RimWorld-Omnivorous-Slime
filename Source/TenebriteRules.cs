using System;

namespace OmnivorousSlime;

internal static class TenebriteRules
{
    internal const string Crystal = "BOR_Tenebrite";
    internal const float HoursPerUnit = 192f / 75;
    internal const float FullDose = 5;
    internal static float Strength(float equivalent) => Math.Clamp(equivalent / FullDose, 0, 1);

    // Work is in unscaled BodySize-1 hours. Scale the dose by time spent
    // actually digesting this ingredient, not the item's total time in storage.
    internal static float ActiveHours(float work, float load, float capacity, float size) =>
        Math.Max(0, work) * Rules.Rate(load / Math.Max(.01f, capacity)) / Math.Max(.01f, size);

    // Apply the shared cap during the active part of the interval. Example:
    // ambient 2 + half of a capped 1 = 2.5. Never lower another mod's value.
    internal static float Combine(float ambient, float max, float days, ref float pending)
    {
        if (days <= 0 || pending <= 0) return ambient;
        float window = 24 * days;
        float used = Math.Min(window, pending);
        pending -= used;
        return ambient + Math.Clamp(max - ambient, 0, 3) * (used / window);
    }

    // Only the added severity from digestion, excluding gear floors, other
    // sources, initial hediff creation, decay and subsequent changes of size.
    internal static float Gain(float hours, float max, float perDay, float resistance) =>
        Math.Max(0, hours) / 24 * Math.Clamp(max, 0, 3) * Math.Max(0, perDay) * Math.Max(0, resistance);
}
