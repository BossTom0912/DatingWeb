/*
  Migration 03 - G03 Files, Memory Optional Location & Coordinate Integrity
  Target: SQL Server (schema app)
  Idempotent script - safe to run multiple times
*/

IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'app')
BEGIN
    EXEC('CREATE SCHEMA app');
END
GO

-- 1. Extend app.Files with Purpose, Sha256Hash, provenance columns and DeletedAt
IF COL_LENGTH(N'app.Files', N'Purpose') IS NULL
BEGIN
    ALTER TABLE app.Files ADD Purpose TINYINT NOT NULL CONSTRAINT DF_Files_Purpose DEFAULT 1;
END
GO

IF COL_LENGTH(N'app.Files', N'Sha256Hash') IS NULL
BEGIN
    ALTER TABLE app.Files ADD Sha256Hash NVARCHAR(64) NULL;
END
GO

IF COL_LENGTH(N'app.Files', N'OriginCoupleId') IS NULL
BEGIN
    ALTER TABLE app.Files ADD OriginCoupleId UNIQUEIDENTIFIER NULL;
END
GO

IF COL_LENGTH(N'app.Files', N'BoundCoupleId') IS NULL
BEGIN
    ALTER TABLE app.Files ADD BoundCoupleId UNIQUEIDENTIFIER NULL;
END
GO

IF COL_LENGTH(N'app.Files', N'BoundEntityId') IS NULL
BEGIN
    ALTER TABLE app.Files ADD BoundEntityId UNIQUEIDENTIFIER NULL;
END
GO

IF COL_LENGTH(N'app.Files', N'DeletedAt') IS NULL
BEGIN
    ALTER TABLE app.Files ADD DeletedAt DATETIME2 NULL;
END
GO

IF OBJECT_ID(N'app.FK_Files_OriginCouple', N'F') IS NULL
BEGIN
    ALTER TABLE app.Files
    ADD CONSTRAINT FK_Files_OriginCouple FOREIGN KEY (OriginCoupleId) REFERENCES app.Couples(Id);
END
GO

IF OBJECT_ID(N'app.FK_Files_BoundCouple', N'F') IS NULL
BEGIN
    ALTER TABLE app.Files
    ADD CONSTRAINT FK_Files_BoundCouple FOREIGN KEY (BoundCoupleId) REFERENCES app.Couples(Id);
END
GO

-- 2. Backfill Purpose and binding provenance for pre-existing attached files
UPDATE f
SET f.Purpose = 2,
    f.BoundCoupleId = m.CoupleId,
    f.BoundEntityId = m.Id
FROM app.Files f
INNER JOIN app.MemoryImages mi ON mi.FileId = f.Id
INNER JOIN app.Memories m ON m.Id = mi.MemoryId
WHERE f.BoundEntityId IS NULL;
GO

UPDATE f
SET f.Purpose = 3,
    f.BoundCoupleId = dp.CoupleId,
    f.BoundEntityId = dp.Id
FROM app.Files f
INNER JOIN app.DatePlans dp ON dp.CoverFileId = f.Id
WHERE f.BoundEntityId IS NULL;
GO

-- 3. F11: Make app.Memories.LocationName nullable (location optional per D03)
IF EXISTS (
    SELECT 1
    FROM sys.columns
    WHERE object_id = OBJECT_ID(N'app.Memories')
      AND name = N'LocationName'
      AND is_nullable = 0
)
BEGIN
    ALTER TABLE app.Memories ALTER COLUMN LocationName NVARCHAR(250) NULL;
END
GO

-- 4. F17: Preflight invalid coordinates and add CK_Memories_Coordinates (rejecting SQL UNKNOWN)
IF EXISTS (
    SELECT 1
    FROM app.Memories
    WHERE NOT (
        (Latitude IS NULL AND Longitude IS NULL)
        OR (
            Latitude IS NOT NULL AND Longitude IS NOT NULL
            AND Latitude >= -90.000000 AND Latitude <= 90.000000
            AND Longitude >= -180.000000 AND Longitude <= 180.000000
        )
    )
)
BEGIN
    THROW 51001, 'Preflight migration check failed: Invalid coordinate pairs or out-of-range coordinates exist in app.Memories. Manual cleanup required.', 1;
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.check_constraints
    WHERE name = N'CK_Memories_Coordinates'
      AND parent_object_id = OBJECT_ID(N'app.Memories')
)
BEGIN
    ALTER TABLE app.Memories
    WITH CHECK ADD CONSTRAINT CK_Memories_Coordinates CHECK (
        CASE
            WHEN Latitude IS NULL AND Longitude IS NULL THEN 1
            WHEN Latitude IS NOT NULL AND Longitude IS NOT NULL
                 AND Latitude >= -90.000000 AND Latitude <= 90.000000
                 AND Longitude >= -180.000000 AND Longitude <= 180.000000 THEN 1
            ELSE 0
        END = 1
    );
END
GO

-- 5. Preflight duplicate FileId in app.MemoryImages and enforce unique binding index
IF EXISTS (
    SELECT 1
    FROM app.MemoryImages
    GROUP BY FileId
    HAVING COUNT(*) > 1
)
BEGIN
    THROW 51002, 'Preflight migration check failed: Duplicate FileId attachments exist in app.MemoryImages. Manual cleanup required.', 1;
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'UX_MemoryImages_FileId'
      AND object_id = OBJECT_ID(N'app.MemoryImages')
)
BEGIN
    CREATE UNIQUE INDEX UX_MemoryImages_FileId ON app.MemoryImages(FileId);
END
GO
