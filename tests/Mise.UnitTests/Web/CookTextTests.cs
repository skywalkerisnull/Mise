using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Plans.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Web;
using static Mise.UnitTests.Web.CookSamples;

namespace Mise.UnitTests.Web;

/// <summary>The Cook tab's "Cooking now" copy (m-cook) and cook mode's (m-cook-step, m-cook-all, m-cook-timer-done, d-cook),
/// on the flow-cook-together session with Mum signed in.</summary>
public class CookTextTests
{
    [Fact]
    public void Join_names_the_others_cooking()
    {
        Assert.Equal("Join Dad", CookText.JoinLabel(["Dad"]));
        Assert.Equal("Join Dad and Ella", CookText.JoinLabel(["Dad", "Ella"]));
        Assert.Equal("Join Dad, Ella and Sam", CookText.JoinLabel(["Dad", "Ella", "Sam"]));
        Assert.Equal("Join in", CookText.JoinLabel([]));
    }

    [Fact]
    public void Start_by_names_the_first_thing_to_do_and_its_time()
    {
        var now = At(13, 0);
        Assert.Equal("Start by 2:01 pm · Out of the fridge",
            CookText.StartBy(new TimelineRow("2:01 pm", "Out of the fridge", "Bench 60 min, covered", At(14, 1), 60), now));
        // A recipe's plain "Start" row names its first step.
        Assert.Equal("Start by 4:30 pm · Brown the mince.",
            CookText.StartBy(new TimelineRow("4:30 pm", "Start", "Brown the mince.", At(16, 30), 0), now));
        Assert.Equal("Should have started at 12:30 pm",
            CookText.StartBy(new TimelineRow("12:30 pm", "Out of the fridge", "", At(12, 30), 60), now));
        Assert.Equal("Serve 6:00 pm · set the weight to see when to start", CookText.WeighToStart("6:00 pm"));
    }

    [Fact]
    public void Started_says_who_and_what_it_serves()
    {
        Assert.Equal("Started by Dad · serves 5 + 4 to freeze", CookText.Started("Dad", 5, 4));
        Assert.Equal("Started by Dad · serves 5", CookText.Started("Dad", 5, 0));
        Assert.Equal("Live · 2 cooking", CookText.Live(2));
    }

    [Fact]
    public void The_step_it_is_on_is_the_first_not_done()
    {
        var session = new CookSession { Plan = new CookPlan() };
        for (var n = 1; n <= 9; n++) session.Plan.Steps.Add(new CookStep { Number = n, DoneByPersonId = n <= 3 ? "mum" : "" });
        Assert.Equal("Step 4 of 9", CookText.StepOf(session));

        foreach (var step in session.Plan.Steps) step.DoneByPersonId = "mum";
        Assert.Equal("Step 9 of 9", CookText.StepOf(session));
        Assert.Equal("No steps", CookText.StepOf(new CookSession { Plan = new CookPlan() }));
    }

    private static CookStep Step(CookSession s, int n) => s.Plan.Steps[n - 1];

    [Theory]
    [InlineData(4, "Dad is on this")]
    [InlineData(8, "Ella is on this")]
    [InlineData(5, "")]
    [InlineData(1, "")]
    public void Claim_says_who_is_on_a_step(int n, string expected) =>
        Assert.Equal(expected, CookText.Claim(Step(FlowSession(), n), FlowPeople(), "mum"));

    [Fact]
    public void Claim_and_done_say_you_for_me()
    {
        var session = FlowSession();
        Step(session, 5).ClaimedByPersonId = "mum";
        Assert.Equal("You're on this", CookText.Claim(Step(session, 5), FlowPeople(), "mum"));
        Assert.Equal("Done by you", CookText.DoneBy(Step(session, 1), FlowPeople(), "mum"));
    }

    [Theory]
    [InlineData(1, "Done by Mum")]
    [InlineData(2, "Done by Ella")]
    [InlineData(4, "")]
    public void Done_by_names_who_did_it(int n, string expected) =>
        Assert.Equal(expected, CookText.DoneBy(Step(FlowSession(), n), FlowPeople(), "dad"));

    [Theory]
    [InlineData(4, 9, "Step 4 of 9")]
    [InlineData(1, 1, "Step 1 of 1")]
    public void Step_count(int n, int total, string expected) => Assert.Equal(expected, CookText.StepCount(n, total));

    [Fact]
    public void Progress_label_reads_the_bar()
    {
        Assert.Equal("Steps 1 to 3 done, step 4 in progress, step 8 claimed by Ella", CookText.ProgressLabel(FlowSession(), FlowPeople(), 4, "mum"));
        Assert.Equal("Steps 1 to 5 done, step 6 in progress, step 8 claimed by Ella", CookText.ProgressLabel(AlarmSession(), FlowPeople(), 6, "mum"));
        var all = FlowSession();
        foreach (var step in all.Plan.Steps) { step.DoneByPersonId = "mum"; step.ClaimedByPersonId = ""; }
        Assert.Equal("All 9 steps done", CookText.ProgressLabel(all, FlowPeople(), 9, "mum"));
    }

    [Fact]
    public void Live_label_counts_and_names_the_cooks()
    {
        var (text, aria) = CookText.LiveLabel(CookText.Cooks(FlowSession(), FlowPeople()));
        Assert.Equal("Live · 3 cooking", text);
        Assert.Equal("Live · 3 cooking: Mum, Dad, Ella cooking", aria);
    }

    [Fact]
    public void Started_by_and_portions()
    {
        Assert.Equal("Started by Dad · serves 5 + 4 to freeze", CookText.StartedBy(FlowSession(), FlowPeople()));
        Assert.Equal("×2.25 · 9 portions (5 + 4 to freeze)", CookText.Portions(FlowSession()));
        Assert.Equal("Spaghetti bolognese · 3 of 9 done", CookText.DoneCount(FlowSession()));
    }

    [Theory]
    [InlineData("Add the mince and cook until browned, breaking it up.", "Add the mince")]
    [InlineData("Simmer, lid ajar, stirring now and then.", "Simmer")]
    [InlineData("Crush the garlic.", "Crush the garlic")]
    [InlineData("Stir in tomato paste, passata and stock.", "Stir in tomato paste")]
    [InlineData("Bring a very large saucepan of well salted water to the boil", "Bring a very large saucepan of…")]
    [InlineData("", "")]
    public void Clause_is_the_first_part_of_a_step(string text, string expected) => Assert.Equal(expected, CookText.Clause(text));

    [Fact]
    public void Timer_label_names_its_step_or_its_owner()
    {
        var session = FlowSession();
        var step = new CookTimer { Id = "t4", StepNumber = 4, StartedByPersonId = "dad" };
        Assert.Equal("Step 4 · Add the mince", CookText.TimerLabel(step, session.Plan, FlowPeople(), "mum"));
        var free = new CookTimer { Id = "f", Label = "Pasta water to the boil", StartedByPersonId = "ella" };
        Assert.Equal("Pasta water to the boil · Ella", CookText.TimerLabel(free, session.Plan, FlowPeople(), "mum"));
        Assert.Equal("Pasta water to the boil", CookText.TimerLabel(free, session.Plan, FlowPeople(), "ella"));
    }

    [Fact]
    public void Alarm_says_what_is_done_and_who_set_it()
    {
        var session = AlarmSession();
        var timer = session.Timers[0];
        Assert.Equal("Simmer done", CookText.AlarmTitle(timer, session.Plan));
        Assert.Equal("Step 6 · set by Dad", CookText.SetBy(timer, FlowPeople(), "mum"));
        Assert.Equal("Step 6 · set by you", CookText.SetBy(timer, FlowPeople(), "dad"));
    }

    [Theory]
    [InlineData(161, "2:41")]
    [InlineData(480, "8:00")]
    [InlineData(2700, "45:00")]
    [InlineData(3900, "1:05:00")]
    [InlineData(0, "0:00")]
    [InlineData(-5, "0:00")]
    public void Countdown(int seconds, string expected) => Assert.Equal(expected, CookText.Countdown(seconds));

    [Theory]
    [InlineData(161, "2 minutes 41 seconds")]
    [InlineData(2700, "45 minutes")]
    [InlineData(3660, "1 hour 1 minute")]
    [InlineData(1, "1 second")]
    public void Spoken_time(int seconds, string expected) => Assert.Equal(expected, CookText.Spoken(seconds));

    [Fact]
    public void Ticked_count() => Assert.Equal("5 of 11 ticked", CookText.TickedCount(FlowSession()));

    [Fact]
    public void Scaled_amounts_read_as_a_cook_would()
    {
        var plan = FlowSession().Plan;
        Assert.Equal("1.1 kg beef mince", CookText.IngredientLine(plan.Ingredients[0]));
        Assert.Equal("4½ tbsp olive oil", CookText.IngredientLine(plan.Ingredients[5]));
        Assert.Equal("1.6 kg passata", CookText.IngredientLine(plan.Ingredients[6]));
        Assert.Equal("parmesan, to serve", CookText.IngredientLine(plan.Ingredients[10]));
        Assert.Equal("×2.25 of 500 g", CookText.ScaledFrom(plan.Ingredients[0], plan.Scale));
        Assert.Equal("", CookText.ScaledFrom(plan.Ingredients[10], plan.Scale));
        Assert.Equal("", CookText.ScaledFrom(new Ingredient { Quantity = 2, Unit = "", Name = "eggs" }, 1));
    }

    [Theory]
    [InlineData(4, "Next: stir in tomato paste")]
    [InlineData(1, "Next: crush the garlic")]
    [InlineData(9, "Done")]
    public void Next_label(int n, string expected) => Assert.Equal(expected, CookText.NextLabel(FlowSession().Plan, n));

    [Fact]
    public void Cooks_say_what_they_are_doing()
    {
        var session = FlowSession();
        var people = FlowPeople();
        Assert.Equal("Free · claim a step", CookText.Doing(session, people[0]));
        Assert.Equal("Step 4 · add the mince", CookText.Doing(session, people[1]));
        Assert.Equal("Step 8 · grate the parmesan", CookText.Doing(session, people[2]));
    }

    [Theory]
    [InlineData(MealSlot.Breakfast, "Breakfast's ready")]
    [InlineData(MealSlot.Lunch, "Lunch's ready")]
    [InlineData(MealSlot.Dinner, "Dinner's ready")]
    [InlineData(MealSlot.Unspecified, "Ready to eat")]
    public void Ready_heading_follows_the_slot(MealSlot slot, string expected) => Assert.Equal(expected, CookText.ReadyHeading(slot));

    [Fact]
    public void Ready_heading_without_a_meal_is_ready_to_eat() => Assert.Equal("Ready to eat", CookText.ReadyHeading(null));

    [Fact]
    public void Finished_line_says_who_did_what_and_what_it_makes()
    {
        var people = FlowPeople();
        Assert.Equal("All 9 steps done by Mum, Dad and Ella. 5 to eat, 4 portions to freeze.", CookText.FinishedLine(AllDoneSession(), people));

        var some = FlowSession();
        Assert.Equal("3 of 9 steps done by Mum and Ella. 5 to eat, 4 portions to freeze.", CookText.FinishedLine(some, people));

        var noExtra = AllDoneSession();
        noExtra.ExtraToFreeze = 0;
        Assert.Equal("All 9 steps done by Mum, Dad and Ella. 5 to eat.", CookText.FinishedLine(noExtra, people));

        var one = FlowSession();
        one.ExtraToFreeze = 1;
        foreach (var s in one.Plan.Steps) { s.DoneByPersonId = ""; s.ClaimedByPersonId = ""; }
        Assert.Equal("0 of 9 steps done. 5 to eat, 1 portion to freeze.", CookText.FinishedLine(one, people));
    }
}
