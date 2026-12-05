/*
  Migration 07 - G09 Hero Background Sync & Date Plan Multi-Locations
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

-- 1. Add per-member HeroBackgroundFileId to app.CoupleMembers so each partner can keep default or custom synced photo independently
IF COL_LENGTH(N'app.CoupleMembers', N'HeroBackgroundFileId') IS NULL
BEGIN
    ALTER TABLE app.CoupleMembers ADD HeroBackgroundFileId UNIQUEIDENTIFIER NULL;
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.foreign_keys
    WHERE name = N'FK_CoupleMembers_HeroBackgroundFile'
      AND parent_object_id = OBJECT_ID(N'app.CoupleMembers')
)
BEGIN
    ALTER TABLE app.CoupleMembers
    ADD CONSTRAINT FK_CoupleMembers_HeroBackgroundFile
    FOREIGN KEY (HeroBackgroundFileId) REFERENCES app.Files(Id);
END
GO

-- 2. Create app.CoupleHeroSyncRequests to track partner sync invitations for Home hero backgrounds
IF OBJECT_ID(N'app.CoupleHeroSyncRequests', N'U') IS NULL
BEGIN
    CREATE TABLE app.CoupleHeroSyncRequests (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_CoupleHeroSyncRequests PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
        CoupleId UNIQUEIDENTIFIER NOT NULL,
        ProposedByUserId UNIQUEIDENTIFIER NOT NULL,
        TargetUserId UNIQUEIDENTIFIER NOT NULL,
        FileId UNIQUEIDENTIFIER NOT NULL,
        Status TINYINT NOT NULL CONSTRAINT DF_CoupleHeroSyncRequests_Status DEFAULT 1, -- Pending=1, Accepted=2, Declined=3, Superseded=4
        CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_CoupleHeroSyncRequests_CreatedAt DEFAULT SYSUTCDATETIME(),
        RespondedAt DATETIME2 NULL,
        CONSTRAINT FK_CoupleHeroSyncRequests_Couples FOREIGN KEY (CoupleId) REFERENCES app.Couples(Id),
        CONSTRAINT FK_CoupleHeroSyncRequests_ProposedBy FOREIGN KEY (ProposedByUserId) REFERENCES app.Users(Id),
        CONSTRAINT FK_CoupleHeroSyncRequests_TargetUser FOREIGN KEY (TargetUserId) REFERENCES app.Users(Id),
        CONSTRAINT FK_CoupleHeroSyncRequests_Files FOREIGN KEY (FileId) REFERENCES app.Files(Id)
    );
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'UX_CoupleHeroSyncRequests_Couple_Pending'
      AND object_id = OBJECT_ID(N'app.CoupleHeroSyncRequests')
)
BEGIN
    CREATE UNIQUE INDEX UX_CoupleHeroSyncRequests_Couple_Pending
    ON app.CoupleHeroSyncRequests(CoupleId)
    WHERE Status = 1;
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_CoupleHeroSyncRequests_Target_Status'
      AND object_id = OBJECT_ID(N'app.CoupleHeroSyncRequests')
)
BEGIN
    CREATE INDEX IX_CoupleHeroSyncRequests_Target_Status
    ON app.CoupleHeroSyncRequests(TargetUserId, Status, CreatedAt DESC);
END
GO

-- 3. Create app.DatePlanLocations to store ordered multi-location stops per date plan
IF OBJECT_ID(N'app.DatePlanLocations', N'U') IS NULL
BEGIN
    CREATE TABLE app.DatePlanLocations (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_DatePlanLocations PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
        DatePlanId UNIQUEIDENTIFIER NOT NULL,
        Name NVARCHAR(250) NOT NULL,
        SortOrder INT NOT NULL CONSTRAINT DF_DatePlanLocations_SortOrder DEFAULT 0,
        CONSTRAINT FK_DatePlanLocations_DatePlans FOREIGN KEY (DatePlanId) REFERENCES app.DatePlans(Id)
    );
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_DatePlanLocations_DatePlan'
      AND object_id = OBJECT_ID(N'app.DatePlanLocations')
)
BEGIN
    CREATE INDEX IX_DatePlanLocations_DatePlan
    ON app.DatePlanLocations(DatePlanId, SortOrder);
END
GO

-- Backfill single LocationName into app.DatePlanLocations for existing rows without child locations
INSERT INTO app.DatePlanLocations (DatePlanId, Name, SortOrder)
SELECT dp.Id, LTRIM(RTRIM(dp.LocationName)), 0
FROM app.DatePlans dp
WHERE dp.LocationName IS NOT NULL
  AND LEN(LTRIM(RTRIM(dp.LocationName))) > 0
  AND NOT EXISTS (
      SELECT 1 FROM app.DatePlanLocations dpl WHERE dpl.DatePlanId = dp.Id
  );
GO
