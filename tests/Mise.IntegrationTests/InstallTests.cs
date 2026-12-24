using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Mise.IntegrationTests;

/// <summary>What a phone needs to install Mise and open it offline, all without a session.</summary>
[Collection(MiseCollection.Name)]
public partial class InstallTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [GeneratedRegex("<script src=\"(js/[^\"?]+)\\?v=[0-9a-f]{12}\"")]
    private static partial Regex Scripts();

    [GeneratedRegex("name=\"mise-version\" content=\"([0-9a-f]{12})\"")]
    private static partial Regex Version();

    [Fact]
    public async Task The_manifest_names_the_app_and_its_icons_exist()
    {
        var client = await fixture.ApiClientAsync(null);
        var response = await client.GetAsync("/manifest.webmanifest", Ct);

        Assert.Equal("application/manifest+json", response.Content.Headers.ContentType?.MediaType);
        var manifest = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal(("Mise", "standalone", "/plan"), ((string)manifest["name"]!, (string)manifest["display"]!, (string)manifest["start_url"]!));
        foreach (var icon in manifest["icons"]!.AsArray().Select(i => (string)i!["src"]!).Append("/icons/apple-touch-icon.png"))
        {
            var png = await client.GetAsync(icon, Ct);
            Assert.Equal((HttpStatusCode.OK, "image/png"), (png.StatusCode, png.Content.Headers.ContentType?.MediaType));
        }
    }

    [Theory]
    [InlineData("/apple-touch-icon.png", "/icons/apple-touch-icon.png")]
    [InlineData("/apple-touch-icon-precomposed.png", "/icons/apple-touch-icon.png")]
    [InlineData("/favicon.ico", "/icons/favicon-32.png")]
    public async Task Browsers_that_look_for_the_icon_at_its_usual_address_find_it(string usual, string icon)
    {
        var client = await fixture.ApiClientAsync(null); // the phone asks without the session
        var response = await client.GetAsync(usual, Ct);
        Assert.Equal((HttpStatusCode.OK, "image/png"), (response.StatusCode, response.Content.Headers.ContentType?.MediaType));
        Assert.Equal(await client.GetByteArrayAsync(icon, Ct), await response.Content.ReadAsByteArrayAsync(Ct));
    }

    [Fact]
    public async Task A_page_shared_to_the_app_opens_the_product_form_but_only_for_a_parent()
    {
        var manifest = JsonNode.Parse(await (await fixture.ApiClientAsync(null)).GetStringAsync("/manifest.webmanifest", Ct))!;
        var target = manifest["share_target"]!;
        Assert.Equal("GET", (string)target["method"]!);
        var shared = $"{(string)target["action"]!}?{(string)target["params"]!["text"]!}={Uri.EscapeDataString("Cocoa https://www.coles.com.au/product/coles-cocoa-powder-250g-1838060")}";

        var parent = await fixture.PageClientAsync($"Sharer{Guid.NewGuid():N}"[..14]);
        var form = await parent.GetAsync(shared, Ct);
        Assert.StartsWith("/products/new?", form.Headers.Location!.OriginalString, StringComparison.Ordinal);
        var html = await parent.GetStringAsync(form.Headers.Location, Ct);
        Assert.Contains("value=\"Coles cocoa powder 250g\"", html, StringComparison.Ordinal);

        var child = await fixture.PageClientAsync($"child-{Guid.NewGuid():N}"[..14]);
        Assert.DoesNotContain("/products/new", (await child.GetAsync(shared, Ct)).Headers.Location?.OriginalString ?? "", StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, (await (await fixture.ApiClientAsync(null)).GetAsync(shared, Ct)).StatusCode);
    }

    [Fact]
    public async Task The_service_worker_saves_every_script_the_pages_load()
    {
        var anonymous = await fixture.ApiClientAsync(null);
        var worker = await anonymous.GetStringAsync("/sw.js", Ct);
        var page = await fixture.PageClientAsync($"Installer{Guid.NewGuid():N}"[..14]);
        var scripts = Scripts().Matches(await page.GetStringAsync("/plan", Ct)).Select(m => "/" + m.Groups[1].Value).ToList();

        Assert.Contains("/js/pwa.js", scripts);
        Assert.All(scripts, s => Assert.Contains($"'{s}'", worker, StringComparison.Ordinal));
        // One missing file and the worker never installs.
        foreach (var file in Regex.Matches(worker[worker.IndexOf("const FILES", StringComparison.Ordinal)..worker.IndexOf("];", StringComparison.Ordinal)], "'(/[^']+)'").Select(m => m.Groups[1].Value))
        {
            Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync(file, Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task Every_response_says_which_build_answered_and_files_are_checked_each_time()
    {
        var client = await fixture.ApiClientAsync(null);
        var page = await fixture.PageClientAsync($"Installer{Guid.NewGuid():N}"[..14]);
        var version = Version().Match(await page.GetStringAsync("/plan", Ct)).Groups[1].Value;

        Assert.Equal(12, version.Length);
        foreach (var url in new[] { "/health/live", "/sw.js", "/js/pwa.js", "/css/mise.css", "/v1/recipes", "/nothing-here.js" })
        {
            Assert.Equal(version, Assert.Single((await client.GetAsync(url, Ct)).Headers.GetValues("X-Mise")));
        }

        // The worker has the build written in, so a deploy changes it.
        var worker = await client.GetAsync("/sw.js", Ct);
        Assert.Contains($"const VERSION = '{version}';", await worker.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal((true, "text/javascript"), (worker.Headers.CacheControl?.NoCache, worker.Content.Headers.ContentType?.MediaType));

        Assert.True((await client.GetAsync("/css/mise.css", Ct)).Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task A_file_asked_for_by_its_content_is_kept_for_good()
    {
        var client = await fixture.ApiClientAsync(null);
        var page = await (await fixture.PageClientAsync($"Installer{Guid.NewGuid():N}"[..14])).GetStringAsync("/cook", Ct);
        var files = Regex.Matches(page, "(?:src|href)=\"((?:js|css)/[^\"]+)\"").Select(m => m.Groups[1].Value).ToList();

        Assert.Contains(files, f => f.StartsWith("css/mise.css?v=", StringComparison.Ordinal));
        Assert.Contains(files, f => f.StartsWith("js/signalr.min.js?v=", StringComparison.Ordinal));
        foreach (var file in files) Assert.Contains("immutable", (await client.GetAsync("/" + file, Ct)).Headers.CacheControl?.ToString(), StringComparison.Ordinal);
        // Another build's: what's here now, and not to be kept as that.
        Assert.True((await client.GetAsync("/css/mise.css?v=000000000000", Ct)).Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task A_page_says_how_long_it_took_and_only_members_report_timings()
    {
        var page = await fixture.PageClientAsync($"Installer{Guid.NewGuid():N}"[..14]);
        var plan = await page.GetAsync("/plan", Ct);
        Assert.Matches(@"^app;dur=\d+\.\d$", Assert.Single(plan.Headers.GetValues("Server-Timing")));

        var report = new StringContent("""{"path":"/plan","tap":180,"worker":2,"fetch":3,"ttfb":90,"server":40,"end":95,"interactive":120,"paint":140}""", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.NoContent, (await page.PostAsync("/timing", report, Ct)).StatusCode);
        var anonymous = await fixture.ApiClientAsync(null);
        Assert.NotEqual(HttpStatusCode.NoContent, (await anonymous.PostAsync("/timing", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"), Ct)).StatusCode);
    }
}
