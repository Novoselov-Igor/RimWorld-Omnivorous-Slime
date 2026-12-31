namespace OmnivorousSlime;

// Absolute game time. One deadline for the entire stomach, including transit.
internal static class ShelterClock
{
    internal const int Hour = 2500, Duration = 5 * Hour;
    internal static int Start(int now, int deadline, bool occupied) => occupied ? deadline : now + Duration;
    internal static int Left(int now, int deadline) => deadline <= 0 ? 0 : Math.Max(0, deadline - now);
    internal static int Work(int now, int deadline, int interval) =>
        deadline <= 0 ? interval : Math.Clamp(now - deadline, 0, interval);
    internal static string Display(int ticks)
    {
        int minutes = (int)Math.Ceiling(60d * ticks / Hour);
        return $"{minutes / 60}:{minutes % 60:00}";
    }
}
