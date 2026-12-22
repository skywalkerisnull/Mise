using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Mise.IntegrationTests;

/// <summary>"Pick from these" groups when cooking: the cook plan and a cook session use only what's picked.</summary>
[Collection(MiseCollection.Name)]
public class PicksCookingApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private async Task<string> VegetablesAsync(HttpClient api)
    {
        var response = await api.PostAsJsonAsync("/v1/recipes", new
        {
            title = "Roast vegetables " + Tag(), servings = 6,
            ingredients = new object[]
            {
                new { quantity = 2, unit = "tbsp", name = "olive oil" },
                new { quantity = 800, unit = "g", name = "pumpkin", pickGroup = "Vegetables", pickedByDefault = true },
                new { quantity = 4, unit = "", name = "parsnips", pickGroup = "Vegetables", pickedByDefault = true },
                new { quantity = 3, unit = "", name = "carrots", pickGroup = "Vegetables", pickedByDefault = false },
            },
            steps = new[] { "Toss the vegetables in the olive oil.", "Roast." },
        }, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return JsonDocument.Parse(text).RootElement.GetProperty("id").GetString()!;
    }

    private static string[] Names(JsonElement plan) => [.. plan.GetProperty("ingredients").EnumerateArray().Select(i => i.GetProperty("name").GetString()!)];

    [Fact]
    public async Task The_cook_plan_uses_the_defaults_or_what_is_picked_even_nothing()
    {
        var api = await fixture.ApiClientAsync("parent");
        var id = await VegetablesAsync(api);
        async Task<string[]> PlanAsync(string query) => Names(await api.GetFromJsonAsync<JsonElement>($"/v1/recipes/{id}/cook-plan?servings=6{query}", Ct));

        Assert.Equal(["olive oil", "pumpkin", "parsnips"], await PlanAsync(""));
        Assert.Equal(["olive oil", "carrots"], await PlanAsync("&picks.names=Carrots&picks.names=beetroot"));
        Assert.Equal(["olive oil"], await PlanAsync("&picks.names="));
    }

    [Fact]
    public async Task A_cook_keeps_what_was_picked_when_it_started()
    {
        var api = await fixture.ApiClientAsync("parent");
        var id = await VegetablesAsync(api);
        var response = await api.PostAsJsonAsync("/v1/cook-sessions", new { recipeId = id, servings = 6, picks = new { names = new[] { "carrots", "pumpkin", "beetroot" } } }, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var session = JsonDocument.Parse(text).RootElement;

        // Stored as the recipe's own names, in its order; a name it doesn't have is dropped.
        Assert.Equal(["pumpkin", "carrots"], session.GetProperty("picks").GetProperty("names").EnumerateArray().Select(n => n.GetString()));
        Assert.Equal(["olive oil", "pumpkin", "carrots"], Names(session.GetProperty("plan")));

        var again = await api.GetFromJsonAsync<JsonElement>($"/v1/cook-sessions/{session.GetProperty("id").GetString()}", Ct);
        Assert.Equal(["olive oil", "pumpkin", "carrots"], Names(again.GetProperty("plan")));
    }

    [Fact]
    public async Task Cooking_a_whole_meal_uses_each_dishs_own_picks()
    {
        var api = await fixture.ApiClientAsync("parent");
        var veg = await VegetablesAsync(api);
        var main = await api.PostAsJsonAsync("/v1/recipes", new { title = "Beef " + Tag(), servings = 6, ingredients = new[] { new { quantity = 1, unit = "kg", name = "beef" } }, steps = new[] { "Roast." } }, Ct);
        var beef = JsonDocument.Parse(await main.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("id").GetString();
        var day = new DateOnly(2072, 3, 4).AddDays(Random.Shared.Next(0, 3000)).ToString("yyyy-MM-dd");
        async Task<string> PlanAsync(object body)
        {
            var r = await api.PostAsJsonAsync("/v1/meal-entries", body, Ct);
            var text = await r.Content.ReadAsStringAsync(Ct);
            Assert.True(r.IsSuccessStatusCode, text);
            return JsonDocument.Parse(text).RootElement.GetProperty("id").GetString()!;
        }

        var meal = await PlanAsync(new { date = day, slot = 3, recipeId = beef });
        var dish = await PlanAsync(new { date = day, slot = 3, recipeId = veg, withEntryId = meal, course = 4 });
        var set = await api.PostAsJsonAsync($"/v1/meal-entries/{dish}:picks", new { picks = new { names = new[] { "carrots" } } }, Ct);
        Assert.True(set.IsSuccessStatusCode, await set.Content.ReadAsStringAsync(Ct));

        var plan = await api.GetFromJsonAsync<JsonElement>($"/v1/recipes/{beef}/cook-plan?servings=6&mealEntryId={meal}", Ct);
        Assert.Equal(["beef", "olive oil", "carrots"], Names(plan));
    }

    private async Task<(string Beef, string Meal, string Dish)> MealWithVegetablesAsync(HttpClient api)
    {
        var veg = await VegetablesAsync(api);
        var main = await api.PostAsJsonAsync("/v1/recipes", new { title = "Beef " + Tag(), servings = 6, ingredients = new[] { new { quantity = 1, unit = "kg", name = "beef" } }, steps = new[] { "Roast." } }, Ct);
        var beef = JsonDocument.Parse(await main.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("id").GetString()!;
        var day = new DateOnly(2072, 3, 4).AddDays(Random.Shared.Next(0, 3000)).ToString("yyyy-MM-dd");
        async Task<string> PlanAsync(object body)
        {
            var r = await api.PostAsJsonAsync("/v1/meal-entries", body, Ct);
            var text = await r.Content.ReadAsStringAsync(Ct);
            Assert.True(r.IsSuccessStatusCode, text);
            return JsonDocument.Parse(text).RootElement.GetProperty("id").GetString()!;
        }

        var meal = await PlanAsync(new { date = day, slot = 3, recipeId = beef });
        var dish = await PlanAsync(new { date = day, slot = 3, recipeId = veg, withEntryId = meal, course = 4 });
        return (beef, meal, dish);
    }

    [Fact]
    public async Task The_whole_meals_cook_plan_takes_picks_given_for_a_dish_without_saving_them()
    {
        var api = await fixture.ApiClientAsync("parent");
        var (beef, meal, dish) = await MealWithVegetablesAsync(api);

        var response = await api.PostAsJsonAsync($"/v1/recipes/{beef}/cook-plan", new
        {
            servings = 6, mealEntryId = meal,
            dishPicks = new object[]
            {
                new { mealEntryId = dish, picks = new { names = new[] { "carrots", "pumpkin" } } },
                new { mealEntryId = Guid.NewGuid().ToString(), picks = new { names = new[] { "beef" } } }, // not a dish of this meal: ignored
            },
        }, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        Assert.Equal(["beef", "olive oil", "pumpkin", "carrots"], Names(JsonDocument.Parse(text).RootElement));

        // Nothing picked is a pick too.
        var none = await api.PostAsJsonAsync($"/v1/recipes/{beef}/cook-plan", new { servings = 6, mealEntryId = meal, dishPicks = new[] { new { mealEntryId = dish, picks = new { names = Array.Empty<string>() } } } }, Ct);
        Assert.Equal(["beef", "olive oil"], Names(JsonDocument.Parse(await none.Content.ReadAsStringAsync(Ct)).RootElement));

        // The dish's own picks are untouched: the GET plan still uses its defaults.
        var plan = await api.GetFromJsonAsync<JsonElement>($"/v1/recipes/{beef}/cook-plan?servings=6&mealEntryId={meal}", Ct);
        Assert.Equal(["beef", "olive oil", "pumpkin", "parsnips"], Names(plan));
    }

    [Fact]
    public async Task Too_many_dish_picks_are_refused()
    {
        var api = await fixture.ApiClientAsync("parent");
        var (beef, meal, dish) = await MealWithVegetablesAsync(api);
        var response = await api.PostAsJsonAsync($"/v1/recipes/{beef}/cook-plan", new
        {
            servings = 6, mealEntryId = meal,
            dishPicks = new[] { new { mealEntryId = dish, picks = new { names = Enumerable.Range(0, 101).Select(i => $"thing {i}").ToArray() } } },
        }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("dish_picks", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_whole_meal_cook_stores_the_picks_given_for_a_dish()
    {
        var api = await fixture.ApiClientAsync("parent");
        var (_, meal, dish) = await MealWithVegetablesAsync(api);
        var response = await api.PostAsJsonAsync("/v1/cook-sessions", new
        {
            mealEntryId = meal, servings = 6, dishPicks = new[] { new { mealEntryId = dish, picks = new { names = new[] { "carrots" } } } },
        }, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var session = JsonDocument.Parse(text).RootElement;
        Assert.Equal(["beef", "olive oil", "carrots"], Names(session.GetProperty("plan")));

        // Fixed at the start: every read re-plans with them.
        var again = await api.GetFromJsonAsync<JsonElement>($"/v1/cook-sessions/{session.GetProperty("id").GetString()}", Ct);
        Assert.Equal(["beef", "olive oil", "carrots"], Names(again.GetProperty("plan")));
    }
}
