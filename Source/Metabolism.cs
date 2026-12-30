namespace OmnivorousSlime;

// All quantities here are nutrition units, not normalized hunger or resource bars.
public static class Metabolism
{
    public const float PerSize = 6f;
    public const float MaxReserve = PerSize * 4f;

    public readonly record struct Allocation(float Reserve, float ToFood, float Excess);

    public static Allocation Allocate(float reserve, float target, float capacity,
                                      float food, float stomach, float input)
    {
        float total = Math.Max(0, reserve) + Math.Max(0, input);
        capacity = Math.Clamp(capacity, 0, MaxReserve);
        target = Math.Clamp(target, 0, capacity);
        float space = Math.Max(0, stomach - food);
        // Keep a small emergency ration even when the growth target is high.
        // This is an absolute buffer, independent of maximum stomach size.
        float emergency = Math.Max(0, 0.3f - food);
        float sent = Math.Min(space, Math.Min(total, Math.Max(emergency, total - target)));
        if (sent < 0.000001f && total <= capacity) sent = 0;
        float left = total - sent;
        return new(Math.Min(left, capacity), sent, Math.Max(0, left - capacity));
    }

    public static float BodyYield(float size, float remaining, bool freshMeat, int eater, int killer)
    {
        float multiplier = freshMeat && killer > 0 && killer == eater ? 2 : 1;
        return PerSize * Math.Max(0, size) * Math.Clamp(remaining, 0, 1) * multiplier;
    }
}
