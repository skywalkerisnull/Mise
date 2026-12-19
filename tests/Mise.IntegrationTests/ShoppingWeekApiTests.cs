using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

[Collection(MiseCollection.Name)]
public class ShoppingWeekApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    // Each test plans in its own far-future week, clear of the other plan tests' weeks.
    private static DateOnly FreshSaturday() => new DateOnly(2037, 1, 3).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd");

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static string Text(JsonNode node, string name) => node[name]?.GetValue<string>() ?? "";

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static async Task<string> RecipeAsync(HttpClient parent, string title, int servings, params object[] ingredients) =>
        Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new { title, servings, ingredients }, Ct)), "id");

    private static async Task<JsonNode> PlanAsync(HttpClient parent, object entry) =>
        await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", entry, Ct));

    private static Task<HttpResponseMessage> SkipAsync(HttpClient client, string id, string reason = "") =>
        client.PostAsJsonAsync($"/v1/meal-entries/{id}:skip", new { reason }, Ct);

    private static Task<HttpResponseMessage> ShoppedAsync(HttpClient client, DateOnly week, bool shopped) =>
        client.PostAsJsonAsync($"/v1/weeks/{D(week)}/shopping-list:shopped", new { shopped }, Ct);

    private static async Task<JsonNode> ListAsync(HttpClient client, DateOnly week) =>
        await ReadAsync(await client.GetAsync($"/v1/weeks/{D(week)}/shopping-list", Ct));

    private static async Task<JsonNode> WeekAsync(HttpClient client, DateOnly week) =>
        await ReadAsync(await client.GetAsync($"/v1/weeks/{D(week)}", Ct));

    private static async Task<int> PortionsLeftAsync(HttpClient client, string batchId)
    {
        var list = await ReadAsync(await client.GetAsync("/v1/freezer-batches?includeEmpty=true", Ct));
        var batch = list["batches"]!.AsArray().Single(b => Text(b!, "id") == batchId)!;
        return batch["portions"]?.GetValue<int>() ?? 0;
    }

    private static async Task<string> MessageAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {text}");
        return text;
    }

    [Fact]
    public async Task Entries_are_bought_for_in_their_own_week()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var wednesday = saturday.AddDays(4);
        var recipe = await RecipeAsync(parent, $"Tacos {Tag()}", 4);

        var entry = await PlanAsync(parent, new { date = D(wednesday), slot = "MEAL_SLOT_DINNER", recipeId = recipe });

        Assert.Equal(D(saturday), Text(entry, "shoppingWeek"));
        Assert.Equal("", Text(entry, "movedFrom"));
        Assert.Equal("", Text(entry, "reason"));
        var week = await WeekAsync(parent, saturday);
        Assert.Equal(D(saturday), Text(week["entries"]!.AsArray().Single(e => Text(e!, "id") == Text(entry, "id"))!, "shoppingWeek"));
    }

    [Fact]
    public async Task A_skipped_meal_leaves_the_shopping_list_and_stays_in_the_week()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var tag = Tag();
        var recipe = await RecipeAsync(parent, $"Fried rice {tag}", 4, new { name = $"rice{tag}", quantity = 300.0, unit = "g" });
        var entry = await PlanAsync(parent, new { date = D(saturday.AddDays(2)), slot = "MEAL_SLOT_DINNER", recipeId = recipe });
        Assert.Contains((await ListAsync(parent, saturday))["items"]!.AsArray(), i => Text(i!, "key") == $"rice{tag}");

        var skipped = await ReadAsync(await SkipAsync(parent, Text(entry, "id"), "  Ate out "));

        Assert.Equal("MEAL_ENTRY_STATUS_SKIPPED", Text(skipped, "status"));
        Assert.Equal("Ate out", Text(skipped, "reason"));
        Assert.DoesNotContain((await ListAsync(parent, saturday))["items"]!.AsArray(), i => Text(i!, "key") == $"rice{tag}");
        var inWeek = (await WeekAsync(parent, saturday))["entries"]!.AsArray().Single(e => Text(e!, "id") == Text(entry, "id"))!;
        Assert.Equal("MEAL_ENTRY_STATUS_SKIPPED", Text(inWeek, "status"));
        Assert.Equal("Ate out", Text(inWeek, "reason"));

        // Skipped is final in this phase: it can't be skipped or had again.
        await MessageAsync(await SkipAsync(parent, Text(entry, "id")), HttpStatusCode.BadRequest);
        await MessageAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{Text(entry, "id")}:cook", new { }, Ct), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_reason_longer_than_200_characters_is_refused()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var entry = await PlanAsync(parent, new { date = D(saturday), slot = "MEAL_SLOT_DINNER", recipeId = await RecipeAsync(parent, $"Soup {Tag()}", 4) });

        var text = await MessageAsync(await SkipAsync(parent, Text(entry, "id"), new string('x', 201)), HttpStatusCode.BadRequest);

        Assert.Contains("\"reason\"", text);
        Assert.Equal("MEAL_ENTRY_STATUS_PLANNED", Text((await WeekAsync(parent, saturday))["entries"]![0]!, "status"));
    }

    [Fact]
    public async Task Skipping_a_freezer_meal_puts_its_portions_back()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var batch = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches", new { name = $"Lasagne {Tag()}", portions = 5 }, Ct)), "id");
        var entry = await PlanAsync(parent, new { date = D(saturday), slot = "MEAL_SLOT_DINNER", freezerBatchId = batch, servings = 2 });
        Assert.Equal(3, await PortionsLeftAsync(parent, batch));

        var skipped = await ReadAsync(await SkipAsync(parent, Text(entry, "id")));

        Assert.Equal("MEAL_ENTRY_STATUS_SKIPPED", Text(skipped, "status"));
        Assert.Equal(5, await PortionsLeftAsync(parent, batch));
    }

    [Fact]
    public async Task A_meal_with_leftovers_cannot_be_skipped()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var roast = await PlanAsync(parent, new { date = D(saturday.AddDays(1)), slot = "MEAL_SLOT_DINNER", recipeId = await RecipeAsync(parent, $"Roast {Tag()}", 6) });
        await PlanAsync(parent, new { date = D(saturday.AddDays(2)), slot = "MEAL_SLOT_DINNER", leftoversOfEntryId = Text(roast, "id") });

        var text = await MessageAsync(await SkipAsync(parent, Text(roast, "id")), HttpStatusCode.BadRequest);

        Assert.Contains("leftovers come from this meal", text);
        var inWeek = (await WeekAsync(parent, saturday))["entries"]!.AsArray().Single(e => Text(e!, "id") == Text(roast, "id"))!;
        Assert.Equal("MEAL_ENTRY_STATUS_PLANNED", Text(inWeek, "status"));
    }

    [Fact]
    public async Task Only_planned_meals_can_be_skipped()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var option = await PlanAsync(parent, new
        {
            date = D(saturday), slot = "MEAL_SLOT_DINNER", recipeId = await RecipeAsync(parent, $"Curry {Tag()}", 4), status = "MEAL_ENTRY_STATUS_CANDIDATE",
        });

        var text = await MessageAsync(await SkipAsync(parent, Text(option, "id")), HttpStatusCode.BadRequest);

        Assert.Contains("Only planned meals can be skipped.", text);
        Assert.Equal(HttpStatusCode.NotFound, (await SkipAsync(parent, Guid.NewGuid().ToString())).StatusCode);
    }

    [Fact]
    public async Task Done_shopping_marks_and_unmarks_the_week()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        Assert.Null((await ListAsync(parent, saturday))["shoppedTime"]);

        await ReadAsync(await ShoppedAsync(parent, saturday.AddDays(3), true)); // any day in the week
        var list = await ListAsync(parent, saturday);
        var first = Text(list, "shoppedTime");
        Assert.NotEqual("", first);
        Assert.Equal("SHOPPED_VIA_DONE", Text(list, "shoppedVia"));
        Assert.NotEqual("", Text(await WeekAsync(parent, saturday), "shoppedTime"));

        // Marking it again is harmless and keeps when it was shopped.
        await ReadAsync(await ShoppedAsync(parent, saturday, true));
        Assert.Equal(first, Text(await ListAsync(parent, saturday), "shoppedTime"));

        await ReadAsync(await ShoppedAsync(parent, saturday, false));
        list = await ListAsync(parent, saturday);
        Assert.Null(list["shoppedTime"]);
        Assert.Contains(Text(list, "shoppedVia"), new[] { "", "SHOPPED_VIA_UNSPECIFIED" });
        Assert.Null((await WeekAsync(parent, saturday))["shoppedTime"]);
        await ReadAsync(await ShoppedAsync(parent, saturday, false));
    }

    [Fact]
    public async Task The_coles_extension_can_mark_a_week_shopped_via_coles_when_the_integration_is_enabled()
    {
        var parent = await fixture.ColesEnabledApiClientAsync("parent");
        var saturday = FreshSaturday();

        await ReadAsync(await parent.PostAsJsonAsync($"/v1/weeks/{D(saturday)}/shopping-list:shopped", new { shopped = true, via = "SHOPPED_VIA_COLES" }, Ct));

        Assert.Equal("SHOPPED_VIA_COLES", Text(await ListAsync(parent, saturday), "shoppedVia"));
    }

    [Fact]
    public async Task Marking_a_week_shopped_via_coles_is_refused_while_the_integration_is_off()
    {
        // The whole Coles integration is behind the "Coles" feature flag, off by default.
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();

        var refused = await parent.PostAsJsonAsync($"/v1/weeks/{D(saturday)}/shopping-list:shopped", new { shopped = true, via = "SHOPPED_VIA_COLES" }, Ct);
        await MessageAsync(refused, HttpStatusCode.BadRequest);

        // Marking it done by hand still works with the integration off.
        await ReadAsync(await ShoppedAsync(parent, saturday, true));
        Assert.Equal("SHOPPED_VIA_DONE", Text(await ListAsync(parent, saturday), "shoppedVia"));
    }

    [Fact]
    public async Task Children_cannot_skip_or_mark_shopping_done()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var saturday = FreshSaturday();
        var entry = await PlanAsync(parent, new { date = D(saturday), slot = "MEAL_SLOT_DINNER", recipeId = await RecipeAsync(parent, $"Pasta {Tag()}", 4) });

        Assert.Equal(HttpStatusCode.Forbidden, (await SkipAsync(child, Text(entry, "id"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ShoppedAsync(child, saturday, true)).StatusCode);
        Assert.Null((await ListAsync(parent, saturday))["shoppedTime"]);
    }

    [Fact]
    public async Task Any_planned_meal_can_be_marked_had()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var name = $"Noodle Bar {Tag()}";
        var place = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/takeaway-places", new { name }, Ct)), "id");
        var entry = await PlanAsync(parent, new { date = D(saturday), slot = "MEAL_SLOT_DINNER", takeawayPlaceId = place });

        var had = await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{Text(entry, "id")}:cook", new { }, Ct));

        Assert.True(had["cooked"]!.GetValue<bool>());
        var freezer = await ReadAsync(await parent.GetAsync("/v1/freezer-batches?includeEmpty=true", Ct));
        Assert.DoesNotContain(freezer["batches"]!.AsArray(), b => Text(b!, "name") == name);
    }

    [Fact]
    public async Task A_freezer_meal_carries_its_frozen_date_and_can_be_had()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var batch = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches", new { name = $"Stew {Tag()}", portions = 4, frozenOn = "2026-11-02" }, Ct)), "id");
        var entry = await PlanAsync(parent, new { date = D(saturday), slot = "MEAL_SLOT_DINNER", freezerBatchId = batch, servings = 2 });
        Assert.Equal("2026-11-02", Text(entry, "frozenOn"));

        var had = await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{Text(entry, "id")}:cook", new { }, Ct));

        Assert.True(had["cooked"]!.GetValue<bool>());
        Assert.Equal(2, await PortionsLeftAsync(parent, batch));
    }
}
