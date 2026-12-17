using Mise.Server.Plans;

namespace Mise.UnitTests;

public class FreezerTests
{
    [Theory]
    [InlineData("2026-09-17", false)] // exactly three months: still fine
    [InlineData("2026-09-16", true)]
    [InlineData("2026-12-18", false)]
    public void Batches_frozen_over_three_months_ago_are_stale(string frozenOn, bool stale)
    {
        Weeks.TryParse(frozenOn, out var date);
        Assert.Equal(stale, FreezerGrpcService.IsStale(date, new DateOnly(2026, 12, 17)));
    }
}
