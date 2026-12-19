using Google.Protobuf.WellKnownTypes;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Household.V1;
using Mise.Server.Web;

namespace Mise.UnitTests.Web;

public class KitchenTimersModelTests
{
    private static readonly DateTimeOffset Now = new(2032, 1, 3, 7, 30, 0, TimeSpan.Zero); // 6:30 pm in Sydney (AEDT)
    private static readonly TimeZoneInfo Sydney = TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");

    private static KitchenTimer Running(string label, int secondsLeft, string session = "") => new()
    {
        Id = Guid.NewGuid().ToString(), Label = label, State = KitchenTimerState.Running, DurationSeconds = 600,
        EndsAt = Timestamp.FromDateTimeOffset(Now.AddSeconds(secondsLeft)), CookSessionId = session,
    };

    private static KitchenTimer Paused(string label, int left) => new()
    {
        Id = Guid.NewGuid().ToString(), Label = label, State = KitchenTimerState.Paused, DurationSeconds = 600, PausedRemainingSeconds = left,
    };

    private static KitchenTimersModel Model(params KitchenTimer[] timers) => new(timers, Now, Sydney, 1);

    [Fact]
    public void A_running_timer_shows_what_is_left_and_when_it_ends()
    {
        var pasta = Running("Pasta", 600);
        var model = Model(pasta);

        Assert.Equal(KitchenTimerState.Running, model.StateOf(pasta));
        Assert.Equal(600, model.SecondsLeft(pasta));
        Assert.Equal("Ends 6:40 pm", model.When(pasta));
        Assert.Equal(Now.AddMinutes(10).ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture), KitchenTimersModel.EndAttribute(pasta));
        Assert.Equal(Now.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture), model.NowAttribute);
    }

    [Fact]
    public void A_timer_that_ran_out_since_the_api_read_it_renders_as_done()
    {
        var eggs = Running("Eggs", -2);
        var model = Model(eggs);

        Assert.Equal(KitchenTimerState.Done, model.StateOf(eggs));
        Assert.Equal(0, model.SecondsLeft(eggs));
        Assert.Equal([eggs], model.Alarms);
        Assert.Empty(model.Counting);
        Assert.Equal("done", model.DataState(eggs));
        Assert.Equal("Ended 6:29 pm", model.When(eggs));
    }

    [Fact]
    public void Counting_timers_are_soonest_first_then_paused_least_left_first()
    {
        var rice = Running("Rice", 900);
        var eggs = Running("Eggs", 300);
        var peas = Paused("Peas", 600);
        var bread = Paused("Bread", 120);

        Assert.Equal(["Eggs", "Rice", "Bread", "Peas"], Model(rice, peas, eggs, bread).Counting.Select(t => t.Label));
    }

    [Fact]
    public void A_cook_screen_shows_its_sessions_timers_and_the_standalone_ones()
    {
        var mine = Running("Pasta", 60, "s1");
        var other = Running("Rice", 60, "s2");
        var kitchen = Running("Kettle", 60);

        Assert.Equal(["Pasta", "Kettle"], KitchenTimersModel.ForSession([mine, other, kitchen], "s1").Select(t => t.Label));
    }

    [Fact]
    public void Set_by_names_who_made_it()
    {
        var people = new[] { new Person { Id = "p1", Name = "Dad" }, new Person { Id = "p2", Name = "Ella" } };
        var model = Model() with { People = people, MeId = "p2" };

        Assert.Equal("Set by Dad", model.SetBy(new KitchenTimer { CreatedByPersonId = "p1" }));
        Assert.Equal("Set by you", model.SetBy(new KitchenTimer { CreatedByPersonId = "p2" }));
        Assert.Equal("", model.SetBy(new KitchenTimer { CreatedByPersonId = "gone" }));
    }

    [Fact]
    public void Forms_answer_into_cook_live_in_a_session_and_the_timers_area_on_the_cook_tab()
    {
        Assert.Equal("#kitchen-timers", Model().Target);
        Assert.Equal("#cook-live", (Model() with { SessionId = "s1" }).Target);
    }

    [Fact]
    public void A_step_with_a_duration_offers_its_clause_and_minutes()
    {
        var step = new CookStep { Number = 7, Text = "Cook the spaghetti, stirring now and then.", Minutes = 10 };

        Assert.Equal(new TimerSuggestion(7, "Cook the spaghetti", 600), KitchenTimersModel.Suggest(step));
        Assert.Equal(0, KitchenTimersModel.Suggest(new CookStep { Number = 1, Text = "Chop the onion." })!.Seconds);
        Assert.Null(KitchenTimersModel.Suggest(null));
    }

    [Theory]
    [InlineData("10", 600)]
    [InlineData(" 10:00 ", 600)]
    [InlineData("2:30", 150)]
    [InlineData("0:01", 1)]
    [InlineData("1:05:00", 3900)]
    [InlineData("90", 5400)]
    public void A_typed_time_is_minutes_or_minutes_and_seconds(string text, int seconds) =>
        Assert.Equal(seconds, KitchenTimerInput.ParseTime(text));

    [Theory]
    [InlineData("")]
    [InlineData("ten")]
    [InlineData("1:75")]
    [InlineData("1::00")]
    [InlineData("-5")]
    [InlineData("1:2:3:4")]
    public void Anything_else_is_not_a_time(string text) => Assert.Null(KitchenTimerInput.ParseTime(text));

    private static Func<string, string?> Form(params (string Key, string Value)[] fields) =>
        key => fields.FirstOrDefault(f => f.Key == key).Value;

    [Fact]
    public void The_form_takes_a_step_offer_then_a_preset_then_a_typed_time_then_the_minutes()
    {
        Assert.Equal(("Cook the spaghetti", 600, (string?)null),
            KitchenTimerInput.Read(Form(("use", "step"), ("step_label", "Cook the spaghetti"), ("step_seconds", "600"), ("label", "x"), ("preset", "60"))));
        Assert.Equal(("Pasta", 480, (string?)null), KitchenTimerInput.Read(Form(("label", " Pasta "), ("preset", "480"), ("time", "2:00"), ("minutes", "3"))));
        Assert.Equal(("Pasta", 120, (string?)null), KitchenTimerInput.Read(Form(("label", "Pasta"), ("time", "2:00"), ("minutes", "3"))));
        Assert.Equal(("Pasta", 180, (string?)null), KitchenTimerInput.Read(Form(("label", "Pasta"), ("time", " "), ("minutes", "3"))));
    }

    [Fact]
    public void A_time_that_cannot_be_read_says_so()
    {
        Assert.NotNull(KitchenTimerInput.Read(Form(("label", "Pasta"), ("time", "soon"))).Error);
        Assert.NotNull(KitchenTimerInput.Read(Form(("label", "Pasta"))).Error);
    }
}
