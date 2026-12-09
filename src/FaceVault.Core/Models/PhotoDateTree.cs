namespace FaceVault.Core.Models;

public sealed record DayBucket(DateTime Date, int Count);
public sealed record MonthBucket(int Year, int Month, int Count, IReadOnlyList<DayBucket> Days);
public sealed record YearBucket(int Year, int Count, IReadOnlyList<MonthBucket> Months);

/// <summary>Header granularity for the continuous "browse by date" view.</summary>
public enum DateGranularity { Day, Month }

/// <summary>One section of the continuous date scroll: a header label (e.g. "March 2, 2026" or "March 2026") and the
/// photo ids that fall under it, newest first.</summary>
public sealed record DatePhotoGroup(string Header, IReadOnlyList<string> PhotoIds);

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

    /// <summary>One flat, newest-first list of (header, photo ids) sections for a continuous scroll — the "like other
    /// gallery apps" view: no separate screens, just section labels as you scroll. <paramref name="photos"/> must
    /// already be ordered newest first; each is grouped with its neighbours sharing the same day/month.</summary>
    public static IReadOnlyList<DatePhotoGroup> BuildContinuous(IEnumerable<(string PhotoId, DateTime Date)> photos, DateGranularity granularity)
    {
        var groups = new List<(string Key, string Header, List<string> Ids)>();
        foreach (var (id, date) in photos)
        {
            var key = granularity == DateGranularity.Day ? date.ToString("yyyy-MM-dd") : date.ToString("yyyy-MM");
            if (groups.Count == 0 || groups[^1].Key != key)
            {
                var header = granularity == DateGranularity.Day ? date.ToString("MMMM d, yyyy") : date.ToString("MMMM yyyy");
                groups.Add((key, header, []));
            }
            groups[^1].Ids.Add(id);
        }
        return groups.Select(g => new DatePhotoGroup(g.Header, g.Ids)).ToList();
    }
}
