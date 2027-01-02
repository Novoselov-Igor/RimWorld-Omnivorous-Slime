namespace OmnivorousSlime;

public sealed partial class Processor
{
    // Store IDs, never a second reference owning a pawn. True means the
    // passenger boarded while the carrier had a Divine Bio symbiont.
    internal Dictionary<int, bool> passengers = new();
    internal Dictionary<int, int> struggles = new();
    internal void BeginStruggle(Pawn v)
    {
        struggles.Remove(v.thingIDNumber);
        if (Symbiont.Match(pawn, v) is { Forced: true } or { Bite: > 0 })
            struggles[v.thingIDNumber] = -elapsed;
    }
    internal HashSet<int> blockedLandings = new();
    internal int shelterUntil, spitUntil;
    bool warned, expired;
    internal bool checkPreviousOccupants;
    internal int ShelterLeft => passengers.Count == 0 ? 0 : ShelterClock.Left(Find.TickManager.TicksGame, shelterUntil);
    internal bool Paused => ShelterLeft > 0;
    internal void Board(Pawn v, bool bound)
    {
        int now = Find.TickManager.TicksGame;
        bool occupied = passengers.Count > 0;
        if (!passengers.TryAdd(v.thingIDNumber, bound)) return;
        shelterUntil = ShelterClock.Start(now, shelterUntil, occupied);
        if (!occupied) warned = expired = false;
        TraceLog.Event("sheltered", pawn, $"target={TraceLog.Id(v)} bound={bound} until={shelterUntil}");
        if (Paused) WoundSeal.Close(pawn, v);
    }

    internal void CheckClock()
    {
        if (passengers.Count == 0) return;
        int left = ShelterLeft;
        bool over = left == 0;
        if (over ? expired : warned || left > ShelterClock.Hour) return;
        warned = true;
        expired = over;
        TraceLog.Event("shelter_clock", pawn, $"left={left} until={shelterUntil} expired={over}");
        if (pawn.Faction == null || pawn.Faction != Faction.OfPlayer) return;
        string msg = over ? T("Переваривание возобновилось! Немедленно выпустите союзников.",
            "Digestion has resumed! Release allies immediately.") :
            T("Выпустите союзников. До начала переваривания осталось ", "Release allies. Digestion resumes in ") +
            ShelterClock.Display(left);
        Messages.Message(pawn.LabelShortCap + " — " + msg, pawn, MessageTypeDefOf.NegativeHealthEvent, false);
    }

    internal void ExposePassengers()
    {
        Scribe_Collections.Look(ref passengers, "os_passengers", LookMode.Value, LookMode.Value);
        passengers ??= new();
        Scribe_Collections.Look(ref struggles, "os_struggles", LookMode.Value, LookMode.Value);
        struggles ??= new();
        Scribe_Values.Look(ref spitUntil, "os_spitUntil");
        Scribe_Values.Look(ref shelterUntil, "os_shelterUntil");
        Scribe_Values.Look(ref warned, "os_shelterWarned");
        Scribe_Values.Look(ref expired, "os_shelterExpired");
        if (Scribe.mode == LoadSaveMode.PostLoadInit) checkPreviousOccupants = passengers.Count == 0;
    }
}

internal static partial class Bodies
{
    internal static bool FriendTarget(Pawn p, Pawn v) => p != v && v is { Spawned: true, Dead: false }
        && p.Spawned && p.Map == v.Map && Friend(p, v);

    internal static string ShelterReason(Pawn p, Pawn v, float limit)
    {
        if (!Active(p) || p.Downed || !p.Drafted || !FriendTarget(p, v) || Symbiont.Resource(p) == null)
            return T("Призовите слизь с симбионтом и выберите своего бойца", "Draft a slime with a symbiont and choose a friendly pawn");
        if (Princess.Notice(p, v) is { } notice) return notice;
        if (Get(p) is { passengers.Count: > 0, Paused: false })
            return T("Сначала выпустите прежних пассажиров", "Release the previous passengers first");
        if (!p.health.capacities.CapableOf(DefDatabase<PawnCapacityDef>.GetNamed("Eating")))
            return T("Слизь не может глотать", "Cannot swallow");
        if (!Symbiont.Fits(p, v, limit))
            return T("Пассажир не помещается", "Passenger will not fit");
        if (!p.CanReach(v, PathEndMode.Touch, Danger.Deadly)) return T("Нет пути", "No path");
        return null;
    }

    internal static void OrderShelter(Pawn p, Pawn v)
    {
        if (ShelterReason(p, v, 1.2f) is { } why) { Reject(why, p); return; }
        bool overload = !Symbiont.Fits(p, v, 1);
        void Issue()
        {
            if (ShelterReason(p, v, overload ? 1.2f : 1) is { } reason) { Reject(reason, p); return; }
            var job = JobMaker.MakeJob(OS_Shelter, v);
            job.count = overload ? 120 : 100;
            p.jobs.TryTakeOrderedJob(job, JobTag.Misc);
            TraceLog.Event("shelter_order", p, $"target={TraceLog.Id(v)} limit={job.count}");
        }
        int left = Get(p) is { Paused: true } s ? s.ShelterLeft : ShelterClock.Duration;
        string caution = T("Всё переваривание приостановится. Выпустите союзника до истечения срока, иначе слизь начнёт его переваривать. Осталось ",
            "All digestion pauses. Release the ally before the deadline or the slime will digest them. Time left ") + ShelterClock.Display(left) +
            T(". Новые пассажиры не продлевают срок.", ". New passengers do not extend the deadline.");
        if (overload) caution += T("\nПассажир вызовет перегруз.", "\nThis passenger will overload the slime.");
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(caution, Issue, true));
    }

    internal static Pawn PassengerPawn(Thing t) => t is Corpse c ? c.InnerPawn : t as Pawn;
    internal static bool Protected(Pawn p, Thing t) => PassengerPawn(t) is { } v &&
        Get(p) is { Paused: true } s && s.passengers.ContainsKey(v.thingIDNumber);

    internal static void Track(Processor s, Pawn v) => s.Board(v, Symbiont.Resource(s.pawn) != null);

    // Keep the deadline on failed drops. An early release of the final passenger ends the pause.
    internal static bool Drop(Pawn p, Thing t, string reason) =>
        DropAt(p, t, reason, p.Position, ThingPlaceMode.Near);

    internal static bool DropAt(Pawn p, Thing t, string reason, IntVec3 cell, ThingPlaceMode mode)
    {
        if (t == null || !p.Spawned || Inside(p) is not { } holder || !holder.Contains(t)) return false;
        var v = PassengerPawn(t);
        bool ok = holder.TryDrop(t, cell, p.Map, mode, out _);
        if (v != null && Get(p) is { } s)
        {
            if (ok)
            {
                s.struggles.Remove(v.thingIDNumber);
                s.blockedLandings.Remove(v.thingIDNumber);
                if (s.passengers.Remove(v.thingIDNumber) && s.passengers.Count == 0)
                    s.shelterUntil = Math.Min(s.shelterUntil, Find.TickManager.TicksGame);
                if (!holder.Any(x => x is Pawn { Dead: false })) s.damageHeld = 0;
            }
            else if ((reason is "resistance" or "princess_body" or "princess_host" or "princess_unknown" || s.passengers.ContainsKey(v.thingIDNumber)) && !s.blockedLandings.Add(v.thingIDNumber))
                return false; // Keep retrying without flooding the log.
        }
        TraceLog.Event("release", p, $"target={TraceLog.Id(t)} occupant={TraceLog.Id(v)} live={t is Pawn} ok={ok} reason={reason}");
        return ok;
    }

    // Older versions protected allies implicitly, with no passenger IDs.
    // Inspect a loaded holder once, never grant a new clock on expiry.
    internal static void RestorePassengers(Processor s)
    {
        if (s is not { checkPreviousOccupants: true } || !s.pawn.Spawned) return;
        s.checkPreviousOccupants = false;
        foreach (var v in List(s.pawn).OfType<Pawn>().ToArray())
            if (!v.Dead && Friend(s.pawn, v)) Track(s, v);
    }

    internal static void CheckPassengers(Processor s)
    {
        RestorePassengers(s);
        if (s.passengers.Count == 0) return;
        if (!s.pawn.Spawned) { s.CheckClock(); return; }
        var p = s.pawn;
        var occupants = List(p).ToArray();
        bool? hasSymbiont = null;
        foreach (var id in s.passengers.Keys.ToArray())
        {
            var t = occupants.FirstOrDefault(x => PassengerPawn(x)?.thingIDNumber == id);
            if (t == null) { s.passengers.Remove(id); s.blockedLandings.Remove(id); continue; }
            if (Princess.Reason(p, t) != null) continue;
            if (!s.Paused) { s.blockedLandings.Remove(id); continue; }
            var v = PassengerPawn(t);
            bool bound = s.passengers[id];
            string cause = Rules.PassengerExit(t is Corpse, v.Dead, !v.Dead && Friend(p, v), bound,
                bound && (hasSymbiont ??= Symbiont.Resource(p) != null));
            if (cause != null) Drop(p, t, cause);
            else
            {
                s.blockedLandings.Remove(id);
                if (!v.Dead) WoundSeal.Close(p, v);
            }
        }
        if (s.passengers.Count == 0) s.shelterUntil = Math.Min(s.shelterUntil, Find.TickManager.TicksGame);
        else s.CheckClock();
    }

    internal static void ReleaseMenu(Pawn p) => SelectLive(p, v =>
    {
        if (v.Dead || !Drop(p, v, "manual")) Reject(T("Не удалось выпустить пешку", "Cannot release pawn"), p);
    });

    internal static void SelectLive(Pawn p, Action<Pawn> select)
    {
        var live = List(p).OfType<Pawn>().Where(v => !v.Dead).ToList();
        if (live.Count == 0) { Reject(T("Внутри никого нет", "No living occupants"), p); return; }
        if (live.Count == 1) { select(live[0]); return; }
        Find.WindowStack.Add(new FloatMenu(live.Select(v => new FloatMenuOption(
            v.LabelShortCap + (Protected(p, v) ? T(" · под защитой", " · sheltered") : ""),
            () => select(v))).ToList()));
    }
}
