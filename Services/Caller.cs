namespace BulkDataProcessingPlatform.Api.Services;

public record Caller(Guid UserId, string Username, bool IsAdmin, string? Ip);
