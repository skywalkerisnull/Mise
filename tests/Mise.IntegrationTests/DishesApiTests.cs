using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Mise.IntegrationTests;

/// <summary>Pick-and-mix meals: dishes served with a planned meal, and the snacks and supper slots.</summary>
[Collection(MiseCollection.Name)]
public class DishesApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static int week;

    private static DateOnly FreshDay() => new DateOnly(2071, 1, 3).AddDays(7 * Interlocked.Increment(ref week) + 2);

    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd");

    private async Task<JsonElement> PostAsync(HttpClient api, string url, object body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await api.PostAsJsonAsync(url, body, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == expected, $"{url}: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text.Length == 0 ? "{}" : text).RootElement;
    }

    private async Task<string> RecipeAsync(HttpClient api, string title, string ingredient, int course = 0) =>
        (await PostAsync(api, "/v1/recipes", new { title, servings = 2, course, ingredients = new[] { new { quantity = 100, unit = "g", name = ingredient } }, steps = new[] { "Cook." } })).GetProperty("id").GetString()!;

    private async Task<List<JsonElement>> WeekAsync(HttpClient api, DateOnly day) =>
        [.. (await api.GetFromJsonAsync<JsonElement>($"/v1/weeks/{Text(day)}", Ct)).GetProperty("entries").EnumerateArray()];

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static int Int(JsonElement e, string name) => e.GetProperty(name).GetInt32();

    private static string Str(JsonElement e, string name) => e.GetProperty(name).GetString()!;

    [Fact]
    public async Task Dishes_feed_the_meals_eaters_are_bought_for_and_go_where_it_goes()
    {
        var api = await fixture.ApiClientAsync("parent");
        var (day, sauceIngredient) = (FreshDay(), "cream" + Tag());
        var beef = await RecipeAsync(api, "Beef " + Tag(), "beef" + Tag());
        var sauce = await RecipeAsync(api, "Sauce " + Tag(), sauceIngredient, course: 3);
        var batch = Str(await PostAsync(api, "/v1/freezer-batches", new { name = "Mash " + Tag(), portions = 20, frozenOn = "2020-01-01" }), "id");

        var main = await PostAsync(api, "/v1/meal-entries", new { date = Text(day), slot = 3, recipeId = beef, servings = 8 });
        var id = Str(main, "id");
        var withSauce = await PostAsync(api, "/v1/meal-entries", new { withEntryId = id, recipeId = sauce });
        Assert.Equal((Text(day), "MEAL_SLOT_DINNER", "COURSE_SAUCE", 8), (Str(withSauce, "date"), Str(withSauce, "slot"), Str(withSauce, "course"), Int(withSauce, "servings")));
        var mash = await PostAsync(api, "/v1/meal-entries", new { withEntryId = id, freezerBatchId = batch });
        Assert.Equal(("COURSE_SIDE", 8), (Str(mash, "course"), Int(mash, "servings")));
        await PostAsync(api, "/v1/meal-entries", new { withEntryId = id, kind = 5, note = "Steamed greens" });

        // It takes nobody from the meal, and its ingredients are on the list.
        Assert.Equal(8, Int((await WeekAsync(api, day)).Single(e => Str(e, "id") == id), "servings"));
        var list = await api.GetFromJsonAsync<JsonElement>($"/v1/weeks/{Text(day)}/shopping-list", Ct);
        var item = list.GetProperty("items").EnumerateArray().Single(i => Str(i, "name").Contains(sauceIngredient));
        Assert.Equal(400, item.GetProperty("amounts")[0].GetProperty("quantity").GetDouble());

        // The whole meal moves; a dish doesn't move by itself.
        await PostAsync(api, $"/v1/meal-entries/{Str(mash, "id")}:move", new { date = Text(day.AddDays(2)), slot = 3 }, HttpStatusCode.BadRequest);
        await PostAsync(api, $"/v1/meal-entries/{id}:move", new { date = Text(day.AddDays(1)), slot = 5 });
        var moved = await WeekAsync(api, day);
        Assert.Equal(4, moved.Count);
        Assert.All(moved, e => Assert.Equal((Text(day.AddDays(1)), "MEAL_SLOT_SUPPER"), (Str(e, "date"), Str(e, "slot"))));

        // Cooking for fewer gives the mash back; removing the meal gives back the rest and takes every dish.
        await PostAsync(api, $"/v1/meal-entries/{id}:eaters", new { servings = 5 });
        Assert.Equal(15, await PortionsAsync(api, batch));
        (await api.DeleteAsync($"/v1/meal-entries/{id}", Ct)).EnsureSuccessStatusCode();
        Assert.Empty(await WeekAsync(api, day));
        Assert.Equal(20, await PortionsAsync(api, batch));
    }

    [Fact]
    public async Task Skipping_and_having_a_meal_takes_its_dishes_along()
    {
        var api = await fixture.ApiClientAsync("parent");
        var day = FreshDay();
        var beef = await RecipeAsync(api, "Beef " + Tag(), "beef");
        async Task<string> MealAsync(DateOnly on)
        {
            var id = Str(await PostAsync(api, "/v1/meal-entries", new { date = Text(on), slot = 3, recipeId = beef }), "id");
            await PostAsync(api, "/v1/meal-entries", new { withEntryId = id, kind = 5, note = "Greens" });
            return id;
        }

        await PostAsync(api, $"/v1/meal-entries/{await MealAsync(day)}:cook", new { });
        await PostAsync(api, $"/v1/meal-entries/{await MealAsync(day.AddDays(1))}:skip", new { reason = "Ate out" });
        var entries = await WeekAsync(api, day);
        Assert.Equal(2, entries.Count(e => Str(e, "date") == Text(day) && e.GetProperty("cooked").GetBoolean()));
        Assert.Equal(2, entries.Count(e => Str(e, "status") == "MEAL_ENTRY_STATUS_SKIPPED"));
    }

    [Fact]
    public async Task A_course_given_once_is_remembered_and_bad_dishes_are_refused()
    {
        var api = await fixture.ApiClientAsync("parent");
        var day = FreshDay();
        var (beef, pie) = (await RecipeAsync(api, "Beef " + Tag(), "beef"), await RecipeAsync(api, "Pie " + Tag(), "apples"));
        var id = Str(await PostAsync(api, "/v1/meal-entries", new { date = Text(day), slot = 3, recipeId = beef }), "id");
        var dessert = Str(await PostAsync(api, "/v1/meal-entries", new { withEntryId = id, recipeId = pie, course = 5 }), "id");
        Assert.Equal("COURSE_DESSERT", Str(await api.GetFromJsonAsync<JsonElement>($"/v1/recipes/{pie}", Ct), "course"));

        await PostAsync(api, "/v1/meal-entries", new { withEntryId = dessert, recipeId = beef }, HttpStatusCode.BadRequest);
        await PostAsync(api, "/v1/meal-entries", new { withEntryId = Guid.NewGuid(), recipeId = beef }, HttpStatusCode.BadRequest);
        await PostAsync(api, "/v1/meal-entries", new { withEntryId = id, recipeId = beef, status = 2 }, HttpStatusCode.BadRequest);
        await PostAsync(api, "/v1/meal-entries", new { withEntryId = id, kind = 5 }, HttpStatusCode.BadRequest);
        await PostAsync(api, "/v1/meal-entries", new { date = Text(day), slot = 6, recipeId = beef }, HttpStatusCode.BadRequest);
        await PostAsync(await fixture.ApiClientAsync("child"), "/v1/meal-entries", new { withEntryId = id, recipeId = beef }, HttpStatusCode.Forbidden);

        // Deleting the main's recipe leaves the rest of the meal.
        (await api.DeleteAsync($"/v1/recipes/{beef}", Ct)).EnsureSuccessStatusCode();
        Assert.Equal("", Str(Assert.Single(await WeekAsync(api, day)), "withEntryId"));
    }

    private static async Task<int> PortionsAsync(HttpClient api, string batch) =>
        Int((await api.GetFromJsonAsync<JsonElement>("/v1/freezer-batches", Ct)).GetProperty("batches").EnumerateArray().Single(b => Str(b, "id") == batch), "portions");
}
