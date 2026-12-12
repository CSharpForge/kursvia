using Kursvia.Core.Embeds;
using Microsoft.AspNetCore.Mvc;

namespace Kursvia.Web.Controllers;

/// <summary>
/// The public embed URL <c>/e/{embed}</c> (iframe-embed.md EMB-002). Learners open it inside the customer's iframe, so it
/// needs no sign-in; it either redirects to the player with a fresh token or shows a plain page the allowed sites may frame.
/// </summary>
[ApiController]
[Route("e")]
public sealed class LaunchController(EmbedLauncher launcher) : ControllerBase
{
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Launch(Guid id, [FromQuery] string? learner, CancellationToken cancellationToken)
    {
        var result = await launcher.LaunchAsync(id, learner, cancellationToken);

        // The redirect carries a launch token: never cache it, never leak it in a Referer.
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";

        if (result.Kind == LaunchKind.Redirect)
        {
            return Redirect(result.Url!);
        }

        Response.Headers.ContentSecurityPolicy = $"default-src 'none'; frame-ancestors {result.FrameAncestors}";
        var message = result.Kind == LaunchKind.InvalidLearner
            ? "This course link is not valid. Ask whoever shared it for a new one."
            : "This course is not available.";
        return new ContentResult
        {
            StatusCode = result.Status,
            ContentType = "text/html; charset=utf-8",
            Content = $"<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"robots\" content=\"noindex\"><title>Course not available</title></head><body><p>{message}</p></body></html>",
        };
    }
}
