using Kursvia.Core.Dispatches;
using Kursvia.Core.Embeds;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kursvia.Web.Controllers;

public sealed record DispatchBody(string? Name, DateTimeOffset? ExpiresAt, int? LaunchCap, IReadOnlyList<string>? AllowedOrigins, bool? Enabled)
{
    public DispatchSettings ToSettings() => new(Name, ExpiresAt, LaunchCap, AllowedOrigins, Enabled ?? true);
}

/// <summary>Owner-only management of dispatches and their zips (dispatch.md DSP-001, DSP-002, DSP-005).</summary>
[ApiController]
[Authorize]
public sealed class DispatchesController(DispatchService dispatches) : ControllerBase
{
    [HttpPost("api/packages/{packageId:guid}/dispatches")]
    public async Task<IActionResult> Create(Guid packageId, [FromBody] DispatchBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        var outcome = await dispatches.CreateAsync(User.OwnerId(), packageId, body.ToSettings(), cancellationToken);
        return outcome.Kind == EmbedOutcomeKind.Ok ? Created($"/api/dispatches/{outcome.Value!.Id}", outcome.Value) : Result(outcome);
    }

    [HttpGet("api/packages/{packageId:guid}/dispatches")]
    public async Task<IActionResult> List(Guid packageId, CancellationToken cancellationToken) =>
        Result(await dispatches.ListAsync(User.OwnerId(), packageId, cancellationToken));

    [HttpPut("api/dispatches/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] DispatchBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        return Result(await dispatches.UpdateAsync(User.OwnerId(), id, body.ToSettings(), cancellationToken));
    }

    [HttpDelete("api/dispatches/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var outcome = await dispatches.DeleteAsync(User.OwnerId(), id, cancellationToken);
        return outcome.Kind == EmbedOutcomeKind.Ok ? NoContent() : Result(outcome);
    }

    [HttpGet("api/dispatches/{id:guid}/package.zip")]
    public async Task<IActionResult> Zip(Guid id, CancellationToken cancellationToken) =>
        await dispatches.ZipAsync(User.OwnerId(), id, cancellationToken) is { } zip
            ? File(zip.Bytes, "application/zip", zip.FileName)
            : NotFound();

    private IActionResult Result<T>(EmbedOutcome<T> outcome) => outcome.Kind switch
    {
        EmbedOutcomeKind.Ok => Ok(outcome.Value),
        EmbedOutcomeKind.Invalid => BadRequest(new EmbedError(outcome.Message)),
        _ => NotFound(),
    };
}
