using Kursvia.Core.Launch;
using Microsoft.AspNetCore.Mvc;

namespace Kursvia.Web.Controllers;

/// <summary>
/// Asked by the content nginx before it serves a label's page (content-serving.md CNT-005, CNT-011, CNT-012). Answers only
/// on the internal port and never to a proxied request; nginx forwards the original host and path as headers.
/// </summary>
[ApiController]
[Route("internal/content-auth")]
public sealed class ContentAuthController(ContentAccess access, IConfiguration configuration) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Check(CancellationToken cancellationToken)
    {
        if (Request.Host.Port != configuration.GetValue("Internal:Port", 8090) || Request.Headers.ContainsKey("X-Forwarded-For"))
        {
            return NotFound();
        }

        var decision = await access.CheckAsync(Request.Headers["X-Original-Host"], Request.Headers["X-Original-URI"], cancellationToken);
        if (decision.Status == ContentAccessStatus.Allowed)
        {
            Response.Headers["X-Frame-Ancestors"] = decision.FrameAncestors;
            return NoContent();
        }

        Response.Headers["X-Content-Status"] = decision.Status switch
        {
            ContentAccessStatus.Gone => "410",
            ContentAccessStatus.Forbidden => "403",
            _ => "404",
        };
        return StatusCode(StatusCodes.Status403Forbidden);
    }
}
