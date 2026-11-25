/*
  Migration 01 - G01 Core Idempotency, Audit, Notification Settings & Deduplication
  Target: SQL Server (schema app)
  Idempotent script - safe to run multiple times
*/

IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'app')
BEGIN
    EXEC('CREATE SCHEMA app');
END
GO

-- 1. Create table app.IdempotencyRecords if not exists
IF OBJECT_ID(N'app.IdempotencyRecords', N'U') IS NULL
BEGIN
    CREATE TABLE app.IdempotencyRecords (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_IdempotencyRecords PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
        KeyScope NVARCHAR(450) NOT NULL,
        IdempotencyKey UNIQUEIDENTIFIER NOT NULL,
        ActorUserId UNIQUEIDENTIFIER NOT NULL,
        OperationName NVARCHAR(100) NOT NULL,
        ResourceId NVARCHAR(100) NULL,
        RequestPayloadHash NVARCHAR(64) NOT NULL,
        ResponseStatusCode INT NOT NULL,
        ResponseBodyJson NVARCHAR(MAX) NOT NULL,
        CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_IdempotencyRecords_CreatedAt DEFAULT SYSUTCDATETIME(),
        ExpiresAt DATETIME2 NULL,
        CONSTRAINT FK_IdempotencyRecords_Users FOREIGN KEY (ActorUserId) REFERENCES app.Users(Id)
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_IdempotencyRecords_KeyScope' AND object_id = OBJECT_ID(N'app.IdempotencyRecords'))
BEGIN
    CREATE UNIQUE INDEX UX_IdempotencyRecords_KeyScope ON app.IdempotencyRecords(KeyScope);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_IdempotencyRecords_CreatedAt' AND object_id = OBJECT_ID(N'app.IdempotencyRecords'))
BEGIN
    CREATE INDEX IX_IdempotencyRecords_CreatedAt ON app.IdempotencyRecords(CreatedAt DESC);
END
GO

-- 2. Alter table app.AuditLogs (Add EventId, CorrelationId, RequestPath, HttpMethod, UserAgent)
IF COL_LENGTH(N'app.AuditLogs', N'EventId') IS NULL
BEGIN
    ALTER TABLE app.AuditLogs ADD EventId UNIQUEIDENTIFIER NULL;
END
GO

IF COL_LENGTH(N'app.AuditLogs', N'CorrelationId') IS NULL
BEGIN
    ALTER TABLE app.AuditLogs ADD CorrelationId UNIQUEIDENTIFIER NULL;
END
GO

IF COL_LENGTH(N'app.AuditLogs', N'RequestPath') IS NULL
BEGIN
    ALTER TABLE app.AuditLogs ADD RequestPath NVARCHAR(500) NULL;
END
GO

IF COL_LENGTH(N'app.AuditLogs', N'HttpMethod') IS NULL
BEGIN
    ALTER TABLE app.AuditLogs ADD HttpMethod NVARCHAR(10) NULL;
END
GO

IF COL_LENGTH(N'app.AuditLogs', N'UserAgent') IS NULL
BEGIN
    ALTER TABLE app.AuditLogs ADD UserAgent NVARCHAR(500) NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLogs_EventId' AND object_id = OBJECT_ID(N'app.AuditLogs'))
BEGIN
    CREATE INDEX IX_AuditLogs_EventId ON app.AuditLogs(EventId) WHERE EventId IS NOT NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLogs_CorrelationId' AND object_id = OBJECT_ID(N'app.AuditLogs'))
BEGIN
    CREATE INDEX IX_AuditLogs_CorrelationId ON app.AuditLogs(CorrelationId) WHERE CorrelationId IS NOT NULL;
END
GO

-- 3. Alter table app.NotificationSettings (Add EnableCoupleInvitations, EnableCoupleDisconnection)
IF COL_LENGTH(N'app.NotificationSettings', N'EnableCoupleInvitations') IS NULL
BEGIN
    ALTER TABLE app.NotificationSettings ADD EnableCoupleInvitations BIT NOT NULL CONSTRAINT DF_NotificationSettings_EnableCoupleInvitations DEFAULT 1;
END
GO

IF COL_LENGTH(N'app.NotificationSettings', N'EnableCoupleDisconnection') IS NULL
BEGIN
    ALTER TABLE app.NotificationSettings ADD EnableCoupleDisconnection BIT NOT NULL CONSTRAINT DF_NotificationSettings_EnableCoupleDisconnection DEFAULT 1;
END
GO

-- 4. Alter table app.Notifications (Add EventId and UX_Notifications_Event_Recipient)
IF COL_LENGTH(N'app.Notifications', N'EventId') IS NULL
BEGIN
    ALTER TABLE app.Notifications ADD EventId UNIQUEIDENTIFIER NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Notifications_Event_Recipient' AND object_id = OBJECT_ID(N'app.Notifications'))
BEGIN
    CREATE UNIQUE INDEX UX_Notifications_Event_Recipient ON app.Notifications(EventId, UserId) WHERE EventId IS NOT NULL;
END
GO
