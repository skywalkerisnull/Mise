using System.ComponentModel;
using Mise.Contracts.Products.V1;
using Mise.Server.Plans;
using Mise.Server.Web;
using ModelContextProtocol.Server;

namespace Mise.Server.Mcp;

/// <summary>The week's shopping list, and the shop products things are bought as.</summary>
[McpServerToolType]
internal sealed class ShoppingTools(MiseApiClient api, TimeProvider clock, IConfiguration configuration)
{
    private const string AnyDate = "Any date in the week, YYYY-MM-DD. Leave out for this week.";

    private string Start(string? date) => Weeks.ToText(Weeks.StartOf(Weeks.TryParse(date, out var d) ? d
        : string.IsNullOrEmpty(date) ? Weeks.Today(clock, configuration)
        : throw new ModelContextProtocol.McpException("Give the date as YYYY-MM-DD.")));

    [McpServerTool(Name = "get_shopping_list", Title = "The shopping list", ReadOnly = true, OpenWorld = false)]
    [Description("What the week's planned meals need. checked means got it, or already at home (onHand says where). It's built from the plan: to add or drop something, change the meals.")]
    public async Task<string> List([Description(AnyDate)] string? date = null, CancellationToken ct = default)
    {
        var list = await api.GetShoppingListAsync(Start(date), ct);
        list.Meals.Clear(); // get_week has them
        foreach (var item in list.Items) item.Shares.Clear();
        return McpJson.Of(list);
    }

    [McpServerTool(Name = "check_shopping_items", Title = "Tick shopping items", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Ticks items off the week's list, or unticks them.")]
    public async Task<string> Check([Description("The items' keys, from get_shopping_list.")] string[] keys, bool isChecked = true, [Description(AnyDate)] string? date = null, CancellationToken ct = default)
    {
        await api.SetShoppingItemsCheckedAsync(Start(date), keys, isChecked, ct);
        return isChecked ? "Ticked." : "Unticked.";
    }

    [McpServerTool(Name = "set_week_shopped", Title = "Shopping is done", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Marks the week's shopping as done, or not.")]
    public async Task<string> Shopped(bool shopped = true, [Description(AnyDate)] string? date = null, CancellationToken ct = default)
    {
        await api.SetShoppingListShoppedAsync(Start(date), shopped, ct);
        return shopped ? "Marked as shopped." : "Marked as not shopped yet.";
    }

    [McpServerTool(Name = "list_products", Title = "Shop products", ReadOnly = true, OpenWorld = false)]
    [Description("The shop product each ingredient is bought as, with pack sizes.")]
    public async Task<string> Products(CancellationToken ct) => McpJson.Of(("products", await api.ListProductLinksAsync(ct)));

    [McpServerTool(Name = "link_product", Title = "Link a shop product", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Says which shop product an ingredient is bought as, from its page's address. The shop, name and pack size are read from the address when they can be. Linking again at the same shop replaces the link.")]
    public async Task<string> Link(
        string ingredient,
        [Description("The product page's full address.")] string url,
        string? name = null,
        [Description("How much one pack holds, in packUnit.")] double packQuantity = 0,
        [Description("g, kg, ml or l; leave out for a count of items.")] string? packUnit = null,
        [Description("Only for this recipe, instead of everywhere.")] string? recipeId = null,
        [Description("Make it the one usually bought.")] bool usual = false,
        CancellationToken ct = default) =>
        McpJson.Of(await api.CreateProductLinkAsync(new ProductLink
        {
            Ingredient = ingredient, Url = url, Name = name ?? "", PackQuantity = packQuantity, PackUnit = packQuantity > 0 ? packUnit ?? "" : "", RecipeId = recipeId ?? "", Usual = usual,
        }, ct));

    [McpServerTool(Name = "unlink_product", Title = "Remove a product link", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Removes a product link.")]
    public async Task<string> Unlink([Description("From list_products.")] string productLinkId, CancellationToken ct)
    {
        await api.DeleteProductLinkAsync(productLinkId, ct);
        return "Removed.";
    }
}
