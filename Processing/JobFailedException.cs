namespace BulkDataProcessingPlatform.Api.Processing;

// Permanent failure (unreadable file, bad header). Job goes to Failed; no automatic retry.
public sealed class JobFailedException(string reason) : Exception(reason);
