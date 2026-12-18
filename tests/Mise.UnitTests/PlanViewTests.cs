using Mise.Server.Web;

namespace Mise.UnitTests;

public class PlanViewTests
{
    [Theory]
    [InlineData("2026-12-19", "Sat 19 – Fri 25 December")]
    [InlineData("2026-12-26", "Sat 26 December – Fri 1 January")]
    [InlineData("2027-01-30", "Sat 30 January – Fri 5 February")]
    public void WeekRange_reads_as_one_line(string weekStart, string expected)
    {
        Assert.Equal(expected, PlanView.WeekRange(DateOnly.Parse(weekStart, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("2026-08-14", "4 months old")]
    [InlineData("2026-09-16", "3 months old")]
    [InlineData("2025-11-01", "13 months old")]
    [InlineData("2026-11-18", "1 month old")]
    public void Age_counts_whole_months(string frozenOn, string expected)
    {
        var today = new DateOnly(2026, 12, 18);
        Assert.Equal(expected, PlanView.Age(DateOnly.Parse(frozenOn, System.Globalization.CultureInfo.InvariantCulture), today));
    }

    [Theory]
    [InlineData("2026-10-03", "Frozen 3 October")]
    [InlineData("2025-10-03", "Frozen 3 October 2025")]
    [InlineData("not a date", "Frozen not a date")]
    public void Frozen_drops_the_year_when_it_is_this_year(string frozenOn, string expected)
    {
        Assert.Equal(expected, PlanView.Frozen(frozenOn, new DateOnly(2026, 12, 18)));
    }
}
