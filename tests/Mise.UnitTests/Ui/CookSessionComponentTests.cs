using AngleSharp.Dom;
using Mise.Contracts.Cooking.V1;
using Mise.Server.Web;
using Mise.Server.Web.Components.Cooking.Session;
using static Mise.UnitTests.Web.CookSamples;

namespace Mise.UnitTests.Ui;

/// <summary>Cook mode on the flow-cook-together session, as Mum (m-cook-step, m-cook-all, m-cook-timer-done, d-cook).</summary>
public class CookSessionComponentTests
{
    private static Task<IElement> Render(CookSession session, CookView view = CookView.Step, int? step = null, string? error = null) =>
        UiRenderer.RenderAsync<CookLive>(new Dictionary<string, object?>
        {
            ["Model"] = CookSessionModel.Create(session, FlowPeople(), view, step, FlowNow, Zone) with { Error = error },
        });

    private static string Text(IElement e) => string.Join(" ", e.TextContent.Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public async Task The_phone_step_matches_m_cook_step()
    {
        var root = await Render(FlowSession());

        var live = root.QuerySelector("#cook-live.cook-live")!;
        Assert.Equal("s1", live.GetAttribute("data-session"));
        Assert.Equal("7", live.GetAttribute("data-version"));
        Assert.Equal("active", live.GetAttribute("data-state"));
        Assert.Equal("/cook/sessions/s1/_live?view=step&step=4", live.GetAttribute("data-live-url"));

        var phone = root.QuerySelector(".cook-phone.only-phone")!;
        var bars = phone.QuerySelectorAll(".progress span");
        Assert.Equal(["is-done", "is-done", "is-done", "is-current", "", "", "", "is-claimed", ""], bars.Select(b => b.ClassName ?? ""));
        Assert.Equal("Steps 1 to 3 done, step 4 in progress, step 8 claimed by Ella", phone.QuerySelector(".progress")!.GetAttribute("aria-label"));

        var mini = phone.QuerySelector("a.timer.timer--mini.timer--running")!;
        Assert.Equal("/cook/sessions/s1?step=3", mini.GetAttribute("href"));
        Assert.Equal("2:41", mini.QuerySelector(".timer__time")!.TextContent);

        var step = phone.QuerySelector("section.step")!;
        Assert.Equal("Step 4 of 9", step.QuerySelector(".step__count")!.TextContent);
        Assert.Contains("8 min", step.QuerySelector(".rule")!.TextContent);
        Assert.Equal("Add the mince and cook until browned, breaking it up.", step.QuerySelector(".step__text")!.TextContent);
        Assert.Contains("Dad is on this", step.QuerySelector(".claim")!.TextContent);
        var takeOver = step.QuerySelector("form[action='/cook/sessions/s1/steps/4/claim'] button")!;
        Assert.Equal("Take over", takeOver.TextContent.Trim());

        var ings = phone.QuerySelector("section.cook-step-ings")!;
        Assert.Equal("For this step", ings.QuerySelector("h2")!.TextContent);
        var tick = ings.QuerySelector("form[action='/cook/sessions/s1/ingredients/0/tick'] button.row[role=checkbox]")!;
        Assert.Equal("false", tick.GetAttribute("aria-checked"));
        Assert.Equal("1.1 kg beef mince", tick.QuerySelector(".row__title")!.TextContent);
        Assert.Equal("×2.25 of 500 g", tick.QuerySelector(".row__sub")!.TextContent);
        Assert.Equal("true", tick.Closest("form")!.QuerySelector("input[name=ticked]")!.GetAttribute("value"));

        var timer = phone.QuerySelector(".timer[role=timer]:not(.timer--mini)")!;
        Assert.Equal("8:00", timer.QuerySelector(".timer__time")!.TextContent);
        var start = timer.QuerySelector("form[action='/cook/sessions/s1/timers/start'] button")!;
        Assert.Equal("Start", start.TextContent.Trim());
        Assert.Equal("4", start.Closest("form")!.QuerySelector("input[name=step]")!.GetAttribute("value"));

        var nav = phone.ParentElement!.QuerySelector("nav.cook-nav")!;
        Assert.Equal(["Previous", "All steps", "Next"], nav.QuerySelectorAll("a, button").Select(e => e.TextContent.Trim()));
        Assert.Equal("/cook/sessions/s1?step=3", nav.QuerySelector("a#prev")!.GetAttribute("href"));
        Assert.Equal("/cook/sessions/s1/steps?step=4", nav.QuerySelector("a#all-steps")!.GetAttribute("href"));
    }

    [Fact]
    public async Task Every_form_posts_with_htmx_and_back()
    {
        var root = await Render(FlowSession());

        foreach (var form in root.QuerySelectorAll("#cook-live form"))
        {
            var action = form.GetAttribute("action")!;
            Assert.Equal("post", form.GetAttribute("method"));
            Assert.Equal(action, form.GetAttribute("hx-post"));
            Assert.Equal("#cook-live", form.GetAttribute("hx-target"));
            Assert.Equal("outerHTML", form.GetAttribute("hx-swap"));
            Assert.NotNull(form.QuerySelector("input[name=__RequestVerificationToken]"));
            Assert.Equal("/cook/sessions/s1?step=4", form.QuerySelector("input[name=back]")!.GetAttribute("value"));
        }
    }

    [Fact]
    public async Task Next_is_a_link_when_someone_else_has_the_step()
    {
        var root = await Render(FlowSession());
        var next = root.QuerySelector(".cook-phone + nav.cook-nav #next")!;
        Assert.Equal("a", next.LocalName);
        Assert.Equal("/cook/sessions/s1?step=5", next.GetAttribute("href"));

        // A free step: Next completes it and moves on.
        var free = await Render(FlowSession(), step: 5);
        var button = free.QuerySelector(".cook-phone + nav.cook-nav form[action='/cook/sessions/s1/steps/5/complete'] button#next")!;
        Assert.Equal("Next", button.TextContent.Trim());
        Assert.Equal("1", button.Closest("form")!.QuerySelector("input[name=next]")!.GetAttribute("value"));
        Assert.Null(free.QuerySelector(".cook-phone + nav.cook-nav a#next"));
    }

    [Fact]
    public async Task On_the_last_step_next_reads_done()
    {
        var root = await Render(FlowSession(), step: 9);
        var next = root.QuerySelector(".cook-phone + nav.cook-nav #next")!;
        Assert.Equal("Done", next.TextContent.Trim());
        Assert.Equal("button", next.LocalName);

        var first = await Render(FlowSession(), step: 1);
        Assert.Null(first.QuerySelector("nav.cook-nav #prev"));
    }

    [Fact]
    public async Task The_desktop_board_has_three_columns()
    {
        var root = await Render(FlowSession());

        var desk = root.QuerySelector(".cook-desk.only-desktop")!;
        Assert.Equal("Spaghetti bolognese", desk.QuerySelector("h1")!.TextContent);
        Assert.Contains("×2.25 · 9 portions (5 + 4 to freeze)", desk.QuerySelector(".meta")!.TextContent);
        Assert.Contains("Eat 6:30 pm", desk.QuerySelector(".meta")!.TextContent);
        Assert.Contains("Live · 3 cooking", desk.QuerySelector(".live")!.TextContent);
        Assert.Equal("/cook", desk.QuerySelector("a#d-leave")!.GetAttribute("href"));

        var board = desk.QuerySelector(".cook-board")!;
        Assert.Equal(3, board.Children.Length);
        Assert.Contains("5 of 11 ticked · grouped by step", Text(board.Children[0]));
        var groups = board.Children[0].QuerySelectorAll("h3").Select(h => h.TextContent).ToList();
        Assert.Contains("Step 4 · now", groups);
        Assert.Equal("Step 1", groups[0]);
        Assert.Equal("true", board.Children[0].QuerySelector("#d-tick-1")!.GetAttribute("aria-checked"));

        var current = board.Children[1].QuerySelector("article.steplist__item--current")!;
        Assert.Equal("Step 4 of 9", current.QuerySelector(".step__count")!.TextContent);
        Assert.Contains("Uses 1.1 kg beef mince", Text(current));
        Assert.Equal("Next: stir in tomato paste", current.QuerySelector("#d-next")!.TextContent.Trim());
        Assert.Equal(3, board.Children[1].QuerySelectorAll(".steplist__item--done").Length);
        Assert.Equal("/cook/sessions/s1?step=5", board.Children[1].QuerySelector("a#d-step-5")!.GetAttribute("href"));
        Assert.Equal("Claim step 5", Text(board.Children[1].QuerySelector("#d-claim-5")!));

        var aside = board.Children[2];
        Assert.Equal(["Timers", "Cooks"], aside.QuerySelectorAll("h2").Select(h => h.TextContent));
        Assert.Contains("Step 3 · Heat the oil", Text(aside.QuerySelector(".timer--running")!));
        Assert.NotNull(aside.QuerySelector("details form[action='/cook/sessions/s1/timers/start'] input[name=label]"));
        Assert.Contains("Add a timer", aside.QuerySelector("details > summary")!.TextContent);
        var cooks = aside.QuerySelectorAll(".row").Select(r => $"{r.QuerySelector(".row__title")!.TextContent}: {r.QuerySelector(".row__sub")!.TextContent}").ToList();
        Assert.Equal(["Mum: Free · claim a step", "Dad: Step 4 · add the mince", "Ella: Step 8 · grate the parmesan"], cooks);
        Assert.Contains("Ticks and claims show up on every screen within a second.", aside.TextContent);
    }

    [Fact]
    public async Task A_done_timer_leads_with_stop_alarm()
    {
        var root = await Render(AlarmSession());

        var phone = root.QuerySelector(".cook-phone")!;
        var alarm = phone.QuerySelector("section.timer.timer--done[role=alert]")!;
        Assert.Same(alarm, phone.QuerySelector(".progress")!.NextElementSibling);
        Assert.Equal("Simmer done", alarm.QuerySelector("h2")!.TextContent);
        Assert.Equal("Step 6 · set by Dad", alarm.QuerySelector(".timer__label")!.TextContent);
        Assert.Equal("45:00", alarm.QuerySelector(".timer__time")!.TextContent);
        Assert.Equal("Stop alarm", alarm.QuerySelector("form[action='/cook/sessions/s1/timers/t6/stop'] button")!.TextContent.Trim());
        Assert.Equal("Step 6 of 9", phone.QuerySelector("section.step .step__count")!.TextContent);
        var next = phone.QuerySelector("section.cook-next")!;
        Assert.Equal("Up next · step 7", next.QuerySelector(".t-label")!.TextContent);
        Assert.Equal("Go to step 7", next.QuerySelector("a")!.TextContent.Trim());
        Assert.Equal("/cook/sessions/s1?step=7", next.QuerySelector("a")!.GetAttribute("href"));

        // The desktop's timers column shows it done too.
        Assert.Equal("Stop alarm", root.QuerySelector(".cook-desk .timer--done form[action$='/timers/t6/stop'] button")!.TextContent.Trim());
    }

    [Fact]
    public async Task Timers_carry_what_cook_live_counts_down_by()
    {
        // The flow session's vegetables timer (t3) runs 2:41 past 5:30 pm; cook-live.js counts every copy of it down
        // from the server's end time, and reads "{left}" out.
        var root = await Render(FlowSession());
        var end = FlowNow.AddSeconds(161).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

        var copies = root.QuerySelectorAll("[data-timer-id='t3']");
        Assert.NotEmpty(copies);
        Assert.All(copies, t =>
        {
            Assert.Equal("running", t.GetAttribute("data-timer-state"));
            Assert.Equal(end, t.GetAttribute("data-timer-end"));
            Assert.Contains("{left} left", t.GetAttribute("data-timer-aria"), StringComparison.Ordinal);
            Assert.NotNull(t.QuerySelector(".timer__time"));
        });

        // A step timer nobody has started has nothing to count.
        var start = await Render(FlowSession(), step: 6);
        var card = start.QuerySelector(".cook-phone .cook-timer")!;
        Assert.Equal("none", card.GetAttribute("data-timer-state"));
        Assert.Null(card.GetAttribute("data-timer-end"));
    }

    [Fact]
    public async Task A_done_timer_rings_from_its_end_time()
    {
        var root = await Render(AlarmSession());

        var alarm = root.QuerySelector(".cook-phone section.cook-alarm")!;
        Assert.Equal("t6", alarm.GetAttribute("data-timer-id"));
        Assert.Equal("done", alarm.GetAttribute("data-timer-state"));
        Assert.NotNull(alarm.GetAttribute("data-timer-end"));
        Assert.Null(alarm.GetAttribute("data-timer-aria"));
    }

    [Fact]
    public async Task All_steps_lists_states_and_claim_buttons()
    {
        var root = await Render(FlowSession(), CookView.Steps);

        Assert.Equal("All steps", root.QuerySelector("header h1")!.TextContent);
        Assert.Equal("Back to step 4", root.QuerySelector("header a#back")!.GetAttribute("aria-label"));
        Assert.Equal("Spaghetti bolognese · 3 of 9 done", root.QuerySelector(".cook-all .t-label")!.TextContent);
        var items = root.QuerySelectorAll("ol.steplist > li");
        Assert.Equal(9, items.Length);
        Assert.Equal(3, items.Count(i => i.ClassList.Contains("steplist__item--done")));
        Assert.Contains("steplist__item--current", items[3].ClassList);
        Assert.Contains("Done by you", Text(items[0]));
        Assert.Contains("Done by Ella", Text(items[1]));
        Assert.Contains("Dad is on this", Text(items[3]));
        Assert.Contains("Ella is on this", Text(items[7]));
        Assert.Equal("Claim step 5", Text(items[4].QuerySelector("form[action='/cook/sessions/s1/steps/5/claim'] button")!));
        Assert.Null(items[7].QuerySelector("button"));
        Assert.Matches(@"^\d{1,2}:\d\d [ap]m$", items[4].QuerySelector(".steplist__time")!.TextContent);
        Assert.Equal("/cook/sessions/s1/ingredients?step=4", root.QuerySelector("a.row#all-ingredients")!.GetAttribute("href"));
        Assert.Contains("All ingredients (scaled)", root.QuerySelector("a.row#all-ingredients")!.TextContent);
        Assert.Equal("Back to step 4", root.QuerySelector(".cook-nav a#back-to-step")!.TextContent.Trim());
    }

    [Fact]
    public async Task The_ingredients_page_groups_by_step()
    {
        var root = await Render(FlowSession(), CookView.Ingredients);
        Assert.Equal("Ingredients", root.QuerySelector("header h1")!.TextContent);
        Assert.Contains("5 of 11 ticked · grouped by step", root.TextContent);
        Assert.Equal(11, root.QuerySelectorAll("button.ing[role=checkbox]").Length);
        Assert.Equal("Back to step 4", root.QuerySelector(".cook-nav a#back-to-step")!.TextContent.Trim());
    }

    [Fact]
    public async Task An_error_shows_at_the_top_and_a_finished_session_says_so()
    {
        var root = await Render(FlowSession(), error: "There is no step 99.");
        Assert.Equal("There is no step 99.", root.QuerySelector("#cook-live > .alert--error")!.TextContent.Trim());

        var finished = FlowSession();
        finished.State = CookSessionState.Finished;
        var done = await Render(finished, error: "This cook session has finished.");
        Assert.Equal("finished", done.QuerySelector("#cook-live")!.GetAttribute("data-state"));
        Assert.Contains("This cook session has finished.", done.TextContent);
        Assert.Equal("/cook", done.QuerySelector("a#back-to-cook")!.GetAttribute("href"));
        Assert.Null(done.QuerySelector("form"));
        Assert.Null(done.QuerySelector(".alert--error"));
    }

    [Theory]
    [InlineData(CookView.Step)]
    [InlineData(CookView.Steps)]
    [InlineData(CookView.Ingredients)]
    public async Task Every_control_in_cook_live_has_an_id(CookView view)
    {
        foreach (var session in new[] { FlowSession(), AlarmSession() })
        {
            var root = await Render(session, view);
            var controls = root.QuerySelectorAll("#cook-live a, #cook-live button, #cook-live summary, #cook-live input:not([type=hidden]), #cook-live select, #cook-live textarea");
            Assert.NotEmpty(controls);
            Assert.All(controls, c => Assert.False(string.IsNullOrEmpty(c.Id), $"<{c.LocalName}> \"{c.TextContent.Trim()}\" has no id"));
            var ids = root.QuerySelectorAll("[id]").Select(e => e.Id).ToList();
            Assert.Equal(ids.Count, ids.Distinct().Count());
        }
    }

    [Theory]
    [InlineData(CookView.Step)]
    [InlineData(CookView.Steps)]
    [InlineData(CookView.Ingredients)]
    public async Task No_inline_styles(CookView view)
    {
        foreach (var session in new[] { FlowSession(), AlarmSession() })
        {
            var root = await Render(session, view);
            Assert.Empty(root.QuerySelectorAll("[style]"));
        }
    }
}
