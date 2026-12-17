using JapaneseDictionary.Core.Search;

namespace JapaneseDictionary.Services;

/// <summary>
/// Which pools (JLPT levels, other common words) the word of the day comes from.
/// Read by the home card and by the home screen widget, which runs outside the
/// app's UI, so this is static and reads <see cref="Preferences"/> each time.
/// Never empty: the last ticked pool can't be removed.
/// </summary>
public static class DailyWordPreferences
{
    private const string Key = "daily_word_pools";

    public static IReadOnlyList<DailyWordPool> Selected => DailyWordPools.Parse(Preferences.Default.Get(Key, ""));

    public static bool IsSelected(DailyWordPool pool) => Selected.Contains(pool);

    /// <summary>Returns false, changing nothing, when it would untick the last pool.</summary>
    public static bool Set(DailyWordPool pool, bool selected)
    {
        var pools = Selected.ToHashSet();
        if (selected) pools.Add(pool); else pools.Remove(pool);
        if (pools.Count == 0) return false;

        Preferences.Default.Set(Key, DailyWordPools.Serialize(pools));
        DailyWordWidget.RequestUpdate();
        return true;
    }
}
