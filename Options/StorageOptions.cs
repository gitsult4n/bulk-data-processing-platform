namespace BulkDataProcessingPlatform.Api.Options;

public sealed class StorageOptions
{
    public string Provider { get; set; } = "Local";
    public string LocalPath { get; set; } = "uploads";
}
