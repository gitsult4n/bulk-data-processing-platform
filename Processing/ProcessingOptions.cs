namespace BulkDataProcessingPlatform.Api.Processing;

public sealed class ProcessingOptions
{
    public int Workers { get; set; } = 2;
    public int BatchSize { get; set; } = 2000;
    public int LeaseSeconds { get; set; } = 60;
    public int MaxAttempts { get; set; } = 3;
    public int PollSeconds { get; set; } = 2;
    public long MaxUploadBytes { get; set; } = 1_000_000_000;
}
