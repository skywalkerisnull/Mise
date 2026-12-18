using Mise.Contracts.Cooking.V1;
using Mise.Server.Web;

namespace Mise.UnitTests.Web;

/// <summary>The Cook tab's "Cooking now" copy (m-cook).</summary>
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
}
