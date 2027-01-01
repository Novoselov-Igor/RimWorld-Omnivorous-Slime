namespace OmnivorousSlime;

// Divine Bio's Pureza counts down towards Biodivine (1).
internal readonly record struct Struggle(bool Forced, float Bite)
{
    internal const string Voracious = "BD_Simbionte_Voraz";
    internal static bool Absorbs(string form, int own, int rival) =>
        form == Voracious && (own == 0 || own != rival);

    internal const int Duration = 180;
    internal static Struggle Match(int host, int prey, int hostLevel, int preyLevel)
    {
        if (host - prey > 2 || (prey == 1 && host > 1)) return new(true, 0);
        if (prey - host > 2) return default;
        return new(false, Math.Max(0, preyLevel - hostLevel) * .2f);
    }

    // A negative initial value discounts time already accrued by the processor
    // before capture. The sheltered part of the interval can overlap that time.
    internal static int Advance(int previous, int interval, int work) =>
        Math.Clamp(Math.Min(previous + interval, Math.Max(0, previous) + work), 0, Duration);

    internal float Damage(float health, int work) =>
        Math.Clamp(Forced ? health - 1 : Bite * work / 60f, 0, Math.Max(0, health - 1));
}
