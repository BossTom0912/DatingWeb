/*
  Migration 02 - G02 Couple Lifecycle, Disconnection IsOpen & Deadlines
  Target: SQL Server (schema app)
  Idempotent script - safe to run multiple times
*/

IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'app')
BEGIN
    EXEC('CREATE SCHEMA app');
END
GO

-- 1. Add columns IsOpen, PartnerDeadlineAt, ExpiresAt if not exist
IF COL_LENGTH(N'app.CoupleDisconnectionRequests', N'IsOpen') IS NULL
BEGIN
    ALTER TABLE app.CoupleDisconnectionRequests ADD IsOpen BIT NULL;
END
GO

IF COL_LENGTH(N'app.CoupleDisconnectionRequests', N'PartnerDeadlineAt') IS NULL
BEGIN
    ALTER TABLE app.CoupleDisconnectionRequests ADD PartnerDeadlineAt DATETIME2 NULL;
END
GO

IF COL_LENGTH(N'app.CoupleDisconnectionRequests', N'ExpiresAt') IS NULL
BEGIN
    ALTER TABLE app.CoupleDisconnectionRequests ADD ExpiresAt DATETIME2 NULL;
END
GO

-- 2. Preflight duplicate unresolved: if any couple has > 1 request with Status IN (1, 3, 4)
IF EXISTS (
    SELECT 1
    FROM app.CoupleDisconnectionRequests
    WHERE Status IN (1, 3, 4)
    GROUP BY CoupleId
    HAVING COUNT(*) > 1
)
BEGIN
    THROW 51000, 'Preflight migration check failed: Duplicate unresolved couple disconnection requests exist for a couple. Manual cleanup required.', 1;
END
GO

-- 3. Backfill IsOpen
UPDATE app.CoupleDisconnectionRequests
SET IsOpen = CASE WHEN Status IN (1, 3, 4) THEN 1 ELSE 0 END
WHERE IsOpen IS NULL;
GO

-- 4. Backfill PartnerDeadlineAt (+72h) and ExpiresAt (+7d for 1, 3; NULL for 4)
UPDATE app.CoupleDisconnectionRequests
SET PartnerDeadlineAt = DATEADD(hour, 72, CreatedAt)
WHERE PartnerDeadlineAt IS NULL;
GO

UPDATE app.CoupleDisconnectionRequests
SET ExpiresAt = CASE WHEN Status IN (1, 3) THEN DATEADD(day, 7, CreatedAt) ELSE NULL END
WHERE ExpiresAt IS NULL AND Status IN (1, 3);
GO

-- 5. Alter IsOpen to BIT NOT NULL DEFAULT 0
IF EXISTS (
    SELECT 1 
    FROM sys.columns 
    WHERE object_id = OBJECT_ID(N'app.CoupleDisconnectionRequests') 
      AND name = N'IsOpen' 
      AND is_nullable = 1
)
BEGIN
    -- Ensure default constraint exists
    IF NOT EXISTS (
        SELECT 1 
        FROM sys.default_constraints 
        WHERE parent_object_id = OBJECT_ID(N'app.CoupleDisconnectionRequests')
          AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'app.CoupleDisconnectionRequests'), N'IsOpen', 'ColumnId')
    )
    BEGIN
        ALTER TABLE app.CoupleDisconnectionRequests ADD CONSTRAINT DF_CoupleDisconnectionRequests_IsOpen DEFAULT 0 FOR IsOpen;
    END

    ALTER TABLE app.CoupleDisconnectionRequests ALTER COLUMN IsOpen BIT NOT NULL;
END
GO

-- 6. Add CHECK constraint CK_CoupleDisconnectionRequests_IsOpen
IF NOT EXISTS (
    SELECT 1 
    FROM sys.check_constraints 
    WHERE name = N'CK_CoupleDisconnectionRequests_IsOpen' 
      AND parent_object_id = OBJECT_ID(N'app.CoupleDisconnectionRequests')
)
BEGIN
    ALTER TABLE app.CoupleDisconnectionRequests 
    WITH CHECK ADD CONSTRAINT CK_CoupleDisconnectionRequests_IsOpen 
    CHECK ((IsOpen = 1 AND Status IN (1, 3, 4)) OR (IsOpen = 0 AND Status NOT IN (1, 3, 4)));
END
GO

-- 7. Drop obsolete index UX_CoupleDisconnectionRequests_Couple_Pending if it exists
IF EXISTS (
    SELECT 1 
    FROM sys.indexes 
    WHERE name = N'UX_CoupleDisconnectionRequests_Couple_Pending' 
      AND object_id = OBJECT_ID(N'app.CoupleDisconnectionRequests')
)
BEGIN
    DROP INDEX UX_CoupleDisconnectionRequests_Couple_Pending ON app.CoupleDisconnectionRequests;
END
GO

-- 8. Create filtered unique index UX_CoupleDisconnectionRequests_Couple_IsOpen
IF NOT EXISTS (
    SELECT 1 
    FROM sys.indexes 
    WHERE name = N'UX_CoupleDisconnectionRequests_Couple_IsOpen' 
      AND object_id = OBJECT_ID(N'app.CoupleDisconnectionRequests')
)
BEGIN
    CREATE UNIQUE INDEX UX_CoupleDisconnectionRequests_Couple_IsOpen 
    ON app.CoupleDisconnectionRequests(CoupleId) 
    WHERE IsOpen = 1;
END
GO
