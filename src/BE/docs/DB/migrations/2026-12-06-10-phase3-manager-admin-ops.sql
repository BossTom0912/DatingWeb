/*
  Migration 10 - Phase 3 Manager & Admin Operations, Moderation, Support Attachments, Templates & Runtime Settings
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

-- 1. app.DatePlanDiaryNotes: moderation status & metadata (reversible Hide/Restore separate from user IsDeleted)
IF COL_LENGTH(N'app.DatePlanDiaryNotes', N'Status') IS NULL
BEGIN
    ALTER TABLE app.DatePlanDiaryNotes
    ADD Status TINYINT NOT NULL CONSTRAINT DF_DatePlanDiaryNotes_Status DEFAULT 1;
END
GO

IF COL_LENGTH(N'app.DatePlanDiaryNotes', N'ModeratedByUserId') IS NULL
BEGIN
    ALTER TABLE app.DatePlanDiaryNotes
    ADD ModeratedByUserId UNIQUEIDENTIFIER NULL;
END
GO

IF COL_LENGTH(N'app.DatePlanDiaryNotes', N'ModeratedAt') IS NULL
BEGIN
    ALTER TABLE app.DatePlanDiaryNotes
    ADD ModeratedAt DATETIME2 NULL;
END
GO

IF COL_LENGTH(N'app.DatePlanDiaryNotes', N'ModerationReason') IS NULL
BEGIN
    ALTER TABLE app.DatePlanDiaryNotes
    ADD ModerationReason NVARCHAR(500) NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DatePlanDiaryNotes_Status' AND parent_object_id = OBJECT_ID(N'app.DatePlanDiaryNotes'))
BEGIN
    ALTER TABLE app.DatePlanDiaryNotes
    ADD CONSTRAINT CK_DatePlanDiaryNotes_Status CHECK (Status IN (1, 2));
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_DatePlanDiaryNotes_ModeratedBy' AND parent_object_id = OBJECT_ID(N'app.DatePlanDiaryNotes'))
BEGIN
    ALTER TABLE app.DatePlanDiaryNotes
    ADD CONSTRAINT FK_DatePlanDiaryNotes_ModeratedBy FOREIGN KEY (ModeratedByUserId) REFERENCES app.Users(Id);
END
GO

-- 2. app.Memories: moderation metadata + status check constraint
IF COL_LENGTH(N'app.Memories', N'ModeratedByUserId') IS NULL
BEGIN
    ALTER TABLE app.Memories
    ADD ModeratedByUserId UNIQUEIDENTIFIER NULL;
END
GO

IF COL_LENGTH(N'app.Memories', N'ModeratedAt') IS NULL
BEGIN
    ALTER TABLE app.Memories
    ADD ModeratedAt DATETIME2 NULL;
END
GO

IF COL_LENGTH(N'app.Memories', N'ModerationReason') IS NULL
BEGIN
    ALTER TABLE app.Memories
    ADD ModerationReason NVARCHAR(500) NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Memories_Status' AND parent_object_id = OBJECT_ID(N'app.Memories'))
BEGIN
    ALTER TABLE app.Memories
    ADD CONSTRAINT CK_Memories_Status CHECK (Status IN (1, 2, 3));
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Memories_ModeratedBy' AND parent_object_id = OBJECT_ID(N'app.Memories'))
BEGIN
    ALTER TABLE app.Memories
    ADD CONSTRAINT FK_Memories_ModeratedBy FOREIGN KEY (ModeratedByUserId) REFERENCES app.Users(Id);
END
GO

-- 3. app.Reports: resolution metadata, RowVersion concurrency, constraints & operational indexes
IF COL_LENGTH(N'app.Reports', N'ResolutionNote') IS NULL
BEGIN
    ALTER TABLE app.Reports
    ADD ResolutionNote NVARCHAR(1000) NULL;
END
GO

IF COL_LENGTH(N'app.Reports', N'ResolvedByUserId') IS NULL
BEGIN
    ALTER TABLE app.Reports
    ADD ResolvedByUserId UNIQUEIDENTIFIER NULL;
END
GO

IF COL_LENGTH(N'app.Reports', N'ResolvedAt') IS NULL
BEGIN
    ALTER TABLE app.Reports
    ADD ResolvedAt DATETIME2 NULL;
END
GO

IF COL_LENGTH(N'app.Reports', N'RowVersion') IS NULL
BEGIN
    ALTER TABLE app.Reports
    ADD RowVersion ROWVERSION NOT NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Reports_Status' AND parent_object_id = OBJECT_ID(N'app.Reports'))
BEGIN
    ALTER TABLE app.Reports
    ADD CONSTRAINT CK_Reports_Status CHECK (Status IN (1, 2, 3, 4));
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Reports_TargetType' AND parent_object_id = OBJECT_ID(N'app.Reports'))
BEGIN
    ALTER TABLE app.Reports
    ADD CONSTRAINT CK_Reports_TargetType CHECK (TargetType IN (1, 2, 3, 99));
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Reports_ResolvedBy' AND parent_object_id = OBJECT_ID(N'app.Reports'))
BEGIN
    ALTER TABLE app.Reports
    ADD CONSTRAINT FK_Reports_ResolvedBy FOREIGN KEY (ResolvedByUserId) REFERENCES app.Users(Id);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Reports_Reporter_CreatedAt' AND object_id = OBJECT_ID(N'app.Reports'))
BEGIN
    CREATE INDEX IX_Reports_Reporter_CreatedAt ON app.Reports(ReporterUserId, CreatedAt DESC);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Reports_AssignedManager_Status' AND object_id = OBJECT_ID(N'app.Reports'))
BEGIN
    CREATE INDEX IX_Reports_AssignedManager_Status ON app.Reports(AssignedManagerId, Status, CreatedAt DESC);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Reports_Target' AND object_id = OBJECT_ID(N'app.Reports'))
BEGIN
    CREATE INDEX IX_Reports_Target ON app.Reports(TargetType, TargetId);
END
GO

-- 4. app.SupportTickets & app.SupportTicketMessages: lifecycle timestamps, RowVersion, AttachmentFileId & indexes
IF COL_LENGTH(N'app.SupportTickets', N'ResolvedAt') IS NULL
BEGIN
    ALTER TABLE app.SupportTickets
    ADD ResolvedAt DATETIME2 NULL;
END
GO

IF COL_LENGTH(N'app.SupportTickets', N'ClosedAt') IS NULL
BEGIN
    ALTER TABLE app.SupportTickets
    ADD ClosedAt DATETIME2 NULL;
END
GO

IF COL_LENGTH(N'app.SupportTickets', N'ClosedByUserId') IS NULL
BEGIN
    ALTER TABLE app.SupportTickets
    ADD ClosedByUserId UNIQUEIDENTIFIER NULL;
END
GO

IF COL_LENGTH(N'app.SupportTickets', N'LastRepliedAt') IS NULL
BEGIN
    ALTER TABLE app.SupportTickets
    ADD LastRepliedAt DATETIME2 NULL;
END
GO

IF COL_LENGTH(N'app.SupportTickets', N'RowVersion') IS NULL
BEGIN
    ALTER TABLE app.SupportTickets
    ADD RowVersion ROWVERSION NOT NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_SupportTickets_Status' AND parent_object_id = OBJECT_ID(N'app.SupportTickets'))
BEGIN
    ALTER TABLE app.SupportTickets
    ADD CONSTRAINT CK_SupportTickets_Status CHECK (Status IN (1, 2, 3, 4));
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_SupportTickets_Priority' AND parent_object_id = OBJECT_ID(N'app.SupportTickets'))
BEGIN
    ALTER TABLE app.SupportTickets
    ADD CONSTRAINT CK_SupportTickets_Priority CHECK (Priority IN (1, 2, 3));
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_SupportTickets_ClosedBy' AND parent_object_id = OBJECT_ID(N'app.SupportTickets'))
BEGIN
    ALTER TABLE app.SupportTickets
    ADD CONSTRAINT FK_SupportTickets_ClosedBy FOREIGN KEY (ClosedByUserId) REFERENCES app.Users(Id);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_SupportTickets_User_CreatedAt' AND object_id = OBJECT_ID(N'app.SupportTickets'))
BEGIN
    CREATE INDEX IX_SupportTickets_User_CreatedAt ON app.SupportTickets(UserId, CreatedAt DESC);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_SupportTickets_AssignedManager_Status' AND object_id = OBJECT_ID(N'app.SupportTickets'))
BEGIN
    CREATE INDEX IX_SupportTickets_AssignedManager_Status ON app.SupportTickets(AssignedManagerId, Status, Priority DESC, CreatedAt DESC);
END
GO

IF COL_LENGTH(N'app.SupportTicketMessages', N'AttachmentFileId') IS NULL
BEGIN
    ALTER TABLE app.SupportTicketMessages
    ADD AttachmentFileId UNIQUEIDENTIFIER NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_SupportTicketMessages_AttachmentFile' AND parent_object_id = OBJECT_ID(N'app.SupportTicketMessages'))
BEGIN
    ALTER TABLE app.SupportTicketMessages
    ADD CONSTRAINT FK_SupportTicketMessages_AttachmentFile FOREIGN KEY (AttachmentFileId) REFERENCES app.Files(Id);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_SupportTicketMessages_AttachmentFileId' AND object_id = OBJECT_ID(N'app.SupportTicketMessages'))
BEGIN
    CREATE UNIQUE INDEX UX_SupportTicketMessages_AttachmentFileId
        ON app.SupportTicketMessages(AttachmentFileId)
        WHERE AttachmentFileId IS NOT NULL;
END
GO

-- 5. app.FoodCategories & app.MilestoneTemplates: ordering/audit columns + idempotent default seeds
IF COL_LENGTH(N'app.FoodCategories', N'SortOrder') IS NULL
BEGIN
    ALTER TABLE app.FoodCategories
    ADD SortOrder INT NOT NULL CONSTRAINT DF_FoodCategories_SortOrder DEFAULT 0;
END
GO

IF COL_LENGTH(N'app.FoodCategories', N'CreatedAt') IS NULL
BEGIN
    ALTER TABLE app.FoodCategories
    ADD CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_FoodCategories_CreatedAt DEFAULT SYSUTCDATETIME();
END
GO

IF COL_LENGTH(N'app.FoodCategories', N'UpdatedAt') IS NULL
BEGIN
    ALTER TABLE app.FoodCategories
    ADD UpdatedAt DATETIME2 NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM app.FoodCategories WHERE Code = N'VIETNAMESE')
    INSERT INTO app.FoodCategories (Code, Name, IsActive, SortOrder) VALUES (N'VIETNAMESE', N'Món Việt', 1, 1);
IF NOT EXISTS (SELECT 1 FROM app.FoodCategories WHERE Code = N'ASIAN')
    INSERT INTO app.FoodCategories (Code, Name, IsActive, SortOrder) VALUES (N'ASIAN', N'Món Á (Hàn / Nhật / Thái)', 1, 2);
IF NOT EXISTS (SELECT 1 FROM app.FoodCategories WHERE Code = N'WESTERN')
    INSERT INTO app.FoodCategories (Code, Name, IsActive, SortOrder) VALUES (N'WESTERN', N'Món Âu & Steak', 1, 3);
IF NOT EXISTS (SELECT 1 FROM app.FoodCategories WHERE Code = N'BBQ_HOTPOT')
    INSERT INTO app.FoodCategories (Code, Name, IsActive, SortOrder) VALUES (N'BBQ_HOTPOT', N'Nướng & Lẩu', 1, 4);
IF NOT EXISTS (SELECT 1 FROM app.FoodCategories WHERE Code = N'CAFE_DESSERT')
    INSERT INTO app.FoodCategories (Code, Name, IsActive, SortOrder) VALUES (N'CAFE_DESSERT', N'Cafe & Tráng miệng', 1, 5);
IF NOT EXISTS (SELECT 1 FROM app.FoodCategories WHERE Code = N'STREET_FOOD')
    INSERT INTO app.FoodCategories (Code, Name, IsActive, SortOrder) VALUES (N'STREET_FOOD', N'Ăn vặt & Đường phố', 1, 6);
IF NOT EXISTS (SELECT 1 FROM app.FoodCategories WHERE Code = N'HEALTHY')
    INSERT INTO app.FoodCategories (Code, Name, IsActive, SortOrder) VALUES (N'HEALTHY', N'Healthy & Chay', 1, 7);
IF NOT EXISTS (SELECT 1 FROM app.FoodCategories WHERE Code = N'DRINKS')
    INSERT INTO app.FoodCategories (Code, Name, IsActive, SortOrder) VALUES (N'DRINKS', N'Trà sữa & Đồ uống', 1, 8);
GO

IF NOT EXISTS (SELECT 1 FROM app.MilestoneTemplates WHERE Code = N'100_DAYS')
    INSERT INTO app.MilestoneTemplates (Code, Name, DayNumber, MonthNumber, IsActive) VALUES (N'100_DAYS', N'Kỷ niệm 100 ngày yêu nhau', 100, NULL, 1);
IF NOT EXISTS (SELECT 1 FROM app.MilestoneTemplates WHERE Code = N'6_MONTHS')
    INSERT INTO app.MilestoneTemplates (Code, Name, DayNumber, MonthNumber, IsActive) VALUES (N'6_MONTHS', N'Kỷ niệm 6 tháng bên nhau', NULL, 6, 1);
IF NOT EXISTS (SELECT 1 FROM app.MilestoneTemplates WHERE Code = N'1_YEAR')
    INSERT INTO app.MilestoneTemplates (Code, Name, DayNumber, MonthNumber, IsActive) VALUES (N'1_YEAR', N'Kỷ niệm 1 năm yêu nhau', NULL, 12, 1);
IF NOT EXISTS (SELECT 1 FROM app.MilestoneTemplates WHERE Code = N'500_DAYS')
    INSERT INTO app.MilestoneTemplates (Code, Name, DayNumber, MonthNumber, IsActive) VALUES (N'500_DAYS', N'Kỷ niệm 500 ngày yêu nhau', 500, NULL, 1);
IF NOT EXISTS (SELECT 1 FROM app.MilestoneTemplates WHERE Code = N'2_YEARS')
    INSERT INTO app.MilestoneTemplates (Code, Name, DayNumber, MonthNumber, IsActive) VALUES (N'2_YEARS', N'Kỷ niệm 2 năm bên nhau', NULL, 24, 1);
IF NOT EXISTS (SELECT 1 FROM app.MilestoneTemplates WHERE Code = N'1000_DAYS')
    INSERT INTO app.MilestoneTemplates (Code, Name, DayNumber, MonthNumber, IsActive) VALUES (N'1000_DAYS', N'Kỷ niệm 1000 ngày yêu nhau', 1000, NULL, 1);
GO

-- 6. app.Users, app.Roles, app.AppSettings, app.AuditLogs: governance metadata, constraints, indexes & runtime settings seed
IF COL_LENGTH(N'app.Users', N'LockReason') IS NULL
BEGIN
    ALTER TABLE app.Users
    ADD LockReason NVARCHAR(500) NULL;
END
GO

IF COL_LENGTH(N'app.Users', N'LockedAt') IS NULL
BEGIN
    ALTER TABLE app.Users
    ADD LockedAt DATETIME2 NULL;
END
GO

IF COL_LENGTH(N'app.Users', N'LockedByUserId') IS NULL
BEGIN
    ALTER TABLE app.Users
    ADD LockedByUserId UNIQUEIDENTIFIER NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Users_Status' AND parent_object_id = OBJECT_ID(N'app.Users'))
BEGIN
    ALTER TABLE app.Users
    ADD CONSTRAINT CK_Users_Status CHECK (Status IN (1, 2, 3));
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Users_LockedBy' AND parent_object_id = OBJECT_ID(N'app.Users'))
BEGIN
    ALTER TABLE app.Users
    ADD CONSTRAINT FK_Users_LockedBy FOREIGN KEY (LockedByUserId) REFERENCES app.Users(Id);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Users_Status_CreatedAt' AND object_id = OBJECT_ID(N'app.Users'))
BEGIN
    CREATE INDEX IX_Users_Status_CreatedAt
        ON app.Users(Status, CreatedAt DESC)
        WHERE IsDeleted = 0;
END
GO

IF COL_LENGTH(N'app.Roles', N'UpdatedAt') IS NULL
BEGIN
    ALTER TABLE app.Roles
    ADD UpdatedAt DATETIME2 NULL;
END
GO

IF COL_LENGTH(N'app.AppSettings', N'UpdatedByUserId') IS NULL
BEGIN
    ALTER TABLE app.AppSettings
    ADD UpdatedByUserId UNIQUEIDENTIFIER NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_AppSettings_UpdatedBy' AND parent_object_id = OBJECT_ID(N'app.AppSettings'))
BEGIN
    ALTER TABLE app.AppSettings
    ADD CONSTRAINT FK_AppSettings_UpdatedBy FOREIGN KEY (UpdatedByUserId) REFERENCES app.Users(Id);
END
GO

IF NOT EXISTS (SELECT 1 FROM app.AppSettings WHERE [Key] = N'CoupleDisconnection.PartnerResponseHours')
    INSERT INTO app.AppSettings ([Key], [Value], ValueType, GroupName, Description, IsSensitive)
    VALUES (N'CoupleDisconnection.PartnerResponseHours', N'72', N'Int32', N'CoupleDisconnection', N'Hours before requester can escalate pending disconnection request to Admin', 0);

IF NOT EXISTS (SELECT 1 FROM app.AppSettings WHERE [Key] = N'CoupleDisconnection.RequestExpiryDays')
    INSERT INTO app.AppSettings ([Key], [Value], ValueType, GroupName, Description, IsSensitive)
    VALUES (N'CoupleDisconnection.RequestExpiryDays', N'14', N'Int32', N'CoupleDisconnection', N'Days before an unescalated disconnection request expires automatically', 0);

IF NOT EXISTS (SELECT 1 FROM app.AppSettings WHERE [Key] = N'CoupleDisconnection.AdminRejectCooldownDays')
    INSERT INTO app.AppSettings ([Key], [Value], ValueType, GroupName, Description, IsSensitive)
    VALUES (N'CoupleDisconnection.AdminRejectCooldownDays', N'7', N'Int32', N'CoupleDisconnection', N'Cooldown days after Admin rejects a disconnection request', 0);

IF NOT EXISTS (SELECT 1 FROM app.AppSettings WHERE [Key] = N'Auth.AuraIdAllowUserRegenerate')
    INSERT INTO app.AppSettings ([Key], [Value], ValueType, GroupName, Description, IsSensitive)
    VALUES (N'Auth.AuraIdAllowUserRegenerate', N'true', N'Boolean', N'Auth', N'Allow users to regenerate their own Aura ID when no invitation is pending', 0);

IF NOT EXISTS (SELECT 1 FROM app.AppSettings WHERE [Key] = N'PiggyBank.AllowOverTargetContribution')
    INSERT INTO app.AppSettings ([Key], [Value], ValueType, GroupName, Description, IsSensitive)
    VALUES (N'PiggyBank.AllowOverTargetContribution', N'false', N'Boolean', N'PiggyBank', N'Allow piggy bank contributions exceeding target amount', 0);

IF NOT EXISTS (SELECT 1 FROM app.AppSettings WHERE [Key] = N'PiggyBank.AllowCompletedGoalTransaction')
    INSERT INTO app.AppSettings ([Key], [Value], ValueType, GroupName, Description, IsSensitive)
    VALUES (N'PiggyBank.AllowCompletedGoalTransaction', N'false', N'Boolean', N'PiggyBank', N'Allow transactions on completed piggy bank goals by default', 0);

IF NOT EXISTS (SELECT 1 FROM app.AppSettings WHERE [Key] = N'Dashboard.UpcomingMilestoneWindowDays')
    INSERT INTO app.AppSettings ([Key], [Value], ValueType, GroupName, Description, IsSensitive)
    VALUES (N'Dashboard.UpcomingMilestoneWindowDays', N'90', N'Int32', N'Dashboard', N'Number of upcoming days scanned for couple milestones on Dashboard', 0);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLogs_Actor_CreatedAt' AND object_id = OBJECT_ID(N'app.AuditLogs'))
BEGIN
    CREATE INDEX IX_AuditLogs_Actor_CreatedAt ON app.AuditLogs(ActorUserId, CreatedAt DESC);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLogs_Action_CreatedAt' AND object_id = OBJECT_ID(N'app.AuditLogs'))
BEGIN
    CREATE INDEX IX_AuditLogs_Action_CreatedAt ON app.AuditLogs(Action, CreatedAt DESC);
END
GO
