/*
  DatingWeb / Aura of Intimacy - SQL Server schema v1

  Design notes:
  - Domain entities should be generated/kept in Domain.
  - EF Core DbContext and table mappings belong in Infrastructure.
  - Status columns use TINYINT and should map to Domain enums.
  - Role, permission, lookup, and app setting values are stored/seeded so they are not hardcoded in controllers/services.
*/

IF DB_ID(N'DatingWebDb') IS NULL
    CREATE DATABASE DatingWebDb;
GO

USE DatingWebDb;
GO

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'app')
    EXEC('CREATE SCHEMA app');
GO

/* =========================================================
   1. Identity, auth, roles, permissions
   ========================================================= */

CREATE TABLE app.Users (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Users PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    Email NVARCHAR(256) NOT NULL,
    NormalizedEmail NVARCHAR(256) NOT NULL,
    UserName NVARCHAR(100) NOT NULL,
    NormalizedUserName NVARCHAR(100) NOT NULL,
    PasswordHash NVARCHAR(500) NOT NULL,
    PhoneNumber NVARCHAR(30) NULL,
    EmailConfirmed BIT NOT NULL CONSTRAINT DF_Users_EmailConfirmed DEFAULT 0,
    Status TINYINT NOT NULL CONSTRAINT DF_Users_Status DEFAULT 1, -- Domain enum: Active=1, Locked=2, Deleted=3
    LastLoginAt DATETIME2 NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Users_CreatedAt DEFAULT SYSUTCDATETIME(),
    UpdatedAt DATETIME2 NULL,
    DeletedAt DATETIME2 NULL,
    IsDeleted BIT NOT NULL CONSTRAINT DF_Users_IsDeleted DEFAULT 0
);
GO

CREATE UNIQUE INDEX UX_Users_NormalizedEmail ON app.Users(NormalizedEmail) WHERE IsDeleted = 0;
CREATE UNIQUE INDEX UX_Users_NormalizedUserName ON app.Users(NormalizedUserName) WHERE IsDeleted = 0;
GO

CREATE TABLE app.Files (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Files PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    OwnerUserId UNIQUEIDENTIFIER NULL,
    OriginalFileName NVARCHAR(255) NOT NULL,
    StoredFileName NVARCHAR(255) NOT NULL,
    ContentType NVARCHAR(100) NOT NULL,
    FileSizeBytes BIGINT NOT NULL,
    StorageProvider NVARCHAR(50) NOT NULL,
    StoragePath NVARCHAR(1000) NOT NULL,
    PublicUrl NVARCHAR(1000) NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Files_CreatedAt DEFAULT SYSUTCDATETIME(),
    IsDeleted BIT NOT NULL CONSTRAINT DF_Files_IsDeleted DEFAULT 0,
    CONSTRAINT FK_Files_OwnerUser FOREIGN KEY (OwnerUserId) REFERENCES app.Users(Id)
);
GO

CREATE TABLE app.UserProfiles (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_UserProfiles PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    UserId UNIQUEIDENTIFIER NOT NULL,
    DisplayName NVARCHAR(120) NOT NULL,
    AvatarFileId UNIQUEIDENTIFIER NULL,
    Bio NVARCHAR(500) NULL,
    BirthDate DATE NULL,
    Gender TINYINT NULL, -- Domain enum
    AuraId NVARCHAR(30) NOT NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_UserProfiles_CreatedAt DEFAULT SYSUTCDATETIME(),
    UpdatedAt DATETIME2 NULL,
    CONSTRAINT FK_UserProfiles_Users FOREIGN KEY (UserId) REFERENCES app.Users(Id),
    CONSTRAINT FK_UserProfiles_AvatarFile FOREIGN KEY (AvatarFileId) REFERENCES app.Files(Id)
);
GO

CREATE UNIQUE INDEX UX_UserProfiles_UserId ON app.UserProfiles(UserId);
CREATE UNIQUE INDEX UX_UserProfiles_AuraId ON app.UserProfiles(AuraId);
GO

CREATE TABLE app.Roles (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Roles PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    Code NVARCHAR(50) NOT NULL,
    Name NVARCHAR(100) NOT NULL,
    Description NVARCHAR(300) NULL,
    IsSystemRole BIT NOT NULL CONSTRAINT DF_Roles_IsSystemRole DEFAULT 1,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Roles_CreatedAt DEFAULT SYSUTCDATETIME()
);
GO

CREATE UNIQUE INDEX UX_Roles_Code ON app.Roles(Code);
GO

CREATE TABLE app.Permissions (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Permissions PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    Code NVARCHAR(100) NOT NULL,
    Name NVARCHAR(150) NOT NULL,
    GroupName NVARCHAR(100) NOT NULL,
    Description NVARCHAR(300) NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Permissions_CreatedAt DEFAULT SYSUTCDATETIME()
);
GO

CREATE UNIQUE INDEX UX_Permissions_Code ON app.Permissions(Code);
GO

CREATE TABLE app.UserRoles (
    UserId UNIQUEIDENTIFIER NOT NULL,
    RoleId UNIQUEIDENTIFIER NOT NULL,
    AssignedAt DATETIME2 NOT NULL CONSTRAINT DF_UserRoles_AssignedAt DEFAULT SYSUTCDATETIME(),
    AssignedByUserId UNIQUEIDENTIFIER NULL,
    CONSTRAINT PK_UserRoles PRIMARY KEY (UserId, RoleId),
    CONSTRAINT FK_UserRoles_Users FOREIGN KEY (UserId) REFERENCES app.Users(Id),
    CONSTRAINT FK_UserRoles_Roles FOREIGN KEY (RoleId) REFERENCES app.Roles(Id),
    CONSTRAINT FK_UserRoles_AssignedBy FOREIGN KEY (AssignedByUserId) REFERENCES app.Users(Id)
);
GO

CREATE TABLE app.RolePermissions (
    RoleId UNIQUEIDENTIFIER NOT NULL,
    PermissionId UNIQUEIDENTIFIER NOT NULL,
    CONSTRAINT PK_RolePermissions PRIMARY KEY (RoleId, PermissionId),
    CONSTRAINT FK_RolePermissions_Roles FOREIGN KEY (RoleId) REFERENCES app.Roles(Id),
    CONSTRAINT FK_RolePermissions_Permissions FOREIGN KEY (PermissionId) REFERENCES app.Permissions(Id)
);
GO

CREATE TABLE app.RefreshTokens (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_RefreshTokens PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    UserId UNIQUEIDENTIFIER NOT NULL,
    TokenHash NVARCHAR(500) NOT NULL,
    ExpiresAt DATETIME2 NOT NULL,
    RevokedAt DATETIME2 NULL,
    DeviceInfo NVARCHAR(300) NULL,
    IpAddress NVARCHAR(64) NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_RefreshTokens_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT FK_RefreshTokens_Users FOREIGN KEY (UserId) REFERENCES app.Users(Id)
);
GO

CREATE INDEX IX_RefreshTokens_UserId ON app.RefreshTokens(UserId);
CREATE INDEX IX_RefreshTokens_ExpiresAt ON app.RefreshTokens(ExpiresAt);
GO

/* Temporary state only. A row here is not a registered user and must be deleted after OTP success or expiry. */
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
GO

CREATE UNIQUE INDEX UX_PendingRegistrations_NormalizedEmail ON app.PendingRegistrations(NormalizedEmail);
CREATE UNIQUE INDEX UX_PendingRegistrations_NormalizedUserName ON app.PendingRegistrations(NormalizedUserName);
GO

/* =========================================================
   2. Couple core
   ========================================================= */

CREATE TABLE app.Couples (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Couples PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    DisplayName NVARCHAR(150) NULL,
    RelationshipStartDate DATE NOT NULL,
    Status TINYINT NOT NULL CONSTRAINT DF_Couples_Status DEFAULT 1, -- Active=1, Disconnected=2, Archived=3
    DisconnectedAt DATETIME2 NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Couples_CreatedAt DEFAULT SYSUTCDATETIME(),
    UpdatedAt DATETIME2 NULL,
    DeletedAt DATETIME2 NULL,
    IsDeleted BIT NOT NULL CONSTRAINT DF_Couples_IsDeleted DEFAULT 0,
    RowVersion ROWVERSION NOT NULL
);
GO

CREATE TABLE app.CoupleMembers (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_CoupleMembers PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    CoupleId UNIQUEIDENTIFIER NOT NULL,
    UserId UNIQUEIDENTIFIER NOT NULL,
    MemberRole TINYINT NOT NULL CONSTRAINT DF_CoupleMembers_MemberRole DEFAULT 1, -- Partner=1, Owner=2
    Status TINYINT NOT NULL CONSTRAINT DF_CoupleMembers_Status DEFAULT 1, -- Active=1, Left=2
    Nickname NVARCHAR(120) NULL,
    JoinedAt DATETIME2 NOT NULL CONSTRAINT DF_CoupleMembers_JoinedAt DEFAULT SYSUTCDATETIME(),
    LeftAt DATETIME2 NULL,
    CONSTRAINT FK_CoupleMembers_Couples FOREIGN KEY (CoupleId) REFERENCES app.Couples(Id),
    CONSTRAINT FK_CoupleMembers_Users FOREIGN KEY (UserId) REFERENCES app.Users(Id)
);
GO

CREATE UNIQUE INDEX UX_CoupleMembers_Couple_User ON app.CoupleMembers(CoupleId, UserId);
CREATE UNIQUE INDEX UX_CoupleMembers_User_Active ON app.CoupleMembers(UserId) WHERE Status = 1;
CREATE INDEX IX_CoupleMembers_User_Status ON app.CoupleMembers(UserId, Status);
GO

CREATE TABLE app.CoupleDisconnectionRequests (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_CoupleDisconnectionRequests PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    CoupleId UNIQUEIDENTIFIER NOT NULL,
    RequestedByUserId UNIQUEIDENTIFIER NOT NULL,
    RequestReason NVARCHAR(1000) NOT NULL,
    RespondedByUserId UNIQUEIDENTIFIER NULL,
    PartnerReason NVARCHAR(1000) NULL,
    AdminReviewedByUserId UNIQUEIDENTIFIER NULL,
    AdminDecisionReason NVARCHAR(1000) NULL,
    Status TINYINT NOT NULL CONSTRAINT DF_CoupleDisconnectionRequests_Status DEFAULT 1, -- PendingPartnerApproval=1
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_CoupleDisconnectionRequests_CreatedAt DEFAULT SYSUTCDATETIME(),
    RespondedAt DATETIME2 NULL,
    AdminReviewedAt DATETIME2 NULL,
    RowVersion ROWVERSION NOT NULL,
    CONSTRAINT FK_CoupleDisconnectionRequests_Couples FOREIGN KEY (CoupleId) REFERENCES app.Couples(Id),
    CONSTRAINT FK_CoupleDisconnectionRequests_Requester FOREIGN KEY (RequestedByUserId) REFERENCES app.Users(Id),
    CONSTRAINT FK_CoupleDisconnectionRequests_Responder FOREIGN KEY (RespondedByUserId) REFERENCES app.Users(Id),
    CONSTRAINT FK_CoupleDisconnectionRequests_AdminReviewer FOREIGN KEY (AdminReviewedByUserId) REFERENCES app.Users(Id)
);
GO

CREATE UNIQUE INDEX UX_CoupleDisconnectionRequests_Couple_Pending ON app.CoupleDisconnectionRequests(CoupleId) WHERE Status = 1;
CREATE INDEX IX_CoupleDisconnectionRequests_Couple_CreatedAt ON app.CoupleDisconnectionRequests(CoupleId, CreatedAt DESC);
GO

CREATE TABLE app.CoupleInvitations (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_CoupleInvitations PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    SenderUserId UNIQUEIDENTIFIER NOT NULL,
    ReceiverUserId UNIQUEIDENTIFIER NULL,
    ReceiverAuraId NVARCHAR(30) NOT NULL,
    Status TINYINT NOT NULL CONSTRAINT DF_CoupleInvitations_Status DEFAULT 1, -- Pending=1, Accepted=2, Rejected=3, Expired=4, Cancelled=5
    ExpiresAt DATETIME2 NOT NULL,
    RespondedAt DATETIME2 NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_CoupleInvitations_CreatedAt DEFAULT SYSUTCDATETIME(),
    RowVersion ROWVERSION NOT NULL,
    CONSTRAINT FK_CoupleInvitations_Sender FOREIGN KEY (SenderUserId) REFERENCES app.Users(Id),
    CONSTRAINT FK_CoupleInvitations_Receiver FOREIGN KEY (ReceiverUserId) REFERENCES app.Users(Id)
);
GO

CREATE UNIQUE INDEX UX_CoupleInvitations_Sender_ReceiverAura_Pending ON app.CoupleInvitations(SenderUserId, ReceiverAuraId) WHERE Status = 1;
CREATE INDEX IX_CoupleInvitations_Sender ON app.CoupleInvitations(SenderUserId);
CREATE INDEX IX_CoupleInvitations_Receiver ON app.CoupleInvitations(ReceiverUserId);
CREATE INDEX IX_CoupleInvitations_ReceiverAura_Status ON app.CoupleInvitations(ReceiverAuraId, Status);
GO

CREATE TABLE app.CoupleSettings (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_CoupleSettings PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    CoupleId UNIQUEIDENTIFIER NOT NULL,
    AllowPartnerEditMemory BIT NOT NULL CONSTRAINT DF_CoupleSettings_AllowPartnerEditMemory DEFAULT 1,
    AllowPartnerEditDatePlan BIT NOT NULL CONSTRAINT DF_CoupleSettings_AllowPartnerEditDatePlan DEFAULT 1,
    PrivacyLevel TINYINT NOT NULL CONSTRAINT DF_CoupleSettings_PrivacyLevel DEFAULT 1, -- CoupleOnly=1
    UpdatedAt DATETIME2 NULL,
    CONSTRAINT FK_CoupleSettings_Couples FOREIGN KEY (CoupleId) REFERENCES app.Couples(Id)
);
GO

CREATE UNIQUE INDEX UX_CoupleSettings_CoupleId ON app.CoupleSettings(CoupleId);
GO

/* =========================================================
   3. Dashboard and milestones
   ========================================================= */

CREATE TABLE app.MilestoneTemplates (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_MilestoneTemplates PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    Code NVARCHAR(50) NOT NULL,
    Name NVARCHAR(150) NOT NULL,
    DayNumber INT NULL,
    MonthNumber INT NULL,
    IsActive BIT NOT NULL CONSTRAINT DF_MilestoneTemplates_IsActive DEFAULT 1,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_MilestoneTemplates_CreatedAt DEFAULT SYSUTCDATETIME()
);
GO

CREATE UNIQUE INDEX UX_MilestoneTemplates_Code ON app.MilestoneTemplates(Code);
GO

CREATE TABLE app.CoupleMilestones (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_CoupleMilestones PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    CoupleId UNIQUEIDENTIFIER NOT NULL,
    TemplateId UNIQUEIDENTIFIER NULL,
    Title NVARCHAR(150) NOT NULL,
    TargetDate DATE NOT NULL,
    CompletedAt DATETIME2 NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_CoupleMilestones_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT FK_CoupleMilestones_Couples FOREIGN KEY (CoupleId) REFERENCES app.Couples(Id),
    CONSTRAINT FK_CoupleMilestones_Template FOREIGN KEY (TemplateId) REFERENCES app.MilestoneTemplates(Id)
);
GO

CREATE INDEX IX_CoupleMilestones_Couple_TargetDate ON app.CoupleMilestones(CoupleId, TargetDate);
GO

/* =========================================================
   4. Memory Map
   ========================================================= */

CREATE TABLE app.Memories (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Memories PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    CoupleId UNIQUEIDENTIFIER NOT NULL,
    Title NVARCHAR(200) NOT NULL,
    LocationName NVARCHAR(250) NOT NULL,
    Latitude DECIMAL(9,6) NULL,
    Longitude DECIMAL(9,6) NULL,
    MemoryDate DATE NOT NULL,
    Type TINYINT NOT NULL, -- Visited=1, Wishlist=2
    Description NVARCHAR(2000) NULL,
    IsFavorite BIT NOT NULL CONSTRAINT DF_Memories_IsFavorite DEFAULT 0,
    Visibility TINYINT NOT NULL CONSTRAINT DF_Memories_Visibility DEFAULT 1, -- CoupleOnly=1, Private=2, Public=3
    Status TINYINT NOT NULL CONSTRAINT DF_Memories_Status DEFAULT 1, -- Active=1, Hidden=2, Archived=3
    CreatedByUserId UNIQUEIDENTIFIER NOT NULL,
    UpdatedByUserId UNIQUEIDENTIFIER NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Memories_CreatedAt DEFAULT SYSUTCDATETIME(),
    UpdatedAt DATETIME2 NULL,
    DeletedAt DATETIME2 NULL,
    IsDeleted BIT NOT NULL CONSTRAINT DF_Memories_IsDeleted DEFAULT 0,
    CONSTRAINT FK_Memories_Couples FOREIGN KEY (CoupleId) REFERENCES app.Couples(Id),
    CONSTRAINT FK_Memories_CreatedBy FOREIGN KEY (CreatedByUserId) REFERENCES app.Users(Id),
    CONSTRAINT FK_Memories_UpdatedBy FOREIGN KEY (UpdatedByUserId) REFERENCES app.Users(Id)
);
GO

CREATE INDEX IX_Memories_Couple_Type_Date ON app.Memories(CoupleId, Type, MemoryDate DESC) WHERE IsDeleted = 0;
CREATE INDEX IX_Memories_Couple_Favorite ON app.Memories(CoupleId, IsFavorite) WHERE IsDeleted = 0;
GO

CREATE TABLE app.MemoryImages (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_MemoryImages PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    MemoryId UNIQUEIDENTIFIER NOT NULL,
    FileId UNIQUEIDENTIFIER NOT NULL,
    SortOrder INT NOT NULL CONSTRAINT DF_MemoryImages_SortOrder DEFAULT 0,
    Caption NVARCHAR(300) NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_MemoryImages_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT FK_MemoryImages_Memories FOREIGN KEY (MemoryId) REFERENCES app.Memories(Id),
    CONSTRAINT FK_MemoryImages_Files FOREIGN KEY (FileId) REFERENCES app.Files(Id)
);
GO

CREATE INDEX IX_MemoryImages_MemoryId ON app.MemoryImages(MemoryId);
GO

CREATE TABLE app.MemoryTags (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_MemoryTags PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    MemoryId UNIQUEIDENTIFIER NOT NULL,
    Name NVARCHAR(80) NOT NULL,
    CONSTRAINT FK_MemoryTags_Memories FOREIGN KEY (MemoryId) REFERENCES app.Memories(Id)
);
GO

CREATE INDEX IX_MemoryTags_MemoryId ON app.MemoryTags(MemoryId);
GO

/* =========================================================
   5. Food Roulette
   ========================================================= */

CREATE TABLE app.FoodCategories (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_FoodCategories PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    Code NVARCHAR(50) NOT NULL,
    Name NVARCHAR(120) NOT NULL,
    IsActive BIT NOT NULL CONSTRAINT DF_FoodCategories_IsActive DEFAULT 1
);
GO

CREATE UNIQUE INDEX UX_FoodCategories_Code ON app.FoodCategories(Code);
GO

CREATE TABLE app.FoodItems (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_FoodItems PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    CoupleId UNIQUEIDENTIFIER NOT NULL,
    Name NVARCHAR(150) NOT NULL,
    Color NVARCHAR(20) NULL,
    CategoryId UNIQUEIDENTIFIER NULL,
    CreatedByUserId UNIQUEIDENTIFIER NOT NULL,
    IsActive BIT NOT NULL CONSTRAINT DF_FoodItems_IsActive DEFAULT 1,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_FoodItems_CreatedAt DEFAULT SYSUTCDATETIME(),
    UpdatedAt DATETIME2 NULL,
    IsDeleted BIT NOT NULL CONSTRAINT DF_FoodItems_IsDeleted DEFAULT 0,
    CONSTRAINT FK_FoodItems_Couples FOREIGN KEY (CoupleId) REFERENCES app.Couples(Id),
    CONSTRAINT FK_FoodItems_Category FOREIGN KEY (CategoryId) REFERENCES app.FoodCategories(Id),
    CONSTRAINT FK_FoodItems_CreatedBy FOREIGN KEY (CreatedByUserId) REFERENCES app.Users(Id)
);
GO

CREATE INDEX IX_FoodItems_Couple ON app.FoodItems(CoupleId) WHERE IsDeleted = 0;
GO

CREATE TABLE app.FoodRouletteSpins (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_FoodRouletteSpins PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    CoupleId UNIQUEIDENTIFIER NOT NULL,
    SelectedFoodItemId UNIQUEIDENTIFIER NOT NULL,
    SpunByUserId UNIQUEIDENTIFIER NOT NULL,
    ResultAt DATETIME2 NOT NULL CONSTRAINT DF_FoodRouletteSpins_ResultAt DEFAULT SYSUTCDATETIME(),
    Note NVARCHAR(500) NULL,
    CONSTRAINT FK_FoodRouletteSpins_Couples FOREIGN KEY (CoupleId) REFERENCES app.Couples(Id),
    CONSTRAINT FK_FoodRouletteSpins_FoodItems FOREIGN KEY (SelectedFoodItemId) REFERENCES app.FoodItems(Id),
    CONSTRAINT FK_FoodRouletteSpins_SpunBy FOREIGN KEY (SpunByUserId) REFERENCES app.Users(Id)
);
GO

CREATE INDEX IX_FoodRouletteSpins_Couple_ResultAt ON app.FoodRouletteSpins(CoupleId, ResultAt DESC);
GO

/* =========================================================
   6. Date Planner
   ========================================================= */

CREATE TABLE app.DatePlans (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_DatePlans PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    CoupleId UNIQUEIDENTIFIER NOT NULL,
    Title NVARCHAR(200) NOT NULL,
    Description NVARCHAR(2000) NULL,
    PlannedAt DATETIME2 NOT NULL,
    LocationName NVARCHAR(250) NULL,
    CoverFileId UNIQUEIDENTIFIER NULL,
    Status TINYINT NOT NULL CONSTRAINT DF_DatePlans_Status DEFAULT 1, -- Draft=1, Planned=2, Done=3, Cancelled=4, Archived=5
    ProgressPercent TINYINT NOT NULL CONSTRAINT DF_DatePlans_ProgressPercent DEFAULT 0,
    CreatedByUserId UNIQUEIDENTIFIER NOT NULL,
    UpdatedByUserId UNIQUEIDENTIFIER NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_DatePlans_CreatedAt DEFAULT SYSUTCDATETIME(),
    UpdatedAt DATETIME2 NULL,
    DeletedAt DATETIME2 NULL,
    IsDeleted BIT NOT NULL CONSTRAINT DF_DatePlans_IsDeleted DEFAULT 0,
    CONSTRAINT FK_DatePlans_Couples FOREIGN KEY (CoupleId) REFERENCES app.Couples(Id),
    CONSTRAINT FK_DatePlans_CoverFile FOREIGN KEY (CoverFileId) REFERENCES app.Files(Id),
    CONSTRAINT FK_DatePlans_CreatedBy FOREIGN KEY (CreatedByUserId) REFERENCES app.Users(Id),
    CONSTRAINT FK_DatePlans_UpdatedBy FOREIGN KEY (UpdatedByUserId) REFERENCES app.Users(Id)
);
GO

CREATE INDEX IX_DatePlans_Couple_PlannedAt ON app.DatePlans(CoupleId, PlannedAt DESC) WHERE IsDeleted = 0;
GO

CREATE TABLE app.DatePlanActivities (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_DatePlanActivities PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    DatePlanId UNIQUEIDENTIFIER NOT NULL,
    StartTime TIME NOT NULL,
    EndTime TIME NULL,
    Title NVARCHAR(180) NOT NULL,
    Description NVARCHAR(1000) NULL,
    LocationName NVARCHAR(250) NULL,
    SortOrder INT NOT NULL CONSTRAINT DF_DatePlanActivities_SortOrder DEFAULT 0,
    CONSTRAINT FK_DatePlanActivities_DatePlans FOREIGN KEY (DatePlanId) REFERENCES app.DatePlans(Id)
);
GO

CREATE INDEX IX_DatePlanActivities_DatePlan ON app.DatePlanActivities(DatePlanId, SortOrder);
GO

CREATE TABLE app.DatePlanChecklistItems (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_DatePlanChecklistItems PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    DatePlanId UNIQUEIDENTIFIER NOT NULL,
    Text NVARCHAR(300) NOT NULL,
    IsCompleted BIT NOT NULL CONSTRAINT DF_DatePlanChecklistItems_IsCompleted DEFAULT 0,
    CompletedAt DATETIME2 NULL,
    SortOrder INT NOT NULL CONSTRAINT DF_DatePlanChecklistItems_SortOrder DEFAULT 0,
    CONSTRAINT FK_DatePlanChecklistItems_DatePlans FOREIGN KEY (DatePlanId) REFERENCES app.DatePlans(Id)
);
GO

CREATE INDEX IX_DatePlanChecklistItems_DatePlan ON app.DatePlanChecklistItems(DatePlanId, SortOrder);
GO

CREATE TABLE app.DatePlanDiaryNotes (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_DatePlanDiaryNotes PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    DatePlanId UNIQUEIDENTIFIER NOT NULL,
    UserId UNIQUEIDENTIFIER NOT NULL,
    Mood NVARCHAR(30) NULL,
    Content NVARCHAR(3000) NOT NULL,
    Visibility TINYINT NOT NULL CONSTRAINT DF_DatePlanDiaryNotes_Visibility DEFAULT 1, -- CoupleOnly=1, Private=2
    WrittenAt DATETIME2 NOT NULL CONSTRAINT DF_DatePlanDiaryNotes_WrittenAt DEFAULT SYSUTCDATETIME(),
    UpdatedAt DATETIME2 NULL,
    CONSTRAINT FK_DatePlanDiaryNotes_DatePlans FOREIGN KEY (DatePlanId) REFERENCES app.DatePlans(Id),
    CONSTRAINT FK_DatePlanDiaryNotes_Users FOREIGN KEY (UserId) REFERENCES app.Users(Id)
);
GO

CREATE INDEX IX_DatePlanDiaryNotes_DatePlan ON app.DatePlanDiaryNotes(DatePlanId);
GO

/* =========================================================
   7. Piggy Bank
   ========================================================= */

CREATE TABLE app.PiggyBankGoals (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_PiggyBankGoals PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    CoupleId UNIQUEIDENTIFIER NOT NULL,
    Name NVARCHAR(180) NOT NULL,
    TargetAmount DECIMAL(18,2) NOT NULL,
    CurrentAmount DECIMAL(18,2) NOT NULL CONSTRAINT DF_PiggyBankGoals_CurrentAmount DEFAULT 0,
    CurrencyCode CHAR(3) NOT NULL CONSTRAINT DF_PiggyBankGoals_CurrencyCode DEFAULT 'VND',
    TargetDate DATE NULL,
    Status TINYINT NOT NULL CONSTRAINT DF_PiggyBankGoals_Status DEFAULT 1, -- Active=1, Completed=2, Archived=3
    CreatedByUserId UNIQUEIDENTIFIER NOT NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_PiggyBankGoals_CreatedAt DEFAULT SYSUTCDATETIME(),
    UpdatedAt DATETIME2 NULL,
    IsDeleted BIT NOT NULL CONSTRAINT DF_PiggyBankGoals_IsDeleted DEFAULT 0,
    RowVersion ROWVERSION NOT NULL,
    CONSTRAINT FK_PiggyBankGoals_Couples FOREIGN KEY (CoupleId) REFERENCES app.Couples(Id),
    CONSTRAINT FK_PiggyBankGoals_CreatedBy FOREIGN KEY (CreatedByUserId) REFERENCES app.Users(Id)
);
GO

CREATE INDEX IX_PiggyBankGoals_Couple ON app.PiggyBankGoals(CoupleId) WHERE IsDeleted = 0;
GO

CREATE TABLE app.PiggyBankTransactions (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_PiggyBankTransactions PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    GoalId UNIQUEIDENTIFIER NOT NULL,
    UserId UNIQUEIDENTIFIER NOT NULL,
    Amount DECIMAL(18,2) NOT NULL,
    Type TINYINT NOT NULL, -- Contribution=1, Withdrawal=2, Adjustment=3
    Note NVARCHAR(500) NULL,
    TransactionDate DATETIME2 NOT NULL CONSTRAINT DF_PiggyBankTransactions_TransactionDate DEFAULT SYSUTCDATETIME(),
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_PiggyBankTransactions_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT FK_PiggyBankTransactions_Goals FOREIGN KEY (GoalId) REFERENCES app.PiggyBankGoals(Id),
    CONSTRAINT FK_PiggyBankTransactions_Users FOREIGN KEY (UserId) REFERENCES app.Users(Id)
);
GO

CREATE INDEX IX_PiggyBankTransactions_Goal_Date ON app.PiggyBankTransactions(GoalId, TransactionDate DESC);
GO

/* =========================================================
   8. Notifications
   ========================================================= */

CREATE TABLE app.Notifications (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Notifications PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    UserId UNIQUEIDENTIFIER NOT NULL,
    Type TINYINT NOT NULL, -- Domain enum
    Title NVARCHAR(200) NOT NULL,
    Message NVARCHAR(1000) NOT NULL,
    DataJson NVARCHAR(MAX) NULL,
    ReadAt DATETIME2 NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Notifications_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT FK_Notifications_Users FOREIGN KEY (UserId) REFERENCES app.Users(Id)
);
GO

CREATE INDEX IX_Notifications_User_CreatedAt ON app.Notifications(UserId, CreatedAt DESC);
GO

CREATE TABLE app.NotificationSettings (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_NotificationSettings PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    UserId UNIQUEIDENTIFIER NOT NULL,
    EnableAnniversaryReminder BIT NOT NULL CONSTRAINT DF_NotificationSettings_Anniversary DEFAULT 1,
    EnableDatePlanReminder BIT NOT NULL CONSTRAINT DF_NotificationSettings_DatePlan DEFAULT 1,
    EnablePiggyBankReminder BIT NOT NULL CONSTRAINT DF_NotificationSettings_PiggyBank DEFAULT 1,
    ReminderTime TIME NULL,
    UpdatedAt DATETIME2 NULL,
    CONSTRAINT FK_NotificationSettings_Users FOREIGN KEY (UserId) REFERENCES app.Users(Id)
);
GO

CREATE UNIQUE INDEX UX_NotificationSettings_UserId ON app.NotificationSettings(UserId);
GO

/* =========================================================
   9. Manager support and moderation
   ========================================================= */

CREATE TABLE app.Reports (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Reports PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    ReporterUserId UNIQUEIDENTIFIER NOT NULL,
    TargetType TINYINT NOT NULL, -- Memory=1, Diary=2, User=3, Other=99
    TargetId UNIQUEIDENTIFIER NOT NULL,
    ReasonCode NVARCHAR(80) NOT NULL,
    Description NVARCHAR(1000) NULL,
    Status TINYINT NOT NULL CONSTRAINT DF_Reports_Status DEFAULT 1, -- Pending=1, Reviewing=2, Resolved=3, Rejected=4
    AssignedManagerId UNIQUEIDENTIFIER NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Reports_CreatedAt DEFAULT SYSUTCDATETIME(),
    UpdatedAt DATETIME2 NULL,
    CONSTRAINT FK_Reports_Reporter FOREIGN KEY (ReporterUserId) REFERENCES app.Users(Id),
    CONSTRAINT FK_Reports_AssignedManager FOREIGN KEY (AssignedManagerId) REFERENCES app.Users(Id)
);
GO

CREATE INDEX IX_Reports_Status_CreatedAt ON app.Reports(Status, CreatedAt DESC);
GO

CREATE TABLE app.ReportNotes (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_ReportNotes PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    ReportId UNIQUEIDENTIFIER NOT NULL,
    ManagerUserId UNIQUEIDENTIFIER NOT NULL,
    Note NVARCHAR(1000) NOT NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_ReportNotes_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT FK_ReportNotes_Reports FOREIGN KEY (ReportId) REFERENCES app.Reports(Id),
    CONSTRAINT FK_ReportNotes_Manager FOREIGN KEY (ManagerUserId) REFERENCES app.Users(Id)
);
GO

CREATE INDEX IX_ReportNotes_ReportId ON app.ReportNotes(ReportId);
GO

CREATE TABLE app.SupportTickets (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_SupportTickets PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    UserId UNIQUEIDENTIFIER NOT NULL,
    Subject NVARCHAR(200) NOT NULL,
    Status TINYINT NOT NULL CONSTRAINT DF_SupportTickets_Status DEFAULT 1, -- Open=1, InProgress=2, Resolved=3, Closed=4
    Priority TINYINT NOT NULL CONSTRAINT DF_SupportTickets_Priority DEFAULT 2, -- Low=1, Normal=2, High=3
    AssignedManagerId UNIQUEIDENTIFIER NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_SupportTickets_CreatedAt DEFAULT SYSUTCDATETIME(),
    UpdatedAt DATETIME2 NULL,
    CONSTRAINT FK_SupportTickets_Users FOREIGN KEY (UserId) REFERENCES app.Users(Id),
    CONSTRAINT FK_SupportTickets_AssignedManager FOREIGN KEY (AssignedManagerId) REFERENCES app.Users(Id)
);
GO

CREATE INDEX IX_SupportTickets_Status_CreatedAt ON app.SupportTickets(Status, CreatedAt DESC);
GO

CREATE TABLE app.SupportTicketMessages (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_SupportTicketMessages PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    TicketId UNIQUEIDENTIFIER NOT NULL,
    SenderUserId UNIQUEIDENTIFIER NOT NULL,
    Message NVARCHAR(3000) NOT NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_SupportTicketMessages_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT FK_SupportTicketMessages_Tickets FOREIGN KEY (TicketId) REFERENCES app.SupportTickets(Id),
    CONSTRAINT FK_SupportTicketMessages_Sender FOREIGN KEY (SenderUserId) REFERENCES app.Users(Id)
);
GO

CREATE INDEX IX_SupportTicketMessages_Ticket_CreatedAt ON app.SupportTicketMessages(TicketId, CreatedAt);
GO

/* =========================================================
   10. Admin settings, lookups, audit, future subscriptions
   ========================================================= */

CREATE TABLE app.AppSettings (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_AppSettings PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    [Key] NVARCHAR(150) NOT NULL,
    [Value] NVARCHAR(2000) NOT NULL,
    ValueType NVARCHAR(50) NOT NULL,
    GroupName NVARCHAR(100) NOT NULL,
    Description NVARCHAR(500) NULL,
    IsSensitive BIT NOT NULL CONSTRAINT DF_AppSettings_IsSensitive DEFAULT 0,
    UpdatedAt DATETIME2 NULL
);
GO

CREATE UNIQUE INDEX UX_AppSettings_Key ON app.AppSettings([Key]);
GO

CREATE TABLE app.LookupTypes (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_LookupTypes PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    Code NVARCHAR(80) NOT NULL,
    Name NVARCHAR(150) NOT NULL
);
GO

CREATE UNIQUE INDEX UX_LookupTypes_Code ON app.LookupTypes(Code);
GO

CREATE TABLE app.LookupValues (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_LookupValues PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    LookupTypeId UNIQUEIDENTIFIER NOT NULL,
    Code NVARCHAR(80) NOT NULL,
    Name NVARCHAR(150) NOT NULL,
    SortOrder INT NOT NULL CONSTRAINT DF_LookupValues_SortOrder DEFAULT 0,
    IsActive BIT NOT NULL CONSTRAINT DF_LookupValues_IsActive DEFAULT 1,
    CONSTRAINT FK_LookupValues_LookupTypes FOREIGN KEY (LookupTypeId) REFERENCES app.LookupTypes(Id)
);
GO

CREATE UNIQUE INDEX UX_LookupValues_Type_Code ON app.LookupValues(LookupTypeId, Code);
GO

CREATE TABLE app.AuditLogs (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_AuditLogs PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    ActorUserId UNIQUEIDENTIFIER NULL,
    Action NVARCHAR(150) NOT NULL,
    EntityName NVARCHAR(150) NOT NULL,
    EntityId UNIQUEIDENTIFIER NULL,
    OldValueJson NVARCHAR(MAX) NULL,
    NewValueJson NVARCHAR(MAX) NULL,
    IpAddress NVARCHAR(64) NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_AuditLogs_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT FK_AuditLogs_Actor FOREIGN KEY (ActorUserId) REFERENCES app.Users(Id)
);
GO

CREATE INDEX IX_AuditLogs_CreatedAt ON app.AuditLogs(CreatedAt DESC);
CREATE INDEX IX_AuditLogs_Entity ON app.AuditLogs(EntityName, EntityId);
GO

CREATE TABLE app.Plans (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Plans PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    Code NVARCHAR(50) NOT NULL,
    Name NVARCHAR(120) NOT NULL,
    Price DECIMAL(18,2) NOT NULL,
    BillingCycle TINYINT NOT NULL, -- Free=0, Monthly=1, Yearly=2
    IsActive BIT NOT NULL CONSTRAINT DF_Plans_IsActive DEFAULT 1,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Plans_CreatedAt DEFAULT SYSUTCDATETIME()
);
GO

CREATE UNIQUE INDEX UX_Plans_Code ON app.Plans(Code);
GO

CREATE TABLE app.UserSubscriptions (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_UserSubscriptions PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
    UserId UNIQUEIDENTIFIER NOT NULL,
    PlanId UNIQUEIDENTIFIER NOT NULL,
    Status TINYINT NOT NULL, -- Active=1, Cancelled=2, Expired=3
    StartedAt DATETIME2 NOT NULL,
    ExpiresAt DATETIME2 NULL,
    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_UserSubscriptions_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT FK_UserSubscriptions_Users FOREIGN KEY (UserId) REFERENCES app.Users(Id),
    CONSTRAINT FK_UserSubscriptions_Plans FOREIGN KEY (PlanId) REFERENCES app.Plans(Id)
);
GO

CREATE INDEX IX_UserSubscriptions_User_Status ON app.UserSubscriptions(UserId, Status);
GO

/* =========================================================
   11. Seed base roles, permissions, role-permissions, settings
   ========================================================= */

DECLARE @UserRoleId UNIQUEIDENTIFIER = NEWID();
DECLARE @ManagerRoleId UNIQUEIDENTIFIER = NEWID();
DECLARE @AdminRoleId UNIQUEIDENTIFIER = NEWID();

IF NOT EXISTS (SELECT 1 FROM app.Roles WHERE Code = 'USER')
    INSERT INTO app.Roles (Id, Code, Name, Description, IsSystemRole)
    VALUES (@UserRoleId, 'USER', 'User', 'Default app user role', 1);
ELSE
    SELECT @UserRoleId = Id FROM app.Roles WHERE Code = 'USER';

IF NOT EXISTS (SELECT 1 FROM app.Roles WHERE Code = 'MANAGER')
    INSERT INTO app.Roles (Id, Code, Name, Description, IsSystemRole)
    VALUES (@ManagerRoleId, 'MANAGER', 'Manager', 'Operational moderation and support role', 1);
ELSE
    SELECT @ManagerRoleId = Id FROM app.Roles WHERE Code = 'MANAGER';

IF NOT EXISTS (SELECT 1 FROM app.Roles WHERE Code = 'ADMIN')
    INSERT INTO app.Roles (Id, Code, Name, Description, IsSystemRole)
    VALUES (@AdminRoleId, 'ADMIN', 'Admin', 'System administration role', 1);
ELSE
    SELECT @AdminRoleId = Id FROM app.Roles WHERE Code = 'ADMIN';

DECLARE @Permissions TABLE (Code NVARCHAR(100), Name NVARCHAR(150), GroupName NVARCHAR(100), Description NVARCHAR(300));

INSERT INTO @Permissions (Code, Name, GroupName, Description)
VALUES
('CanUseUserApp', 'Use user app', 'User', 'Access couple app features'),
('CanManageOwnProfile', 'Manage own profile', 'User', 'View and update own profile'),
('CanManageOwnCouple', 'Manage own couple', 'User', 'Invite partner, respond to invitations, and disconnect own couple'),
('CanManageOwnMemories', 'Manage own memories', 'User', 'Create, update, delete, and view own couple memories'),
('CanManageOwnFoodItems', 'Manage own food items', 'User', 'Create, update, delete, and spin own couple food roulette'),
('CanManageOwnDatePlans', 'Manage own date plans', 'User', 'Create, update, delete, and complete own couple date plans'),
('CanManageOwnPiggyBank', 'Manage own piggy bank', 'User', 'Create goals and record contribution, withdrawal, and adjustment transactions'),
('CanReadOwnNotifications', 'Read own notifications', 'User', 'Read and mark own notifications'),
('CanCreateSupportTicket', 'Create support ticket', 'User', 'Create own support ticket'),
('CanCreateReport', 'Create report', 'User', 'Create reports for visible content or users'),
('CanManageReports', 'Manage reports', 'Manager', 'Review and resolve reports'),
('CanManageSupportTickets', 'Manage support tickets', 'Manager', 'Handle customer support tickets'),
('CanManageContentTemplates', 'Manage content templates', 'Manager', 'Manage food, date, and milestone templates'),
('CanViewManagerDashboard', 'View manager dashboard', 'Manager', 'View operational dashboard'),
('CanModerateUserContent', 'Moderate user content', 'Manager', 'Hide, archive, or inspect reported user content'),
('CanManageUsers', 'Manage users', 'Admin', 'Lock, unlock, and inspect users'),
('CanManageRoles', 'Manage roles', 'Admin', 'Manage roles and role permissions'),
('CanManageSystemSettings', 'Manage system settings', 'Admin', 'Manage runtime settings'),
('CanViewAuditLogs', 'View audit logs', 'Admin', 'View system audit logs');

INSERT INTO app.Permissions (Id, Code, Name, GroupName, Description)
SELECT NEWID(), p.Code, p.Name, p.GroupName, p.Description
FROM @Permissions p
WHERE NOT EXISTS (SELECT 1 FROM app.Permissions existing WHERE existing.Code = p.Code);

INSERT INTO app.RolePermissions (RoleId, PermissionId)
SELECT @UserRoleId, p.Id
FROM app.Permissions p
WHERE p.Code IN (
    'CanUseUserApp',
    'CanManageOwnProfile',
    'CanManageOwnCouple',
    'CanManageOwnMemories',
    'CanManageOwnFoodItems',
    'CanManageOwnDatePlans',
    'CanManageOwnPiggyBank',
    'CanReadOwnNotifications',
    'CanCreateSupportTicket',
    'CanCreateReport'
)
  AND NOT EXISTS (SELECT 1 FROM app.RolePermissions rp WHERE rp.RoleId = @UserRoleId AND rp.PermissionId = p.Id);

INSERT INTO app.RolePermissions (RoleId, PermissionId)
SELECT @ManagerRoleId, p.Id
FROM app.Permissions p
WHERE p.Code IN (
    'CanUseUserApp',
    'CanManageOwnProfile',
    'CanManageOwnCouple',
    'CanManageOwnMemories',
    'CanManageOwnFoodItems',
    'CanManageOwnDatePlans',
    'CanManageOwnPiggyBank',
    'CanReadOwnNotifications',
    'CanCreateSupportTicket',
    'CanCreateReport',
    'CanManageReports',
    'CanManageSupportTickets',
    'CanManageContentTemplates',
    'CanViewManagerDashboard',
    'CanModerateUserContent'
)
  AND NOT EXISTS (SELECT 1 FROM app.RolePermissions rp WHERE rp.RoleId = @ManagerRoleId AND rp.PermissionId = p.Id);

INSERT INTO app.RolePermissions (RoleId, PermissionId)
SELECT @AdminRoleId, p.Id
FROM app.Permissions p
WHERE NOT EXISTS (SELECT 1 FROM app.RolePermissions rp WHERE rp.RoleId = @AdminRoleId AND rp.PermissionId = p.Id);

IF NOT EXISTS (SELECT 1 FROM app.AppSettings WHERE [Key] = 'Invitation.ExpiryDays')
    INSERT INTO app.AppSettings ([Key], [Value], ValueType, GroupName, Description)
    VALUES ('Invitation.ExpiryDays', '7', 'Int32', 'Invitation', 'Number of days before a couple invitation expires');

IF NOT EXISTS (SELECT 1 FROM app.AppSettings WHERE [Key] = 'Memory.MaxImagesPerMemory')
    INSERT INTO app.AppSettings ([Key], [Value], ValueType, GroupName, Description)
    VALUES ('Memory.MaxImagesPerMemory', '10', 'Int32', 'Memory', 'Maximum images allowed for one memory');

IF NOT EXISTS (SELECT 1 FROM app.AppSettings WHERE [Key] = 'File.MaxUploadSizeMb')
    INSERT INTO app.AppSettings ([Key], [Value], ValueType, GroupName, Description)
    VALUES ('File.MaxUploadSizeMb', '10', 'Int32', 'File', 'Maximum upload size in MB');

IF NOT EXISTS (SELECT 1 FROM app.AppSettings WHERE [Key] = 'Auth.RefreshTokenDays')
    INSERT INTO app.AppSettings ([Key], [Value], ValueType, GroupName, Description)
    VALUES ('Auth.RefreshTokenDays', '30', 'Int32', 'Auth', 'Refresh token lifetime in days');
GO

/* =========================================================
   End of schema v1
   ========================================================= */
