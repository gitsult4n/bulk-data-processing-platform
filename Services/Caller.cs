using System.Security.Claims;
using BulkDataProcessingPlatform.Api.Enums;

namespace BulkDataProcessingPlatform.Api.Services;

public record Caller(Guid UserId, string Username, bool IsAdmin, string? Ip)
{
    public static Caller From(HttpContext http) => new(
        Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!),
        http.User.FindFirstValue(ClaimTypes.Name) ?? "?",
        http.User.IsInRole(nameof(Role.Admin)),
        http.Connection.RemoteIpAddress?.ToString());
}
