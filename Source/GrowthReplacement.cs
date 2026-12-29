using System.Collections.Generic;

namespace OmnivorousSlime;

internal static class GrowthReplacement
{
    // Keep unrelated genes and their order. A third party might already have
    // inserted our gene before this pass, or inherited the same entry twice.
    internal static void Apply<T>(List<T> genes, T original, T replacement) where T : class
    {
        var comparer = EqualityComparer<T>.Default;
        if (genes == null || original == null || replacement == null || comparer.Equals(original, replacement)) return;
        int first = genes.IndexOf(original);
        if (first < 0) return;
        if (!genes.Contains(replacement)) genes[first] = replacement;
        genes.RemoveAll(item => comparer.Equals(item, original));
    }
}
