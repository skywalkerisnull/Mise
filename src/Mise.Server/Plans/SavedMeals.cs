using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Plans.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Auth;
using Mise.Server.Data;
using Mise.Server.Infrastructure;
using Npgsql;

namespace Mise.Server.Plans;

/// <summary>Rules for saved meals. Pure.</summary>
public static class SavedMealRules
{
    public const int NameMax = 80, DishesMax = 12;

    /// <summary>Problems with a saved meal, keyed by proto field name; empty when it's fine. Whether the recipes exist is the handler's check.</summary>
    public static Dictionary<string, string> Validate(SavedMeal meal)
    {
        var errors = new Dictionary<string, string>();
        var name = meal.Name.Trim();
        if (name.Length == 0) errors["name"] = "Give the meal a name.";
        else if (name.Length > NameMax) errors["name"] = "Keep the name to 80 characters.";

        if (meal.Dishes.Count == 0) errors["dishes"] = "Add at least one dish.";
        else if (meal.Dishes.Count > DishesMax) errors["dishes"] = "Keep it to 12 dishes.";
        else if (meal.Dishes.Any(d => d.RecipeId.Length == 0 && d.Title.Trim().Length == 0)) errors["dishes"] = "Each dish needs a recipe or a name.";
        else if (meal.Dishes.Any(d => d.RecipeId.Length == 0 && d.Title.Trim().Length > MealKinds.NoteMax)) errors["dishes"] = "Keep each dish under 200 characters.";
        else if (meal.Dishes.Any(d => !System.Enum.IsDefined(d.Course))) errors["dishes"] = "Choose entrée, main, sauce, side or dessert.";
        return errors;
    }

    /// <summary>The dishes with the one the rest are served with first: the first main, else the first dish.</summary>
    public static IReadOnlyList<T> MainFirst<T>(IReadOnlyList<T> dishes, Func<T, Course> course)
    {
        var main = 0;
        for (var i = dishes.Count - 1; i >= 0; i--)
        {
            if (course(dishes[i]) == Course.Main) main = i;
        }

        return [.. dishes.Skip(main).Take(1), .. dishes.Where((_, i) => i != main)];
    }
}

/// <summary>Hand-written handlers behind the generated <c>SavedMealService</c> base.</summary>
[Authorize(Policy = MisePolicies.Member)]
public sealed class SavedMealGrpcService(MiseDbContext db, TimeProvider clock) : SavedMealService.SavedMealServiceBase
{
    public override async Task<ListSavedMealsResponse> ListSavedMeals(ListSavedMealsRequest request, ServerCallContext context)
    {
        var meals = await Query().AsNoTracking().ToListAsync(context.CancellationToken);
        var response = new ListSavedMealsResponse();
        response.SavedMeals.AddRange(meals.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).Select(ToContract));
        return response;
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<CreateSavedMealResponse> CreateSavedMeal(CreateSavedMealRequest request, ServerCallContext context)
    {
        var entity = new SavedMealEntity { Id = Guid.CreateVersion7(), Name = "", NameKey = "", CreatedAt = clock.GetUtcNow() };
        db.SavedMeals.Add(entity);
        return new CreateSavedMealResponse { SavedMeal = await ApplyAsync(entity, request.SavedMeal, context.CancellationToken) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<UpdateSavedMealResponse> UpdateSavedMeal(UpdateSavedMealRequest request, ServerCallContext context)
    {
        var id = Guid.TryParse(request.SavedMeal?.Id, out var guid) ? guid : throw RpcErrors.NotFound("Saved meal");
        var entity = await Query().FirstOrDefaultAsync(m => m.Id == id, context.CancellationToken) ?? throw RpcErrors.NotFound("Saved meal");
        return new UpdateSavedMealResponse { SavedMeal = await ApplyAsync(entity, request.SavedMeal, context.CancellationToken) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<DeleteSavedMealResponse> DeleteSavedMeal(DeleteSavedMealRequest request, ServerCallContext context)
    {
        var id = Guid.TryParse(request.Id, out var guid) ? guid : throw RpcErrors.NotFound("Saved meal");
        if (await db.SavedMeals.Where(m => m.Id == id).ExecuteDeleteAsync(context.CancellationToken) == 0) throw RpcErrors.NotFound("Saved meal");
        return new DeleteSavedMealResponse();
    }

    private IQueryable<SavedMealEntity> Query() => db.SavedMeals.Include(m => m.Dishes.OrderBy(d => d.Position)).ThenInclude(d => d.Recipe);

    private async Task<SavedMeal> ApplyAsync(SavedMealEntity entity, SavedMeal? input, CancellationToken ct)
    {
        if (input is null) throw RpcErrors.Invalid("saved_meal", "A meal is required.");
        var errors = SavedMealRules.Validate(input);
        var name = input.Name.Trim();
        var key = TakeawayRules.NameKey(name);
        if (!errors.ContainsKey("name") && await db.SavedMeals.AnyAsync(m => m.NameKey == key && m.Id != entity.Id, ct)) errors["name"] = Duplicate(name);

        var ids = input.Dishes.Where(d => d.RecipeId.Length > 0).Select(d => Guid.TryParse(d.RecipeId, out var id) ? id : Guid.Empty).Distinct().ToList();
        var recipes = await db.Recipes.AsNoTracking().Where(r => ids.Contains(r.Id)).Select(r => new { r.Id, r.Title }).ToDictionaryAsync(r => r.Id, r => r.Title, ct);
        if (recipes.Count < ids.Count) errors.TryAdd("dishes", "One of those recipes doesn't exist.");
        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        entity.Name = name;
        entity.NameKey = key;
        entity.UpdatedAt = clock.GetUtcNow();
        db.SavedMealDishes.RemoveRange(entity.Dishes);
        entity.Dishes.Clear();
        foreach (var (dish, position) in input.Dishes.Select((d, i) => (d, i)))
        {
            Guid? recipeId = dish.RecipeId.Length > 0 ? Guid.Parse(dish.RecipeId) : null;
            db.SavedMealDishes.Add(new SavedMealDishEntity
            {
                Id = Guid.CreateVersion7(), SavedMealId = entity.Id, Position = (short)position, RecipeId = recipeId,
                Title = recipeId is { } id ? recipes[id] : dish.Title.Trim(), Course = (short)dish.Course,
            });
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw RpcErrors.Invalid("name", Duplicate(name));
        }

        return ToContract(await Query().AsNoTracking().FirstAsync(m => m.Id == entity.Id, ct));
    }

    private static string Duplicate(string name) => $"You already have a meal called {name}.";

    private static SavedMeal ToContract(SavedMealEntity m)
    {
        var meal = new SavedMeal { Id = m.Id.ToString(), Name = m.Name, CreateTime = Timestamp.FromDateTimeOffset(m.CreatedAt) };
        meal.Dishes.AddRange(m.Dishes.OrderBy(d => d.Position).Select(d => new SavedDish
        {
            RecipeId = d.RecipeId?.ToString() ?? "", Title = d.Recipe?.Title ?? d.Title, Course = (Course)(d.Course != 0 ? d.Course : d.Recipe?.Course ?? 0),
        }));
        return meal;
    }
}
