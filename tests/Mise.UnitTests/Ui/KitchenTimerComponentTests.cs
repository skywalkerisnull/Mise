using AngleSharp.Dom;
using Google.Protobuf.WellKnownTypes;
using Mise.Contracts.Cooking.V1;
using Mise.Server.Web;
using Mise.Server.Web.Components.Cooking.Session;
using Mise.Server.Web.Components.Cooking.Timers;
using static Mise.UnitTests.Web.CookSamples;

namespace Mise.UnitTests.Ui;

/// <summary>Kitchen timers as the pages render them without JavaScript: the time left when rendered, when each ends as a
/// clock time, and every button a plain form post that comes back to where it was.</summary>
public class KitchenTimerComponentTests
{
    private static string Text(IElement e) => string.Join(" ", e.TextContent.Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries));

    private static KitchenTimer Pasta(string session = "") => new()
    {
        Id = "t-pasta", Label = "Pasta", State = KitchenTimerState.Running, DurationSeconds = 600, CookSessionId = session,
        EndsAt = Timestamp.FromDateTimeOffset(FlowNow.AddSeconds(581)), CreatedByPersonId = "dad",
    };

    private static KitchenTimer Rice() => new()
    {
        Id = "t-rice", Label = "Rice", State = KitchenTimerState.Paused, DurationSeconds = 900, PausedRemainingSeconds = 300, CreatedByPersonId = "mum",
    };

    private static KitchenTimer Eggs() => new()
    {
        Id = "t-eggs", Label = "Eggs", State = KitchenTimerState.Running, DurationSeconds = 420,
        EndsAt = Timestamp.FromDateTimeOffset(FlowNow.AddSeconds(-5)), CreatedByPersonId = "ella",
    };

    private static KitchenTimer Other()
    {
        var other = Pasta("other");
        other.Id = "t-other";
        other.Label = "Not ours";
        return other;
    }

    private static KitchenTimersModel CookTab(params KitchenTimer[] timers) =>
        new KitchenTimersModel(timers, FlowNow, Zone, 42) { People = FlowPeople(), MeId = "mum" };

    private static Task<IElement> Panel(KitchenTimersModel model) =>
        UiRenderer.RenderAsync<KitchenTimersPanel>(new Dictionary<string, object?> { ["Model"] = model, ["Id"] = "kitchen-timers", ["Heading"] = true, ["Live"] = true });

    [Fact]
    public async Task The_cook_tab_lists_the_timers_with_their_end_and_the_servers_clock()
    {
        var root = await Panel(CookTab(Rice(), Pasta()));

        var panel = root.QuerySelector("section#kitchen-timers")!;
        Assert.Equal("/cook/timers/_live", panel.GetAttribute("data-live-url"));
        Assert.Equal(FlowNow.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture), panel.GetAttribute("data-kt-now"));
        Assert.Equal("42", panel.GetAttribute("data-kt-stamp"));
        Assert.Equal("Kitchen timers", Text(panel.QuerySelector("h2")!));

        var rows = panel.QuerySelectorAll(".timer.kt-timer");
        Assert.Equal(["t-pasta", "t-rice"], rows.Select(r => r.GetAttribute("data-kt-id")));

        var pasta = rows[0];
        Assert.Contains("timer--running", pasta.ClassList);
        Assert.Equal("running", pasta.GetAttribute("data-kt-state"));
        Assert.Equal(FlowNow.AddSeconds(581).ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture), pasta.GetAttribute("data-kt-end"));
        Assert.Equal("Pasta · Dad", Text(pasta.QuerySelector(".timer__label")!));
        Assert.Equal("9:41", Text(pasta.QuerySelector(".timer__time")!));
        Assert.Equal("Ends 5:39 pm", Text(pasta.QuerySelector(".kt-when")!));
        Assert.Equal("Pasta, 9 minutes 41 seconds left", pasta.GetAttribute("aria-label"));
        Assert.Equal("Pasta, {left} left", pasta.GetAttribute("data-kt-aria"));

        var rice = rows[1];
        Assert.Contains("timer--paused", rice.ClassList);
        Assert.Null(rice.GetAttribute("data-kt-end"));
        Assert.Equal("5:00", Text(rice.QuerySelector(".timer__time")!));
        Assert.Equal("Paused", Text(rice.QuerySelector(".kt-when")!));
    }

    [Fact]
    public async Task Every_button_is_a_form_post_that_comes_back_to_the_cook_tab()
    {
        var root = await Panel(CookTab(Pasta(), Rice()));

        var forms = root.QuerySelectorAll("form");
        Assert.All(forms, f =>
        {
            Assert.Equal("post", f.GetAttribute("method"));
            Assert.Equal(f.GetAttribute("action"), f.GetAttribute("hx-post"));
            Assert.Equal("#kitchen-timers", f.GetAttribute("hx-target"));
            Assert.Equal("/cook", f.QuerySelector("input[name=back]")!.GetAttribute("value"));
            Assert.NotNull(f.QuerySelector("input[name=__RequestVerificationToken]"));
        });
        var actions = forms.Select(f => f.GetAttribute("action")).ToList();
        Assert.Contains("/cook/timers/t-pasta/pause", actions);
        Assert.Contains("/cook/timers/t-pasta/add", actions);
        Assert.Contains("/cook/timers/t-pasta/dismiss", actions);
        Assert.Contains("/cook/timers/t-rice/resume", actions);
        Assert.Contains("/cook/timers", actions);

        Assert.NotNull(root.QuerySelector("button[aria-label='Pause Pasta']"));
        Assert.NotNull(root.QuerySelector("button[aria-label='Resume Rice']"));
        Assert.NotNull(root.QuerySelector("button[aria-label='Add a minute to Pasta']"));
        Assert.NotNull(root.QuerySelector("button[aria-label='Dismiss Pasta']"));
    }

    [Fact]
    public async Task Add_a_timer_offers_presets_a_stepper_and_a_typed_time()
    {
        var root = await Panel(CookTab());

        Assert.Equal("No timers running.", Text(root.QuerySelector("p.muted")!));
        var form = root.QuerySelector("details.kt-add form[action='/cook/timers']")!;
        Assert.Null(form.QuerySelector("input[name=session]"));
        Assert.Equal("40", form.QuerySelector("input#timer-label[name=label]")!.GetAttribute("maxlength"));
        Assert.Contains("Pasta", form.QuerySelectorAll("datalist#timer-names option").Select(o => o.GetAttribute("value")));
        Assert.Equal(["60", "180", "300", "480", "600", "720", "900", "1200"],
            form.QuerySelectorAll("button[name=preset]").Select(b => b.GetAttribute("value")));
        Assert.Equal("1 min", Text(form.QuerySelector("button[name=preset]")!));
        Assert.Equal("10", form.QuerySelector("input#timer-minutes[name=minutes]")!.GetAttribute("value"));
        Assert.NotNull(form.QuerySelector("input#timer-time[name=time]"));
        Assert.Equal("Start timer", Text(form.QuerySelector("button#timer-add")!));
        Assert.Null(form.QuerySelector("button[name=use]"));
    }

    [Fact]
    public async Task A_timer_that_has_run_out_is_an_alarm_with_dismiss_and_one_more_minute()
    {
        var root = await Panel(CookTab(Pasta(), Eggs()));

        var alarm = root.QuerySelector("section.timer.timer--done.kt-alarm[role=alert]")!;
        Assert.Equal("t-eggs", alarm.GetAttribute("data-kt-id"));
        Assert.Equal("done", alarm.GetAttribute("data-kt-state"));
        Assert.Equal("Eggs is done", Text(alarm.QuerySelector("h2")!));
        Assert.Equal("Ended 5:29 pm · Set by Ella", Text(alarm.QuerySelector(".cook-alarm__title .timer__label")!));
        Assert.Equal("7:00", Text(alarm.QuerySelector(".timer__time")!));
        Assert.Equal("/cook/timers/t-eggs/dismiss", alarm.QuerySelector("#kt-dismiss-t-eggs")!.Closest("form")!.GetAttribute("action"));
        Assert.Equal("/cook/timers/t-eggs/add", alarm.QuerySelector("#kt-more-t-eggs")!.Closest("form")!.GetAttribute("action"));
        Assert.Equal("Dismiss Eggs", Text(alarm.QuerySelector("#kt-dismiss-t-eggs")!));
        Assert.Single(root.QuerySelectorAll(".kt-timer"));
    }

    [Fact]
    public async Task Cook_mode_shows_a_strip_in_cook_live_with_the_step_offered()
    {
        var session = FlowSession();
        var model = CookSessionModel.Create(session, FlowPeople(), CookView.Step, 4, FlowNow, Zone);
        var kitchen = KitchenTimersModel.From(new ListKitchenTimersResponse
        {
            Now = Timestamp.FromDateTimeOffset(FlowNow), Stamp = 9, Timers = { Pasta("s1"), Other(), Rice() },
        }, FlowNow, Zone, "s1") with
        { People = FlowPeople(), MeId = "mum", Back = model.BackUrl, Suggestion = new TimerSuggestion(4, "Add the mince", 480) };

        var root = await UiRenderer.RenderAsync<CookLive>(new Dictionary<string, object?> { ["Model"] = model with { Kitchen = kitchen } });

        var strip = root.QuerySelector("#cook-live > section.kt-strip.only-phone")!;
        Assert.Equal("9", strip.GetAttribute("data-kt-stamp"));
        Assert.Equal(["t-pasta", "t-rice"], strip.QuerySelectorAll(".kt-chip").Select(c => c.GetAttribute("data-kt-id")));
        var chip = strip.QuerySelector(".kt-chip")!;
        Assert.Contains("timer--mini", chip.ClassList);
        Assert.Equal("Ends 5:39 pm", Text(chip.QuerySelector(".kt-when")!));

        var form = strip.QuerySelector("form[action='/cook/timers']")!;
        Assert.Equal("#cook-live", form.GetAttribute("hx-target"));
        Assert.Equal("/cook/sessions/s1?step=4", form.QuerySelector("input[name=back]")!.GetAttribute("value"));
        Assert.Equal("s1", form.QuerySelector("input[name=session]")!.GetAttribute("value"));
        Assert.Equal("Time step 4 · 8 min", Text(form.QuerySelector("button#timer-step[name=use][value=step]")!));
        Assert.Equal("Add the mince", form.QuerySelector("input[name=step_label]")!.GetAttribute("value"));
        Assert.Equal("480", form.QuerySelector("input[name=step_seconds]")!.GetAttribute("value"));
        Assert.Equal("8", form.QuerySelector("input#timer-minutes")!.GetAttribute("value"));

        // The desktop's timers column has them too, with its own ids.
        var aside = root.QuerySelector(".cook-board__aside")!;
        Assert.Equal(["t-pasta", "t-rice"], aside.QuerySelectorAll(".kt-timer").Select(c => c.GetAttribute("data-kt-id")));
        Assert.NotNull(aside.QuerySelector("summary#d-add-timer"));
        Assert.NotNull(aside.QuerySelector("input#d-timer-minutes"));
        Assert.NotNull(aside.QuerySelector("button#d-timer-add"));
    }
}
