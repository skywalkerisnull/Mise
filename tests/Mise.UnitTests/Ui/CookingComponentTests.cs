using AngleSharp.Dom;
using Mise.Server.Web;
using Mise.Server.Web.Components.Cooking;
using static Mise.UnitTests.Web.CookSamples;

namespace Mise.UnitTests.Ui;

/// <summary>The start sheet and its timeline (m-start-cooking, m-start-roast, d-start-cooking).</summary>
public class CookingComponentTests
{
    private static async Task<StartCookingModel> Model(bool roast, StartCookingQuery? q = null)
    {
        q ??= new StartCookingQuery();
        var recipe = roast ? RibEye() : Bolognese();
        var profile = roast ? RibEyeProfile() : null;
        var choices = StartCookingModel.Resolve(q, recipe, profile, People(), At(14, 0), Zone);
        var plan = choices.Request is null ? null : roast ? RibEyePlan(choices.Request.WeightGrams, choices.Request.Doneness) : BolognesePlan(choices.Request.Servings);
        await Task.CompletedTask;
        return new StartCookingModel(recipe, profile, People(), choices, plan, choices.Errors, At(14, 0), Zone);
    }

    private static async Task<IElement> Panel(StartCookingModel model) =>
        await UiRenderer.RenderAsync<StartCookingPanel>(new Dictionary<string, object?> { ["Model"] = model, ["Open"] = true });

    [Fact]
    public async Task The_sheet_asks_for_weight_only_when_needed()
    {
        var bolognese = await Panel(await Model(roast: false));
        Assert.Null(bolognese.QuerySelector("#kg"));
        Assert.Null(bolognese.QuerySelector("input[name=doneness]"));

        var roast = await Panel(await Model(roast: true));
        var kg = roast.QuerySelector("input#kg")!;
        Assert.Equal("decimal", kg.GetAttribute("inputmode"));
        Assert.Contains("From the label on the meat", roast.QuerySelector("#kg")!.Closest(".field")!.TextContent);
        var doneness = roast.QuerySelectorAll(".segmented--radios input[name=doneness]");
        Assert.Contains("Medium rare", doneness.Select(d => d.ParentElement!.TextContent.Trim()));
        Assert.NotNull(roast.QuerySelector("input[name=doneness][value=MediumRare][checked]"));
        Assert.Contains("Probe 54 °C in the centre for medium rare", roast.TextContent);
        Assert.Contains("Enter the weight to see the timeline and what you'll need.", roast.QuerySelector("#prep-preview")!.TextContent);
    }

    [Fact]
    public async Task The_sheet_starts_with_a_start_submit()
    {
        var root = await Panel(await Model(roast: false));

        var dialog = root.QuerySelector("dialog#start-panel.panel-dialog.panel--wide")!;
        Assert.Equal("Start cooking", dialog.QuerySelector("h2")!.TextContent.Trim());
        Assert.Contains("Spaghetti bolognese · base recipe serves 4", dialog.TextContent);
        var form = dialog.QuerySelector("form[method=get][action='/recipes/r1/prep']")!;
        Assert.Equal("/recipes/r1/_prep-sheet", form.GetAttribute("hx-get"));
        Assert.Equal("this", form.GetAttribute("hx-target"));
        Assert.Equal("outerHTML", form.GetAttribute("hx-swap"));
        var start = form.QuerySelector("button[name=start][value='1']")!;
        Assert.Equal("Start cooking", start.TextContent.Trim());
        Assert.NotNull(form.QuerySelector("button:not([name])[type=submit]"));
        Assert.Equal(4, form.QuerySelectorAll("input[type=checkbox][name=eater][checked]").Length);
        Assert.Equal("1", form.QuerySelector("input[type=hidden][name=eaters_posted]")!.GetAttribute("value"));
        Assert.Equal("4", form.QuerySelector("input#servings")!.GetAttribute("placeholder"));
        Assert.Contains("As the recipe is written.", form.TextContent);
        Assert.NotNull(form.QuerySelector("input[name=makes][value=recipe][checked]"));
        Assert.NotNull(form.QuerySelector(".eaters[hidden]"));
        Assert.NotNull(form.QuerySelector("input[name=when][value=at][checked]"));
        Assert.Equal("18:30", form.QuerySelector("input#serve[type=time]")!.GetAttribute("value"));
    }

    [Fact]
    public async Task The_sheet_lists_everything_needed_at_the_amounts_being_cooked()
    {
        var model = await Model(roast: false, new StartCookingQuery { Servings = "9" });
        var needs = (await Panel(model)).QuerySelector("#prep-preview .start-needs")!;
        Assert.Equal("What you'll need", needs.QuerySelector("h3")!.TextContent);
        Assert.Equal(model.Plan!.Ingredients.Count, needs.QuerySelectorAll(".ing").Length);
        Assert.Contains(needs.QuerySelectorAll(".ing"), i => i.TextContent.Contains("1.1 kg", StringComparison.Ordinal) && i.TextContent.Contains("mince", StringComparison.Ordinal));
        Assert.Empty(needs.QuerySelectorAll("h4"));

        // A whole meal: each dish's under its own name.
        var meal = model.Plan.Clone();
        meal.Dishes.Add(new Mise.Contracts.Cooking.V1.CookPlanDish { Title = "Bolognese", IngredientCount = meal.Ingredients.Count - 1 });
        meal.Dishes.Add(new Mise.Contracts.Cooking.V1.CookPlanDish { Title = "Salad", IngredientCount = 1 });
        needs = (await Panel(model with { Plan = meal })).QuerySelector(".start-needs")!;
        Assert.Equal(["Bolognese", "Salad"], needs.QuerySelectorAll("h4").Select(h => h.TextContent));
        Assert.Single(needs.QuerySelectorAll(".ing-group").Last().QuerySelectorAll(".ing"));
    }

    [Fact]
    public async Task The_preview_summarises_the_scale_and_times()
    {
        var root = await Panel(await Model(roast: false, new StartCookingQuery { Servings = "5" }));

        var preview = root.QuerySelector("section#prep-preview[aria-live=polite]")!;
        Assert.Equal("Ingredients scaled ×1.25", preview.QuerySelector(".alert b")!.TextContent);
        Assert.Contains("Start 5:10 pm · eat 6:30 pm", preview.TextContent);
        Assert.Contains("You changed it to 5.", root.TextContent);
        Assert.Equal("Reset to 4", root.QuerySelector("a.btn--ghost[href*='/recipes/r1/prep']")!.TextContent.Trim());
    }

    [Fact]
    public async Task A_roast_preview_lists_the_timeline()
    {
        var root = await Panel(await Model(roast: true, new StartCookingQuery { Kg = "2.6" }));

        var preview = root.QuerySelector("#prep-preview")!;
        Assert.Equal("Your timeline", preview.QuerySelector("h3")!.TextContent.Trim());
        Assert.Equal("Beef, rolled rib eye", preview.QuerySelector(".rule")!.TextContent.Trim());
        var rows = preview.QuerySelectorAll("ol.cook-timeline > li.row");
        Assert.Equal(7, rows.Length);
        Assert.Equal("3:53 pm", rows[0].QuerySelector(".t-num")!.TextContent.Trim());
        Assert.Equal("Out of the fridge", rows[0].QuerySelector(".row__title")!.TextContent.Trim());
        Assert.Contains("Change the weight and every time updates.", preview.TextContent);
    }

    [Fact]
    public async Task The_htmx_re_render_carries_the_field_errors_and_hints()
    {
        // _prep-sheet swaps this whole form, so what depends on the choices outside the preview updates with it.
        var sheet = await UiRenderer.RenderAsync<StartCookingSheet>(new Dictionary<string, object?>
        {
            ["Model"] = await Model(roast: true, new StartCookingQuery { Kg = "40", Servings = "5", Doneness = "Rare" }),
        });

        var form = sheet.QuerySelector("form.start-sheet[hx-target=this]")!;
        Assert.Equal("Weigh it between 0.1 and 15 kg.", form.QuerySelector("#kg-error")!.TextContent.Trim());
        Assert.Equal("true", form.QuerySelector("input#kg")!.GetAttribute("aria-invalid"));
        Assert.Contains("You changed it to 5.", form.TextContent);
        Assert.NotNull(form.QuerySelector("a.btn--ghost[href*='/prep?']"));
        Assert.Contains("for rare", form.TextContent);
        Assert.NotNull(form.QuerySelector("#prep-preview"));
        Assert.NotNull(form.QuerySelector("button#servings-less[type=button]"));
        Assert.NotNull(form.QuerySelector("button#servings-more[type=button]"));
    }

    [Fact]
    public async Task Every_choice_has_a_stable_id_so_htmx_keeps_its_focus()
    {
        // The whole form is swapped on each change; htmx puts focus back only on an element with an id.
        var sheet = await UiRenderer.RenderAsync<StartCookingSheet>(new Dictionary<string, object?>
        {
            ["Model"] = await Model(roast: true, new StartCookingQuery { Kg = "3", Doneness = "Rare" }),
        });

        var boxes = sheet.QuerySelectorAll("input[type=checkbox][name=eater]");
        Assert.NotEmpty(boxes);
        Assert.All(boxes, b => Assert.Equal($"eater-{b.GetAttribute("value")}", b.Id));
        var doneness = sheet.QuerySelectorAll("input[type=radio][name=doneness]");
        Assert.NotEmpty(doneness);
        Assert.All(doneness, r => Assert.Equal($"doneness-{r.GetAttribute("value")}", r.Id));
        Assert.Equal(["when-at", "when-now"], sheet.QuerySelectorAll("input[type=radio][name=when]").Select(r => r.Id!).ToArray());
    }

    // Dad is signed in.
    private static StartCookingModel DadModel(StartCookingQuery q)
    {
        var people = People();
        people.Single(p => p.Id == "dad").IsMe = true;
        foreach (var p in people.Take(2)) p.Role = Mise.Contracts.Household.V1.HouseholdRole.Parent;
        var choices = StartCookingModel.Resolve(q, Bolognese(), null, people, At(14, 0), Zone);
        var plan = choices.Request is null ? null : BolognesePlan(choices.Request.Servings + choices.Request.Extra);
        return new StartCookingModel(Bolognese(), null, people, choices, plan, choices.Errors, At(14, 0), Zone);
    }

    [Fact]
    public async Task The_sheet_asks_whos_cooking_and_extra_to_freeze()
    {
        var root = await Panel(DadModel(new StartCookingQuery { Extra = "4", Servings = "5" }));
        var form = root.QuerySelector("form.start-sheet")!;

        var cooks = form.QuerySelectorAll("input[type=checkbox][name=cook]");
        Assert.Equal(4, cooks.Length);
        Assert.All(cooks, b => Assert.Equal($"cook-{b.GetAttribute("value")}", b.Id));
        Assert.Equal(["dad"], form.QuerySelectorAll("input[name=cook][checked]").Select(b => b.GetAttribute("value")!).ToArray());
        Assert.Equal("1", form.QuerySelector("input[type=hidden][name=cooks_posted]")!.GetAttribute("value"));
        Assert.Contains("Who's cooking", form.TextContent);
        Assert.Contains("Parent", form.QuerySelector("label.person-check:has(#cook-mum)")!.TextContent);

        var extra = form.QuerySelector("input#extra[name=extra]")!;
        Assert.Equal("4", extra.GetAttribute("value"));
        Assert.Contains("Extra to freeze", form.TextContent);
        Assert.Contains("Plus 4 extra to freeze", form.TextContent);
        Assert.NotNull(form.QuerySelector("button#extra-less[type=button]"));
        Assert.Equal("r1", form.QuerySelector("input[type=hidden][name=recipe]")!.GetAttribute("value"));

        // The plan is for 5 + 4.
        var preview = form.QuerySelector("#prep-preview .alert")!;
        Assert.Equal("Ingredients scaled ×2.25", preview.QuerySelector("b")!.TextContent);
        Assert.Contains("(5 + 4 to freeze)", preview.TextContent);
    }

    [Fact]
    public async Task Start_posts_with_htmx_and_falls_back_to_get()
    {
        var root = await Panel(DadModel(new StartCookingQuery()));

        var form = root.QuerySelector("form.start-sheet[method=get]")!;
        var start = form.QuerySelector("button[name=start][value='1']")!;
        Assert.Equal("/cook/sessions", start.GetAttribute("hx-post"));
        Assert.Equal("closest form, #start-af input", start.GetAttribute("hx-include"));
        Assert.Equal("none", start.GetAttribute("hx-swap"));
        // The token never rides in the GET form's address: it sits in a separate form.
        Assert.Null(form.QuerySelector("input[name=__RequestVerificationToken]"));
        var af = root.QuerySelector("form#start-af[method=post][hidden]")!;
        Assert.NotNull(af.QuerySelector("input[name=__RequestVerificationToken]"));
        Assert.Null(af.Closest("form.start-sheet"));
    }

    [Fact]
    public async Task A_running_session_offers_join_instead()
    {
        var model = DadModel(new StartCookingQuery()) with
        {
            Running = new Mise.Contracts.Cooking.V1.CookSession { Id = "s1", StartedByPersonId = "mum", Title = "Spaghetti bolognese" },
        };
        var root = await Panel(model);

        var form = root.QuerySelector("form.start-sheet")!;
        Assert.Null(form.QuerySelector("button[name=start]"));
        Assert.Contains("Mum is already cooking this.", form.QuerySelector(".start-sheet__actions .alert")!.TextContent);
        var join = form.QuerySelector("button[form=start-af]")!;
        Assert.Equal("Join Mum", join.TextContent.Trim());
        Assert.Equal("/cook/sessions/s1/join", join.GetAttribute("formaction"));
        Assert.Equal("post", join.GetAttribute("formmethod"));
        Assert.Equal("/cook/sessions/s1/join", join.GetAttribute("hx-post"));
    }

    [Fact]
    public async Task Ready_to_start_mirrors_the_choices_in_a_post_form()
    {
        var model = DadModel(new StartCookingQuery { Servings = "5", Extra = "4", CooksPosted = "1", Cook = ["mum", "dad"], When = "at", Serve = "18:30", Start = 1 });
        var root = await UiRenderer.RenderAsync<StartConfirm>(new Dictionary<string, object?> { ["Model"] = model });

        var card = root.QuerySelector(".start-confirm")!;
        Assert.Equal("Ready to start", card.QuerySelector("h2")!.TextContent.Trim());
        Assert.Contains("Serves 5 + 4 to freeze", card.TextContent);
        Assert.Contains("Start 5:10 pm · eat 6:30 pm", card.TextContent);
        Assert.Contains("Who's cooking: Mum, Dad", card.TextContent);

        var form = card.QuerySelector("form[method=post][action='/cook/sessions']")!;
        string[] Values(string name) => form.QuerySelectorAll($"input[type=hidden][name={name}]").Select(i => i.GetAttribute("value")!).ToArray();
        Assert.Equal(["r1"], Values("recipe"));
        Assert.Equal(["5"], Values("servings"));
        Assert.Equal(["4"], Values("extra"));
        Assert.Equal(["mum", "dad"], Values("cook"));
        Assert.Equal(["1"], Values("cooks_posted"));
        Assert.Equal(["at"], Values("when"));
        Assert.Equal(["18:30"], Values("serve"));
        Assert.Empty(Values("start"));
        Assert.NotNull(form.QuerySelector("input[name=__RequestVerificationToken]"));
        Assert.Equal("Start cooking", form.QuerySelector("button.btn--primary.btn--lg[type=submit]")!.TextContent.Trim());
        var change = card.QuerySelector("a.btn")!;
        Assert.Equal("Change", card.QuerySelectorAll("a.btn").Single().TextContent.Trim());
        Assert.DoesNotContain("start=1", change.GetAttribute("href"));
        Assert.StartsWith("/recipes/r1/prep?", change.GetAttribute("href"));
    }

    [Fact]
    public async Task A_bad_weight_is_shown_on_the_field()
    {
        var root = await Panel(await Model(roast: true, new StartCookingQuery { Kg = "40" }));

        Assert.Equal("Weigh it between 0.1 and 15 kg.", root.QuerySelector("#kg-error")!.TextContent.Trim());
        Assert.Equal("40", root.QuerySelector("input#kg")!.GetAttribute("value"));
        Assert.Null(root.QuerySelector(".cook-timeline"));
    }

    [Fact]
    public async Task The_timeline_marks_done_and_next()
    {
        IReadOnlyList<TimelineRow> rows =
        [
            new("5:00 pm", "Start", "", At(17, 0), 10),
            new("5:30 pm", "Simmer", "45 min", At(17, 30), 45),
            new("6:30 pm", "Serve", "", At(18, 30), 0),
        ];

        var root = await UiRenderer.RenderAsync<CookTimeline>(new Dictionary<string, object?> { ["Rows"] = rows, ["Now"] = At(17, 15) });

        Assert.NotNull(root.QuerySelector("ol.list.list--divided.cook-timeline > li:nth-child(1).row.row--done"));
        var next = root.QuerySelector("li:nth-child(2).row--selected")!;
        Assert.Equal("Next", next.QuerySelector(".chip.chip--accent")!.TextContent.Trim());
        Assert.Null(root.QuerySelector("li:nth-child(3).row--selected"));
        Assert.Null(root.QuerySelector("li[data-start]"));

        var live = await UiRenderer.RenderAsync<CookTimeline>(new Dictionary<string, object?> { ["Rows"] = rows, ["Live"] = true });
        Assert.Equal("2026-12-20T07:30:00.0000000Z", live.QuerySelector("li:nth-child(2)")!.GetAttribute("data-start"));
        Assert.Equal("45", live.QuerySelector("li:nth-child(2)")!.GetAttribute("data-minutes"));
    }
    private static async Task<IElement> Timeline(StartCookingModel model, DateTimeOffset now) =>
        await UiRenderer.RenderAsync<CookTimelineView>(new Dictionary<string, object?>
        {
            ["Recipe"] = model.Recipe, ["Profile"] = model.Profile, ["Plan"] = model.Plan, ["BackHref"] = "/cook/sessions/s1?step=2",
            ["BackLabel"] = "Back to step 2", ["Now"] = now, ["Zone"] = Zone,
        });

    [Fact]
    public async Task The_roast_timeline_names_the_next_step()
    {
        var model = await Model(roast: true, new StartCookingQuery { Kg = "2.6", When = "at", Serve = "18:30", Start = 1 });

        var root = await Timeline(model, At(16, 40));

        var back = root.QuerySelector(".cook-nav a#back-to-step")!;
        Assert.Equal("Back to step 2", back.TextContent.Trim());
        Assert.Equal("/cook/sessions/s1?step=2", back.GetAttribute("href"));
        Assert.Null(root.QuerySelector("h1"));
        var timer = root.QuerySelector("section.timer.timer--running[role=timer][data-cook-timeline]")!;
        Assert.Equal("Next, at 4:53 pm", timer.QuerySelector(".timer__label")!.TextContent.Trim());
        Assert.Equal("Into the oven at 220 °C", timer.QuerySelector("h2.t-h1")!.TextContent.Trim());
        Assert.Equal("in 13 min", timer.QuerySelector(".timer__time")!.TextContent.Trim());
        Assert.Equal("20 min to brown", timer.QuerySelector(".muted")!.TextContent.Trim());
        var chips = root.QuerySelectorAll(".cook-view__chips .chip").Select(c => c.TextContent.Trim()).ToList();
        Assert.Contains("Probe 54 °C", chips);
        Assert.Contains("2.6 kg · medium rare", chips);
        Assert.Null(root.QuerySelector("a.chip")); // the session's weight is fixed once it starts
        Assert.Contains("Timeline · serve 6:30 pm", root.TextContent);
        var rows = root.QuerySelectorAll("ol.cook-timeline > li[data-start][data-minutes]");
        Assert.Equal(CookPlanText.Rows(model.Plan!, model.Profile, Zone).Count, rows.Length);
        Assert.Equal("Into the oven at 220 °C", root.QuerySelector("li.row--selected .row__title")!.TextContent.Trim());
        Assert.Contains("Screen stays on while you cook. Times are a guide: trust the probe.", root.QuerySelector(".alert")!.TextContent);
    }

    [Fact]
    public async Task After_serve_time_it_is_time_to_eat()
    {
        var model = await Model(roast: true, new StartCookingQuery { Kg = "2.6", When = "at", Serve = "18:30", Start = 1 });

        var root = await Timeline(model, At(18, 45));

        var timer = root.QuerySelector("section.timer.timer--done[data-cook-timeline]")!;
        Assert.Equal("Time to eat.", timer.QuerySelector("h2")!.TextContent.Trim());
        Assert.Null(timer.QuerySelector(".timer__time"));
        Assert.Null(root.QuerySelector(".timer--running"));
    }

    [Fact]
    public async Task A_plain_recipe_lists_scaled_ingredients_and_timed_method()
    {
        var model = await Model(roast: false, new StartCookingQuery { Servings = "5", When = "at", Serve = "18:30", Start = 1 });

        var root = await Timeline(model, At(17, 0));

        var chips = root.QuerySelectorAll(".cook-view__chips .chip").Select(c => c.TextContent.Trim()).ToList();
        Assert.Contains("Serves 5", chips);
        Assert.Contains("Ingredients scaled ×1.25", chips);
        Assert.Null(root.QuerySelector("a.chip"));
        var mince = root.QuerySelectorAll(".ingredient-list li").First(l => l.TextContent.Contains("beef mince"));
        Assert.Equal("625 g", mince.QuerySelector(".ing__qty")!.TextContent.Trim());
        var step6 = root.QuerySelectorAll("ol.method > li")[5];
        Assert.Equal("5:35 pm", step6.QuerySelector("span.t-num")!.TextContent.Trim());
        Assert.Equal("45 min", step6.QuerySelector(".rule")!.TextContent.Trim());
        Assert.Contains("Screen stays on while you cook.", root.QuerySelector(".alert")!.TextContent);
        Assert.DoesNotContain("trust the probe", root.TextContent);
    }
}
