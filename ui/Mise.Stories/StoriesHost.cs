using BlazingStory.Components;
using Mise.Stories.Components.Pages;

namespace Mise.Stories;

/// <summary>
/// Builds the catalogue's web host: BlazingStory's explorer in interactive server mode (ADR-0005, this project
/// only), a fixed clock, Brisbane time, and the app's stylesheet and font.
/// </summary>
public static class StoriesHost
{
    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Mise:TimeZone"] = "Australia/Brisbane",
        });

        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddSingleton<TimeProvider, FixedClock>();

        var app = builder.Build();

        app.UseAntiforgery();
        // Registers _framework/blazor.web.js and the catalogue's own wwwroot with their real content types;
        // without it BlazingStory's catch-all route answers them with the explorer's HTML.
        app.MapStaticAssets();
        MiseAssets.Map(app);
        app.MapRazorComponents<BlazingStoryServerComponent<IndexPage, IFramePage>>()
            .AddInteractiveServerRenderMode();

        return app;
    }
}
