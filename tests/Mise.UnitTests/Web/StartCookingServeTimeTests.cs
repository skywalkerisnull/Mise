using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;
using Mise.Server.Web;
using static Mise.UnitTests.Web.CookSamples;

namespace Mise.UnitTests.Web;

/// <summary>A planned meal's serve time (<c>MealEntry.serve_time</c>): read as HH:mm, shown, and the start sheet's default.</summary>
public class StartCookingServeTimeTests
{
    // Sunday 20 December 2026's dinner, Brisbane, served at the time given.
    private static MealEntry Meal(string serveTime, string date = "2026-12-20")
    {
        var e = new MealEntry
        {
            Id = "e1", RecipeId = Bolognese().Id, Date = date, Slot = MealSlot.Dinner, Servings = 4,
            Kind = MealKind.Recipe, Status = MealEntryStatus.Planned, ServeTime = serveTime,
        };
        e.EatingIds.AddRange(["mum", "dad", "ella", "sam"]);
        return e;
    }

    private static StartCookingChoices Resolve(StartCookingQuery q, MealEntry entry, DateTimeOffset now) =>
        StartCookingModel.Resolve(q, Bolognese(), null, People(), now, Zone, entry);

    [Theory]
    [InlineData("18:00", 18, 0)]
    [InlineData(" 07:05 ", 7, 5)]
    [InlineData("00:00", 0, 0)]
    [InlineData("23:59", 23, 59)]
    public void HH_mm_reads_as_a_time(string text, int hour, int minute)
    {
        Assert.True(ServeTimes.TryParse(text, out var time));
        Assert.Equal(new TimeOnly(hour, minute), time);
    }

    [Theory]
    [InlineData("6pm")]
    [InlineData("24:00")]
    [InlineData("18:60")]
    [InlineData("6:00")]
    [InlineData("18:00:00")]
    public void Anything_else_is_refused(string text) => Assert.False(ServeTimes.TryParse(text, out _));

    [Fact]
    public void Empty_is_not_set()
    {
        Assert.True(ServeTimes.TryParse("", out var time));
        Assert.Null(time);
        Assert.Equal("", ServeTimes.ToText(null));
        Assert.Equal("18:00", ServeTimes.ToText(new TimeOnly(18, 0)));
    }

    [Fact]
    public void The_time_is_said_on_the_meal()
    {
        Assert.Equal("Serve 6:00 pm", MealText.Serve(Meal("18:00")));
        Assert.Equal("7:30 am", MealText.ServeClock(Meal("07:30")));
        Assert.Null(MealText.Serve(Meal("")));
    }

    [Fact]
    public void A_meal_with_a_serve_time_defaults_to_eating_then()
    {
        var c = Resolve(new StartCookingQuery { Entry = "e1" }, Meal("18:00"), At(14, 0));

        Assert.Equal("at", c.When);
        Assert.Equal("18:00", c.Serve);
        Assert.Equal(At(18, 0), c.Request!.ServeTime);
    }

    [Fact]
    public void Even_after_the_evening_cut_off()
    {
        // Past 6:30 pm the sheet otherwise says "Start now".
        var c = Resolve(new StartCookingQuery { Entry = "e1" }, Meal("20:00"), At(19, 0));

        Assert.Equal("at", c.When);
        Assert.Equal("20:00", c.Serve);
        Assert.Equal(At(20, 0), c.Request!.ServeTime);
        Assert.False(c.Request.ServeTomorrow);
    }

    [Fact]
    public void A_meal_on_a_later_day_is_served_that_day()
    {
        var c = Resolve(new StartCookingQuery { Entry = "e1" }, Meal("12:30", date: "2026-12-22"), At(19, 0));

        Assert.Equal("at", c.When);
        Assert.Equal(At(12, 30, day: 22), c.Request!.ServeTime);
    }

    [Fact]
    public void The_address_still_wins()
    {
        var now = Resolve(new StartCookingQuery { Entry = "e1", When = "now" }, Meal("18:00"), At(14, 0));
        Assert.Equal("now", now.When);
        Assert.Null(now.Request!.ServeTime);

        var typed = Resolve(new StartCookingQuery { Entry = "e1", When = "at", Serve = "19:15" }, Meal("18:00"), At(14, 0));
        Assert.Equal("19:15", typed.Serve);
        Assert.Equal(At(19, 15), typed.Request!.ServeTime);
    }

    [Fact]
    public void A_serve_time_already_gone_falls_back_to_the_usual_default()
    {
        var c = Resolve(new StartCookingQuery { Entry = "e1" }, Meal("18:00"), At(19, 0));

        Assert.Equal("now", c.When);
    }

    [Fact]
    public void Without_a_serve_time_nothing_changes()
    {
        var c = Resolve(new StartCookingQuery { Entry = "e1" }, Meal(""), At(19, 0));

        Assert.Equal("now", c.When);
        Assert.Equal("18:30", c.Serve);
    }
}
