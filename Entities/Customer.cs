namespace BulkDataProcessingPlatform.Api.Entities;

public class Customer : BaseEntity
{
    public Guid JobId { get; set; }
    public int RowNumber { get; set; }
    public string? Name { get; set; }
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public string? City { get; set; }
}
