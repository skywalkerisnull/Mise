using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Mise.IntegrationTests;

/// <summary>What a phone saves, and the changes it sends later.</summary>
[Collection(MiseCollection.Name)]
public class OfflineDataTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private async Task<HttpClient> ParentAsync() => await fixture.PageClientAsync($"Offline{Guid.NewGuid():N}"[..14]);

    private static async Task<string> TokenAsync(HttpClient client) =>
        Regex.Match(await client.GetStringAsync("/pantry", Ct), "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;

    private static async Task<HttpResponseMessage> AddAsync(HttpClient client, string token, string name, Guid change)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/pantry")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token, ["name"] = name, ["location"] = "1" }),
        };
        request.Headers.Add("X-Mise-Change", change.ToString());
        return await client.SendAsync(request, Ct);
    }

    [Fact]
    public async Task A_change_sent_twice_is_done_once_and_a_failed_one_can_be_sent_again()
    {
        var client = await ParentAsync();
        var name = $"twice{Guid.NewGuid():N}"[..12];
        var change = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(client, "not a token", name, change)).StatusCode);
        var token = await TokenAsync(client);
        await AddAsync(client, token, name, change);
        Assert.Equal(HttpStatusCode.NoContent, (await AddAsync(client, token, name, change)).StatusCode);

        Assert.Single(Regex.Matches(await client.GetStringAsync("/pantry", Ct), $"row__title\">{name}<"));
    }

    [Fact]
    public async Task The_data_needs_a_sign_in_and_every_address_it_lists_opens()
    {
        var anonymous = await fixture.ApiClientAsync(null);
        Assert.NotEqual(HttpStatusCode.OK, (await anonymous.GetAsync("/offline/data", Ct)).StatusCode);

        var client = await ParentAsync();
        var data = JsonNode.Parse(await client.GetStringAsync("/offline/data", Ct))!;
        var saves = data["saves"]!.AsArray().Select(s => (string)s!["url"]!).ToList();
        Assert.Contains("/pantry", saves);
        Assert.Equal(saves.Count, saves.Distinct().Count());
        foreach (var url in saves.Where(u => !u.Contains("recipes/", StringComparison.Ordinal)).Concat(saves.Where(u => u.Contains("recipes/", StringComparison.Ordinal)).Take(4)))
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(url, Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task A_stamp_changes_only_with_what_it_is_for()
    {
        var client = await ParentAsync();
        async Task<Dictionary<string, string>> StampsAsync() => JsonNode.Parse(await client.GetStringAsync("/offline/data", Ct))!["saves"]!.AsArray()
            .ToDictionary(s => (string)s!["url"]!, s => (string)s!["stamp"]!);

        var before = await StampsAsync();
        await AddAsync(client, await TokenAsync(client), $"stamp{Guid.NewGuid():N}"[..12], Guid.NewGuid());
        var after = await StampsAsync();

        Assert.NotEqual(before["/pantry"], after["/pantry"]);
        Assert.Equal(before["/freezer"], after["/freezer"]);
        Assert.Equal(before["/recipes"], after["/recipes"]);
    }

    [Fact]
    public async Task The_first_page_after_signing_in_sets_the_antiforgery_cookie_even_with_no_form_on_it()
    {
        // Otherwise the pages saved side by side each set their own, and the next form posted is refused.
        var client = await fixture.PageClientAsync("child-" + Guid.NewGuid().ToString("N")[..8]);
        var page = await client.GetAsync("/recipes", Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains(page.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [], c => c.StartsWith("mise.af=", StringComparison.Ordinal));
    }
}
