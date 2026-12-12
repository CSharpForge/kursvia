using Kursvia.Core.Dispatches;
using Kursvia.Core.Embeds;
using Microsoft.AspNetCore.Mvc;

namespace Kursvia.Web.Controllers;

public sealed record DispatchLaunchBody(string? Url, string? Origin, string? Error);

/// <summary>
/// Public launches, no sign-in. The embed URL <c>/e/{embed}</c> (iframe-embed.md EMB-002) redirects to the player or shows a
/// plain page the allowed sites may frame; <c>/api/dispatches/{id}/launch</c> (dispatch.md DSP-004) answers a dispatch stub
/// in any LMS with the player URL and the label origin it may trust.
/// </summary>
[ApiController]
public sealed class LaunchController(EmbedLauncher launcher, DispatchLauncher dispatchLauncher) : ControllerBase
{
    [HttpGet("api/dispatches/{id:guid}/launch")]
    public async Task<IActionResult> LaunchDispatch(Guid id, CancellationToken cancellationToken)
    {
        var result = await dispatchLauncher.LaunchAsync(id, Request.Headers.Origin, cancellationToken);

        // Any LMS may ask, but never with cookies; the answer carries a launch token, so it is never cached.
        Response.Headers.AccessControlAllowOrigin = "*";
        Response.Headers.CacheControl = "no-store";
        return result.Kind == DispatchLaunchKind.Ok
            ? Ok(new DispatchLaunchBody(result.Url, result.Origin, null))
            : StatusCode(result.Status, new DispatchLaunchBody(null, null, result.Error));
    }

    [HttpGet("e/{id:guid}")]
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
