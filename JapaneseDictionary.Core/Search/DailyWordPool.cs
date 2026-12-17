namespace JapaneseDictionary.Core.Search;

/// <summary>A set of words the word of the day can come from. The declaration
/// order is the rotation order (see <see cref="WordOfTheDay.Pick"/>).</summary>
public enum DailyWordPool
{
    N5,
    N4,
    N3,
    N2,
    N1,

    /// <summary>Common words (JMdict's news/ichi/spec/gai/nf markers) with no JLPT level.
    /// The uncommon untagged entries (~196k) are never used: they're mostly obscure.</summary>
    OtherCommon,
}

public static class DailyWordPools
{
    public static IReadOnlyList<DailyWordPool> All { get; } = Enum.GetValues<DailyWordPool>();

    public static IReadOnlyList<DailyWordPool> DefaultSelection { get; } =
        [DailyWordPool.N5, DailyWordPool.N4, DailyWordPool.N3, DailyWordPool.N2, DailyWordPool.N1];

    /// <summary>The JLPT level stored in the database (5 = N5 … 1 = N1), or null for
    /// <see cref="DailyWordPool.OtherCommon"/>.</summary>
    public static int? JlptLevel(DailyWordPool pool) => pool switch
    {
        DailyWordPool.N5 => 5,
        DailyWordPool.N4 => 4,
        DailyWordPool.N3 => 3,
        DailyWordPool.N2 => 2,
        DailyWordPool.N1 => 1,
        _ => null,
    };

    /// <summary>Deduplicated, in rotation order, never empty: an empty or
    /// unrecognised selection falls back to <see cref="DefaultSelection"/>.</summary>
    public static IReadOnlyList<DailyWordPool> Normalize(IEnumerable<DailyWordPool> pools)
    {
        var set = pools.Where(Enum.IsDefined).ToHashSet();
        return set.Count == 0 ? DefaultSelection : All.Where(set.Contains).ToArray();
    }

    public static string Serialize(IEnumerable<DailyWordPool> pools) =>
        string.Join(',', Normalize(pools));

    /// <summary>Reads <see cref="Serialize"/>'s format; unknown names are ignored.</summary>
    public static IReadOnlyList<DailyWordPool> Parse(string? stored) =>
        Normalize((stored ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(name => !int.TryParse(name, out _))
            .Select(name => Enum.TryParse<DailyWordPool>(name, out var pool) ? pool : (DailyWordPool?)null)
            .OfType<DailyWordPool>());
}
