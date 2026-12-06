/*
  Migration 09 - SecurityStamp on Users, Message on CoupleInvitations, CancelledAt on DatePlans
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

-- 1. Add SecurityStamp to app.Users for immediate access token revocation on LogoutAll / Lock / Delete
IF COL_LENGTH(N'app.Users', N'SecurityStamp') IS NULL
BEGIN
    ALTER TABLE app.Users
    ADD SecurityStamp NVARCHAR(64) NOT NULL
        CONSTRAINT DF_Users_SecurityStamp DEFAULT REPLACE(CONVERT(NVARCHAR(36), NEWID()), N'-', N'');
END
GO

-- 2. Add Message to app.CoupleInvitations to persist optional invitation message (max 200 chars)
IF COL_LENGTH(N'app.CoupleInvitations', N'Message') IS NULL
BEGIN
    ALTER TABLE app.CoupleInvitations
    ADD Message NVARCHAR(200) NULL;
END
GO

-- 3. Add CancelledAt to app.DatePlans so Cancelled -> Archived plans still preserve cancellation eligibility for Piggy Bank refunds
IF COL_LENGTH(N'app.DatePlans', N'CancelledAt') IS NULL
BEGIN
    ALTER TABLE app.DatePlans
    ADD CancelledAt DATETIME2 NULL;
END
GO

UPDATE app.DatePlans
SET CancelledAt = COALESCE(UpdatedAt, CreatedAt)
WHERE Status = 4 AND CancelledAt IS NULL;
GO
