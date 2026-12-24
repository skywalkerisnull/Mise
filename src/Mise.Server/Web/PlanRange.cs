using Mise.Server.Plans;

namespace Mise.Server.Web;

/// <summary>Which days the plan opens on: days that move along with today, or this week (Saturday to Friday).</summary>
public enum PlanRange
{
    Rolling,
    Week,
    Fortnight,
}

/// <summary>The plan's ranges, and which one to show. Each device remembers its own, like the theme. Pure.</summary>
public static class PlanRanges
{
    /// <summary>The cookie that remembers the range, like <c>mise-theme</c>.</summary>
    public const string CookieName = "mise-plan-range";

    /// <summary>However the plan is shown, at most this many days before today are on it.</summary>
    public const int PastDays = 2;

    public static readonly IReadOnlyList<(PlanRange Range, string Name, string Text)> All =
        [(PlanRange.Rolling, "rolling", "Rolling week"), (PlanRange.Week, "week", "This week"), (PlanRange.Fortnight, "fortnight", "Two weeks")];

    public static string Name(PlanRange range) => All.First(r => r.Range == range).Name;

    /// <summary>The range named in the form or the cookie, else a rolling week, which every device starts on.</summary>
    public static PlanRange Parse(string? text) => All.Where(r => r.Name == text).Select(r => r.Range).FirstOrDefault(PlanRange.Rolling);

    public static PlanRange FromRequest(HttpRequest request) => Parse(request.Cookies[CookieName]);

    /// <summary>The first and last day shown: seven days in a rolling week, fourteen in two, today's own week otherwise.</summary>
    public static (DateOnly From, DateOnly To) Window(PlanRange range, DateOnly today)
    {
        var from = today.AddDays(-PastDays);
        var start = Weeks.StartOf(today);
        return range switch
        {
            PlanRange.Rolling => (from, from.AddDays(6)),
            PlanRange.Fortnight => (from, from.AddDays(13)),
            _ => (from > start ? from : start, start.AddDays(6)),
        };
    }

    /// <summary>The Saturdays of the weeks <paramref name="range"/> reaches into.</summary>
    public static IReadOnlyList<DateOnly> WeeksOf(PlanRange range, DateOnly today)
    {
        var (from, to) = Window(range, today);
        var weeks = new List<DateOnly>();
        for (var week = Weeks.StartOf(from); week <= to; week = week.AddDays(7)) weeks.Add(week);
        return weeks;
    }
}
