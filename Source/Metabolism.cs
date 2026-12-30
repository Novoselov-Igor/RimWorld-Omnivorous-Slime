namespace OmnivorousSlime;

// All quantities here are nutrition units, not normalized hunger or resource bars.
public static class Metabolism
{
    public const float PerSize = 6f;
    internal const int CheckWindow = 600;
    public const float MaxReserve = PerSize * 4f;

    public readonly record struct Allocation(float Reserve, float ToFood, float Excess);

    public static Allocation Allocate(float reserve, float target, float capacity,
                                      float food, float stomach, float input, float emergencyFloor = 0)
    {
        // Keep the incoming fraction separate from float rounding at the cap.
        double total = Math.Max(0d, reserve) + Math.Max(0d, input);
        capacity = Math.Clamp(capacity, 0, MaxReserve);
        target = Math.Clamp(target, 0, capacity);
        double space = Math.Max(0, (double)stomach - food);
        // A full stomach leaves any surplus above the slider in the reserve.
        float emergency = Math.Max(0, emergencyFloor - food);
        double sent = Math.Min(space, Math.Min(total, Math.Max(emergency, total - target)));
        if (sent < 0.000001f && total <= capacity) sent = 0;
        double left = total - sent;
        return new((float)Math.Min(left, capacity), (float)sent, (float)Math.Max(0, left - capacity));
    }

    // BS exchanges every 500 ticks. Food falls in 150-tick steps. Cover at
    // least four steps, but avoid topping up a healthy pawn on each deposit.
    internal static float EmergencyFloor(float food, float fallPerTick, float nextMealTicks)
    {
        if (fallPerTick <= 0 || !float.IsFinite(fallPerTick) || food > fallPerTick * CheckWindow) return 0;
        return fallPerTick * Math.Clamp(nextMealTicks, CheckWindow, 2500);
    }

    // Estimate a queue at the current hunger rate. Each step accounts for
    // consumption before the next delivery and cannot borrow future food.
    internal struct Forecast(float reserve, float food, float target, float capacity, float stomach)
    {
        internal float Reserve = reserve, Food = food, Used, Excess;
        // Approximate successive deliveries without iterating huge modded stacks per frame.
        internal void Batch(float demand, float delivery, int count)
        {
            int steps = Math.Clamp(count, 1, 16);
            for (int i = 0; i < steps; i++) Step(demand / steps, delivery / steps);
        }
        internal void Step(float demand, float delivery)
        {
            float used = Math.Min(Reserve + Food, Math.Max(0, demand));
            Used += used;
            Reserve -= Math.Max(0, used - Food);
            Food = Math.Max(0, Food - used);
            var result = Allocate(Reserve, target, capacity, Food, stomach, delivery);
            Reserve = result.Reserve;
            Food += result.ToFood;
            Excess += result.Excess;
        }
    }

    public static float BodyYield(float size, float remaining, bool freshMeat, int eater, int killer)
    {
        float multiplier = freshMeat && killer > 0 && killer == eater ? 2 : 1;
        return PerSize * Math.Max(0, size) * Math.Clamp(remaining, 0, 1) * multiplier;
    }
}
