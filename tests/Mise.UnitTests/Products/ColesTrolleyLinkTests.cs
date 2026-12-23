using Mise.Contracts.Plans.V1;
using Mise.Contracts.Products.V1;
using Mise.Server.Coles;

namespace Mise.UnitTests.Products;

public class ColesTrolleyLinkTests
{
    private static ShoppingItem Item(string name, string code = "", int packs = 0, Store store = Store.Coles, bool ticked = false,
        ShoppingItemCheck check = ShoppingItemCheck.Unspecified, bool answered = false)
    {
        var item = new ShoppingItem { Key = name + "#" + code, Name = name, Checked = ticked, Check = check, Answered = answered };
        if (code.Length > 0) item.Product = new ShoppingProduct { Store = store, Stockcode = code, Name = $"Coles {name}", Packs = packs };
        return item;
    }

    [Fact]
    public void The_link_names_the_partner_and_each_product_with_its_packs()
    {
        var trolley = ColesTrolleyLink.Build([Item("arborio rice", "5988586", 2), Item("beef mince", "8465788", 3)], "partner");

        Assert.Equal("https://coles.com.au/ext-cart?cid=partner:referral:recipes&product_ids=5988586_2,8465788_3", trolley.Url);
        Assert.Equal(["Coles arborio rice", "Coles beef mince"], trolley.Lines.Select(l => l.Name));
        Assert.Empty(trolley.LeftOut);
    }

    [Fact]
    public void Only_whats_still_to_buy_from_Coles_goes()
    {
        var trolley = ColesTrolleyLink.Build(
        [
            Item("rice", "1", 1), Item("eggs", "2", 1, ticked: true), Item("onions"), Item("bread", "3", 1, Store.Woolworths),
            Item("salt", "4", 1, check: ShoppingItemCheck.Staple), Item("flour", "5", 1, check: ShoppingItemCheck.Staple, answered: true),
        ], "partner");

        Assert.Equal(["1", "5"], trolley.Lines.Select(l => l.Stockcode));
        Assert.Equal(["onions", "bread"], trolley.LeftOut);
        Assert.Equal(1, trolley.ToCheck);
    }

    [Fact]
    public void The_same_product_is_one_line_and_an_unknown_number_of_packs_is_one()
    {
        var trolley = ColesTrolleyLink.Build([Item("cheese", "7", 2), Item("grated cheese", "7"), Item("ham", "8"), Item("water", "9", 999)], "partner");

        Assert.Equal([("7", 3, true), ("8", 1, true), ("9", 99, false)], trolley.Lines.Select(l => (l.Stockcode, l.Quantity, l.QuantityUnknown)));
    }

    [Fact]
    public void Nothing_to_send_or_no_partner_makes_no_link_and_nothing_can_break_out_of_it()
    {
        Assert.Equal("", ColesTrolleyLink.Build([Item("onions")], "partner").Url);
        Assert.Equal("", ColesTrolleyLink.Build([Item("rice", "1", 1)], " ").Url);
        Assert.StartsWith("https://coles.com.au/ext-cart?cid=a%26b%3Dc:referral", ColesTrolleyLink.Build([Item("rice", "1", 1)], "a&b=c").Url);
        Assert.Equal(["odd"], ColesTrolleyLink.Build([Item("odd", "1_9,2", 1)], "partner").LeftOut);
    }
}
