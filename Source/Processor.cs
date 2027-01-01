namespace OmnivorousSlime;

public sealed partial class Processor : Hediff, IThingHolder
{
    internal ThingOwner<Thing> Contents;
    internal List<Batch> Queue = new();
    private int elapsed, traceTicks;
    private Batch traced;
    internal float damageHeld;
    internal int burning;
    internal float tenebriteHours;
    internal float Mass => Queue.Sum(x => x.Weight);
    internal Batch Next => Queue.Where(x => !x.ReturnOnly).OrderBy(x => x.Current.Priority).FirstOrDefault();
    public Processor() => Contents = new ThingOwner<Thing>(this);
    public IThingHolder ParentHolder => pawn;
    public ThingOwner GetDirectlyHeldThings() => Contents;
    public void GetChildHolders(List<IThingHolder> children) => ThingOwnerUtility.AppendThingHoldersFromThings(children, Contents);
    public override string LabelInBrackets => $"{Mass:0.##} kg";
    public override bool ShouldRemove => (spitUntil == 0 || spitUntil <= Find.TickManager.TicksGame) &&
        Contents.Count == 0 && Queue.Count == 0 &&
        (pawn == null || !Bodies.List(pawn).Any()) && memory.Count == 0 && part == null && residues.Count == 0 &&
        !(tenebriteHours > 0 && pawn != null && Tenebrite.Applies(pawn));

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Deep.Look(ref Contents, "contents", this);
        if (Scribe.mode == LoadSaveMode.Saving)
        {
            Queue.RemoveAll(b => b.Item != null && !Contents.Contains(b.Item));
            foreach (var b in Queue)
            {
                b.Index = b.Item == null ? -1 : Contents.IndexOf(b.Item);
                b.ItemId = b.Item?.thingIDNumber ?? -1;
            }
        }
        Scribe_Collections.Look(ref Queue, "queue", LookMode.Deep);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            RestoreQueue();
            foreach (var b in Queue) Hazards.Track(this, b.Item);
        }
        State();
        Scribe_Values.Look(ref elapsed, "os_elapsed");
        ExposePassengers();
        if (Scribe.mode == LoadSaveMode.PostLoadInit || Scribe.mode == LoadSaveMode.Saving)
        {
            TraceLog.FlushPending(pawn);
            TraceLog.Event(Scribe.mode == LoadSaveMode.Saving ? "save" : "load", pawn,
                $"queue={Queue.Count} objects={Contents.Count} passengers={passengers.Count} struggles={struggles.Count} until={shelterUntil} kg={Mass:0.####}");
            if (TraceLog.Enabled) foreach (var b in Queue.Take(20)) TraceLog.Item(pawn, b, "saved_batch");
        }
    }

    internal bool Store(Thing t, int count, Material m)
    {
        if (count < 1 || t.Destroyed || count > t.stackCount) return false;
        var wick = t.TryGetComp<CompExplosive>();
        int fuse = wick is { wickStarted: true } ? Math.Max(1, wick.wickTicksLeft) : -1;
        var instigator = fuse > 0 ? Hazards.Source(wick) : null;
        Thing piece;
        if (t.holdingOwner is { } holder && holder.Owner is not Map)
        {
            if (holder == Contents || holder.TryTransferToContainer(t, Contents, count, out piece, false) <= 0) return false;
            Hazards.RestoreWick(piece, fuse, instigator);
        }
        else
        {
            piece = t.SplitOff(count);
            if (piece == null) return false;
            if (piece.Spawned) piece.DeSpawn();
            Hazards.RestoreWick(piece, fuse, instigator);
            if (!Contents.TryAdd(piece, false))
            {
                ReturnItem(pawn, piece);
                return false;
            }
        }
        Enqueue(piece, m);
        return true;
    }

    internal void Enqueue(Thing piece, Material m)
    {
        var batch = new Batch { Item = piece, M = m };
        Queue.Add(batch);
        Hazards.Track(this, piece);
        if (Obsidia.Heart(piece) is { } heart)
            TraceLog.Event("heart_store", pawn, $"item={TraceLog.Id(piece)} count={piece.stackCount} hatch={Obsidia.Gestation(heart):R}");
        TraceLog.Item(pawn, batch, "store");
        TraceLog.State(pawn, "stored", this);
    }

    internal void AddMaterial(Material m)
    {
        if (m.Weight <= 0) return;
        var last = Queue.LastOrDefault(x => x.Item == null && x.M.Name == m.Name && x.Progress == 0);
        if (last == null || last.Weight >= .5f) Queue.Add(new Batch { M = m });
        else last.M = last.M.Scale(1 + m.Weight / last.Weight);
    }

    internal Batch Urgent => Queue.Where(x => Hazards.Armed(x.Item)).MinBy(x => Hazards.Remaining(x.Item));

    internal bool Spit(bool emergency = false)
    {
        var b = Urgent ?? (emergency ? null : Queue.LastOrDefault(x => x.Item != null));
        if (b == null || !pawn.Spawned) return false;
        // A paused game or a queued click can run before the first map tick.
        // Never substitute another stack once the most urgent one is locked.
        if (Hazards.Expired(b.Item))
        {
            TraceLog.Event("spit_locked", pawn, $"item={TraceLog.Id(b.Item)}");
            return false;
        }
        TraceLog.Item(pawn, b, "spit_attempt");
        if (!Contents.TryDrop(b.Item, pawn.Position, pawn.Map, ThingPlaceMode.Near, out Thing _,
            nearPlaceValidator: Obsidia.Placement(b.Item, pawn.Map)))
        {
            TraceLog.Event("spit_failed", pawn);
            return false;
        }
        Queue.Remove(b);
        if (Obsidia.Heart(b.Item) is { } heart)
            TraceLog.Event("heart_release", pawn, $"item={TraceLog.Id(b.Item)} count={b.Count} hatch={Obsidia.Gestation(heart):R}");
        TraceLog.State(pawn, "spit_item", this);
        return true;
    }
    public override void Notify_PawnDied(DamageInfo? dinfo, Hediff culprit = null)
    {
        TraceLog.State(pawn, "carrier_died", this);
        Empty();
        base.Notify_PawnDied(dinfo, culprit);
    }
    public override void PostRemoved() { Empty(); base.PostRemoved(); }

    public override void TickInterval(int delta)
    {
        base.TickInterval(delta);
        elapsed += delta;
        if (elapsed < 60 || pawn.Dead) return;
        int ticks = elapsed;
        elapsed = 0;
        AdvanceMemory(ticks);
        Queue.RemoveAll(b => b.Item != null && !Contents.Contains(b.Item));
        Bodies.CheckPassengers(this);
        if (!Active(pawn))
        {
            if (pawn.genes?.GetGene(OS_Absorption) == null)
            {
                if (Contents.Count > 0 || Queue.Count > 0) Empty();
                if (pawn.Spawned) Bodies.ReleaseAll(pawn);
            }
            stage = new HediffStage();
            return;
        }
        bool oversized = false;
        if (pawn.Spawned)
        {
            if (Queue.Any(b => b.ReturnOnly))
                Queue.RemoveAll(b => b.ReturnOnly && !Hazards.Expired(b.Item) && ReturnItem(pawn, b.Item));
            Hazards.Update(this, ticks);
            if (pawn.Dead) return;
            oversized = Bodies.ReleaseOversized(pawn);
            if (!oversized) Bodies.Update(this, ticks);
            if (pawn.Dead) return;
        }
        if (TraceLog.Enabled && Queue.Count > 0)
        {
            traceTicks += ticks;
            if (Next != traced || traceTicks >= 1250)
            {
                TraceLog.State(pawn, Next != traced ? "active" : "progress", this);
                traceTicks = 0;
                traced = Next;
            }
        }
        int work = ShelterClock.Work(Find.TickManager.TicksGame, shelterUntil, ticks);
        if (work > 0) DigestQueue(work, pawn.Spawned);
        if (pawn.Dead) return;
        if (pawn.Spawned && !oversized) ClearOverload();
        UpdateStats(ticks);
    }

    private void DigestQueue(int ticks, bool onMap)
    {
        if (Paused) return;
        float hours = ticks / 2500f;
        for (int i = 0; i < 128 && hours > 0 && Next is { } b; i++)
        {
            if (Hazards.Armed(b.Item)) break;
            bool exposed = b.Current.Name == TenebriteRules.Crystal && Tenebrite.Applies(pawn);
            // BOR updates only spawned humanlikes. Don't bank days of
            // undelivered exposure during a caravan trip or gravship flight.
            if (exposed && !onMap) break;
            float duration = Math.Max(.000001f, Duration(b));
            float used = Math.Min(hours, Math.Max(0, 1 - b.Progress) * duration);
            b.Progress += used / duration;
            hours -= used;
            if (exposed) tenebriteHours += used;
            if (b.Progress < .999999f)
            {
                DigestPartial(b);
                break;
            }
            if (b.MoreParts)
            {
                DigestPartial(b);
                Tool(b, true);
                b.Progress = 0;
                b.Phase++;
                TraceLog.Item(pawn, b, "phase");
                continue;
            }
            bool traceEnd = TraceLog.Enabled && (b.M.Food || (b.Item != null && b.Count == 1 && (b == traced || b.M.Parts != null)));
            if (traceEnd) TraceLog.Item(pawn, b, "finishing");
            Complete(b);
            if (traceEnd || (TraceLog.Enabled && Queue.Count == 0)) TraceLog.State(pawn, "completed", this);
            if (pawn.Dead) break;
        }
    }

    private void ClearOverload()
    {
        float excess = Load(pawn) - Capacity(pawn) * 1.2f;
        if (excess <= .0001f) return;
        TraceLog.Event("overload", pawn, $"kgOver={excess:0.#####}");
        // No free cell is a temporary failure. Don't release a passenger
        // just because there was no place for the first stack.
        if (Queue.Any(b => b.Item != null)) { Spit(); return; }
        if (Bodies.List(pawn).Any(t => t is not Pawn)) { Bodies.Release(pawn, false); return; }
        // Already dissolved structure material has no physical Thing. Discard
        // only the excess slurry, without minting resources or awarding biomass.
        if (Queue.LastOrDefault(b => b.Item == null) is { } slurry)
        {
            if (excess >= slurry.Weight) Queue.Remove(slurry);
            else slurry.M = slurry.M.Scale(1 - excess / slurry.Weight);
            return;
        }
        Bodies.Release(pawn, true);
    }

    internal float NextMealTicks()
    {
        float hours = ShelterLeft / 2500f;
        foreach (var b in Queue)
        {
            if (!b.M.Food) continue;
            if (Hazards.Armed(b.Item)) break;
            float duration = Duration(b);
            hours += duration * Math.Max(0, 1 - b.Progress);
            if (b.M.Nutrition > 0) return hours * 2500;
            hours += duration * (b.Count - 1);
        }
        return float.PositiveInfinity;
    }

    private void DigestPartial(Batch b)
    {
        if (Wear.Subject(b.Item, b.M) == null) return;
        float initial = b.Condition;
        float delta = Rules.Payout(initial, b.Released, Math.Min(.999999f, b.UnitProgress), true);
        if (delta <= 0) return;
        // A stack shares one HP value. Only the current unit may be damaged.
        if (b.Count > 1)
        {
            var piece = Contents.Take(b.Item, 1);
            if (piece == null) return;
            if (!Contents.TryAdd(piece, false))
            {
                b.Item.TryAbsorbStack(piece, true);
                return;
            }
            Queue.Insert(Queue.IndexOf(b) + 1, new Batch { Item = b.Item, M = b.M });
            b.Item = piece;
        }
        b.Initial = initial;
        b.Released += delta;
        Wear.Apply(Wear.Subject(b.Item, b.M), initial - b.Released, delta);
        Credit(b.M.Nutrition * delta);
    }

    internal float Duration(Batch b) => b.Current.Hours * b.WorkingShare *
        Rules.Rate((GrossLoad(pawn) - b.M.Weight * .5f) / Capacity(pawn)) / Math.Max(.01f, pawn.BodySize) * Tool(b, false);

    internal float RemainingHours(Batch b, float load, float capacity)
    {
        float work = b.Current.Hours * (1 - b.Progress) * Tool(b, false);
        if (b.M.Parts != null)
            for (int i = b.Phase + 1; i < b.M.Parts.Length; i++) work += b.M.Parts[i].Hours;
        work = work * b.WorkingShare + (b.Count - 1) * b.M.Hours;
        return work * Rules.Rate((load - b.Weight * .5f) / capacity) / Math.Max(.01f, pawn.BodySize);
    }
    internal void Credit(float amount)
    {
        if (amount <= 0 || pawn.needs?.food is not { } food) return;
        if (SlimePatches.Reserve(pawn) is { } g) amount = SlimePatches.Deposit(g, food, amount);
        food.CurLevel += amount;
    }
    private void Complete(Batch b)
    {
        b.Progress = 0;
        Tool(b, true);
        b.Phase = 0;
        var m = b.M;
        if (b.Item == null)
        {
            Queue.Remove(b);
            Credit(m.Nutrition);
            Residue(m);
            return;
        }
        float condition = b.Condition;
        float payout = m.Nutrition * Rules.Payout(condition, b.Released, 1, b.Initial >= 0);
        b.Initial = -1;
        b.Released = 0;
        bool last = b.Item.stackCount == 1;
        var t = Contents.Take(b.Item, 1);
        if (last || t == null) Queue.Remove(b);
        if (t == null) return;
        Travel.Refresh(pawn);
        if (m.Food && t.IngestibleNow)
        {
            // Call the real ingestion path once. The existing postfix routes nutrition.
            try
            {
                Controls.Finishing = t;
                // Let Ingested run EBSG's resource effect exactly once.
                var gel = t.def.defName == Obsidia.Gel;
                var resource = gel && TraceLog.Enabled ? Obsidia.Reserve(pawn) : null;
                float before = resource?.Value ?? 0;
                float n = t.Ingested(pawn, Math.Max(.001f, m.Nutrition));
                if (gel) TraceLog.Event("nanogel", pawn,
                    $"item={TraceLog.Id(t)} gene={resource != null} before={before:R} after={resource?.Value ?? 0:R}");
                if (pawn.needs?.food is { } food) food.CurLevel += n;
                TraceLog.Event("ingested", pawn, $"item={TraceLog.Id(t)} predicted={m.Nutrition:R} sent={n:R}");
            }
            finally { Controls.Finishing = null; }
            return;
        }
        if (!m.Food && m.Kind != "NoYield")
        {
            Credit(payout);
            var parts = m.Parts;
            if (parts == null && t is MinifiedThing { InnerThing: Building building })
                parts = Corrosion.Parts(building, pawn, true).ToArray();
            if (parts != null)
                foreach (var part in parts) Residue(part.Scale(condition));
            else Residue(m.Scale(condition));
        }
        if (t is not MinifiedThing)
        {
            Learn(t, condition);
            Symbiont.Sample(pawn, t);
        }
        if (!t.Destroyed) t.Destroy(DestroyMode.Vanish);
    }
}
