using Mise.Server.Web;

namespace Mise.UnitTests.Web;

public class MealTextTests
{
    [Theory]
    [InlineData(0, "Not ordered yet")]
    [InlineData(1, "Ordered once")]
    [InlineData(2, "Ordered twice")]
    [InlineData(6, "Ordered 6 times")]
    public void Ordered_counts(int n, string text) => Assert.Equal(text, MealText.Ordered(n));
}
