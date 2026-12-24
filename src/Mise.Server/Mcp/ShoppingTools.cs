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

    [Rpc("GetShoppingList")]
    [McpServerTool(Name = "get_shopping_list", Title = "The shopping list", ReadOnly = true, OpenWorld = false)]
    [Description("What the week's planned meals need. checked means got it, or already at home (onHand says where). It's built from the plan: to add or drop something, change the meals.")]
    public async Task<string> List([Description(AnyDate)] string? date = null, CancellationToken ct = default)
    {
        var list = await api.GetShoppingListAsync(Start(date), ct);
        list.Meals.Clear(); // get_week has them
        foreach (var item in list.Items) item.Shares.Clear();
        return McpJson.Of(list);
    }

    [Rpc("SetShoppingItemChecked")]
    [McpServerTool(Name = "check_shopping_items", Title = "Tick shopping items", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Ticks items off the week's list, or unticks them.")]
    public async Task<string> Check([Description("The items' keys, from get_shopping_list.")] string[] keys, bool isChecked = true, [Description(AnyDate)] string? date = null, CancellationToken ct = default)
    {
        await api.SetShoppingItemsCheckedAsync(Start(date), keys, isChecked, ct);
        return isChecked ? "Ticked." : "Unticked.";
    }

    [Rpc("SetShoppingListShopped")]
    [McpServerTool(Name = "set_week_shopped", Title = "Shopping is done", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Marks the week's shopping as done, or not.")]
    public async Task<string> Shopped(bool shopped = true, [Description(AnyDate)] string? date = null, CancellationToken ct = default)
    {
        await api.SetShoppingListShoppedAsync(Start(date), shopped, ct);
        return shopped ? "Marked as shopped." : "Marked as not shopped yet.";
    }

    [Rpc("SendToColes")]
    [McpServerTool(Name = "send_to_coles", Title = "Send to Coles", Destructive = false, OpenWorld = false)]
    [Description("Gives a link that adds what's still to buy to the Coles trolley of whoever opens it, and counts it as sent: give the person the link to open. Coles adds to what's in the trolley, so later calls give only what's new. get_shopping_list's colesTrolley says what would go. Parents only.")]
    public async Task<string> SendToColes([Description(AnyDate)] string? date = null,
        [Description("True sends everything again, for when it never arrived. It doubles what did.")] bool again = false, CancellationToken ct = default) =>
        McpJson.Of(await api.SendToColesAsync(Start(date), again, ct));

    [Rpc("ListProductLinks")]
    [McpServerTool(Name = "list_products", Title = "Shop products", ReadOnly = true, OpenWorld = false)]
    [Description("The shop product each ingredient is bought as, with pack sizes.")]
    public async Task<string> Products(CancellationToken ct) => McpJson.Of(("products", await api.ListProductLinksAsync(ct)));

    [Rpc("GetProductCoverage")]
    [McpServerTool(Name = "list_unlinked_ingredients", Title = "Ingredients without a product", ReadOnly = true, OpenWorld = false)]
    [Description("The recipes' ingredients with no shop product yet, the most used first, with products already linked to something similar (similarLinkIds, from list_products); and which ingredients each link covers. Ask before treating a similar one as the same, then link it with link_product. Name one ingredient to see the recipes using it and how each writes it.")]
    public async Task<string> Coverage([Description("Only this ingredient, with its recipes.")] string? ingredient = null, CancellationToken ct = default)
    {
        var all = await api.GetProductCoverageAsync(ct);
        if (!string.IsNullOrWhiteSpace(ingredient))
        {
            var plain = Mise.Server.Products.IngredientNames.Plain(ingredient);
            return McpJson.Of(("unlinked", all.Unlinked.Where(u => u.Names.Any(IsIt))), ("linked", all.Linked.Where(l => l.Names.Any(IsIt))));
            bool IsIt(string name) => Mise.Server.Products.IngredientNames.Plain(name) == plain;
        }

        // Every recipe of every ingredient is too much at once.
        foreach (var unlinked in all.Unlinked) unlinked.Uses.Clear();
        foreach (var linked in all.Linked) linked.Uses.Clear();
        return McpJson.Of(all);
    }

    [Rpc("SetProductNotSame")]
    [McpServerTool(Name = "set_product_not_same", Title = "Not the same ingredient", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Says an ingredient isn't the same as one a product is linked for, so list_unlinked_ingredients stops suggesting it; or takes that back. Parents only.")]
    public async Task<string> NotSame([Description("The ingredient without a product.")] string ingredient, [Description("The suggested link, from similarLinkIds.")] string productLinkId,
        [Description("False suggests it again.")] bool notSame = true, CancellationToken ct = default)
    {
        await api.SetProductNotSameAsync(ingredient, productLinkId, notSame, ct);
        return notSame ? "Won't be suggested again." : "Suggested again.";
    }

    [Rpc("SearchProducts")]
    [McpServerTool(Name = "search_coles_products", Title = "Search Coles products", ReadOnly = true, OpenWorld = true)]
    [Description("Looks for an ingredient among Coles products, the likeliest first, with sizes and guide prices in cents. Link one with link_product, using its url, packQuantity and packUnit.")]
    public async Task<string> SearchProducts([Description("Like \"cocoa powder\".")] string query, CancellationToken ct = default)
    {
        var found = await api.SearchProductsAsync(query, ct);
        return McpJson.Of(("searchedFor", found.Query), ("products", found.Products));
    }

    [Rpc("CreateProductLink")]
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

    [Rpc("UpdateProductLink")]
    [McpServerTool(Name = "update_product", Title = "Change a product link", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Changes a product link: its address, name, pack size, or whether it's the one usually bought. Only what's given changes.")]
    public async Task<string> Update([Description("From list_products.")] string productLinkId, string? url = null, string? name = null,
        [Description("How much one pack holds, in packUnit.")] double? packQuantity = null, [Description("g, kg, ml or l; empty for a count of items.")] string? packUnit = null,
        bool? usual = null, CancellationToken ct = default)
    {
        var link = (await api.ListProductLinksAsync(ct)).FirstOrDefault(p => p.Id == productLinkId) ?? throw new ModelContextProtocol.McpException("Not found: check the id with list_products.");
        if (url is not null) link.Url = url;
        if (name is not null) link.Name = name;
        if (packQuantity is { } quantity) link.PackQuantity = quantity;
        if (packUnit is not null) link.PackUnit = packUnit;
        if (usual is { } u) link.Usual = u;
        return McpJson.Of(await api.UpdateProductLinkAsync(link, ct));
    }

    [Rpc("DeleteProductLink")]
    [McpServerTool(Name = "unlink_product", Title = "Remove a product link", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Removes a product link.")]
    public async Task<string> Unlink([Description("From list_products.")] string productLinkId, CancellationToken ct)
    {
        await api.DeleteProductLinkAsync(productLinkId, ct);
        return "Removed.";
    }
}
