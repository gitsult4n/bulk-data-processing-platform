namespace BulkDataProcessingPlatform.Api.Processing;

public readonly record struct ErrorRow(int RowNumber, string Reason, string RawLine);
