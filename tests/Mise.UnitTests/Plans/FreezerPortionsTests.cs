using Mise.Server.Plans;

namespace Mise.UnitTests.Plans;

public class FreezerPortionsTests
{
    [Fact]
    public void Fewer_eaters_put_portions_back() => Assert.Equal(2, FreezerPortions.Adjust(taken: 4, target: 2, inBatch: 0));

    [Fact]
    public void More_eaters_take_what_is_left()
    {
        Assert.Equal(3, FreezerPortions.Adjust(taken: 2, target: 4, inBatch: 1));
        Assert.Equal(4, FreezerPortions.Adjust(taken: 2, target: 4, inBatch: 5));
    }

    [Fact]
    public void Nobody_eating_takes_nothing() => Assert.Equal(0, FreezerPortions.Adjust(taken: 3, target: 0, inBatch: 0));

    [Fact]
    public void An_empty_batch_takes_nothing_more() => Assert.Equal(2, FreezerPortions.Adjust(taken: 2, target: 4, inBatch: 0));

    [Fact]
    public void It_never_goes_below_nothing()
    {
        Assert.Equal(0, FreezerPortions.Adjust(taken: 2, target: -1, inBatch: 0));
        Assert.Equal(2, FreezerPortions.Adjust(taken: 2, target: 4, inBatch: -3));
    }
}
