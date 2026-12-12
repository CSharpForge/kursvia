using System.Text;
using Kursvia.Core.Embeds;
using Kursvia.Core.Packages;
using Microsoft.AspNetCore.Mvc;

namespace Kursvia.Web.Controllers;

/// <summary>
/// Where the player commits and resumes embed progress (iframe-embed.md EMB-003, EMB-007). Called cross-origin from the
/// label origin, without cookies; the launch token in the query is the only credential.
/// </summary>
[ApiController]
[Route("api/tracking/{id:guid}")]
public sealed class TrackingController(Tracker tracker, EmbedOptions options, IConfiguration configuration) : ControllerBase
{
    private const string Saved = """{"result":true,"errorCode":0}""";
    private const string NotSaved = """{"result":false,"errorCode":101}""";

    [HttpOptions]
    public IActionResult Preflight()
    {
        if (IsLabelOrigin(Request.Headers.Origin) is { } origin)
        {
            AllowOrigin(origin);
            Response.Headers.AccessControlAllowMethods = "GET, POST";
            Response.Headers.AccessControlAllowHeaders = "Content-Type";
            Response.Headers.AccessControlMaxAge = "600";
        }

        return NoContent();
    }

    [HttpPost]
    [RequestSizeLimit(1024 * 1024)]
    public async Task<IActionResult> Commit(Guid id, [FromQuery(Name = "t")] string? token, [FromQuery] string? learner, CancellationToken cancellationToken)
    {
        var limit = configuration.GetValue("Tracking:MaxBodyBytes", 131_072);
        var body = await ReadAtMostAsync(limit, cancellationToken);
        if (body is null)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        var result = await tracker.CommitAsync(id, token, Request.Headers.Origin, learner, body, cancellationToken);
        return Answer(result, result.Kind == TrackingKind.Ok ? Saved : NotSaved);
    }

    [HttpGet]
    public async Task<IActionResult> Load(Guid id, [FromQuery(Name = "t")] string? token, [FromQuery] string? learner, CancellationToken cancellationToken)
    {
        var result = await tracker.LoadAsync(id, token, Request.Headers.Origin, learner, cancellationToken);
        return Answer(result, result.Kind == TrackingKind.Ok ? result.CmiJson! : NotSaved);
    }

    private ContentResult Answer(TrackingResult result, string json)
    {
        if (result.AllowedOrigin is { } origin)
        {
            AllowOrigin(origin);
        }

        return new ContentResult
        {
            StatusCode = result.Kind switch
            {
                TrackingKind.Ok => StatusCodes.Status200OK,
                TrackingKind.Invalid => StatusCodes.Status400BadRequest,
                _ => StatusCodes.Status403Forbidden,
            },
            ContentType = "application/json",
            Content = json,
        };
    }

    private void AllowOrigin(string origin)
    {
        Response.Headers.AccessControlAllowOrigin = origin;
        Response.Headers.Vary = "Origin";
    }

    /// <summary>The origin if it is some label's origin on the content domain; preflights carry no token to check more.</summary>
    private string? IsLabelOrigin(string? origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != options.ContentScheme || uri.AbsolutePath != "/")
        {
            return null;
        }

        var host = uri.Host.ToLowerInvariant();
        var suffix = "." + options.ContentDomain;
        return host.EndsWith(suffix, StringComparison.Ordinal) && ContentLabel.TryParse(host[..^suffix.Length], out _) ? origin : null;
    }

    /// <summary>The body as text, or null when it is longer than <paramref name="limit"/> bytes (EMB-003).</summary>
    private async Task<string?> ReadAtMostAsync(int limit, CancellationToken cancellationToken)
    {
        var buffer = new byte[limit + 1];
        var total = 0;
        int read;
        while (total <= limit && (read = await Request.Body.ReadAsync(buffer.AsMemory(total, buffer.Length - total), cancellationToken)) > 0)
        {
            total += read;
        }

        return total > limit ? null : Encoding.UTF8.GetString(buffer, 0, total);
    }
}
