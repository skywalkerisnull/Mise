using Mise.Contracts.Plans.V1;
using Mise.Server.Web;
using Mise.Server.Web.Components.Ui;
using static Mise.UnitTests.Web.PlanSamples;

namespace Mise.UnitTests.Web;

public class MoveTextTests
{
    private static readonly DateOnly Monday = new(2026, 12, 21);
    private static readonly DateOnly Sunday = new(2026, 12, 20);

    private static IReadOnlyList<DayPlan> Days() => PlanView.Build(Week(), null, Monday, true, [], null).Days;

    private static MealEntry Get(string id) => Week().Entries.Single(e => e.Id == id);

    [Fact]
    public void Nights_start_after_the_meal_or_today_and_say_what_is_there()
    {
        var nights = MoveText.Nights(Days(), Sunday, Monday, MealSlot.Dinner);

        Assert.Equal(
            [
                (new DateOnly(2026, 12, 21), "Tonight"), (new DateOnly(2026, 12, 22), "Swap"), (new DateOnly(2026, 12, 23), "Swap"),
                (new DateOnly(2026, 12, 24), "Vote"), (new DateOnly(2026, 12, 25), "Free"), (new DateOnly(2026, 12, 26), "Free"),
                (new DateOnly(2026, 12, 27), "Free"),
            ],
            nights.Select(n => (n.Date, n.State)));

        // A meal later than today: its nights start the day after it.
        var fromTuesday = MoveText.Nights(Days(), new DateOnly(2026, 12, 22), Monday, MealSlot.Dinner);
        Assert.Equal(new DateOnly(2026, 12, 23), fromTuesday[0].Date);
        Assert.Equal(7, fromTuesday.Count);

        // A meal's own leftovers don't make their night a swap.
        var today = MoveText.Nights(Days(), Sunday, Sunday, MealSlot.Dinner, movingId: "roast");
        Assert.Equal((new DateOnly(2026, 12, 21), "Free"), (today[0].Date, today[0].State));
        Assert.Equal("Swap", MoveText.Nights(Days(), Sunday, Sunday, MealSlot.Dinner)[0].State);

        // Breakfast has nothing planned all week.
        Assert.All(MoveText.Nights(Days(), Sunday, Monday, MealSlot.Breakfast).Skip(1), n => Assert.Equal("Free", n.State));
    }

    [Fact]
    public void Titles_and_buttons_use_the_short_name()
    {
        var roast = Get("roast");
        Assert.Equal("Sunday's roast didn't happen", MoveText.Title(roast));
        Assert.Equal("Move roast to Thursday 24", MoveText.MoveButton(roast, new DateOnly(2026, 12, 24), null));
        Assert.Equal("Swap roast and bolognese", MoveText.MoveButton(roast, new DateOnly(2026, 12, 22), Get("bolognese")));

        Assert.Equal("Saturday's Rosso's Pizza didn't happen", MoveText.Title(Get("pizza")));
        Assert.Equal("Wednesday's Beef and barley soup didn't happen", MoveText.Title(Get("soup")));
        Assert.Equal("roast", MoveText.Short(roast));
    }

    [Fact]
    public void Consequences_cover_leftovers_freshness_shopping_and_votes()
    {
        var roast = Get("roast");
        var rolls = Get("rolls");
        var thursday = new DateOnly(2026, 12, 24);

        var lines = MoveText.Consequences(roast, thursday, [rolls], weekShopped: true, closesVote: true);
        Assert.Equal(
            [
                (AlertTone.Info, "Monday's Leftovers: Rolled rib eye roast depend on this meal. They'll move to Friday 25 too."),
                (AlertTone.Warn, "That's 4 days later. It was bought for Sunday: check the use-by dates, or freeze it today."),
                (AlertTone.Info, "Already on this week's shopping. It won't be bought again."),
                (AlertTone.Info, "Thursday's vote closes."),
            ],
            lines);

        // Three days later is still fresh. Not shopped, into next week: it follows to that week's list.
        var nextWeek = MoveText.Consequences(Get("bolognese"), new DateOnly(2026, 12, 25), [], weekShopped: false, closesVote: false);
        Assert.Empty(nextWeek);
        var friday = Get("bolognese");
        friday.Date = "2026-12-25";
        Assert.Equal([(AlertTone.Info, "It moves to that week's shopping list.")],
            MoveText.Consequences(friday, new DateOnly(2026, 12, 28), [], weekShopped: false, closesVote: false));

        // Not shopped, same week: nothing to say.
        Assert.Empty(MoveText.Consequences(roast, new DateOnly(2026, 12, 22), [], weekShopped: false, closesVote: false));

        // A freezer meal or takeaway isn't bought: no freshness or shopping lines.
        Assert.Empty(MoveText.Consequences(Get("soup"), new DateOnly(2027, 1, 2), [], weekShopped: true, closesVote: false));
    }
}
