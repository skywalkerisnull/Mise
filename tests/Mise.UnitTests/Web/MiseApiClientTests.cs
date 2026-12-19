using System.Net;
using Mise.Server.Web;

namespace Mise.UnitTests.Web;

public class MiseApiClientTests
{
    private sealed class Recorder : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!);
            var id = System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query).GetValues("recipeIds")![0];
            var body = $$"""{"warnings":[{"recipeId":"{{id}}","personId":"p","personName":"Ella","words":["peanut"]}]}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task Food_warnings_for_many_recipes_are_asked_in_batches_the_server_accepts()
    {
        // The add sheet asks about up to 200 recipes for everyone ticked: in one GET that passed Kestrel's 8 KB request
        // line and came back 414, so the sheet failed once the family had enough recipes.
        var recorder = new Recorder();
        var api = new MiseApiClient(new HttpClient(recorder) { BaseAddress = new Uri("http://mise.test/") });
        var recipes = Enumerable.Range(0, 200).Select(_ => Guid.CreateVersion7().ToString()).ToList();
        var people = Enumerable.Range(0, 20).Select(_ => Guid.CreateVersion7().ToString()).ToList();

        var warnings = await api.ListFoodWarningsAsync(recipes, people, TestContext.Current.CancellationToken);

        Assert.All(recorder.Requests, uri => Assert.True(uri.PathAndQuery.Length < 4096, $"{uri.PathAndQuery.Length} characters"));
        Assert.True(recorder.Requests.Count > 1);
        Assert.Equal(recorder.Requests.Count, warnings.Count); // every batch's warnings, together
        Assert.All(recorder.Requests, uri => Assert.Equal(20, System.Web.HttpUtility.ParseQueryString(uri.Query).GetValues("personIds")!.Length));
    }
}
