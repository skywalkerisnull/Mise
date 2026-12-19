using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;
using Mise.Server.Web;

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

    [Theory]
    [InlineData(6, 2, "3 containers of 2")]
    [InlineData(5, 2, "2 containers of 2 + 1 portion")] // one has been started
    [InlineData(6, 4, "1 container of 4 + 2 portions")]
    [InlineData(1, 2, null)] // less than a container left
    [InlineData(0, 2, null)]
    [InlineData(6, 0, null)] // not recorded
    public void Portions_left_are_counted_in_containers(int portions, int each, string? expected) =>
        Assert.Equal(expected, PlanView.Containers(new FreezerBatch { Portions = portions, PortionsPerContainer = each }));

    [Theory]
    [InlineData(3, 2, 6)]
    [InlineData(0, 4, 0)]
    [InlineData(-2, -3, 0)]
    [InlineData(int.MaxValue, int.MaxValue, 101)] // refused by the API, never wrapped round
    public void Containers_times_portions_is_the_total(int containers, int each, int total) =>
        Assert.Equal(total, PlanView.TotalPortions(containers, each));
}
