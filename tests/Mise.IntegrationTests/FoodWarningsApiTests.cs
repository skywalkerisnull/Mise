using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary>Recipes and planned meals warn about the allergies and dislikes of who's eating them.</summary>
[Collection(MiseCollection.Name)]
public class FoodWarningsApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static DateOnly FreshWeek() => new DateOnly(2045, 1, 7).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd");

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static string Text(JsonNode node, string name) => node[name]?.GetValue<string>() ?? "";

    private static List<string> Texts(JsonNode node, string name) => node[name]?.AsArray().Select(n => n!.GetValue<string>()).ToList() ?? [];

    private static JsonArray Warnings(JsonNode node) => node["warnings"]?.AsArray() ?? [];

    /// <summary>A, allergic to zorbnuts (the tag in front, so the plural folds); B, who doesn't like quorn; and a recipe with both in it.</summary>
    private sealed record Setup(string Tag, string A, string B, string Recipe);

    private static async Task<Setup> SetUpAsync(HttpClient parent)
    {
        var tag = Tag();
        var a = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/people",
            new { name = $"Ava{tag}", role = "HOUSEHOLD_ROLE_CHILD", portion = 0.75, allergies = new[] { $"{tag}zorbnuts" } }, Ct)), "id");
        var b = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/people",
            new { name = $"Bea{tag}", role = "HOUSEHOLD_ROLE_PARENT", portion = 1.0, dislikes = new[] { $"quorn{tag}" } }, Ct)), "id");
        var recipe = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Satay {tag}",
            servings = 4,
            ingredients = new object[]
            {
                new { name = $"{tag}zorbnut butter", quantity = 100.0, unit = "g" },
                new { name = $"quorn{tag} pieces", quantity = 300.0, unit = "g" },
                new { name = "rice", quantity = 200.0, unit = "g" },
            },
        }, Ct)), "id");
        return new Setup(tag, a, b, recipe);
    }

    private static async Task<JsonArray> WarningsForAsync(HttpClient client, string recipe, params string[] people)
    {
        var query = $"recipeIds={recipe}" + string.Concat(people.Select(p => $"&personIds={p}"));
        return Warnings(await ReadAsync(await client.GetAsync($"/v1/food-warnings?{query}", Ct)));
    }

    private static async Task<JsonNode> DinnerAsync(HttpClient parent, object entry) =>
        await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", entry, Ct));

    private static async Task<JsonNode> EntryAsync(HttpClient client, DateOnly date, string id)
    {
        var week = await ReadAsync(await client.GetAsync($"/v1/weeks/{D(date)}", Ct));
        return week["entries"]!.AsArray().Single(e => Text(e!, "id") == id)!;
    }

    [Fact]
    public async Task A_recipe_warns_for_the_people_asked_about()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var s = await SetUpAsync(parent);

        var forA = Assert.Single(await WarningsForAsync(parent, s.Recipe, s.A))!;
        Assert.Equal("FOOD_WARNING_KIND_ALLERGY", Text(forA, "kind"));
        Assert.Equal(s.Recipe, Text(forA, "recipeId"));
        Assert.Equal(s.A, Text(forA, "personId"));
        Assert.Equal($"Ava{s.Tag}", Text(forA, "personName"));
        Assert.Equal($"{s.Tag}zorbnuts", Text(forA, "food"));
        Assert.Equal([$"{s.Tag}zorbnut butter"], Texts(forA, "ingredients"));

        var forB = Assert.Single(await WarningsForAsync(parent, s.Recipe, s.B))!;
        Assert.Equal("FOOD_WARNING_KIND_DISLIKE", Text(forB, "kind"));
        Assert.Equal([$"quorn{s.Tag} pieces"], Texts(forB, "ingredients"));

        // Nobody named: everyone in the household (other tests' people have other foods).
        var everyone = await WarningsForAsync(parent, s.Recipe);
        Assert.Equal(
            [(s.A, "FOOD_WARNING_KIND_ALLERGY"), (s.B, "FOOD_WARNING_KIND_DISLIKE")],
            everyone.Select(w => (Text(w!, "personId"), Text(w!, "kind"))));
    }

    [Fact]
    public async Task Asking_with_no_recipe_or_a_bad_id_is_refused()
    {
        var parent = await fixture.ApiClientAsync("parent");

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await parent.GetAsync("/v1/food-warnings", Ct)).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await parent.GetAsync("/v1/food-warnings?recipeIds=soup", Ct)).StatusCode);
        Assert.Empty(await WarningsForAsync(parent, Guid.NewGuid().ToString()));
    }

    [Fact]
    public async Task A_planned_meal_warns_only_for_who_is_eating()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var s = await SetUpAsync(parent);
        var day = FreshWeek().AddDays(1);

        var dinner = await DinnerAsync(parent, new { date = D(day), slot = "MEAL_SLOT_DINNER", recipeId = s.Recipe, eaterIds = new[] { s.A, s.B } });
        var id = Text(dinner, "id");
        Assert.Equal(
            [(s.A, "FOOD_WARNING_KIND_ALLERGY"), (s.B, "FOOD_WARNING_KIND_DISLIKE")],
            Warnings(dinner).Select(w => (Text(w!, "personId"), Text(w!, "kind"))));

        await ReadAsync(await parent.PostAsJsonAsync("/v1/absences", new { personId = s.A, date = D(day), slot = "MEAL_SLOT_DINNER" }, Ct));

        var read = await EntryAsync(parent, day, id);
        var only = Assert.Single(Warnings(read))!;
        Assert.Equal(s.B, Text(only, "personId"));
        Assert.Equal("FOOD_WARNING_KIND_DISLIKE", Text(only, "kind"));
    }

    [Fact]
    public async Task Leftovers_and_freezer_meals_carry_their_recipe_warnings()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var s = await SetUpAsync(parent);
        var week = FreshWeek();
        var eaters = new[] { s.A };

        var source = await DinnerAsync(parent, new { date = D(week), slot = "MEAL_SLOT_DINNER", recipeId = s.Recipe, eaterIds = eaters });
        var leftovers = await DinnerAsync(parent,
            new { date = D(week.AddDays(1)), slot = "MEAL_SLOT_DINNER", leftoversOfEntryId = Text(source, "id"), eaterIds = eaters });
        var batch = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches",
            new { name = $"Satay {s.Tag}", portions = 4, recipeId = s.Recipe }, Ct)), "id");
        var freezer = await DinnerAsync(parent,
            new { date = D(week.AddDays(2)), slot = "MEAL_SLOT_DINNER", freezerBatchId = batch, eaterIds = eaters });
        var place = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/takeaway-places", new { name = $"Satay House {s.Tag}" }, Ct)), "id");
        var takeaway = await DinnerAsync(parent,
            new { date = D(week.AddDays(3)), slot = "MEAL_SLOT_DINNER", takeawayPlaceId = place, eaterIds = eaters });

        foreach (var meal in new[] { leftovers, freezer })
        {
            var warning = Assert.Single(Warnings(meal))!;
            Assert.Equal("FOOD_WARNING_KIND_ALLERGY", Text(warning, "kind"));
            Assert.Equal(s.Recipe, Text(warning, "recipeId"));
            Assert.Equal([$"{s.Tag}zorbnut butter"], Texts(warning, "ingredients"));
        }

        Assert.Empty(Warnings(takeaway));
        Assert.Single(Warnings(await EntryAsync(parent, week.AddDays(1), Text(leftovers, "id"))));
        Assert.Single(Warnings(await EntryAsync(parent, week.AddDays(2), Text(freezer, "id"))));
    }

    [Fact]
    public async Task Children_can_read_warnings()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var s = await SetUpAsync(parent);
        var child = await fixture.ApiClientAsync("child", $"Kid{Tag()}");

        var warning = Assert.Single(await WarningsForAsync(child, s.Recipe, s.A))!;
        Assert.Equal("FOOD_WARNING_KIND_ALLERGY", Text(warning, "kind"));
    }
}
