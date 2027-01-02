namespace OmnivorousSlime;

internal readonly record struct DeviceState(string Part, float Charge);

public sealed partial class Processor
{
    internal DeviceState CurrentDevice => new(part, charge);

    static float Factor(Batch b, Material m, string device, bool danger)
    {
        if (device == null || m.Food || m.Special || b.Danger || b.Item != null && Device(b.Item) != null)
            return 1;
        bool mixed = b.M.Kind == "Mixed" || b.Item?.def.costList?.Count > 1 && Obsidia.Heart(b.Item) == null;
        return DeviceWork.Factor(device, m.Kind, m.K, mixed, danger);
    }

    private void SpendDevice(float kg)
    {
        if (kg <= 0) return;
        charge = Math.Max(0, charge - kg);
        if (charge > 0) return;
        TraceLog.Event("device_empty", pawn, $"device={part}");
        part = null;
        deviceLost = 0;
        initialCharge = 0;
    }

    private DeviceWork AdvanceWork(Batch b, float hours)
    {
        float factor = part != null && Benefits
            ? Factor(b, b.Current, part, part == "Plasma" && Queue.Any(x => x.Danger)) : 1;
        var step = DeviceWork.Advance(b.Progress, Duration(b), b.Current.Weight * b.WorkingShare, factor, charge, hours);
        SpendDevice(step.Spent);
        return step;
    }

    // One copy per open-tab refresh. No item or real device is touched.
    internal sealed class QueueTiming
    {
        readonly bool enabled, study;
        readonly float size;
        int dangers;
        internal DeviceState DeviceNow { get; private set; }
        internal string Usage { get; private set; }

        internal QueueTiming(Processor s)
        {
            enabled = s.Benefits;
            study = s.Study;
            size = Math.Max(.01f, s.pawn.BodySize);
            dangers = s.Queue.Count(b => b.Danger);
            DeviceNow = s.CurrentDevice;
        }

        internal float RemainingHours(Batch b, float load, float capacity)
        {
            float share = b.WorkingShare;
            var state = DeviceNow;
            float remaining = state.Charge;
            float Unit(int first, float progress, float available, out float spent)
            {
                float work = 0;
                spent = 0;
                for (int i = first; i < (b.M.Parts?.Length ?? 1); i++)
                {
                    var m = b.M.Parts == null ? b.M : b.M.Parts[i];
                    float factor = enabled ? Factor(b, m, state.Part, dangers > 0) : 1;
                    var step = DeviceWork.Advance(i == first ? progress : 0, m.Hours * share,
                        m.Weight * share, factor, available - spent, float.PositiveInfinity);
                    work += step.Hours;
                    spent += step.Spent;
                }
                return work;
            }

            // Weight falls one whole item at a time. Rate is linear within
            // capacity. Group identical units so even a 5000-stack is cheap.
            float Group(int count, float work)
            {
                float weight = count * b.M.Weight;
                float hours = work * count * Rules.Rate((load - weight * .5f) / capacity) / size;
                load -= weight;
                return hours;
            }

            float result = Group(1, Unit(b.Phase, b.Progress, remaining, out float used));
            remaining = Math.Max(0, remaining - used);
            int rest = b.Count - 1;
            if (rest > 0 && remaining > 0)
            {
                float full = Unit(0, 0, float.PositiveInfinity, out float cost);
                if (cost > 0)
                {
                    int n = (int)Math.Min(rest, MathF.Floor(remaining / cost));
                    result += Group(n, full);
                    remaining = Math.Max(0, remaining - n * cost);
                    rest -= n;
                    if (rest > 0 && remaining > 0)
                    {
                        result += Group(1, Unit(0, 0, remaining, out _));
                        remaining = 0;
                        rest--;
                    }
                }
            }
            if (rest > 0) result += Group(rest, b.M.Hours);
            if (enabled && state.Part == "Core" && !b.M.Food && b.M.Kind != "NoYield")
            {
                float kg = b.M.Parts?.Where(x => !x.Organic).Sum(x => x.Weight) ?? (b.M.Organic ? 0 : b.M.Weight);
                remaining = Math.Max(0, remaining - kg * b.Condition * b.Count);
            }
            Usage = state.Charge - remaining >= .0005f
                ? $"{Local(state.Part)}   {state.Charge:0.###} → {remaining:0.###} kg"
                : null;
            DeviceNow = remaining > 0 ? new(state.Part, remaining) : default;
            if (study && b.Item != null && Device(b.Item) is { } next)
            {
                float old = next == state.Part ? remaining : 0;
                float gain = Rules.DeviceCharge(b.Item.def.defName, b.Condition, 0);
                DeviceNow = new(next, Math.Min(75, old + gain * b.Count));
            }
            if (b.Danger) dangers--;
            return result;
        }
    }
}
