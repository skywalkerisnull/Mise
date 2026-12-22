using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Mise.UnitTests.Ui;

/// <summary>
/// Renders a static-SSR component to HTML with the framework's <see cref="HtmlRenderer"/> and parses it with
/// AngleSharp. Returns a wrapper <c>div</c> holding the rendered fragment.
/// </summary>
internal static class UiRenderer
{
    public static async Task<IElement> RenderAsync<TComponent>(IDictionary<string, object?>? parameters = null,
        Action<IServiceCollection>? configure = null)
        where TComponent : IComponent
    {
        var services = new ServiceCollection();
        services.AddLogging();
        configure?.Invoke(services);
        services.AddSingleton<AntiforgeryStateProvider, TestAntiforgeryStateProvider>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var view = parameters is null ? ParameterView.Empty : ParameterView.FromDictionary(parameters);
            var output = await renderer.RenderComponentAsync<TComponent>(view);
            return output.ToHtmlString();
        });

        var document = new HtmlParser().ParseDocument("<!DOCTYPE html><html><body><div id=\"ui-root\"></div></body></html>");
        var wrapper = document.GetElementById("ui-root")!;
        var nodes = new HtmlParser().ParseFragment(html, wrapper);
        foreach (var node in nodes.ToArray())
        {
            wrapper.AppendChild(node);
        }
        return wrapper;
    }

    /// <summary>A text-only <see cref="RenderFragment"/> for ChildContent-style parameters.</summary>
    public static RenderFragment Text(string text) => b => b.AddContent(0, text);

    private sealed class TestAntiforgeryStateProvider : AntiforgeryStateProvider
    {
        public override AntiforgeryRequestToken? GetAntiforgeryToken() =>
            new("t", "__RequestVerificationToken");
    }
}
