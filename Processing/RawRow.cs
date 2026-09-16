namespace BulkDataProcessingPlatform.Api.Processing;

public readonly record struct RawRow(string[] Cells, string Raw)
{
    public bool IsBlank => Cells.All(string.IsNullOrWhiteSpace);
}
