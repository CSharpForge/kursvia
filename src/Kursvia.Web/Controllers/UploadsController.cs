using System.Security.Claims;
using Kursvia.Core.Uploads;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kursvia.Web.Controllers;

public sealed record StartUploadBody(string? Title, string? FileName, long Size, Guid? PackageId);

public sealed record UploadBody(Guid Id, Guid PackageId, string State, int ChunkSize, int ChunkCount, int ChunksReceived, string? Reason, string? FailedStep)
{
    public static UploadBody? Of(UploadStatus? s) =>
        s is null ? null : new(s.UploadId, s.PackageId, s.State.ToString(), s.ChunkSize, s.ChunkCount, s.ChunksReceived, s.Reason, s.FailedStep);
}

public sealed record UploadError(string? Error, int? ExpectedIndex, UploadBody? Upload);

/// <summary>Chunked uploads for signed-in users (uploads.md UPL-010). Translates HTTP to <see cref="UploadService"/> and back.</summary>
[ApiController]
[Authorize]
[Route("api/uploads")]
public sealed class UploadsController(UploadService uploads) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Start([FromBody] StartUploadBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        var outcome = await uploads.StartAsync(Owner, new StartUploadRequest(body.Title, body.FileName, body.Size, body.PackageId), cancellationToken);
        return outcome.Kind == UploadOutcomeKind.Ok
            ? CreatedAtAction(nameof(Get), new { id = outcome.Status!.UploadId }, UploadBody.Of(outcome.Status))
            : Result(outcome);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        Result(await uploads.GetAsync(Owner, id, cancellationToken));

    [HttpPut("{id:guid}/chunks/{index:int}")]
    [RequestSizeLimit(UploadOptions.MaxChunkSize + 1024)]
    public async Task<IActionResult> Chunk(Guid id, int index, CancellationToken cancellationToken) =>
        Result(await uploads.AppendChunkAsync(Owner, id, index, Request.Body, cancellationToken));

    [HttpPost("{id:guid}/complete")]
    public async Task<IActionResult> Complete(Guid id, CancellationToken cancellationToken) =>
        Result(await uploads.CompleteAsync(Owner, id, cancellationToken));

    private Guid Owner => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private ObjectResult Result(UploadOutcome outcome)
    {
        var status = outcome.Kind switch
        {
            UploadOutcomeKind.Ok => StatusCodes.Status200OK,
            UploadOutcomeKind.Accepted => StatusCodes.Status202Accepted,
            UploadOutcomeKind.Invalid => StatusCodes.Status400BadRequest,
            UploadOutcomeKind.NotFound => StatusCodes.Status404NotFound,
            UploadOutcomeKind.Conflict => StatusCodes.Status409Conflict,
            UploadOutcomeKind.LimitReached => StatusCodes.Status413PayloadTooLarge,
            _ => StatusCodes.Status500InternalServerError,
        };

        object? body = outcome.Kind is UploadOutcomeKind.Ok or UploadOutcomeKind.Accepted
            ? UploadBody.Of(outcome.Status)
            : new UploadError(outcome.Message, outcome.ExpectedIndex, UploadBody.Of(outcome.Status));
        return StatusCode(status, body);
    }
}
