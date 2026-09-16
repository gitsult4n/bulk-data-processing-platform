namespace BulkDataProcessingPlatform.Api.Processing;

public readonly record struct ValidRow(int RowNumber, string Name, string Email, string? Phone, string? City);
