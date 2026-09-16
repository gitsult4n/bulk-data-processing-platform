using BulkDataProcessingPlatform.Api.Dtos.Audit;
using BulkDataProcessingPlatform.Api.Dtos.Jobs;
using BulkDataProcessingPlatform.Api.Enums;
using BulkDataProcessingPlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BulkDataProcessingPlatform.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = nameof(Role.Admin))]
public class AuditController(IAuditService auditService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResponse<AuditLogResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResponse<AuditLogResponse>>> List(
        [FromQuery] Guid? jobId,
        [FromQuery] Guid? actorId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        Ok(await auditService.ListAsync(jobId, actorId, page, pageSize, ct));
}
