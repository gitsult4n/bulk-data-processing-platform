using BulkDataProcessingPlatform.Api.Dtos.Jobs;
using BulkDataProcessingPlatform.Api.Enums;
using BulkDataProcessingPlatform.Api.Extensions;
using BulkDataProcessingPlatform.Api.Options;
using BulkDataProcessingPlatform.Api.Processing;
using BulkDataProcessingPlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace BulkDataProcessingPlatform.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class JobsController(IJobService jobService, IOptions<ProcessingOptions> options) : ControllerBase
{
    private Caller Caller => new(User.GetUserId(), User.GetUsername(), User.IsAdmin(), HttpContext.Connection.RemoteIpAddress?.ToString());

    [HttpPost]
    [Consumes("multipart/form-data")]
    [DisableRequestSizeLimit]
    [ProducesResponseType<JobResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<JobResponse>> Upload(IFormFile file, CancellationToken ct)
    {
        if (file.Length == 0)
            return BadRequest("File is empty.");
        if (file.Length > options.Value.MaxUploadBytes)
            return BadRequest("File too large.");
        if (!RowReaderFactory.IsSupported(file.FileName))
            return BadRequest($"Only {string.Join(", ", RowReaderFactory.SupportedExtensions)} files are accepted.");

        try
        {
            var job = await jobService.UploadAsync(file, Caller, ct);
            return CreatedAtAction(nameof(Get), new { id = job.Id }, job);
        }
        catch (JobFailedException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpPost("{id:guid}/start")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Start(Guid id, CancellationToken ct) =>
        Map(await jobService.StartAsync(id, Caller, ct), "Job already started.");

    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct) =>
        Map(await jobService.CancelAsync(id, Caller, ct), "Job is not queued or running.");

    [HttpPost("{id:guid}/retry")]
    [Authorize(Roles = nameof(Role.Admin))]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Retry(Guid id, CancellationToken ct) =>
        Map(await jobService.RetryAsync(id, Caller, ct), "Only Failed or Cancelled jobs can be retried.");

    [HttpGet("{id:guid}")]
    [ProducesResponseType<JobResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<JobResponse>> Get(Guid id, CancellationToken ct)
    {
        var job = await jobService.GetAsync(id, Caller, ct);
        return job is null ? NotFound() : Ok(job);
    }

    [HttpGet]
    [ProducesResponseType<PagedResponse<JobResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResponse<JobResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(await jobService.ListAsync(Caller, page, pageSize, ct));

    [HttpGet("{id:guid}/errors")]
    [Produces("text/csv")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task Errors(Guid id, CancellationToken ct)
    {
        if (!await jobService.ExistsForAsync(id, Caller, ct))
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await jobService.RecordReportDownloadAsync(id, Caller, ct);

        Response.ContentType = "text/csv";
        Response.Headers.ContentDisposition = $"attachment; filename=\"job-{id}-errors.csv\"";

        await using var writer = new StreamWriter(Response.Body);
        await writer.WriteLineAsync("row_number,reason,raw");
        await foreach (var e in jobService.StreamErrorsAsync(id, ct).WithCancellation(ct))
            await writer.WriteLineAsync($"{e.RowNumber},{Csv(e.Reason)},{Csv(e.RawLine)}");
    }

    private IActionResult Map(TransitionResult result, string conflictMessage) => result switch
    {
        TransitionResult.Done => Ok(),
        TransitionResult.Accepted => Accepted(),
        TransitionResult.NotFound => NotFound(),
        _ => Conflict(conflictMessage)
    };

    private static string Csv(string s) =>
        s.Contains(',') || s.Contains('"') || s.Contains('\n') || s.Contains('\r')
            ? $"\"{s.Replace("\"", "\"\"")}\""
            : s;
}
