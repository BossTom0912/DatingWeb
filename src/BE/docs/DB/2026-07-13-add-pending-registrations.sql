/*
  Apply once before deploying the pending-registration OTP flow.
  This table is temporary registration state, not an account table.
*/

USE DatingWebDb;
GO

IF OBJECT_ID(N'app.PendingRegistrations', N'U') IS NULL
BEGIN
    CREATE TABLE app.PendingRegistrations (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_PendingRegistrations PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
        Email NVARCHAR(256) NOT NULL,
        NormalizedEmail NVARCHAR(256) NOT NULL,
        UserName NVARCHAR(100) NOT NULL,
        NormalizedUserName NVARCHAR(100) NOT NULL,
        DisplayName NVARCHAR(120) NOT NULL,
        PasswordHash NVARCHAR(500) NOT NULL,
        CodeHash NVARCHAR(500) NOT NULL,
        ExpiresAt DATETIME2 NOT NULL,
        LastCodeSentAt DATETIME2 NOT NULL,
        FailedAttemptCount INT NOT NULL CONSTRAINT DF_PendingRegistrations_FailedAttemptCount DEFAULT 0,
        CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_PendingRegistrations_CreatedAt DEFAULT SYSUTCDATETIME()
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_PendingRegistrations_NormalizedEmail' AND object_id = OBJECT_ID(N'app.PendingRegistrations'))
    CREATE UNIQUE INDEX UX_PendingRegistrations_NormalizedEmail ON app.PendingRegistrations(NormalizedEmail);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_PendingRegistrations_NormalizedUserName' AND object_id = OBJECT_ID(N'app.PendingRegistrations'))
    CREATE UNIQUE INDEX UX_PendingRegistrations_NormalizedUserName ON app.PendingRegistrations(NormalizedUserName);
GO
