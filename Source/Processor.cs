namespace OmnivorousSlime;

public sealed partial class Processor : Hediff, IThingHolder
{
    internal ThingOwner<Thing> Contents;
    internal List<Batch> Queue = new();
    private int elapsed;
    internal float damageHeld;
    internal int burning;
    internal float tenebriteHours;
    internal float Mass => Queue.Sum(x => x.Weight);
    internal Batch Next => Queue.OrderBy(x => x.M.Priority).FirstOrDefault();
    public Processor() => Contents = new ThingOwner<Thing>(this);
    public IThingHolder ParentHolder => pawn;
    public ThingOwner GetDirectlyHeldThings() => Contents;
    public void GetChildHolders(List<IThingHolder> children) => ThingOwnerUtility.AppendThingHoldersFromThings(children, Contents);
    public override string LabelInBrackets => $"{Mass:0.##} kg";
    public override bool ShouldRemove => Contents.Count == 0 && Queue.Count == 0 && (pawn == null || !Bodies.List(pawn).Any()) && memory.Count == 0 && part == null && residues.Count == 0;

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Deep.Look(ref Contents, "contents", this);
        if (Scribe.mode == LoadSaveMode.Saving)
            foreach (var b in Queue) b.Index = b.Item == null ? -1 : Contents.IndexOf(b.Item);
        Scribe_Collections.Look(ref Queue, "queue", LookMode.Deep);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            Queue ??= new();
            Queue.RemoveAll(b => b.Index >= Contents.Count);
            foreach (var b in Queue)
            {
                if (b.Index < 0) continue;
                b.Item = Contents[b.Index];
                // 0.2.0 stored only the remaining material value of packed buildings.
                if (b.Initial < 0 && b.Item is MinifiedThing { InnerThing: Building building })
                    b.M = b.M with { Nutrition = Corrosion.Parts(building, pawn, true).Sum(x => x.Nutrition) };
            }
        }
        State();
    }

    internal bool Store(Thing t, int count, Material m)
    {
        if (count < 1 || t.Destroyed || count > t.stackCount) return false;
        Thing piece = t.holdingOwner != null ? t.holdingOwner.Take(t, count) : t.SplitOff(count);
        if (piece == null) return false;
        if (piece.Spawned) piece.DeSpawn();
        if (!Contents.TryAdd(piece, false))
        {
            if (pawn.Spawned) GenPlace.TryPlaceThing(piece, pawn.Position, pawn.Map, ThingPlaceMode.Near);
            return false;
        }
        Queue.Add(new Batch { Item = piece, M = m });
        return true;
    }

    internal void AddMaterial(Material m)
    {
        if (m.Weight <= 0) return;
        var last = Queue.LastOrDefault(x => x.Item == null && x.M.Name == m.Name && x.Progress == 0);
        if (last == null || last.Weight >= .5f) Queue.Add(new Batch { M = m });
        else last.M = last.M.Scale(1 + m.Weight / last.Weight);
    }

    internal bool Spit()
    {
        var b = Queue.Where(x => Hazards.Armed(x.Item)).OrderBy(x => Hazards.Remaining(x.Item)).FirstOrDefault() ??
              Queue.LastOrDefault(x => x.Item != null);
        if (b == null || !pawn.Spawned) return false;
        if (!Contents.TryDrop(b.Item, pawn.Position, pawn.Map, ThingPlaceMode.Near, out Thing _)) return false;
        Queue.Remove(b);
        return true;
    }
    private void Empty()
    {
        if (pawn.MapHeld != null) Contents.TryDropAll(pawn.PositionHeld, pawn.MapHeld, ThingPlaceMode.Near);
        Queue.RemoveAll(b => b.Item != null && !Contents.Contains(b.Item));
    }
    public override void Notify_PawnDied(DamageInfo? dinfo, Hediff culprit = null)
    {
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
        if (!Active(pawn))
        {
            if (pawn.genes?.GetGene(OS_Absorption) == null && pawn.Spawned) Empty();
            stage = new HediffStage();
            return;
        }
        bool oversized = false;
        if (pawn.Spawned)
        {
            Hazards.Update(this, ticks);
            if (pawn.Dead) return;
            oversized = Bodies.ReleaseOversized(pawn);
            if (!oversized) Bodies.Update(this, ticks);
            if (pawn.Dead) return;
        }
        float hours = ticks / 2500f;
        for (int i = 0; i < 128 && hours > 0 && Next is { } b; i++)
        {
            if (Hazards.Armed(b.Item)) break;
            float duration = Math.Max(.000001f, Duration(b));
            float used = Math.Min(hours, Math.Max(0, 1 - b.Progress) * duration);
            b.Progress += used / duration;
            hours -= used;
            if (b.M.Name == "BOR_Tenebrite") Hazards.Expose(pawn, used);
            if (b.Progress < .999999f)
            {
                DigestPartial(b);
                break;
            }
            Complete(b);
            if (pawn.Dead) break;
        }
        if (pawn.Dead) return;
        if (pawn.Spawned && !oversized) ClearOverload();
        UpdateStats(ticks);
    }

    private void ClearOverload()
    {
        float excess = Load(pawn) - Capacity(pawn) * 1.2f;
        if (excess <= .0001f || Spit() || Bodies.Release(pawn, false)) return;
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
        float hours = 0;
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
        float delta = Rules.Payout(initial, b.Released, b.Progress, true);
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

    internal float Duration(Batch b) => b.M.Hours * Rules.Rate((Load(pawn) - b.M.Weight * .5f) / Capacity(pawn)) /
        Math.Max(.01f, pawn.BodySize) * Tool(b, false);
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
        if (m.Food && t.IngestibleNow)
        {
            // Call the real ingestion path once. The existing postfix routes nutrition.
            try
            {
                Controls.Finishing = t;
                float n = t.Ingested(pawn, Math.Max(.001f, m.Nutrition));
                if (pawn.needs?.food is { } food) food.CurLevel += n;
            }
            finally { Controls.Finishing = null; }
            return;
        }
        if (t is MinifiedThing mini && mini.InnerThing is Building building)
        {
            Credit(payout);
            foreach (var part in Corrosion.Parts(building, pawn, true)) Residue(part.Scale(condition));
        }
        else
        {
            if (!m.Food) { Credit(payout); Residue(m.Scale(condition)); }
            Learn(t, condition);
            Symbiont.Sample(pawn, t);
        }
        if (!t.Destroyed) t.Destroy(DestroyMode.Vanish);
    }
}
