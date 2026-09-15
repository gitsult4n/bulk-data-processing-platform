namespace BulkDataProcessingPlatform.Api.Entities;

public class JobError
{
    public long Id { get; set; }
    public Guid JobId { get; set; }
    public int RowNumber { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string RawLine { get; set; } = string.Empty;
}
