using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Google.Protobuf;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Household.V1;
using Mise.Contracts.Notifications.V1;
using Mise.Contracts.Pantry.V1;
using Mise.Contracts.Plans.V1;
using Mise.Contracts.Products.V1;
using Mise.Contracts.Recipes.V1;

namespace Mise.Server.Web;

/// <summary>The API refused the caller's token: the browser session must sign in again.</summary>
public sealed class ApiUnauthorizedException() : Exception("The API rejected the session's access token.");

/// <summary>The API forbade the call for the caller's role.</summary>
public sealed class ApiForbiddenException() : Exception("The API forbade the call.");

/// <summary>INVALID_ARGUMENT from the API, with its per-field messages.</summary>
public sealed class ApiValidationException(string message, IReadOnlyDictionary<string, string> fields) : Exception(message)
{
    public IReadOnlyDictionary<string, string> Fields { get; } = fields;
}

/// <summary>
/// The web front end's only way to the data: the API's transcoded REST/JSON routes, the same surface
/// the Coles extension uses. Messages are the proto-generated types, in proto3 JSON form.
/// </summary>
public sealed class MiseApiClient(HttpClient http)
{
    private static readonly JsonParser Parser = new(JsonParser.Settings.Default.WithIgnoreUnknownFields(true));

    public async Task<ListRecipesResponse> ListRecipesAsync(string? query, CancellationToken ct = default)
    {
        var url = "v1/recipes?pageSize=200" + (string.IsNullOrWhiteSpace(query) ? "" : "&query=" + Uri.EscapeDataString(query.Trim()));
        return await SendAsync<ListRecipesResponse>(HttpMethod.Get, url, null, ct);
    }

    public async Task<Recipe?> GetRecipeAsync(string id, CancellationToken ct = default)
    {
        try
        {
            return await SendAsync<Recipe>(HttpMethod.Get, $"v1/recipes/{Uri.EscapeDataString(id)}", null, ct);
        }
        catch (ApiNotFoundException)
        {
            return null;
        }
    }

    public Task<Recipe> CreateRecipeAsync(Recipe recipe, CancellationToken ct = default) =>
        SendAsync<Recipe>(HttpMethod.Post, "v1/recipes", recipe, ct);

    public Task<Recipe> UpdateRecipeAsync(Recipe recipe, CancellationToken ct = default) =>
        SendAsync<Recipe>(HttpMethod.Put, $"v1/recipes/{Uri.EscapeDataString(recipe.Id)}", recipe, ct);

    public async Task<bool> DeleteRecipeAsync(string id, CancellationToken ct = default)
    {
        try
        {
            await SendAsync<DeleteRecipeResponse>(HttpMethod.Delete, $"v1/recipes/{Uri.EscapeDataString(id)}", null, ct);
            return true;
        }
        catch (ApiNotFoundException)
        {
            return false;
        }
    }

    public async Task<Recipe> ImportRecipeAsync(string url, CancellationToken ct = default) =>
        (await SendAsync<ImportRecipeResponse>(HttpMethod.Post, "v1/recipes:import", new ImportRecipeRequest { Url = url }, ct)).Draft;

    public async Task<IReadOnlyList<Ingredient>> ParseIngredientsAsync(IEnumerable<string> lines, CancellationToken ct = default)
    {
        var request = new ParseIngredientsRequest();
        // Blank lines stay: one ends a "Pick from" group.
        request.Lines.AddRange(lines.Select(l => l.Trim()));
        if (request.Lines.All(l => l.Length == 0)) return [];
        return (await SendAsync<ParseIngredientsResponse>(HttpMethod.Post, "v1/ingredients:parse", request, ct)).Ingredients;
    }

    public Task<Week> GetWeekAsync(string weekStart, CancellationToken ct = default) =>
        SendAsync<Week>(HttpMethod.Get, $"v1/weeks/{Uri.EscapeDataString(weekStart)}", null, ct);

    public Task<MealEntry> CreateMealEntryAsync(MealEntry entry, CancellationToken ct = default) =>
        SendAsync<MealEntry>(HttpMethod.Post, "v1/meal-entries", entry, ct);

    /// <summary>One meal on several days at once (cooked once, each time, or from the freezer): all of it or none.</summary>
    public Task<PlanMealAcrossDaysResponse> PlanMealAcrossDaysAsync(PlanMealAcrossDaysRequest request, CancellationToken ct = default) =>
        SendAsync<PlanMealAcrossDaysResponse>(HttpMethod.Post, "v1/meal-entries:planAcross", request, ct);

    public async Task DeleteMealEntryAsync(string id, CancellationToken ct = default)
    {
        try
        {
            await SendAsync<DeleteMealEntryResponse>(HttpMethod.Delete, $"v1/meal-entries/{Uri.EscapeDataString(id)}", null, ct);
        }
        catch (ApiNotFoundException)
        {
            // Already gone: the outcome the caller wanted.
        }
    }

    public Task<MealEntry> VoteForMealEntryAsync(string id, CancellationToken ct = default) =>
        SendAsync<MealEntry>(HttpMethod.Post, $"v1/meal-entries/{Uri.EscapeDataString(id)}:vote", new VoteForMealEntryRequest(), ct);

    public Task<MealEntry> ChooseMealEntryAsync(string id, CancellationToken ct = default) =>
        SendAsync<MealEntry>(HttpMethod.Post, $"v1/meal-entries/{Uri.EscapeDataString(id)}:choose", new ChooseMealEntryRequest(), ct);

    public Task<MealEntry> CookMealEntryAsync(string id, CancellationToken ct = default) =>
        SendAsync<MealEntry>(HttpMethod.Post, $"v1/meal-entries/{Uri.EscapeDataString(id)}:cook", new CookMealEntryRequest(), ct);

    public Task<MealEntry> SkipMealEntryAsync(string id, string reason, CancellationToken ct = default) =>
        SendAsync<MealEntry>(HttpMethod.Post, $"v1/meal-entries/{Uri.EscapeDataString(id)}:skip", new SkipMealEntryRequest { Reason = reason }, ct);

    public Task<MealEntry> MoveMealEntryAsync(string id, string date, MealSlot slot, bool swap, string reason, CancellationToken ct = default) =>
        SendAsync<MealEntry>(HttpMethod.Post, $"v1/meal-entries/{Uri.EscapeDataString(id)}:move",
            new MoveMealEntryRequest { Date = date, Slot = slot, Swap = swap, Reason = reason }, ct);

    public Task<MealEntry> SetMealEntryEatersAsync(string id, IEnumerable<string> eaterIds, int servings, CancellationToken ct = default)
    {
        var request = new SetMealEntryEatersRequest { Servings = servings };
        request.EaterIds.AddRange(eaterIds);
        return SendAsync<MealEntry>(HttpMethod.Post, $"v1/meal-entries/{Uri.EscapeDataString(id)}:eaters", request, ct);
    }

    /// <summary>Sets what's picked from a recipe meal's pick groups; null puts the recipe's defaults back.</summary>
    public Task<MealEntry> SetMealEntryPicksAsync(string id, IEnumerable<string>? names, CancellationToken ct = default)
    {
        var request = new SetMealEntryPicksRequest();
        if (names is not null)
        {
            request.Picks = new IngredientPicks();
            request.Picks.Names.AddRange(names);
        }

        return SendAsync<MealEntry>(HttpMethod.Post, $"v1/meal-entries/{Uri.EscapeDataString(id)}:picks", request, ct);
    }

    /// <summary>Sets who's cooking a meal (person ids); empty clears it. A dish's id sets its meal's.</summary>
    public Task<MealEntry> SetMealEntryCooksAsync(string id, IEnumerable<string> personIds, CancellationToken ct = default)
    {
        var request = new SetMealEntryCooksRequest();
        request.PersonIds.AddRange(personIds);
        return SendAsync<MealEntry>(HttpMethod.Post, $"v1/meal-entries/{Uri.EscapeDataString(id)}:cooks", request, ct);
    }

    /// <summary>Sets when a meal is served (HH:mm); empty clears it. A dish's id sets its meal's.</summary>
    public Task<MealEntry> SetMealEntryServeTimeAsync(string id, string serveTime, CancellationToken ct = default) =>
        SendAsync<MealEntry>(HttpMethod.Post, $"v1/meal-entries/{Uri.EscapeDataString(id)}:serveTime",
            new SetMealEntryServeTimeRequest { ServeTime = serveTime }, ct);

    /// <summary>Sets how heavy a planned roast is (grams) and how well done; 0 grams clears both. A dish's id sets the dish's own.</summary>
    public Task<MealEntry> SetMealEntryRoastAsync(string id, int weightGrams, Mise.Contracts.Cooking.V1.Doneness doneness, CancellationToken ct = default) =>
        SendAsync<MealEntry>(HttpMethod.Post, $"v1/meal-entries/{Uri.EscapeDataString(id)}:roast",
            new SetMealEntryRoastRequest { WeightGrams = weightGrams, Doneness = doneness }, ct);

    public Task<MealEntry> SetMealEntryExtraToFreezeAsync(string id, int extraToFreeze, CancellationToken ct = default) =>
        SendAsync<MealEntry>(HttpMethod.Post, $"v1/meal-entries/{Uri.EscapeDataString(id)}:extraToFreeze",
            new SetMealEntryExtraToFreezeRequest { ExtraToFreeze = extraToFreeze }, ct);

    public async Task<IReadOnlyList<FreezerBatch>> ListFreezerBatchesAsync(bool includeEmpty = false, CancellationToken ct = default) =>
        (await SendAsync<ListFreezerBatchesResponse>(HttpMethod.Get, "v1/freezer-batches" + (includeEmpty ? "?includeEmpty=true" : ""), null, ct)).Batches;

    public Task<FreezerBatch> CreateFreezerBatchAsync(FreezerBatch batch, CancellationToken ct = default) =>
        SendAsync<FreezerBatch>(HttpMethod.Post, "v1/freezer-batches", batch, ct);

    public Task<FreezerBatch> UpdateFreezerBatchAsync(FreezerBatch batch, CancellationToken ct = default) =>
        SendAsync<FreezerBatch>(HttpMethod.Put, $"v1/freezer-batches/{Uri.EscapeDataString(batch.Id)}", batch, ct);

    public async Task DeleteFreezerBatchAsync(string id, CancellationToken ct = default)
    {
        try
        {
            await SendAsync<DeleteFreezerBatchResponse>(HttpMethod.Delete, $"v1/freezer-batches/{Uri.EscapeDataString(id)}", null, ct);
        }
        catch (ApiNotFoundException)
        {
            // Already gone.
        }
    }

    public async Task<IReadOnlyList<SavedMeal>> ListSavedMealsAsync(CancellationToken ct = default) =>
        (await SendAsync<ListSavedMealsResponse>(HttpMethod.Get, "v1/saved-meals", null, ct)).SavedMeals;

    public Task<SavedMeal> CreateSavedMealAsync(SavedMeal meal, CancellationToken ct = default) =>
        SendAsync<SavedMeal>(HttpMethod.Post, "v1/saved-meals", meal, ct);

    public Task<SavedMeal> UpdateSavedMealAsync(SavedMeal meal, CancellationToken ct = default) =>
        SendAsync<SavedMeal>(HttpMethod.Put, $"v1/saved-meals/{Uri.EscapeDataString(meal.Id)}", meal, ct);

    public async Task DeleteSavedMealAsync(string id, CancellationToken ct = default)
    {
        try
        {
            await SendAsync<DeleteSavedMealResponse>(HttpMethod.Delete, $"v1/saved-meals/{Uri.EscapeDataString(id)}", null, ct);
        }
        catch (ApiNotFoundException)
        {
            // Already gone.
        }
    }

    public Task<PlanSavedMealResponse> PlanSavedMealAsync(PlanSavedMealRequest request, CancellationToken ct = default) =>
        SendAsync<PlanSavedMealResponse>(HttpMethod.Post, "v1/meal-entries:planSaved", request, ct);

    public async Task<IReadOnlyList<TakeawayPlace>> ListTakeawayPlacesAsync(CancellationToken ct = default) =>
        (await SendAsync<ListTakeawayPlacesResponse>(HttpMethod.Get, "v1/takeaway-places", null, ct)).Places;

    public Task<TakeawayPlace> CreateTakeawayPlaceAsync(TakeawayPlace place, CancellationToken ct = default) =>
        SendAsync<TakeawayPlace>(HttpMethod.Post, "v1/takeaway-places", place, ct);

    public Task<TakeawayPlace> UpdateTakeawayPlaceAsync(TakeawayPlace place, CancellationToken ct = default) =>
        SendAsync<TakeawayPlace>(HttpMethod.Put, $"v1/takeaway-places/{Uri.EscapeDataString(place.Id)}", place, ct);

    public async Task DeleteTakeawayPlaceAsync(string id, CancellationToken ct = default)
    {
        try
        {
            await SendAsync<DeleteTakeawayPlaceResponse>(HttpMethod.Delete, $"v1/takeaway-places/{Uri.EscapeDataString(id)}", null, ct);
        }
        catch (ApiNotFoundException)
        {
            // Already gone.
        }
    }

    public async Task<IReadOnlyList<ProductLink>> ListProductLinksAsync(CancellationToken ct = default) =>
        (await SendAsync<ListProductLinksResponse>(HttpMethod.Get, "v1/product-links", null, ct)).Links;

    /// <summary>The recipes' ingredients with no product, and what each link covers.</summary>
    public Task<GetProductCoverageResponse> GetProductCoverageAsync(CancellationToken ct = default) =>
        SendAsync<GetProductCoverageResponse>(HttpMethod.Get, "v1/product-links:coverage", null, ct);

    /// <summary>Stops suggesting a link's product for <paramref name="ingredient"/>, or starts again.</summary>
    public Task SetProductNotSameAsync(string ingredient, string linkId, bool notSame, CancellationToken ct = default) =>
        SendAsync<SetProductNotSameResponse>(HttpMethod.Post, "v1/product-links:notSame", new SetProductNotSameRequest { Ingredient = ingredient, LinkId = linkId, NotSame = notSame }, ct);

    /// <summary>Coles products for <paramref name="query"/>, the likeliest first.</summary>
    public Task<SearchProductsResponse> SearchProductsAsync(string query, CancellationToken ct = default) =>
        SendAsync<SearchProductsResponse>(HttpMethod.Get, "v1/products:search?query=" + Uri.EscapeDataString(query), null, ct);

    public Task<ProductLink> CreateProductLinkAsync(ProductLink link, CancellationToken ct = default) =>
        SendAsync<ProductLink>(HttpMethod.Post, "v1/product-links", link, ct);

    public Task<ProductLink> UpdateProductLinkAsync(ProductLink link, CancellationToken ct = default) =>
        SendAsync<ProductLink>(HttpMethod.Put, $"v1/product-links/{Uri.EscapeDataString(link.Id)}", link, ct);

    public async Task DeleteProductLinkAsync(string id, CancellationToken ct = default)
    {
        try
        {
            await SendAsync<DeleteProductLinkResponse>(HttpMethod.Delete, $"v1/product-links/{Uri.EscapeDataString(id)}", null, ct);
        }
        catch (ApiNotFoundException)
        {
            // Already gone.
        }
    }

    public async Task<IReadOnlyList<PantryItem>> ListPantryItemsAsync(CancellationToken ct = default) =>
        (await SendAsync<ListPantryItemsResponse>(HttpMethod.Get, "v1/pantry-items", null, ct)).Items;

    public Task<PantryItem> CreatePantryItemAsync(PantryItem item, CancellationToken ct = default) =>
        SendAsync<PantryItem>(HttpMethod.Post, "v1/pantry-items", item, ct);

    public Task<PantryItem> UpdatePantryItemAsync(PantryItem item, CancellationToken ct = default) =>
        SendAsync<PantryItem>(HttpMethod.Put, $"v1/pantry-items/{Uri.EscapeDataString(item.Id)}", item, ct);

    public async Task DeletePantryItemAsync(string id, CancellationToken ct = default)
    {
        try
        {
            await SendAsync<DeletePantryItemResponse>(HttpMethod.Delete, $"v1/pantry-items/{Uri.EscapeDataString(id)}", null, ct);
        }
        catch (ApiNotFoundException)
        {
            // Already gone.
        }
    }

    public async Task<IReadOnlyList<RecipeMatch>> MatchRecipesAsync(IEnumerable<string> ingredients, CancellationToken ct = default)
    {
        var query = string.Join('&', ingredients.Select(i => "ingredients=" + Uri.EscapeDataString(i)));
        return (await SendAsync<MatchRecipesResponse>(HttpMethod.Get, "v1/recipes:match?" + query, null, ct)).Matches;
    }

    public async Task<IReadOnlyList<RoastProfile>> ListRoastProfilesAsync(CancellationToken ct = default) =>
        (await SendAsync<ListRoastProfilesResponse>(HttpMethod.Get, "v1/roast-profiles", null, ct)).Profiles;

    public async Task<RoastProfile?> GetRoastProfileAsync(string id, CancellationToken ct = default)
    {
        try
        {
            return await SendAsync<RoastProfile>(HttpMethod.Get, $"v1/roast-profiles/{Uri.EscapeDataString(id)}", null, ct);
        }
        catch (ApiNotFoundException)
        {
            return null;
        }
    }

    public Task<RoastProfile> CreateRoastProfileAsync(RoastProfile profile, CancellationToken ct = default) =>
        SendAsync<RoastProfile>(HttpMethod.Post, "v1/roast-profiles", profile, ct);

    public Task<RoastProfile> UpdateRoastProfileAsync(RoastProfile profile, CancellationToken ct = default) =>
        SendAsync<RoastProfile>(HttpMethod.Put, $"v1/roast-profiles/{Uri.EscapeDataString(profile.Id)}", profile, ct);

    public async Task DeleteRoastProfileAsync(string id, CancellationToken ct = default)
    {
        try
        {
            await SendAsync<DeleteRoastProfileResponse>(HttpMethod.Delete, $"v1/roast-profiles/{Uri.EscapeDataString(id)}", null, ct);
        }
        catch (ApiNotFoundException)
        {
        }
    }

    public Task<RoastPlan> PlanRoastAsync(string profileId, int weightGrams, Doneness doneness, DateTimeOffset? serveTime, CancellationToken ct = default)
    {
        var url = $"v1/roast-profiles/{Uri.EscapeDataString(profileId)}:plan?weightGrams={weightGrams}&doneness={CookingReflection.Descriptor.FindTypeByName<Google.Protobuf.Reflection.EnumDescriptor>("Doneness").FindValueByNumber((int)doneness).Name}";
        if (serveTime is { } serve) url += "&serveTime=" + Uri.EscapeDataString(serve.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture));
        return SendAsync<RoastPlan>(HttpMethod.Get, url, null, ct);
    }

    public Task<CookPlan> GetCookPlanAsync(string recipeId, int servings, int weightGrams, Doneness doneness,
        DateTimeOffset? serveTime, DateTimeOffset? startTime, CancellationToken ct = default, string? mealEntryId = null, int dishServings = 0,
        IngredientPicks? picks = null, IReadOnlyList<DishPicks>? dishPicks = null, IReadOnlyList<AdHocDish>? extraDishes = null)
    {
        // Picks for the meal's dishes, and dishes cooked with it, can't ride in a query string: the same call as a POST.
        if ((dishPicks is { Count: > 0 } && !string.IsNullOrEmpty(mealEntryId)) || extraDishes is { Count: > 0 })
        {
            var body = new GetCookPlanRequest
            {
                RecipeId = recipeId, Servings = servings, WeightGrams = weightGrams, Doneness = doneness, MealEntryId = mealEntryId ?? "", DishServings = dishServings, Picks = picks,
                ServeTime = serveTime is { } s ? Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(s) : null,
                StartTime = startTime is { } t ? Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(t) : null,
            };
            if (!string.IsNullOrEmpty(mealEntryId)) body.DishPicks.AddRange(dishPicks ?? []);
            body.ExtraDishes.AddRange(extraDishes ?? []);
            return SendAsync<CookPlan>(HttpMethod.Post, $"v1/recipes/{Uri.EscapeDataString(recipeId)}/cook-plan", body, ct);
        }

        static string Rfc3339(DateTimeOffset t) =>
            Uri.EscapeDataString(t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture));
        var url = $"v1/recipes/{Uri.EscapeDataString(recipeId)}/cook-plan?servings={servings}&weightGrams={weightGrams}&doneness={CookingReflection.Descriptor.FindTypeByName<Google.Protobuf.Reflection.EnumDescriptor>("Doneness").FindValueByNumber((int)doneness).Name}";
        if (serveTime is { } serve) url += "&serveTime=" + Rfc3339(serve);
        if (startTime is { } start) url += "&startTime=" + Rfc3339(start);
        if (!string.IsNullOrEmpty(mealEntryId)) url += $"&mealEntryId={Uri.EscapeDataString(mealEntryId)}&dishServings={dishServings}";
        // Nothing picked still has to say so: one blank name, which matches no line.
        if (picks is not null) url += string.Concat((picks.Names.Count == 0 ? [""] : picks.Names).Select(n => "&picks.names=" + Uri.EscapeDataString(n)));
        return SendAsync<CookPlan>(HttpMethod.Get, url, null, ct);
    }

    public Task<CookSession> StartCookSessionAsync(StartCookSessionRequest request, CancellationToken ct = default) =>
        SendAsync<CookSession>(HttpMethod.Post, "v1/cook-sessions", request, ct);

    /// <summary>The session, or null when there is no such session.</summary>
    public async Task<CookSession?> GetCookSessionAsync(string id, CancellationToken ct = default)
    {
        try
        {
            return await SendAsync<CookSession>(HttpMethod.Get, $"v1/cook-sessions/{Uri.EscapeDataString(id)}", null, ct);
        }
        catch (ApiNotFoundException)
        {
            return null;
        }
    }

    /// <summary>The active sessions started in the last 24 hours, newest first.</summary>
    public async Task<IReadOnlyList<CookSession>> ListCookSessionsAsync(CancellationToken ct = default) =>
        (await SendAsync<ListCookSessionsResponse>(HttpMethod.Get, "v1/cook-sessions", null, ct)).Sessions;

    public Task<CookSession> JoinCookSessionAsync(string id, CancellationToken ct = default) =>
        SendAsync<CookSession>(HttpMethod.Post, $"v1/cook-sessions/{Uri.EscapeDataString(id)}:join", new JoinCookSessionRequest { Id = id }, ct);

    public Task<CookSession> ClaimCookStepAsync(string id, int number, CancellationToken ct = default) =>
        SendAsync<CookSession>(HttpMethod.Post, $"{Session(id)}/steps/{number}:claim", new ClaimCookStepRequest { SessionId = id, Number = number }, ct);

    public Task<CookSession> ReleaseCookStepAsync(string id, int number, CancellationToken ct = default) =>
        SendAsync<CookSession>(HttpMethod.Post, $"{Session(id)}/steps/{number}:release", new ReleaseCookStepRequest { SessionId = id, Number = number }, ct);

    public Task<CookSession> CompleteCookStepAsync(string id, int number, bool reopen, CancellationToken ct = default) =>
        SendAsync<CookSession>(HttpMethod.Post, $"{Session(id)}/steps/{number}:complete",
            new CompleteCookStepRequest { SessionId = id, Number = number, Reopen = reopen }, ct);

    public Task<CookSession> TickCookIngredientAsync(string id, int index, bool ticked, CancellationToken ct = default) =>
        SendAsync<CookSession>(HttpMethod.Post, $"{Session(id)}/ingredients/{index}:tick",
            new TickCookIngredientRequest { SessionId = id, Index = index, Ticked = ticked }, ct);

    /// <summary>Starts (or resumes, or restarts) a timer: give <paramref name="timerId"/>, or <paramref name="step"/>, or a
    /// <paramref name="label"/> and <paramref name="minutes"/> for a free timer.</summary>
    public Task<CookSession> StartCookTimerAsync(string id, string? timerId, int? step, string? label, int? minutes, CancellationToken ct = default)
    {
        var request = new StartCookTimerRequest { SessionId = id, TimerId = timerId ?? "", StepNumber = step ?? 0, Label = label ?? "", Minutes = minutes ?? 0 };
        return SendAsync<CookSession>(HttpMethod.Post, $"{Session(id)}/timers:start", request, ct);
    }

    public Task<CookSession> PauseCookTimerAsync(string id, string timerId, CancellationToken ct = default) =>
        SendAsync<CookSession>(HttpMethod.Post, $"{Session(id)}/timers/{Uri.EscapeDataString(timerId)}:pause",
            new PauseCookTimerRequest { SessionId = id, TimerId = timerId }, ct);

    public Task<CookSession> ResetCookTimerAsync(string id, string timerId, CancellationToken ct = default) =>
        SendAsync<CookSession>(HttpMethod.Post, $"{Session(id)}/timers/{Uri.EscapeDataString(timerId)}:reset",
            new ResetCookTimerRequest { SessionId = id, TimerId = timerId }, ct);

    public Task<CookSession> StopCookTimerAsync(string id, string timerId, CancellationToken ct = default) =>
        SendAsync<CookSession>(HttpMethod.Post, $"{Session(id)}/timers/{Uri.EscapeDataString(timerId)}:stop",
            new StopCookTimerRequest { SessionId = id, TimerId = timerId }, ct);

    public Task<CookSession> FinishCookSessionAsync(string id, bool markCooked, int freeze, int perContainer, string part, string note, CancellationToken ct = default) =>
        SendAsync<CookSession>(HttpMethod.Post, $"v1/cook-sessions/{Uri.EscapeDataString(id)}:finish",
            new FinishCookSessionRequest { Id = id, MarkCooked = markCooked, FreezePortions = freeze, FreezePortionsPerContainer = perContainer, FreezePart = part, Note = note }, ct);

    private static string Session(string id) => $"v1/cook-sessions/{Uri.EscapeDataString(id)}";

    // Kitchen timers (KitchenTimerService): the household's free-form countdowns.
    public Task<ListKitchenTimersResponse> ListKitchenTimersAsync(CancellationToken ct = default) =>
        SendAsync<ListKitchenTimersResponse>(HttpMethod.Get, "v1/kitchen-timers", null, ct);

    public Task<KitchenTimer> CreateKitchenTimerAsync(string label, int seconds, string? cookSessionId, CancellationToken ct = default) =>
        SendAsync<KitchenTimer>(HttpMethod.Post, "v1/kitchen-timers",
            new CreateKitchenTimerRequest { Label = label, DurationSeconds = seconds, CookSessionId = cookSessionId ?? "" }, ct);

    public Task<KitchenTimer> PauseKitchenTimerAsync(string id, CancellationToken ct = default) =>
        SendAsync<KitchenTimer>(HttpMethod.Post, $"{TimerPath(id)}:pause", new PauseKitchenTimerRequest { Id = id }, ct);

    public Task<KitchenTimer> ResumeKitchenTimerAsync(string id, CancellationToken ct = default) =>
        SendAsync<KitchenTimer>(HttpMethod.Post, $"{TimerPath(id)}:resume", new ResumeKitchenTimerRequest { Id = id }, ct);

    public Task<KitchenTimer> AddKitchenTimerTimeAsync(string id, int seconds, CancellationToken ct = default) =>
        SendAsync<KitchenTimer>(HttpMethod.Post, $"{TimerPath(id)}:addTime", new AddKitchenTimerTimeRequest { Id = id, Seconds = seconds }, ct);

    public Task<KitchenTimer> DismissKitchenTimerAsync(string id, CancellationToken ct = default) =>
        SendAsync<KitchenTimer>(HttpMethod.Post, $"{TimerPath(id)}:dismiss", new DismissKitchenTimerRequest { Id = id }, ct);

    private static string TimerPath(string id) => $"v1/kitchen-timers/{Uri.EscapeDataString(id)}";

    public Task<ShoppingList> GetShoppingListAsync(string weekStart, CancellationToken ct = default) =>
        SendAsync<ShoppingList>(HttpMethod.Get, $"v1/weeks/{Uri.EscapeDataString(weekStart)}/shopping-list", null, ct);

    public Task SetShoppingItemsCheckedAsync(string weekStart, IEnumerable<string> keys, bool isChecked, CancellationToken ct = default) =>
        SendAsync<SetShoppingItemCheckedResponse>(HttpMethod.Post, $"v1/weeks/{Uri.EscapeDataString(weekStart)}/shopping-list:check",
            new SetShoppingItemCheckedRequest { WeekStart = weekStart, Keys = { keys }, Checked = isChecked }, ct);

    public Task SetShoppingListShoppedAsync(string weekStart, bool shopped, CancellationToken ct = default) =>
        SendAsync<SetShoppingListShoppedResponse>(HttpMethod.Post, $"v1/weeks/{Uri.EscapeDataString(weekStart)}/shopping-list:shopped",
            new SetShoppingListShoppedRequest { WeekStart = weekStart, Shopped = shopped }, ct);

    /// <summary>The address that adds what's still to send to the Coles trolley, remembered as sent.</summary>
    public Task<SendToColesResponse> SendToColesAsync(string weekStart, bool again, CancellationToken ct = default) =>
        SendAsync<SendToColesResponse>(HttpMethod.Post, $"v1/weeks/{Uri.EscapeDataString(weekStart)}/shopping-list:sendToColes",
            new SendToColesRequest { WeekStart = weekStart, Again = again }, ct);

    public async Task<IReadOnlyList<Person>> ListPeopleAsync(CancellationToken ct = default) =>
        (await SendAsync<ListPeopleResponse>(HttpMethod.Get, "v1/people", null, ct)).People;

    public async Task<Person?> GetPersonAsync(string id, CancellationToken ct = default)
    {
        try
        {
            return await SendAsync<Person>(HttpMethod.Get, $"v1/people/{Uri.EscapeDataString(id)}", null, ct);
        }
        catch (ApiNotFoundException)
        {
            return null;
        }
    }

    public Task<Person> CreatePersonAsync(Person person, CancellationToken ct = default) =>
        SendAsync<Person>(HttpMethod.Post, "v1/people", person, ct);

    public Task<Person> UpdatePersonAsync(Person person, CancellationToken ct = default) =>
        SendAsync<Person>(HttpMethod.Put, $"v1/people/{Uri.EscapeDataString(person.Id)}", person, ct);

    public async Task DeletePersonAsync(string id, CancellationToken ct = default)
    {
        try
        {
            await SendAsync<DeletePersonResponse>(HttpMethod.Delete, $"v1/people/{Uri.EscapeDataString(id)}", null, ct);
        }
        catch (ApiNotFoundException)
        {
            // Already gone.
        }
    }

    /// <summary>The caller's person, linked first if needed. Pass a token when there is no session yet (at sign-in).</summary>
    public Task<Person> ClaimMyPersonAsync(string? accessToken = null, CancellationToken ct = default) =>
        SendAsync<Person>(HttpMethod.Post, "v1/people:claim", new ClaimMyPersonRequest(), ct, accessToken);

    public Task<Person> UnlinkPersonAsync(string id, CancellationToken ct = default) =>
        SendAsync<Person>(HttpMethod.Post, $"v1/people/{Uri.EscapeDataString(id)}:unlink", new UnlinkPersonRequest(), ct);

    public Task<Person> LinkPersonAsync(string id, string fromPersonId, CancellationToken ct = default) =>
        SendAsync<Person>(HttpMethod.Post, $"v1/people/{Uri.EscapeDataString(id)}:link", new LinkPersonRequest { FromPersonId = fromPersonId }, ct);

    public Task<Person> MergePeopleAsync(string id, string otherId, CancellationToken ct = default) =>
        SendAsync<Person>(HttpMethod.Post, $"v1/people/{Uri.EscapeDataString(id)}:merge", new MergePeopleRequest { OtherId = otherId }, ct);

    public Task<Absence> SetAbsenceAsync(Absence absence, CancellationToken ct = default) =>
        SendAsync<Absence>(HttpMethod.Post, "v1/absences", absence, ct);

    public Task ClearAbsenceAsync(string personId, string date, MealSlot slot, CancellationToken ct = default) =>
        SendAsync<ClearAbsenceResponse>(HttpMethod.Post, "v1/absences:clear", new ClearAbsenceRequest { PersonId = personId, Date = date, Slot = slot }, ct);

    public async Task<IReadOnlyList<Absence>> ListAbsencesAsync(string start, string end, CancellationToken ct = default) =>
        (await SendAsync<ListAbsencesResponse>(HttpMethod.Get,
            $"v1/absences?startDate={Uri.EscapeDataString(start)}&endDate={Uri.EscapeDataString(end)}", null, ct)).Absences;

    /// <summary>How many recipes one food-warnings GET asks about, so its query stays well inside the server's request line limit.</summary>
    private const int FoodWarningsBatch = 40;

    /// <summary>
    /// Allergy and dislike warnings for the recipes, for the given people or, when none are given, everyone. Many recipes
    /// are asked about in batches (one GET each), so the query never outgrows the request line (414).
    /// </summary>
    public async Task<IReadOnlyList<FoodWarning>> ListFoodWarningsAsync(IEnumerable<string> recipeIds, IEnumerable<string>? personIds, CancellationToken ct = default)
    {
        var people = string.Concat((personIds ?? []).Select(id => "&personIds=" + Uri.EscapeDataString(id)));
        var warnings = new List<FoodWarning>();
        foreach (var batch in recipeIds.Chunk(FoodWarningsBatch))
        {
            var query = string.Join('&', batch.Select(id => "recipeIds=" + Uri.EscapeDataString(id))) + people;
            warnings.AddRange((await SendAsync<ListFoodWarningsResponse>(HttpMethod.Get, "v1/food-warnings?" + query, null, ct)).Warnings);
        }

        return warnings;
    }

    // Notifications: the caller's own devices and preferences.

    public async Task<string> GetVapidPublicKeyAsync(CancellationToken ct = default) =>
        (await SendAsync<GetVapidPublicKeyResponse>(HttpMethod.Get, "v1/push-config", null, ct)).PublicKey;

    public Task<PushDevice> CreatePushDeviceAsync(PushDevice device, CancellationToken ct = default) =>
        SendAsync<PushDevice>(HttpMethod.Post, "v1/push-devices", device, ct);

    public async Task<IReadOnlyList<PushDevice>> ListPushDevicesAsync(CancellationToken ct = default) =>
        (await SendAsync<ListPushDevicesResponse>(HttpMethod.Get, "v1/push-devices", null, ct)).Devices;

    public Task<PushDevice> UpdatePushDeviceAsync(string id, bool? enabled, string? label, CancellationToken ct = default)
    {
        var request = new UpdatePushDeviceRequest();
        if (enabled is { } on) request.Enabled = on;
        if (label is not null) request.Label = label;
        return SendAsync<PushDevice>(HttpMethod.Patch, $"v1/push-devices/{Uri.EscapeDataString(id)}", request, ct);
    }

    public Task DeletePushDeviceAsync(string id, CancellationToken ct = default) =>
        SendAsync<DeletePushDeviceResponse>(HttpMethod.Delete, $"v1/push-devices/{Uri.EscapeDataString(id)}", null, ct);

    public Task<NotificationPreferences> GetNotificationPreferencesAsync(CancellationToken ct = default) =>
        SendAsync<NotificationPreferences>(HttpMethod.Get, "v1/notification-preferences", null, ct);

    /// <summary>Turns the kinds given on or off and, when given, sets the thaw lead; the rest stay.</summary>
    public Task<NotificationPreferences> UpdateNotificationPreferencesAsync(IEnumerable<(string Kind, bool Enabled)> kinds, ThawLead? thawLead, CancellationToken ct = default)
    {
        var request = new UpdateNotificationPreferencesRequest { ThawLead = thawLead };
        request.Kinds.AddRange(kinds.Select(k => new NotificationKindSetting { Kind = k.Kind, Enabled = k.Enabled }));
        return SendAsync<NotificationPreferences>(HttpMethod.Post, "v1/notification-preferences", request, ct);
    }

    public Task<SendTestNotificationResponse> SendTestNotificationAsync(CancellationToken ct = default) =>
        SendAsync<SendTestNotificationResponse>(HttpMethod.Post, "v1/push-devices:test", new SendTestNotificationRequest(), ct);

    private async Task<T> SendAsync<T>(HttpMethod method, string url, IMessage? body, CancellationToken ct, string? accessToken = null) where T : IMessage, new()
    {
        using var request = new HttpRequestMessage(method, url);
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        if (body is not null)
        {
            request.Content = new StringContent(JsonFormatter.Default.Format(body), Encoding.UTF8, "application/json");
        }

        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        switch (response.StatusCode)
        {
            case HttpStatusCode.Unauthorized: throw new ApiUnauthorizedException();
            case HttpStatusCode.Forbidden: throw new ApiForbiddenException();
            case HttpStatusCode.NotFound: throw new ApiNotFoundException();
            case HttpStatusCode.BadRequest: throw ToValidation(text);
        }

        response.EnsureSuccessStatusCode();
        return Parser.Parse<T>(text.Length == 0 ? "{}" : text);
    }

    /// <summary>Reads google.rpc.Status JSON, pulling BadRequest field violations out of its details.</summary>
    private static ApiValidationException ToValidation(string json)
    {
        var fields = new Dictionary<string, string>();
        var message = "The request was invalid.";
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("message", out var m) && m.GetString() is { Length: > 0 } msg) message = msg;
            if (doc.RootElement.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Array)
            {
                foreach (var detail in details.EnumerateArray())
                {
                    if (!detail.TryGetProperty("fieldViolations", out var violations)) continue;
                    foreach (var v in violations.EnumerateArray())
                    {
                        var field = v.TryGetProperty("field", out var f) ? f.GetString() ?? "" : "";
                        var description = v.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";
                        fields[field] = description;
                    }
                }
            }
        }
        catch (JsonException)
        {
        }

        return new ApiValidationException(message, fields);
    }

    public sealed class ApiNotFoundException() : Exception("Not found.");
}

/// <summary>Forwards the signed-in browser session's access token, or an MCP caller's own, to the API as a bearer token.</summary>
public sealed class AccessTokenHandler(IHttpContextAccessor accessor) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        // A token set by the caller (the sign-in in progress has no session yet) is left alone.
        if (request.Headers.Authorization is null && accessor.HttpContext is { } mcp && Auth.AuthSetup.IsMcpRequest(mcp.Request))
        {
            // An MCP tool acts as whoever called it, with the token they sent (already checked), never as a browser session.
            if (AuthenticationHeaderValue.TryParse(mcp.Request.Headers.Authorization, out var caller)) request.Headers.Authorization = caller;
        }
        else if (request.Headers.Authorization is null
            && accessor.HttpContext is { } context
            && await context.GetTokenAsync(CookieAuthenticationDefaults.AuthenticationScheme, "access_token") is { Length: > 0 } token)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await base.SendAsync(request, ct);
    }
}
