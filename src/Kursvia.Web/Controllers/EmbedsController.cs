using System.Text;
using Kursvia.Core.Embeds;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kursvia.Web.Controllers;

public sealed record EmbedBody(string? Name, IReadOnlyList<string>? AllowedSites);

public sealed record EmbedError(string? Error);

/// <summary>Owner-only management of embeds and their results (iframe-embed.md EMB-001, EMB-005, EMB-006).</summary>
[ApiController]
[Authorize]
public sealed class EmbedsController(EmbedService embeds, EmbedResults results) : ControllerBase
{
    [HttpPost("api/packages/{packageId:guid}/embeds")]
    public async Task<IActionResult> Create(Guid packageId, [FromBody] EmbedBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        var outcome = await embeds.CreateAsync(User.OwnerId(), packageId, body.Name, body.AllowedSites, cancellationToken);
        return outcome.Kind == EmbedOutcomeKind.Ok ? Created($"/api/embeds/{outcome.Value!.Id}", outcome.Value) : Result(outcome);
    }

    [HttpGet("api/packages/{packageId:guid}/embeds")]
    public async Task<IActionResult> List(Guid packageId, CancellationToken cancellationToken) =>
        Result(await embeds.ListAsync(User.OwnerId(), packageId, cancellationToken));

    [HttpPut("api/embeds/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] EmbedBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        return Result(await embeds.UpdateAsync(User.OwnerId(), id, body.Name, body.AllowedSites, cancellationToken));
    }

    [HttpDelete("api/embeds/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var outcome = await embeds.DeleteAsync(User.OwnerId(), id, cancellationToken);
        return outcome.Kind == EmbedOutcomeKind.Ok ? NoContent() : Result(outcome);
    }

    [HttpGet("api/embeds/{id:guid}/results")]
    public async Task<IActionResult> Results(Guid id, CancellationToken cancellationToken) =>
        await results.GetAsync(User.OwnerId(), id, cancellationToken) is { } view ? Ok(view) : NotFound();

    [HttpGet("api/embeds/{id:guid}/results.csv")]
    public async Task<IActionResult> ResultsCsv(Guid id, CancellationToken cancellationToken) =>
        await results.CsvAsync(User.OwnerId(), id, cancellationToken) is { } csv
            ? File(Encoding.UTF8.GetBytes(csv), "text/csv", $"kursvia-results-{id}.csv")
            : NotFound();

    private IActionResult Result<T>(EmbedOutcome<T> outcome) => outcome.Kind switch
    {
        EmbedOutcomeKind.Ok => Ok(outcome.Value),
        EmbedOutcomeKind.Invalid => BadRequest(new EmbedError(outcome.Message)),
        _ => NotFound(),
    };
}
