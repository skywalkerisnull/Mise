using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

[Collection(MiseCollection.Name)]
public class AbsencesApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    // Each test uses its own far-future week; people are unique per test too.
    private static DateOnly FreshWeek() => new DateOnly(2031, 1, 4).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd");

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static async Task<List<string>> FieldViolationsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        return body["details"]!.AsArray()
            .SelectMany(d => d!["fieldViolations"]?.AsArray() ?? [])
            .Select(v => v!["field"]!.GetValue<string>())
            .ToList();
    }

    private static string Text(JsonNode node, string name) => node[name]?.GetValue<string>() ?? "";

    private static async Task<string> PersonAsync(HttpClient parent, string name, string role = "HOUSEHOLD_ROLE_CHILD") =>
        Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/people", new { name, role, portion = 0.75 }, Ct)), "id");

    private static Task<HttpResponseMessage> SetAsync(HttpClient client, string personId, DateOnly date, string slot = "MEAL_SLOT_DINNER", string note = "") =>
        client.PostAsJsonAsync("/v1/absences", new { personId, date = D(date), slot, note }, Ct);

    private static Task<HttpResponseMessage> ClearAsync(HttpClient client, string personId, DateOnly date, string slot = "MEAL_SLOT_DINNER") =>
        client.PostAsJsonAsync("/v1/absences:clear", new { personId, date = D(date), slot }, Ct);

    private static async Task<List<JsonNode>> ListAsync(HttpClient client, DateOnly start, string? personId = null) =>
        ((await ReadAsync(await client.GetAsync($"/v1/absences?startDate={D(start)}&endDate={D(start.AddDays(6))}", Ct)))["absences"]?.AsArray() ?? [])
        .Select(a => a!)
        .Where(a => personId is null || Text(a, "personId") == personId)
        .ToList();

    [Fact]
    public async Task A_parent_marks_anyone_out_and_back_in()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var week = FreshWeek();
        var friday = week.AddDays(6);
        var name = $"Ivo{Tag()}";
        var ivo = await PersonAsync(parent, name);

        var set = await ReadAsync(await SetAsync(parent, ivo, friday, note: " At Nan's "));
        Assert.Equal("At Nan's", Text(set, "note"));
        Assert.Equal(name, Text(set, "personName"));

        var listed = Assert.Single(await ListAsync(parent, week, ivo));
        Assert.Equal(D(friday), Text(listed, "date"));
        Assert.Equal("MEAL_SLOT_DINNER", Text(listed, "slot"));
        Assert.Equal(name, Text(listed, "personName"));
        Assert.Equal("At Nan's", Text(listed, "note"));

        await ReadAsync(await SetAsync(parent, ivo, friday, note: "At Gran's"));
        Assert.Equal("At Gran's", Text(Assert.Single(await ListAsync(parent, week, ivo)), "note"));

        Assert.Equal(HttpStatusCode.OK, (await ClearAsync(parent, ivo, friday)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ClearAsync(parent, ivo, friday)).StatusCode);
        Assert.Empty(await ListAsync(parent, week, ivo));
    }

    [Fact]
    public async Task A_child_can_mark_themselves_out()
    {
        var child = await fixture.ApiClientAsync("child", $"Kid{Tag()}");
        var me = Text(await ReadAsync(await child.PostAsJsonAsync("/v1/people:claim", new { }, Ct)), "id");
        var week = FreshWeek();

        await ReadAsync(await SetAsync(child, me, week, "MEAL_SLOT_LUNCH", "Footy"));
        Assert.Equal("Footy", Text(Assert.Single(await ListAsync(child, week, me)), "note"));
        Assert.Equal(HttpStatusCode.OK, (await ClearAsync(child, me, week, "MEAL_SLOT_LUNCH")).StatusCode);
        Assert.Empty(await ListAsync(child, week, me));
    }

    [Fact]
    public async Task A_child_cannot_mark_someone_else_out()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child", $"Kid{Tag()}");
        var week = FreshWeek();
        var ivo = await PersonAsync(parent, $"Ivo{Tag()}");

        Assert.Equal(HttpStatusCode.Forbidden, (await SetAsync(child, ivo, week)).StatusCode);
        Assert.Empty(await ListAsync(parent, week, ivo));

        await ReadAsync(await SetAsync(parent, ivo, week));
        Assert.Equal(HttpStatusCode.Forbidden, (await ClearAsync(child, ivo, week)).StatusCode);
        Assert.Single(await ListAsync(parent, week, ivo));
    }

    [Fact]
    public async Task An_unknown_person_or_slot_is_refused()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var week = FreshWeek();
        var ivo = await PersonAsync(parent, $"Ivo{Tag()}");

        Assert.Equal(["person_id"], await FieldViolationsAsync(await SetAsync(parent, Guid.NewGuid().ToString(), week)));
        Assert.Equal(["slot"], await FieldViolationsAsync(await SetAsync(parent, ivo, week, "MEAL_SLOT_UNSPECIFIED")));
        Assert.Equal(["note"], await FieldViolationsAsync(await SetAsync(parent, ivo, week, note: new string('a', 81))));
        Assert.Empty(await ListAsync(parent, week, ivo));
    }

    [Fact]
    public async Task Absence_ranges_are_capped()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var start = FreshWeek();

        Assert.Equal(HttpStatusCode.OK, (await parent.GetAsync($"/v1/absences?startDate={D(start)}&endDate={D(start.AddDays(61))}", Ct)).StatusCode);
        Assert.Equal(["end_date"], await FieldViolationsAsync(await parent.GetAsync($"/v1/absences?startDate={D(start)}&endDate={D(start.AddDays(62))}", Ct)));
    }

    [Fact]
    public async Task Removing_a_person_removes_their_absences()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var week = FreshWeek();
        var ivo = await PersonAsync(parent, $"Ivo{Tag()}");
        await ReadAsync(await SetAsync(parent, ivo, week));

        await ReadAsync(await parent.DeleteAsync($"/v1/people/{ivo}", Ct));
        Assert.Empty(await ListAsync(parent, week, ivo));
    }

    [Fact]
    public async Task Merging_moves_absences_without_doubling()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var week = FreshWeek();
        var (thursday, friday) = (week.AddDays(5), week.AddDays(6));
        var a = await PersonAsync(parent, $"Ivo{Tag()}");
        var b = await PersonAsync(parent, $"Ada{Tag()}");
        await ReadAsync(await SetAsync(parent, a, friday, note: "Kept"));
        await ReadAsync(await SetAsync(parent, b, friday, note: "Dropped"));
        await ReadAsync(await SetAsync(parent, b, thursday, note: "Moved"));

        await ReadAsync(await parent.PostAsJsonAsync($"/v1/people/{a}:merge", new { otherId = b }, Ct));

        var kept = await ListAsync(parent, week, a);
        Assert.Equal([(D(thursday), "Moved"), (D(friday), "Kept")], kept.Select(x => (Text(x, "date"), Text(x, "note"))));
        Assert.Empty(await ListAsync(parent, week, b));
    }
}
