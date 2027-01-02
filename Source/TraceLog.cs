using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using static System.FormattableString;

namespace OmnivorousSlime;

internal static class TraceLog
{
    private static TraceFile file;
    internal static string FilePath => Path.Combine(GenFilePaths.SaveDataFolderPath, "OmnivorousSlime.log");
    internal static bool Enabled => file != null;
    private static readonly ConditionalWeakTable<Pawn, Flow> flows = new();

    private sealed class Flow
    {
        internal int last, count;
        internal double input, sent, lost;
        internal float start, end, food;
    }

    internal static void Configure(bool enabled)
    {
        try
        {
            file?.Dispose();
            file = enabled ? new TraceFile(FilePath) : null;
            flows.Clear();
            if (enabled) Event("start", null, $"mod={typeof(TraceLog).Assembly.GetName().Version} game={VersionControl.CurrentVersionString}");
        }
        catch { Disable(); }
    }

    private static void Disable()
    {
        var old = file;
        file = null;
        try { old?.Dispose(); } catch { }
        try { Verse.Log.WarningOnce("[Omnivorous Slime] Local diagnostic log unavailable.", 746281); } catch { }
    }

    private static int Tick => Current.Game?.tickManager?.TicksGame ?? -1;
    internal static string Id(Thing t) => t == null ? "-" : $"{t.def?.defName}#{t.thingIDNumber}";

    internal static void Event(string what, Pawn p = null, FormattableString data = null, bool flush = true)
    {
        if (!Enabled) return;
        try
        {
            file.Write($"t={Tick} pawn={p?.thingIDNumber ?? -1} event={what} " +
                (data == null ? "" : Invariant(data)), flush);
        }
        catch { Disable(); }
    }

    internal static void Error(string area, Exception e)
    {
        if (!Enabled) return;
        try
        {
            // Method names only. Avoid player names, local paths and arbitrary exception messages.
            var frames = new StackTrace(e, false).GetFrames().Take(14).Select(f => f.GetMethod())
                .Select(m => m?.DeclaringType?.Name + "." + m?.Name);
            Event("error", null, $"area={area} type={e.GetType().Name} stack={string.Join(">", frames)}");
        }
        catch { }
    }

    internal static void Install(Harmony h)
    {
        foreach (var (type, name) in new (Type, string)[] {
            (typeof(Processor), "TickInterval"), (typeof(Processor), "ExposeData"),
            (typeof(Controls), "Order"), (typeof(Controls), "QueueMeal"),
            (typeof(SlimePatches), "Exchange"), (typeof(DigesterTab), "FillTab"),
            (typeof(Bodies), "Recover"), (typeof(Corrosion), "Parts")
        })
        {
            try { h.Patch(AccessTools.Method(type, name), finalizer: new HarmonyMethod(typeof(TraceLog), nameof(OnException))); }
            catch (Exception e) { Error(name, e); }
        }
    }

    private static void OnException(MethodBase __originalMethod, Exception __exception)
    {
        if (__exception != null) Error(__originalMethod.Name, __exception);
    }

    // Large stacks can issue hundreds of credits per second. Keep totals and
    // both endpoints rather than opening a file for every tiny fraction.
    internal static void Transfer(Pawn p, float before, float input, float after, float food, float sent, float lost, bool emergency)
    {
        if (!Enabled) return;
        try
        {
            var f = flows.GetOrCreateValue(p);
            if (f.count != 0 && Math.Abs(f.end - before) > .00001f)
            {
                Flush(p, f, false);
                Event("outside_exchange", p, $"from={f.end:R} to={before:R}");
            }
            if (f.count == 0) f.start = before;
            f.end = after;
            f.food = food + sent;
            f.count++;
            f.input += input;
            f.sent += sent;
            f.lost += lost;
            if (emergency || input >= .05f || Math.Abs(sent) >= .05f || Tick - f.last >= 600 || Tick < f.last)
                Flush(p, f, emergency);
        }
        catch { }
    }

    private static void Flush(Pawn p, Flow f, bool emergency)
    {
        if (f.count == 0) return;
        double drift = f.start + f.input - f.sent - f.lost - f.end;
        Event("exchange", p, $"events={f.count} before={f.start:R} in={f.input:0.########} after={f.end:R} sent={f.sent:0.########} food={f.food:R} lost={f.lost:0.########} drift={drift:0.########} emergency={emergency}");
        f.count = 0;
        f.last = Tick;
        f.input = f.sent = f.lost = 0;
    }

    internal static void FlushPending(Pawn p)
    {
        if (Enabled && p != null && flows.TryGetValue(p, out var f)) Flush(p, f, false);
    }

    internal static void State(Pawn p, string reason, Processor s = null)
    {
        if (!Enabled || p == null) return;
        try
        {
            s ??= Get(p);
            var g = SlimePatches.Reserve(p);
            var food = p.needs?.food;
            var b = s?.Next;
            var held = Bodies.Measure(p);
            FlushPending(p);
            float goal = g == null ? 0 : SlimePatches.Goal(g);
            var v = s?.CurrentValuables ?? default;
            Event(reason, p, $"size={p.BodySize:R} kg={s?.Mass ?? 0:0.####} bodies={held.charged:0.####} grossBodies={held.gross:0.####} capacity={Capacity(p):0.####} bm={g?.Value * 6:R} goal={goal * 6:R} food={food?.CurLevel:R} stomach={food?.MaxLevel:R} queue={s?.Queue.Count ?? 0} device={s?.CurrentDevice.Part ?? "-"} charge={s?.CurrentDevice.Charge ?? 0:0.#####} shelterTicks={s?.ShelterLeft ?? 0} next={Id(b?.Item)} part={b?.Current.Name} count={b?.Count} progress={b?.Progress:0.####} hp={b?.Item?.HitPoints} phase={b?.Phase} paidFraction={b?.Released:0.######} remaining={b?.RemainingYield:0.######} precious={v.Regular:R} universal={v.Universal:R} social={v.Social:R} negotiation={v.Negotiation:R}");
        }
        catch (Exception e) { Error("snapshot", e); }
    }

    internal static void SnapshotAll()
    {
        if (!Enabled || Current.Game == null) return;
        Event("manual");
        foreach (var p in PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_OfPlayerFaction)
            if (Active(p) || SlimePatches.Reserve(p) != null)
            {
                State(p, "snapshot");
                if (Get(p) is not { } s) continue;
                foreach (var b in s.Queue.Take(100)) Item(p, b, "queued");
                foreach (var t in Bodies.List(p))
                    if (Bodies.PassengerPawn(t) is { } v)
                        Event("occupant", p, $"target={Id(v)} corpse={t is Corpse} protected={Bodies.Protected(p, t)} blocked={s.blockedLandings.Contains(v.thingIDNumber)} struggle={Math.Max(0, s.struggles.GetValueOrDefault(v.thingIDNumber))}");
            }
    }

    internal static void Item(Pawn p, Batch b, string reason)
    {
        if (!Enabled) return;
        try
        {
            var t = b.Item;
            var m = b.M;
            string parts = m.Parts == null ? "-" : string.Join(",", m.Parts.Select(x => Invariant($"{x.Name}/{x.Kind}/{x.Weight:0.###}kg/{x.Nutrition:0.######}BM")));
            Event(reason, p, $"item={Id(t)} count={b.Count} originalStack={(t == null ? 0 : Material.Stack(t.def))} runtimeStack={t?.def.stackLimit} thing={m.Name} kind={m.Kind} kg={b.Weight:0.####} hp={t?.HitPoints} K={m.K:0.####} unitBM={m.Nutrition:0.#######} baseHours={m.Hours:0.#####} phase={b.Phase} paidFraction={b.Released:0.######} parts={parts}");
        }
        catch (Exception e) { Error("item", e); }
    }
}
