using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Application.Projects;

/// <summary>
/// A Log's summary line (owner decision "Log summary"): the latest result and the best one, and
/// nothing else (no trend, delta or streak). Entries without a result count for neither; with
/// no results at all both are null.
/// </summary>
/// <param name="Latest">The result of the newest entry that has one: latest date, then latest logged.</param>
/// <param name="Best">The highest result, or the lowest when lower is better.</param>
public sealed record LogSummary(double? Latest, double? Best)
{
    public static LogSummary For(IEnumerable<LogEntry> entries, bool higherIsBetter)
    {
        var scored = entries.Where(entry => entry.Result is not null).ToList();
        if (scored.Count == 0)
        {
            return new LogSummary(null, null);
        }

        var latest = scored.OrderByDescending(entry => entry.LoggedOn).ThenByDescending(entry => entry.CreatedAt).First();
        var results = scored.Select(entry => entry.Result.GetValueOrDefault()).ToList();
        return new LogSummary(latest.Result, higherIsBetter ? results.Max() : results.Min());
    }
}
