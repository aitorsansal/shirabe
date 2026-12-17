using JapaneseDictionary.Core.Search;

namespace JapaneseDictionary.Tests;

public class WordOfTheDayTests
{
    [Fact]
    public void PickIndex_IsDeterministic()
    {
        var date = new DateOnly(2026, 11, 5);
        Assert.Equal(1972, WordOfTheDay.PickIndex(date, 7700));
        Assert.Equal(WordOfTheDay.PickIndex(date, 7700), WordOfTheDay.PickIndex(date, 7700));
    }

    [Fact]
    public void PickIndex_StaysInRangeAndVariesAcrossDays()
    {
        var date = new DateOnly(2026, 11, 1);
        var indices = Enumerable.Range(0, 30).Select(day => WordOfTheDay.PickIndex(date.AddDays(day), 7700)).ToList();
        Assert.All(indices, index => Assert.InRange(index, 0, 7699));
        Assert.True(indices.Distinct().Count() >= 25);
        Assert.Equal(0, WordOfTheDay.PickIndex(DateOnly.MinValue, 7700));
        Assert.InRange(WordOfTheDay.PickIndex(DateOnly.MaxValue, int.MaxValue), 0, int.MaxValue - 1);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void PickIndex_HandlesSmallPools(int poolSize) =>
        Assert.Equal(0, WordOfTheDay.PickIndex(new DateOnly(2026, 11, 5), poolSize));

    private static IReadOnlyList<int> Bucket(int start, int size) => Enumerable.Range(start, size).ToArray();

    [Fact]
    public void Pick_RotatesBucketsInOrderAcrossDays()
    {
        IReadOnlyList<int>[] buckets = [Bucket(0, 10), Bucket(1000, 20), Bucket(5000, 300)];
        var start = new DateOnly(2026, 12, 17);
        for (var day = 0; day < 30; day++)
        {
            var date = start.AddDays(day);
            var id = WordOfTheDay.Pick(date, buckets)!.Value;
            Assert.Contains(id, buckets[date.DayNumber % 3]);
            Assert.Equal(id, WordOfTheDay.Pick(date, buckets));
        }
    }

    [Fact]
    public void Pick_WalksEachBucketWithoutRepeatsUntilExhausted()
    {
        IReadOnlyList<int>[] buckets = [Bucket(0, 667), Bucket(10_000, 630)];
        var start = new DateOnly(2026, 1, 1);
        var picks = Enumerable.Range(0, 2 * 630).Select(day => WordOfTheDay.Pick(start.AddDays(day), buckets)!.Value).ToList();
        Assert.Equal(picks.Count, picks.Distinct().Count());
    }

    [Fact]
    public void Pick_GivesEveryBucketAnEqualShareWhateverItsSize()
    {
        IReadOnlyList<int>[] buckets = [Bucket(0, 667), Bucket(1000, 630), Bucket(100_000, 15_440)];
        var start = new DateOnly(2026, 1, 1);
        var shares = Enumerable.Range(0, 3000)
            .Select(day => WordOfTheDay.Pick(start.AddDays(day), buckets)!.Value)
            .GroupBy(id => buckets.Select((b, i) => (b, i)).First(x => x.b.Contains(id)).i)
            .ToDictionary(g => g.Key, g => g.Count());
        Assert.All(Enumerable.Range(0, 3), i => Assert.Equal(1000, shares[i]));
    }

    [Fact]
    public void Pick_SkipsEmptyBucketsAndReturnsNullWhenAllAreEmpty()
    {
        var date = new DateOnly(2026, 12, 17);
        IReadOnlyList<int>[] withEmpty = [[], Bucket(0, 50), []];
        Assert.InRange(WordOfTheDay.Pick(date, withEmpty)!.Value, 0, 49);
        Assert.Null(WordOfTheDay.Pick(date, [[], []]));
        Assert.Null(WordOfTheDay.Pick(date, []));
    }

    [Fact]
    public void Pick_WithOneBucketMatchesPickIndex()
    {
        var date = new DateOnly(2026, 11, 5);
        Assert.Equal(1972, WordOfTheDay.Pick(date, [Bucket(0, 7700)]));
    }
}

public class DailyWordPoolsTests
{
    [Fact]
    public void Normalize_DedupesSortsIntoRotationOrderAndNeverReturnsEmpty()
    {
        Assert.Equal(
            [DailyWordPool.N4, DailyWordPool.N1, DailyWordPool.OtherCommon],
            DailyWordPools.Normalize([DailyWordPool.OtherCommon, DailyWordPool.N1, DailyWordPool.N4, DailyWordPool.N1]));
        Assert.Equal(DailyWordPools.DefaultSelection, DailyWordPools.Normalize([]));
    }

    [Fact]
    public void SerializeAndParse_RoundTrip()
    {
        DailyWordPool[] pools = [DailyWordPool.N5, DailyWordPool.OtherCommon];
        var stored = DailyWordPools.Serialize(pools);
        Assert.Equal("N5,OtherCommon", stored);
        Assert.Equal(pools, DailyWordPools.Parse(stored));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("N9,bogus")]
    [InlineData("3,7")]
    public void Parse_FallsBackToTheJlptLevelsWhenNothingIsRecognised(string? stored) =>
        Assert.Equal(DailyWordPools.DefaultSelection, DailyWordPools.Parse(stored));

    [Fact]
    public void Parse_IgnoresUnknownNames() =>
        Assert.Equal([DailyWordPool.N2], DailyWordPools.Parse("N2, Nope"));
}
