using BulkDataProcessingPlatform.Api.Data;
using BulkDataProcessingPlatform.Api.Dtos.Audit;
using BulkDataProcessingPlatform.Api.Dtos.Jobs;
using BulkDataProcessingPlatform.Api.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BulkDataProcessingPlatform.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = nameof(Role.Admin))]
public class AuditController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResponse<AuditLogResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResponse<AuditLogResponse>>> List(
        [FromQuery] Guid? jobId,
        [FromQuery] Guid? actorId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = db.AuditLogs.AsNoTracking();
        if (jobId is not null) query = query.Where(a => a.JobId == jobId);
        if (actorId is not null) query = query.Where(a => a.ActorId == actorId);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(a => a.At)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new AuditLogResponse(a.Id, a.At, a.ActorId, a.ActorName, a.Action, a.JobId, a.Details, a.IpAddress))
            .ToListAsync(ct);

        return Ok(new PagedResponse<AuditLogResponse>(items, page, pageSize, total));
    }
}
