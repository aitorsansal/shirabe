namespace JapaneseDictionary.Core.Search;

public static class WordOfTheDay
{
    // A prime larger than any pool, so consecutive steps visit every index of a
    // pool once before repeating one.
    private const long Stride = 1000003;

    public static int PickIndex(DateOnly date, int poolSize) => PickIndex(date.DayNumber, poolSize);

    private static int PickIndex(long step, int poolSize) =>
        poolSize <= 0 ? 0 : (int)(step * Stride % poolSize);

    /// <summary>
    /// The entry id for <paramref name="date"/>, giving each non-empty bucket an equal
    /// share of days however many words it holds: the buckets take turns in the given
    /// order, and each turn moves one stride further through that bucket. Null when
    /// every bucket is empty. Depends only on the date and the buckets, so every caller
    /// with the same selection gets the same word.
    /// </summary>
    public static int? Pick(DateOnly date, IReadOnlyList<IReadOnlyList<int>> buckets)
    {
        var nonEmpty = buckets.Where(bucket => bucket.Count > 0).ToArray();
        if (nonEmpty.Length == 0) return null;

        var day = (long)date.DayNumber;
        var bucket = nonEmpty[day % nonEmpty.Length];
        return bucket[PickIndex(day / nonEmpty.Length, bucket.Count)];
    }
}
