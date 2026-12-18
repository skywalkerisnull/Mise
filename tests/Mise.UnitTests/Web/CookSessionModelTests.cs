using Mise.Contracts.Cooking.V1;
using Mise.Server.Web;
using static Mise.UnitTests.Web.CookSamples;

namespace Mise.UnitTests.Web;

/// <summary>Which step cook mode opens on, who may complete it, the alarms and the addresses (Call 4).</summary>
public class CookSessionModelTests
{
    private static CookSessionModel Model(CookSession session, CookView view = CookView.Step, int? step = null) =>
        CookSessionModel.Create(session, FlowPeople(), view, step, FlowNow, Zone);

    [Fact]
    public void Opens_on_my_claimed_step()
    {
        Assert.Equal(4, CookSessionModel.CurrentStep(FlowSession(), "dad", null));
        Assert.Equal(8, CookSessionModel.CurrentStep(FlowSession(), "ella", null));
    }

    [Fact]
    public void Else_the_first_step_not_done()
    {
        Assert.Equal(4, CookSessionModel.CurrentStep(FlowSession(), "mum", null));
        var all = FlowSession();
        foreach (var step in all.Plan.Steps) { step.DoneByPersonId = "mum"; step.ClaimedByPersonId = ""; }
        Assert.Equal(9, CookSessionModel.CurrentStep(all, "mum", null));
        Assert.Equal(0, CookSessionModel.CurrentStep(new CookSession { Plan = new CookPlan() }, "mum", null));
    }

    [Fact]
    public void An_asked_step_wins_if_it_exists()
    {
        Assert.Equal(2, CookSessionModel.CurrentStep(FlowSession(), "dad", 2));
        Assert.Equal(4, CookSessionModel.CurrentStep(FlowSession(), "dad", 12));
        Assert.Equal(4, CookSessionModel.CurrentStep(FlowSession(), "dad", 0));
        Assert.Equal(7, Model(FlowSession(), step: 7).Step);
    }

    [Fact]
    public void I_can_complete_free_or_my_steps_only()
    {
        var mum = Model(FlowSession());
        Assert.False(mum.CanComplete(4));
        Assert.False(mum.CanComplete(1));
        Assert.True(mum.CanComplete(5));
        Assert.False(mum.CanComplete(8));

        var dad = CookSessionModel.Create(FlowSession(), FlowPeople().Select(p => { var c = p.Clone(); c.IsMe = c.Id == "dad"; return c; }).ToList(),
            CookView.Step, null, FlowNow, Zone);
        Assert.True(dad.CanComplete(4));
    }

    [Fact]
    public void Done_timers_are_alarms()
    {
        Assert.Empty(Model(FlowSession()).Alarms);
        Assert.Equal(["t6"], Model(AlarmSession()).Alarms.Select(t => t.Id));

        // Running past its end at render time counts as done too.
        var late = FlowSession();
        late.Timers[0].EndTime = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(FlowNow.AddSeconds(-1));
        Assert.Equal(["t3"], Model(late).Alarms.Select(t => t.Id));
    }

    [Fact]
    public void Back_keeps_the_view_and_step()
    {
        Assert.Equal("/cook/sessions/s1?step=4", Model(FlowSession()).BackUrl);
        Assert.Equal("/cook/sessions/s1/steps?step=4", Model(FlowSession(), CookView.Steps).BackUrl);
        Assert.Equal("/cook/sessions/s1/ingredients?step=6", Model(FlowSession(), CookView.Ingredients, 6).BackUrl);
        Assert.Equal("/cook/sessions/s1/_live?view=steps&step=4", Model(FlowSession(), CookView.Steps).LiveUrl);
        Assert.Equal("/cook/sessions/s1?step=5", Model(FlowSession()).NextUrl);
        Assert.Equal("/cook/sessions/s1/finish", Model(FlowSession(), step: 9).NextUrl);
    }

    [Theory]
    [InlineData("/cook/sessions/s1/steps?step=4", "/cook/sessions/s1/steps?step=4", CookView.Steps, 4)]
    [InlineData("/cook/sessions/s1?step=2", "/cook/sessions/s1?step=2", CookView.Step, 2)]
    [InlineData("/cook/sessions/s1/ingredients", "/cook/sessions/s1/ingredients", CookView.Ingredients, null)]
    [InlineData("/cook/sessions/s1", "/cook/sessions/s1", CookView.Step, null)]
    [InlineData("https://evil.example/cook/sessions/s1", "/cook/sessions/s1", CookView.Step, null)]
    [InlineData("//evil.example", "/cook/sessions/s1", CookView.Step, null)]
    [InlineData("/cook/sessions/s10", "/cook/sessions/s1", CookView.Step, null)]
    [InlineData("/cook/sessions/s1/../../plan", "/cook/sessions/s1", CookView.Step, null)]
    [InlineData(null, "/cook/sessions/s1", CookView.Step, null)]
    public void Back_must_stay_in_the_session(string? back, string url, CookView view, int? step)
    {
        var parsed = CookSessionModel.ParseBack("s1", back);
        Assert.Equal(url, parsed.Url);
        Assert.Equal(view, parsed.View);
        Assert.Equal(step, parsed.Step);
    }
}
