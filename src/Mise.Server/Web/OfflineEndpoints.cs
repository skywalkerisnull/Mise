using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Google.Protobuf;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Auth;
using Mise.Server.Infrastructure;
using Mise.Server.Plans;

namespace Mise.Server.Web;

/// <summary>
/// What a phone keeps for when Mise can't be reached (ADR-0006, ADR-0007). <c>/offline/data</c> is everything the offline
/// cook (<c>js/offline-cook.js</c>) works from, less the recipes, and lists every address <c>sw.js</c> should save with a
/// stamp that changes when its content would. <c>/offline/recipes/{id}</c> is one recipe. Messages are in proto3 JSON, as
/// the API gives them.
/// </summary>
internal static class OfflineEndpoints
{
    private static readonly JsonFormatter Json = new(JsonFormatter.Settings.Default.WithFormatDefaultValues(true));

    public static void MapOfflineEndpoints(this WebApplication app)
    {
        app.MapGet("/offline/data", async (HttpContext http, MiseApiClient api, TimeProvider clock, IConfiguration configuration, CancellationToken ct) =>
        {
            var today = Weeks.Today(clock, configuration);
            var start = Weeks.StartOf(today);
            DateOnly[] starts = [start, start.AddDays(7)];
            var weeks = new List<Week>();
            foreach (var s in starts) weeks.Add(await api.GetWeekAsync(Weeks.ToText(s), ct));
            var people = await api.ListPeopleAsync(ct);
            var profiles = await api.ListRoastProfilesAsync(ct);
            var recipes = (await api.ListRecipesAsync(null, ct)).Recipes;
            var freezer = await api.ListFreezerBatchesAsync(false, ct);
            var sessions = (await api.ListCookSessionsAsync(ct)).Where(s => s.State == CookSessionState.Active).ToList();

            var entries = weeks.SelectMany(w => w.Entries).ToList();
            var household = string.Join("|", people.Select(p => p.ToString())) + string.Join("|", profiles.Select(p => p.ToString()))
                + Weeks.ToText(today) + SignedIn.Name(http.User) + PlanView.IsParent(http.User) + http.Request.Cookies[Theme.CookieName]
                + PlanRanges.Name(PlanRanges.FromRequest(http.Request));
            var plan = household + string.Join("|", weeks.Select(w => w.ToString()));
            var recipeStamp = recipes.ToDictionary(r => r.Id, r => Stamp(r.ToString(), household));

            // In the order they matter if the phone goes out of range part way: this week's meals first.
            var saves = new JsonArray();
            void Save(string url, string stamp) => saves.Add(new JsonObject { ["url"] = url, ["stamp"] = stamp });
            var cooking = sessions.Select(s => s.RecipeId)
                .Concat(entries.Where(e => e.Status is MealEntryStatus.Planned or MealEntryStatus.Candidate).OrderBy(e => e.Date, StringComparer.Ordinal)
                    .SelectMany(e => new[] { e.RecipeId, e.FinishRecipeId }))
                .Where(id => id.Length > 0).Distinct().ToList();
            foreach (var id in cooking.Concat(recipes.Select(r => r.Id)).Distinct())
            {
                if (!recipeStamp.TryGetValue(id, out var stamp)) stamp = Stamp(id, household);
                Save($"/offline/recipes/{id}", stamp);
                Save($"/recipes/{id}", stamp);
            }

            var first = cooking.Count * 2;
            var days = starts.SelectMany(s => Enumerable.Range(0, 7).Select(s.AddDays)).Where(d => d >= today).ToList();
            foreach (var (d, i) in days.Select((d, i) => (d, i)))
            {
                saves.Insert(first + i, new JsonObject { ["url"] = $"/plan/{Weeks.ToText(Weeks.StartOf(d))}/day/{Weeks.ToText(d)}", ["stamp"] = Stamp(plan) });
            }

            Save("/recipes", Stamp(household, string.Concat(recipeStamp.Values)));
            Save("/freezer", Stamp(household, string.Join("|", freezer.Select(b => b.ToString())), string.Concat(recipeStamp.Values)));
            Save("/pantry", Stamp(household, string.Join("|", (await api.ListPantryItemsAsync(ct)).Select(i => i.ToString()))));
            Save("/takeaway", Stamp(household, string.Join("|", (await api.ListTakeawayPlacesAsync(ct)).Select(i => i.ToString()))));
            Save("/people", Stamp(household));
            Save("/more", Stamp(household));
            if (PlanView.IsParent(http.User)) Save("/roasts", Stamp(household));

            var data = new JsonObject
            {
                ["today"] = Weeks.ToText(today),
                ["zone"] = Weeks.Zone(configuration).Id,
                ["user"] = SignedIn.Key(http.User),
                ["me"] = people.FirstOrDefault(p => p.IsMe)?.Id,
                ["parent"] = PlanView.IsParent(http.User),
                ["people"] = Array(people),
                ["profiles"] = Array(profiles),
                ["entries"] = Array(entries),
                ["sessions"] = Array(sessions),
                ["freezer"] = Array(freezer),
                ["recipes"] = new JsonArray([.. recipes.Select(r => new JsonObject { ["id"] = r.Id, ["title"] = r.Title, ["servings"] = r.Servings })]),
                ["saves"] = saves,
            };
            http.Response.Headers.CacheControl = "no-store";
            return Results.Text(data.ToJsonString(), "application/json");
        }).RequireAuthorization(MisePolicies.Member);

        app.MapGet("/offline/recipes/{id}", async (string id, HttpContext http, MiseApiClient api, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return await api.GetRecipeAsync(id, ct) is { } recipe ? Results.Text(Json.Format(recipe), "application/json") : Results.NotFound();
        }).RequireAuthorization(MisePolicies.Member);

        // A cook started on the phone carries on at this address once Mise is back. The page itself holds nothing of ours.
        app.MapGet("/cook/offline", (IWebHostEnvironment env, HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-cache";
            return Results.File(env.WebRootFileProvider.GetFileInfo("offline-cook.html").PhysicalPath!, "text/html; charset=utf-8");
        }).RequireAuthorization(MisePolicies.Member);
    }

    private static JsonArray Array(IEnumerable<IMessage> messages) => new([.. messages.Select(m => JsonNode.Parse(Json.Format(m)))]);

    private static string Stamp(params string[] parts) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(AppVersion.Id + string.Join("\n", parts))))[..16].ToString(CultureInfo.InvariantCulture);
}
