using JapaneseDictionary.Core.Data;
using JapaneseDictionary.Core.Models;

namespace JapaneseDictionary.Core.Search;

/// <summary>The word of the day for a pool selection. The home card and the Android
/// widget both go through here, so they always show the same word.</summary>
public static class DailyWord
{
    public static (DictionaryEntry Entry, int? JlptLevel)? Resolve(
        DictionaryRepository repo, DateOnly date, IEnumerable<DailyWordPool> pools)
    {
        var buckets = DailyWordPools.Normalize(pools).Select(repo.GetDailyWordPoolIds).ToArray();
        if (WordOfTheDay.Pick(date, buckets) is not { } id) return null;
        return repo.GetEntry(id) is { } entry ? (entry, repo.GetJlptLevel(id)) : null;
    }
}
