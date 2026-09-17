using BulkDataProcessingPlatform.Api.Dtos.Jobs;
using BulkDataProcessingPlatform.Api.Enums;
using BulkDataProcessingPlatform.Api.Processing;
using BulkDataProcessingPlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BulkDataProcessingPlatform.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class JobsController(JobService jobs) : ControllerBase
{
    private Caller Caller => Caller.From(HttpContext);

    [HttpPost]
    [Consumes("multipart/form-data")]
    [DisableRequestSizeLimit]
    public async Task<ActionResult<JobResponse>> Upload(IFormFile file, CancellationToken ct)
    {
        try
        {
            var job = await jobs.UploadAsync(file, Caller, ct);
            return CreatedAtAction(nameof(Get), new { id = job.Id }, job);
        }
        catch (InvalidFileException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpPost("{id:guid}/start")]
    public async Task<IActionResult> Start(Guid id, CancellationToken ct) =>
        Map(await jobs.StartAsync(id, Caller, ct), "Job already started.");

    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct) =>
        Map(await jobs.CancelAsync(id, Caller, ct), "Job is not queued or running.");

    [HttpPost("{id:guid}/retry")]
    [Authorize(Roles = nameof(Role.Admin))]
    public async Task<IActionResult> Retry(Guid id, CancellationToken ct) =>
        Map(await jobs.RetryAsync(id, Caller, ct), "Only Failed or Cancelled jobs can be retried.");

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<JobResponse>> Get(Guid id, CancellationToken ct)
    {
        var job = await jobs.GetAsync(id, Caller, ct);
        return job is null ? NotFound() : Ok(job);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResponse<JobResponse>>> List([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(await jobs.ListAsync(Caller, page, pageSize, ct));

    [HttpGet("{id:guid}/errors")]
    [Produces("text/csv")]
    public async Task Errors(Guid id, CancellationToken ct)
    {
        if (!await jobs.ExistsAsync(id, Caller, ct))
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        Response.ContentType = "text/csv";
        Response.Headers.ContentDisposition = $"attachment; filename=\"job-{id}-errors.csv\"";
        await jobs.WriteErrorReportAsync(id, Caller, Response.Body, ct);
    }

    private IActionResult Map(TransitionResult result, string conflictMessage) => result switch
    {
        TransitionResult.Done => Ok(),
        TransitionResult.Accepted => Accepted(),
        TransitionResult.NotFound => NotFound(),
        _ => Conflict(conflictMessage)
    };
}
