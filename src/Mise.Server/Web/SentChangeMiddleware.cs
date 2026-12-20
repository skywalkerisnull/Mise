using Microsoft.EntityFrameworkCore;
using Mise.Server.Data;

namespace Mise.Server.Web;

/// <summary>
/// A form post sent from a phone's offline queue (<c>js/pwa.js</c>) carries the change's id in <c>X-Mise-Change</c>. When
/// the answer to one is lost the phone sends it again: the second is answered 204 without being done. One that failed
/// (an error status, or an exception) is forgotten, so it can be tried again.
/// </summary>
internal sealed class SentChangeMiddleware(RequestDelegate next)
{
    public const string Header = "X-Mise-Change";
    private static readonly TimeSpan Kept = TimeSpan.FromDays(60);

    public async Task InvokeAsync(HttpContext context, MiseDbContext db, TimeProvider clock)
    {
        if (!HttpMethods.IsPost(context.Request.Method) || !Guid.TryParse(context.Request.Headers[Header], out var id))
        {
            await next(context);
            return;
        }

        var now = clock.GetUtcNow();
        var ct = context.RequestAborted;
        await db.SentChanges.Where(c => c.ReceivedAt < now - Kept).ExecuteDeleteAsync(ct);
        var added = await db.Database.ExecuteSqlAsync($"INSERT INTO sent_changes (id, received_at) VALUES ({id}, {now}) ON CONFLICT DO NOTHING", ct);
        if (added == 0)
        {
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return;
        }

        var done = false;
        try
        {
            await next(context);
            done = context.Response.StatusCode < 400;
        }
        finally
        {
            if (!done) await db.SentChanges.Where(c => c.Id == id).ExecuteDeleteAsync(CancellationToken.None);
        }
    }
}
