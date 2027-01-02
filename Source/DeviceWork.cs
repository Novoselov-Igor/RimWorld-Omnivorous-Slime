namespace OmnivorousSlime;

// Progress describes a fraction of the material, independent of the speed
// at which it was processed. Charge is measured in kg of accelerated work.
internal readonly record struct DeviceWork(float Progress, float Hours, float Spent)
{
    internal static float Factor(string part, string kind, float k, bool mixed, bool danger) => part switch
    {
        "Pulse" when mixed => .75f,
        "Lance" when k > 1 => (1 + k) / (2 * k),
        "Blade" when kind is "Organic" or "Leathery" => .6f,
        "Plasma" when kind == "Metallic" && !danger => .6f,
        "Hammer" when kind == "Stony" => .6f,
        _ => 1
    };

    // The accelerated portion always comes first, even if the device runs
    // out partway through this tick. Infinite budget gives the ETA.
    internal static DeviceWork Advance(float progress, float hours, float kg, float factor, float charge, float budget)
    {
        hours = Math.Max(.000001f, hours);
        float left = Math.Clamp(1 - progress, 0, 1);
        float covered = factor < 1 && kg > 0 ? Math.Min(Math.Max(0, charge), kg * left) : 0;
        float fast = covered > 0 ? Math.Min(left, covered / kg) : 0;
        float fastHours = fast * hours * factor;
        if (budget < fastHours)
        {
            float done = budget / (hours * factor);
            return new(progress + done, budget, Math.Min(covered, done * kg));
        }
        float total = fastHours + (left - fast) * hours;
        if (budget >= total) return new(1, total, covered);
        return new(progress + fast + (budget - fastHours) / hours, budget, covered);
    }
}
