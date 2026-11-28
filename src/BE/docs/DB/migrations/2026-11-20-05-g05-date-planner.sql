/*
  Migration 05 - G05 Date Planner Budget, Time Range, Cover Uniqueness & Diary Soft-Delete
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

-- 1. Add BudgetAmount and CurrencyCode columns to app.DatePlans
IF COL_LENGTH(N'app.DatePlans', N'BudgetAmount') IS NULL
BEGIN
    ALTER TABLE app.DatePlans ADD BudgetAmount DECIMAL(18,2) NULL;
END
GO

IF COL_LENGTH(N'app.DatePlans', N'CurrencyCode') IS NULL
BEGIN
    ALTER TABLE app.DatePlans ADD CurrencyCode NVARCHAR(3) NULL;
END
GO

-- 2. Add soft-delete columns DeletedAt and IsDeleted to app.DatePlanDiaryNotes
IF COL_LENGTH(N'app.DatePlanDiaryNotes', N'DeletedAt') IS NULL
BEGIN
    ALTER TABLE app.DatePlanDiaryNotes ADD DeletedAt DATETIME2 NULL;
END
GO

IF COL_LENGTH(N'app.DatePlanDiaryNotes', N'IsDeleted') IS NULL
BEGIN
    ALTER TABLE app.DatePlanDiaryNotes
    ADD IsDeleted BIT NOT NULL CONSTRAINT DF_DatePlanDiaryNotes_IsDeleted DEFAULT 0;
END
GO

-- 3. Preflight verify no invalid or unpaired budget rows exist before adding CK_DatePlans_Budget
IF EXISTS (
    SELECT 1
    FROM app.DatePlans
    WHERE NOT (
        (BudgetAmount IS NULL AND CurrencyCode IS NULL)
        OR (
            BudgetAmount IS NOT NULL
            AND CurrencyCode IS NOT NULL
            AND BudgetAmount > 0
            AND LEN(TRIM(CurrencyCode)) = 3
            AND CurrencyCode COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z][A-Z]'
        )
    )
)
BEGIN
    THROW 51006, 'Preflight migration check failed: Invalid or unpaired BudgetAmount/CurrencyCode rows exist in app.DatePlans. Manual cleanup required.', 1;
END
GO

-- 4. Add CHECK constraint CK_DatePlans_Budget (rejecting SQL UNKNOWN)
IF NOT EXISTS (
    SELECT 1
    FROM sys.check_constraints
    WHERE name = N'CK_DatePlans_Budget'
      AND parent_object_id = OBJECT_ID(N'app.DatePlans')
)
BEGIN
    ALTER TABLE app.DatePlans
    WITH CHECK ADD CONSTRAINT CK_DatePlans_Budget CHECK (
        CASE
            WHEN BudgetAmount IS NULL AND CurrencyCode IS NULL THEN 1
            WHEN BudgetAmount IS NOT NULL
                 AND CurrencyCode IS NOT NULL
                 AND BudgetAmount > 0
                 AND LEN(TRIM(CurrencyCode)) = 3
                 AND CurrencyCode COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z][A-Z]' THEN 1
            ELSE 0
        END = 1
    );
END
GO

-- 5. Preflight duplicate non-null CoverFileId and enforce filtered unique index UX_DatePlans_CoverFileId
IF EXISTS (
    SELECT 1
    FROM app.DatePlans
    WHERE CoverFileId IS NOT NULL
    GROUP BY CoverFileId
    HAVING COUNT(*) > 1
)
BEGIN
    THROW 51007, 'Preflight migration check failed: Duplicate CoverFileId attachments exist in app.DatePlans. Manual cleanup required.', 1;
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'UX_DatePlans_CoverFileId'
      AND object_id = OBJECT_ID(N'app.DatePlans')
)
BEGIN
    CREATE UNIQUE INDEX UX_DatePlans_CoverFileId
    ON app.DatePlans(CoverFileId)
    WHERE CoverFileId IS NOT NULL;
END
GO

-- 6. Preflight invalid activity time ranges (overnight / end before start) and add CK_DatePlanActivities_TimeRange
IF EXISTS (
    SELECT 1
    FROM app.DatePlanActivities
    WHERE EndTime IS NOT NULL AND EndTime < StartTime
)
BEGIN
    THROW 51008, 'Preflight migration check failed: DatePlanActivities contains rows with EndTime earlier than StartTime. Manual cleanup required.', 1;
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.check_constraints
    WHERE name = N'CK_DatePlanActivities_TimeRange'
      AND parent_object_id = OBJECT_ID(N'app.DatePlanActivities')
)
BEGIN
    ALTER TABLE app.DatePlanActivities
    WITH CHECK ADD CONSTRAINT CK_DatePlanActivities_TimeRange
    CHECK (EndTime IS NULL OR EndTime >= StartTime);
END
GO

-- 7. Add filtered index for active (non-deleted) diary notes
IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_DatePlanDiaryNotes_DatePlan_Active'
      AND object_id = OBJECT_ID(N'app.DatePlanDiaryNotes')
)
BEGIN
    CREATE INDEX IX_DatePlanDiaryNotes_DatePlan_Active
    ON app.DatePlanDiaryNotes(DatePlanId)
    WHERE IsDeleted = 0;
END
GO
