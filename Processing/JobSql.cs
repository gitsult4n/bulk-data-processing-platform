namespace BulkDataProcessingPlatform.Api.Processing;

// Status ints: Queued = 1, Running = 2, Failed = 4 (see JobStatus).
internal static class JobSql
{
    // Claim one job atomically across all workers/replicas: Queued, or Running whose lease expired.
    public const string Claim = """
        UPDATE "Jobs" j
        SET "Status" = 2,
            "LockedBy" = @worker,
            "LockedUntil" = now() + make_interval(secs => @lease),
            "Attempt" = j."Attempt" + 1,
            "StartedAt" = COALESCE(j."StartedAt", now()),
            "UpdatedAt" = now()
        WHERE j."Id" = (
            SELECT "Id" FROM "Jobs"
            WHERE ("Status" = 1 OR ("Status" = 2 AND "LockedUntil" < now()))
              AND "Attempt" < @max
            ORDER BY "CreatedAt"
            FOR UPDATE SKIP LOCKED
            LIMIT 1)
        RETURNING j."Id";
        """;

    // Running with expired lease and no attempts left → Failed.
    public const string SweepExhausted = """
        UPDATE "Jobs"
        SET "Status" = 4,
            "FailureReason" = 'Exceeded max attempts',
            "CompletedAt" = now(),
            "LockedBy" = NULL,
            "LockedUntil" = NULL,
            "UpdatedAt" = now()
        WHERE "Status" = 2 AND "LockedUntil" < now() AND "Attempt" >= @max;
        """;

    // Fenced progress commit + lease heartbeat. Zero rows = we no longer own the job.
    public const string Progress = """
        UPDATE "Jobs"
        SET "CheckpointRow" = @row,
            "SuccessCount" = @success,
            "FailureCount" = @failure,
            "LockedUntil" = now() + make_interval(secs => @lease),
            "UpdatedAt" = now()
        WHERE "Id" = @job AND "LockedBy" = @worker AND "Status" = 2
        RETURNING "CancelRequested";
        """;

    public const string Finish = """
        UPDATE "Jobs"
        SET "Status" = @status,
            "FailureReason" = @reason,
            "CompletedAt" = now(),
            "LockedBy" = NULL,
            "LockedUntil" = NULL,
            "UpdatedAt" = now()
        WHERE "Id" = @job AND "LockedBy" = @worker AND "Status" = 2;
        """;

    // Transient failure or shutdown: give the job back to the queue (Attempt already counted by Claim).
    public const string Release = """
        UPDATE "Jobs"
        SET "Status" = 1,
            "FailureReason" = @reason,
            "LockedBy" = NULL,
            "LockedUntil" = NULL,
            "UpdatedAt" = now()
        WHERE "Id" = @job AND "LockedBy" = @worker AND "Status" = 2;
        """;

    public const string InsertAudit = """
        INSERT INTO "AuditLogs" ("At", "ActorId", "ActorName", "Action", "JobId", "Details")
        VALUES (now(), NULL, 'system', @action, @job, @details);
        """;

    public const string CopyCustomers = """
        COPY "Customers" ("Id", "JobId", "RowNumber", "Name", "Email", "PhoneNumber", "City", "CreatedAt", "CreatedBy", "UpdatedAt")
        FROM STDIN (FORMAT BINARY)
        """;

    public const string CopyErrors = """
        COPY "JobErrors" ("JobId", "RowNumber", "Reason", "RawLine")
        FROM STDIN (FORMAT BINARY)
        """;
}
