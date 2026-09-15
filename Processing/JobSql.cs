namespace BulkDataProcessingPlatform.Api.Processing;

internal static class JobSql
{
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
