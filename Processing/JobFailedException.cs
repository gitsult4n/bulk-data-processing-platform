namespace BulkDataProcessingPlatform.Api.Processing;

public sealed class JobFailedException(string reason) : Exception(reason);
