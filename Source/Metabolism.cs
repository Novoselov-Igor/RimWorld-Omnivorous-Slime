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
        var result = Split(Math.Max(0d, reserve) + Math.Max(0d, input), target, capacity, food, stomach, emergencyFloor);
        return new((float)result.reserve, (float)result.sent, (float)result.excess);
    }

    private static (double reserve, double sent, double excess) Split(
        double total, double target, double capacity, float food, float stomach, float emergencyFloor)
    {
        capacity = Math.Clamp(capacity, 0, MaxReserve);
        target = Math.Clamp(target, 0, capacity);
        double space = Math.Max(0, (double)stomach - food);
        double emergency = Math.Max(0, emergencyFloor - food);
        double sent = Math.Min(space, Math.Min(total, Math.Max(emergency, total - target)));
        double left = total - sent;
        return (Math.Min(left, capacity), sent, Math.Max(0, left - capacity));
    }

    // The game stores both meters as floats. Carry only the rounding error
    // of their actual writes, never an overflow beyond the biomass cap.
    internal sealed class Meter
    {
        private double correction;
        internal (float value, float sent, float lost) Move(float value, float goal, float max,
            float food, float stomach, float input, float floor)
        {
            double total = Math.Max(0, (double)value * PerSize + Math.Max(0, input) + correction);
            var (reserve, sent, lost) = Split(total, (double)goal * PerSize, (double)max * PerSize, food, stomach, floor);
            float next = (float)(reserve / PerSize);
            float nextFood = (float)(food + sent);
            correction = lost > 0 ? 0 : total - (double)next * PerSize - ((double)nextFood - food);
            return (next, nextFood - food, (float)lost);
        }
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
