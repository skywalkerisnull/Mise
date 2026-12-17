using Mise.Server.Recipes;

namespace Mise.UnitTests;

public class QuantityFormatterTests
{
    [Theory]
    [InlineData(1, "1")]
    [InlineData(0.5, "½")]
    [InlineData(1.5, "1½")]
    [InlineData(0.3333, "⅓")]
    [InlineData(2.6667, "2⅔")]
    [InlineData(0.25, "¼")]
    [InlineData(0.999, "1")]
    [InlineData(333.333, "333")]
    [InlineData(1.1, "1.1")]
    public void Formats_like_a_cook_reads(double value, string expected) =>
        Assert.Equal(expected, QuantityFormatter.Format(value));
}
