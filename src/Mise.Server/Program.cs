using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Mise.Server.Auth;
using Mise.Server.Data;
using Mise.Server.Infrastructure;
using Mise.Server.Mcp;
using Mise.Server.Plans;
using Mise.Server.Recipes;
using Mise.Server.Web;
using Mise.Server.Web.Components;

var builder = WebApplication.CreateBuilder(args);

builder.AddMiseTelemetry();
builder.Services.AddSingleton(_ => Hosting.BuildDataSource(builder.Configuration));
builder.Services.AddDbContext<MiseDbContext>((sp, o) => o.UseNpgsql(sp.GetRequiredService<Npgsql.NpgsqlDataSource>()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<AssetVersions>();
builder.Services.AddMiseForwardedHeaders(builder.Configuration);
builder.Services.AddMiseDataProtection(builder.Configuration);
builder.Services.AddMiseAuth(builder.Configuration);
builder.Services.Configure<Mise.Server.Coles.ColesOptions>(builder.Configuration.GetSection(Mise.Server.Coles.ColesOptions.Section));
builder.Services.AddScoped<Mise.Server.Household.PersonDirectory>();
builder.Services.AddScoped<Mise.Server.Plans.MealServings>();
builder.Services.AddScoped<Mise.Server.Plans.MealCooking>();
builder.Services.AddScoped<Mise.Server.Cooking.CookSessionStore>();
builder.Services.AddSingleton<Mise.Server.Cooking.CookSessionNotifier>();
// Web Push notifications: the timed ones every 30 s, plan activity as it happens, each sent once (notifications_sent).
builder.Services.AddSingleton<Mise.Server.Notifications.VapidKeys>();
builder.Services.AddSingleton<Mise.Server.Notifications.NotificationQueue>();
builder.Services.AddScoped<Mise.Server.Notifications.NotificationSender>();
builder.Services.AddScoped<Mise.Server.Notifications.NotificationScheduler>();
builder.Services.AddScoped<Mise.Server.Notifications.PlanActivityNotices>();
builder.Services.AddHostedService<Mise.Server.Notifications.NotificationWorker>();
// The endpoint came from a browser: connect only to public addresses (SafeHttp), as for recipe imports.
builder.Services.AddHttpClient<Mise.Server.Notifications.IPushTransport, Mise.Server.Notifications.WebPushTransport>(c => c.Timeout = TimeSpan.FromSeconds(15))
    .ConfigurePrimaryHttpMessageHandler(SafeHttp.CreateHandler);
builder.Services.AddSingleton<Mise.Server.Coles.SearchToken>();
builder.Services.AddScoped<Mise.Server.Coles.ProductCache>();
builder.Services.AddHttpClient<Mise.Server.Coles.IProductSearch, Mise.Server.Coles.ProductSearch>(c => c.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(SafeHttp.CreateHandler);
// Notify-only (ADR-0004): one hub tells open cook pages a session changed; it carries no state.
builder.Services.AddSignalR();

// The API: proto-defined gRPC services, served as REST/JSON through google.api.http transcoding.
builder.Services.AddGrpc(o => o.EnableDetailedErrors = !builder.Environment.IsProduction()).AddJsonTranscoding(o =>
    // Error details (google.rpc.BadRequest) must be resolvable to render as JSON.
    o.TypeRegistry = Google.Protobuf.Reflection.TypeRegistry.FromMessages(Google.Rpc.BadRequest.Descriptor));
builder.Services.AddHttpClient<RecipeImporter>(c => c.Timeout = TimeSpan.FromSeconds(15))
    .ConfigurePrimaryHttpMessageHandler(SafeHttp.CreateHandler);

// The web front end: static SSR + htmx, reaching data only through the API's REST routes.
builder.Services.AddHttpContextAccessor();
builder.Services.AddTransient<AccessTokenHandler>();
builder.Services.AddHttpClient<MiseApiClient>(c => c.BaseAddress = new Uri(builder.Configuration["Api:BaseUrl"] ?? "http://127.0.0.1:8080/"))
    .AddHttpMessageHandler<AccessTokenHandler>();
// Mise for AI assistants, another client of the same API (ADR-0008).
builder.Services.AddMiseMcp();
builder.Services.AddRazorComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAntiforgery(o => o.Cookie.Name = "mise.af");

builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);

var app = builder.Build();

await app.MigrateDatabaseAsync();

app.UseForwardedHeaders();
app.UsePageTiming();
// Every answer says it's Mise's own: the service worker (wwwroot/sw.js) takes one without this, such as the proxy's 403
// away from home, as being offline.
app.Use((context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers[AppVersion.Header] = AppVersion.Id;
        return Task.CompletedTask;
    });
    return next(context);
});
if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else
{
    // Mise is internet-facing: a failure renders the styled error page, never its details.
    app.UseMiseErrorPages();
}

// A file asked for by its content (AssetVersions) is kept for good. Anything else is asked about each time (a 304 when it hasn't
// changed): without this browsers guess how long to keep it, and a deploy's pages could run with the old styles and scripts.
var assets = app.Services.GetRequiredService<AssetVersions>();
// Where browsers and phones look for the icon whatever the page says, without a session: public, or they'd get the sign-in page.
app.Use((context, next) =>
{
    context.Request.Path = context.Request.Path.Value switch
    {
        "/apple-touch-icon.png" or "/apple-touch-icon-precomposed.png" => "/icons/apple-touch-icon.png",
        "/favicon.ico" => "/icons/favicon-32.png",
        _ => context.Request.Path,
    };
    return next(context);
});
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = assets.CacheControl(c.Context.Request) });
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.UseMiddleware<SentChangeMiddleware>();
app.UseMiddleware<ApiFailureMiddleware>();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") }).AllowAnonymous();

app.MapGrpcService<RecipeGrpcService>();
app.MapGrpcService<MealPlanGrpcService>();
app.MapGrpcService<FreezerGrpcService>();
app.MapGrpcService<TakeawayGrpcService>();
app.MapGrpcService<SavedMealGrpcService>();
app.MapGrpcService<Mise.Server.Pantry.PantryGrpcService>();
app.MapGrpcService<Mise.Server.Products.ProductLinkGrpcService>();
app.MapGrpcService<Mise.Server.Cooking.CookingGrpcService>();
app.MapGrpcService<Mise.Server.Cooking.CookSessionGrpcService>();
app.MapGrpcService<Mise.Server.Cooking.KitchenTimerGrpcService>();
app.MapGrpcService<Mise.Server.Household.PeopleGrpcService>();
app.MapGrpcService<Mise.Server.Notifications.NotificationGrpcService>();
app.MapHub<Mise.Server.Cooking.CookHub>("/hubs/cook").RequireAuthorization(MisePolicies.Member);
app.MapMcp(McpSetup.Path).RequireAuthorization(MisePolicies.Member);
app.MapWebEndpoints();
app.MapCookEndpoints();
app.MapKitchenTimerEndpoints();
app.MapNotificationEndpoints();
app.MapOfflineEndpoints();
app.MapPageTiming();
app.MapRazorComponents<App>();

app.Run();

public partial class Program;
