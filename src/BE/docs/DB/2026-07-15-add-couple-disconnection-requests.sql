/*
  Idempotent upgrade for the consent-based couple cancellation workflow.
  Run this after DB_DATINGWEB_V1.sql on existing development databases.
*/

IF OBJECT_ID(N'app.CoupleDisconnectionRequests', N'U') IS NULL
BEGIN
    CREATE TABLE app.CoupleDisconnectionRequests (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_CoupleDisconnectionRequests PRIMARY KEY DEFAULT NEWSEQUENTIALID(),
        CoupleId UNIQUEIDENTIFIER NOT NULL,
        RequestedByUserId UNIQUEIDENTIFIER NOT NULL,
        RequestReason NVARCHAR(1000) NOT NULL,
        RespondedByUserId UNIQUEIDENTIFIER NULL,
        PartnerReason NVARCHAR(1000) NULL,
        AdminReviewedByUserId UNIQUEIDENTIFIER NULL,
        AdminDecisionReason NVARCHAR(1000) NULL,
        Status TINYINT NOT NULL CONSTRAINT DF_CoupleDisconnectionRequests_Status DEFAULT 1,
        CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_CoupleDisconnectionRequests_CreatedAt DEFAULT SYSUTCDATETIME(),
        RespondedAt DATETIME2 NULL,
        AdminReviewedAt DATETIME2 NULL,
        RowVersion ROWVERSION NOT NULL,
        CONSTRAINT FK_CoupleDisconnectionRequests_Couples FOREIGN KEY (CoupleId) REFERENCES app.Couples(Id),
        CONSTRAINT FK_CoupleDisconnectionRequests_Requester FOREIGN KEY (RequestedByUserId) REFERENCES app.Users(Id),
        CONSTRAINT FK_CoupleDisconnectionRequests_Responder FOREIGN KEY (RespondedByUserId) REFERENCES app.Users(Id),
        CONSTRAINT FK_CoupleDisconnectionRequests_AdminReviewer FOREIGN KEY (AdminReviewedByUserId) REFERENCES app.Users(Id)
    );
END
GO

IF COL_LENGTH(N'app.CoupleDisconnectionRequests', N'AdminReviewedByUserId') IS NULL
BEGIN
    ALTER TABLE app.CoupleDisconnectionRequests ADD AdminReviewedByUserId UNIQUEIDENTIFIER NULL;
    ALTER TABLE app.CoupleDisconnectionRequests ADD AdminDecisionReason NVARCHAR(1000) NULL;
    ALTER TABLE app.CoupleDisconnectionRequests ADD AdminReviewedAt DATETIME2 NULL;
    ALTER TABLE app.CoupleDisconnectionRequests WITH CHECK ADD CONSTRAINT FK_CoupleDisconnectionRequests_AdminReviewer FOREIGN KEY (AdminReviewedByUserId) REFERENCES app.Users(Id);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_CoupleDisconnectionRequests_Couple_Pending' AND object_id = OBJECT_ID(N'app.CoupleDisconnectionRequests'))
    CREATE UNIQUE INDEX UX_CoupleDisconnectionRequests_Couple_Pending ON app.CoupleDisconnectionRequests(CoupleId) WHERE Status = 1;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_CoupleDisconnectionRequests_Couple_CreatedAt' AND object_id = OBJECT_ID(N'app.CoupleDisconnectionRequests'))
    CREATE INDEX IX_CoupleDisconnectionRequests_Couple_CreatedAt ON app.CoupleDisconnectionRequests(CoupleId, CreatedAt DESC);
GO
