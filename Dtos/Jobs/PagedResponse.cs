namespace BulkDataProcessingPlatform.Api.Dtos.Jobs;

public record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
