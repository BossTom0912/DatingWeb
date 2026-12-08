/*
  Migration 11 - Password Reset Tokens & RefreshToken RevokedReason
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

-- 1. Create app.PasswordResetTokens for OTP-based forgot/reset password flow
IF OBJECT_ID(N'app.PasswordResetTokens', N'U') IS NULL
BEGIN
    CREATE TABLE app.PasswordResetTokens (
        Id UNIQUEIDENTIFIER NOT NULL
            CONSTRAINT PK_PasswordResetTokens PRIMARY KEY
            CONSTRAINT DF_PasswordResetTokens_Id DEFAULT NEWSEQUENTIALID(),
        UserId UNIQUEIDENTIFIER NOT NULL,
        NormalizedEmail NVARCHAR(256) NOT NULL,
        CodeHash NVARCHAR(500) NOT NULL,
        ExpiresAt DATETIME2 NOT NULL,
        LastCodeSentAt DATETIME2 NOT NULL,
        FailedAttemptCount INT NOT NULL
            CONSTRAINT DF_PasswordResetTokens_FailedAttemptCount DEFAULT 0,
        UsedAt DATETIME2 NULL,
        CreatedAt DATETIME2 NOT NULL
            CONSTRAINT DF_PasswordResetTokens_CreatedAt DEFAULT SYSUTCDATETIME(),
        CONSTRAINT FK_PasswordResetTokens_Users FOREIGN KEY (UserId) REFERENCES app.Users(Id)
    );
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.foreign_keys
    WHERE name = N'FK_PasswordResetTokens_Users'
      AND parent_object_id = OBJECT_ID(N'app.PasswordResetTokens')
)
BEGIN
    ALTER TABLE app.PasswordResetTokens
    ADD CONSTRAINT FK_PasswordResetTokens_Users FOREIGN KEY (UserId) REFERENCES app.Users(Id);
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_PasswordResetTokens_NormalizedEmail_UsedAt_ExpiresAt'
      AND object_id = OBJECT_ID(N'app.PasswordResetTokens')
)
BEGIN
    CREATE INDEX IX_PasswordResetTokens_NormalizedEmail_UsedAt_ExpiresAt
        ON app.PasswordResetTokens(NormalizedEmail, UsedAt, ExpiresAt);
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_PasswordResetTokens_UserId_UsedAt'
      AND object_id = OBJECT_ID(N'app.PasswordResetTokens')
)
BEGIN
    CREATE INDEX IX_PasswordResetTokens_UserId_UsedAt
        ON app.PasswordResetTokens(UserId, UsedAt);
END
GO

-- 2. Add RevokedReason to app.RefreshTokens to record session revocation cause (e.g. PasswordReset, PasswordChanged)
IF COL_LENGTH(N'app.RefreshTokens', N'RevokedReason') IS NULL
BEGIN
    ALTER TABLE app.RefreshTokens
    ADD RevokedReason NVARCHAR(100) NULL;
END
GO
