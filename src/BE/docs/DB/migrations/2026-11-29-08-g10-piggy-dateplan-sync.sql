/*
  Migration 08 - G10 Synchronized Piggy Bank Goals Linked to Date Plans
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

-- 1. Align app.PiggyBankGoals.Name max length (200) with app.DatePlans.Title (200)
IF EXISTS (
    SELECT 1
    FROM sys.columns c
    WHERE c.object_id = OBJECT_ID(N'app.PiggyBankGoals')
      AND c.name = N'Name'
      AND c.max_length < 400
)
BEGIN
    ALTER TABLE app.PiggyBankGoals ALTER COLUMN [Name] NVARCHAR(200) NOT NULL;
END
GO

-- 2. Add nullable DatePlanId link to app.PiggyBankGoals (NULL = standalone custom goal)
IF COL_LENGTH(N'app.PiggyBankGoals', N'DatePlanId') IS NULL
BEGIN
    ALTER TABLE app.PiggyBankGoals ADD DatePlanId UNIQUEIDENTIFIER NULL;
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.foreign_keys
    WHERE name = N'FK_PiggyBankGoals_DatePlans'
      AND parent_object_id = OBJECT_ID(N'app.PiggyBankGoals')
)
BEGIN
    ALTER TABLE app.PiggyBankGoals
    ADD CONSTRAINT FK_PiggyBankGoals_DatePlans
    FOREIGN KEY (DatePlanId) REFERENCES app.DatePlans(Id) ON DELETE NO ACTION;
END
GO

-- 3. Enforce at most one non-deleted, non-archived linked goal per DatePlan
IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'UX_PiggyBankGoals_DatePlanId'
      AND object_id = OBJECT_ID(N'app.PiggyBankGoals')
)
BEGIN
    CREATE UNIQUE INDEX UX_PiggyBankGoals_DatePlanId
    ON app.PiggyBankGoals(DatePlanId)
    WHERE DatePlanId IS NOT NULL AND IsDeleted = 0 AND Status <> 3;
END
GO
