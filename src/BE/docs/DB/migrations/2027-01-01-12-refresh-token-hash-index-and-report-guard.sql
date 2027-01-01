/*
  Migration 12 - RefreshTokens.TokenHash unique index & Reports open-target-per-reporter guard
  Target: SQL Server (schema app)
  Idempotent script - safe to run multiple times
*/

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'app')
BEGIN
    EXEC('CREATE SCHEMA app');
END
GO

-- 1. Deduplicate any pre-existing RefreshTokens sharing a TokenHash, then enforce uniqueness
IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'UX_RefreshTokens_TokenHash'
      AND object_id = OBJECT_ID(N'app.RefreshTokens')
)
BEGIN
    ;WITH DuplicateRefreshTokens AS (
        SELECT
            Id,
            ROW_NUMBER() OVER (
                PARTITION BY TokenHash
                ORDER BY CASE WHEN RevokedAt IS NULL THEN 0 ELSE 1 END ASC, CreatedAt DESC, Id DESC
            ) AS RowNum
        FROM app.RefreshTokens
    )
    DELETE FROM DuplicateRefreshTokens
    WHERE RowNum > 1;

    CREATE UNIQUE INDEX UX_RefreshTokens_TokenHash
        ON app.RefreshTokens(TokenHash);
END
GO

-- 2. Auto-close duplicate pre-existing open reports (Pending = 1, Reviewing = 2), then enforce at most one open report per (ReporterUserId, TargetType, TargetId)
IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'UX_Reports_OpenTargetPerReporter'
      AND object_id = OBJECT_ID(N'app.Reports')
)
BEGIN
    ;WITH DuplicateOpenReports AS (
        SELECT
            Id,
            ROW_NUMBER() OVER (
                PARTITION BY ReporterUserId, TargetType, TargetId
                ORDER BY Status DESC, CreatedAt ASC, Id ASC
            ) AS RowNum
        FROM app.Reports
        WHERE Status IN (1, 2)
    )
    UPDATE r
    SET Status = 4,
        ResolutionNote = COALESCE(NULLIF(r.ResolutionNote, N''), N'Auto-closed duplicate open report during Migration 12.'),
        ResolvedAt = COALESCE(r.ResolvedAt, SYSUTCDATETIME()),
        UpdatedAt = SYSUTCDATETIME()
    FROM app.Reports r
    INNER JOIN DuplicateOpenReports d ON r.Id = d.Id
    WHERE d.RowNum > 1;

    CREATE UNIQUE INDEX UX_Reports_OpenTargetPerReporter
        ON app.Reports(ReporterUserId, TargetType, TargetId)
        WHERE Status IN (1, 2);
END
GO
