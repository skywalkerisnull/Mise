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
        var trolley = ColesTrolleyLink.Build([Item("arborio rice", "5988586", 2), Item("beef mince", "8465788", 3)], []);

        Assert.Equal("https://coles.com.au/ext-cart?cid=partner:referral:recipes&product_ids=5988586_2,8465788_3", ColesTrolleyLink.Url(trolley.Lines, "partner"));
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
        ], []);

        Assert.Equal(["1", "5"], trolley.Lines.Select(l => l.Stockcode));
        Assert.Equal(["onions", "bread"], trolley.LeftOut);
        Assert.Equal(1, trolley.ToCheck);
    }

    [Fact]
    public void The_same_product_is_one_line_and_an_unknown_number_of_packs_is_one()
    {
        var trolley = ColesTrolleyLink.Build([Item("cheese", "7", 2), Item("grated cheese", "7"), Item("ham", "8"), Item("water", "9", 999)], []);

        Assert.Equal([("7", 3, true), ("8", 1, true), ("9", 99, false)], trolley.Lines.Select(l => (l.Stockcode, l.Quantity, l.QuantityUnknown)));
    }

    [Fact]
    public void Whats_been_sent_isnt_sent_again_only_what_was_added_since()
    {
        ColesTrolleyLine[] sent = [new() { Stockcode = "1", Name = "Rice", Quantity = 2 }, new() { Stockcode = "2", Name = "Mince", Quantity = 1 }, new() { Stockcode = "9", Name = "Gone", Quantity = 1 }];

        var trolley = ColesTrolleyLink.Build([Item("rice", "1", 2), Item("mince", "2", 3), Item("ham", "8", 1)], sent);

        Assert.Equal([("2", 2), ("8", 1)], trolley.Lines.Select(l => (l.Stockcode, l.Quantity)));
        Assert.Equal(3, trolley.Sent.Count);
        // Needing fewer than were sent sends nothing.
        Assert.Empty(ColesTrolleyLink.Build([Item("rice", "1", 1)], sent).Lines);
    }

    [Fact]
    public void Nothing_can_break_out_of_the_link()
    {
        Assert.StartsWith("https://coles.com.au/ext-cart?cid=a%26b%3Dc:referral", ColesTrolleyLink.Url([], "a&b=c"));
        Assert.Equal(["odd"], ColesTrolleyLink.Build([Item("odd", "1_9,2", 1)], []).LeftOut);
    }
}
