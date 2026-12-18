using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Mise.Server.Web;

namespace Mise.UnitTests.Web;

public class AccessTokenHandlerTests
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    /// <summary>A browser session whose cookie holds <paramref name="token"/> as its access token.</summary>
    private static HttpMessageInvoker Invoker(string token, Action<HttpRequestMessage> seen)
    {
        var services = new ServiceCollection().AddSingleton<IAuthenticationService>(new SessionWith(token)).BuildServiceProvider();
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { RequestServices = services } };
        return new HttpMessageInvoker(new AccessTokenHandler(accessor) { InnerHandler = new Capture(seen) });
    }

    [Fact]
    public async Task The_session_token_is_forwarded_as_a_bearer()
    {
        AuthenticationHeaderValue? sent = null;
        using var invoker = Invoker("session-token", r => sent = r.Headers.Authorization);

        await invoker.SendAsync(new HttpRequestMessage(HttpMethod.Get, "http://api/v1/people"), Ct);

        Assert.Equal("Bearer session-token", sent?.ToString());
    }

    [Fact]
    public async Task A_token_already_on_the_request_is_kept()
    {
        AuthenticationHeaderValue? sent = null;
        using var invoker = Invoker("session-token", r => sent = r.Headers.Authorization);
        var request = new HttpRequestMessage(HttpMethod.Post, "http://api/v1/people:claim");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "fresh-sign-in-token");

        await invoker.SendAsync(request, Ct);

        Assert.Equal("Bearer fresh-sign-in-token", sent?.ToString());
    }

    private sealed class Capture(Action<HttpRequestMessage> seen) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            seen(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private sealed class SessionWith(string token) : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
        {
            var properties = new AuthenticationProperties();
            properties.StoreTokens([new AuthenticationToken { Name = "access_token", Value = token }]);
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity("cookie")), properties, scheme ?? "cookie");
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }

        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }
}
