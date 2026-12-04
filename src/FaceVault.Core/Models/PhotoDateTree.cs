namespace FaceVault.Core.Models;

public sealed record DayBucket(DateTime Date, int Count);
public sealed record MonthBucket(int Year, int Month, int Count, IReadOnlyList<DayBucket> Days);
public sealed record YearBucket(int Year, int Count, IReadOnlyList<MonthBucket> Months);

/// <summary>Groups photo dates into a year → month → day tree, newest first, skipping periods with no photos.</summary>
public static class PhotoDateTree
{
    public static IReadOnlyList<YearBucket> Build(IEnumerable<DateTime> dates)
    {
        var byYear = dates.GroupBy(d => d.Year).OrderByDescending(g => g.Key);
        var years = new List<YearBucket>();
        foreach (var yearGroup in byYear)
        {
            var byMonth = yearGroup.GroupBy(d => d.Month).OrderByDescending(g => g.Key);
            var months = new List<MonthBucket>();
            foreach (var monthGroup in byMonth)
            {
                var days = monthGroup.GroupBy(d => d.Date).OrderByDescending(g => g.Key)
                    .Select(g => new DayBucket(g.Key, g.Count())).ToList();
                months.Add(new MonthBucket(yearGroup.Key, monthGroup.Key, monthGroup.Count(), days));
            }
            years.Add(new YearBucket(yearGroup.Key, yearGroup.Count(), months));
        }
        return years;
    }
}
