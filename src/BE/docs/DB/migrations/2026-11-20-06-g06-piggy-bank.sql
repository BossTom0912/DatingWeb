/*
  Migration 06 - G06 Piggy Bank Adjustment Direction, Constraints & Ledger Reconciliation Preflight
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

-- 1. Add AdjustmentDirection TINYINT NULL to app.PiggyBankTransactions
IF COL_LENGTH(N'app.PiggyBankTransactions', N'AdjustmentDirection') IS NULL
BEGIN
    ALTER TABLE app.PiggyBankTransactions ADD AdjustmentDirection TINYINT NULL;
END
GO

-- 2. Preflight check 1: Validate existing PiggyBankGoals bounds, currency format, and status without mutating data
IF EXISTS (
    SELECT 1
    FROM app.PiggyBankGoals
    WHERE TargetAmount <= 0
       OR CurrentAmount < 0
       OR Status NOT IN (1, 2, 3)
       OR CurrencyCode IS NULL
       OR LEN(TRIM(CurrencyCode)) <> 3
       OR CurrencyCode COLLATE Latin1_General_100_BIN2 NOT LIKE '[A-Z][A-Z][A-Z]'
)
BEGIN
    THROW 51009, 'Preflight migration check failed: Invalid PiggyBankGoals rows (TargetAmount <= 0, CurrentAmount < 0, invalid CurrencyCode, or invalid Status) exist. Manual review required.', 1;
END
GO

-- 3. Preflight check 2: Validate existing PiggyBankTransactions amount, type, adjustment direction, and adjustment note
DECLARE @wsChars NVARCHAR(25) =
    NCHAR(9) + NCHAR(10) + NCHAR(11) + NCHAR(12) + NCHAR(13) + NCHAR(32) +
    NCHAR(133) + NCHAR(160) + NCHAR(5760) +
    NCHAR(8192) + NCHAR(8193) + NCHAR(8194) + NCHAR(8195) + NCHAR(8196) + NCHAR(8197) +
    NCHAR(8198) + NCHAR(8199) + NCHAR(8200) + NCHAR(8201) + NCHAR(8202) +
    NCHAR(8232) + NCHAR(8233) + NCHAR(8239) + NCHAR(8287) + NCHAR(12288);

IF EXISTS (
    SELECT 1
    FROM app.PiggyBankTransactions
    WHERE Amount <= 0
       OR Type NOT IN (1, 2, 3)
)
BEGIN
    THROW 51010, 'Preflight migration check failed: PiggyBankTransactions contains rows with non-positive Amount or unsupported Type. Manual review required.', 1;
END

IF EXISTS (
    SELECT 1
    FROM app.PiggyBankTransactions
    WHERE (
        Type = 3
        AND (
            AdjustmentDirection IS NULL
            OR AdjustmentDirection NOT IN (1, 2)
            OR Note IS NULL
            OR DATALENGTH(TRIM(@wsChars COLLATE Latin1_General_100_BIN2 FROM [Note] COLLATE Latin1_General_100_BIN2)) = 0
        )
    )
    OR (
        Type IN (1, 2)
        AND AdjustmentDirection IS NOT NULL
    )
)
BEGIN
    THROW 51011, 'Preflight migration check failed: PiggyBankTransactions contains invalid AdjustmentDirection or blank Note for Adjustment rows. Manual review required.', 1;
END
GO

-- 4. Preflight check 3: Reconcile CurrentAmount from ledger by Type and AdjustmentDirection without auto-fixing legacy drift
IF EXISTS (
    SELECT 1
    FROM app.PiggyBankGoals g
    OUTER APPLY (
        SELECT COALESCE(SUM(
            CASE
                WHEN t.Type = 1 THEN t.Amount
                WHEN t.Type = 2 THEN -t.Amount
                WHEN t.Type = 3 AND t.AdjustmentDirection = 1 THEN t.Amount
                WHEN t.Type = 3 AND t.AdjustmentDirection = 2 THEN -t.Amount
            END
        ), CAST(0.00 AS DECIMAL(18,2))) AS ReconciledAmount
        FROM app.PiggyBankTransactions t
        WHERE t.GoalId = g.Id
    ) ledger
    WHERE g.CurrentAmount <> ledger.ReconciledAmount
)
BEGIN
    THROW 51012, 'Preflight migration check failed: PiggyBankGoals.CurrentAmount does not reconcile with PiggyBankTransactions ledger sum. Manual review required.', 1;
END
GO

-- 5. Add CHECK constraints on app.PiggyBankGoals
IF NOT EXISTS (
    SELECT 1
    FROM sys.check_constraints
    WHERE name = N'CK_PiggyBankGoals_TargetAmount'
      AND parent_object_id = OBJECT_ID(N'app.PiggyBankGoals')
)
BEGIN
    ALTER TABLE app.PiggyBankGoals
    WITH CHECK ADD CONSTRAINT CK_PiggyBankGoals_TargetAmount
    CHECK (TargetAmount > 0);
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.check_constraints
    WHERE name = N'CK_PiggyBankGoals_CurrentAmount'
      AND parent_object_id = OBJECT_ID(N'app.PiggyBankGoals')
)
BEGIN
    ALTER TABLE app.PiggyBankGoals
    WITH CHECK ADD CONSTRAINT CK_PiggyBankGoals_CurrentAmount
    CHECK (CurrentAmount >= 0);
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.check_constraints
    WHERE name = N'CK_PiggyBankGoals_CurrencyCode'
      AND parent_object_id = OBJECT_ID(N'app.PiggyBankGoals')
)
BEGIN
    ALTER TABLE app.PiggyBankGoals
    WITH CHECK ADD CONSTRAINT CK_PiggyBankGoals_CurrencyCode
    CHECK (LEN(TRIM(CurrencyCode)) = 3 AND CurrencyCode COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z][A-Z]');
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.check_constraints
    WHERE name = N'CK_PiggyBankGoals_Status'
      AND parent_object_id = OBJECT_ID(N'app.PiggyBankGoals')
)
BEGIN
    ALTER TABLE app.PiggyBankGoals
    WITH CHECK ADD CONSTRAINT CK_PiggyBankGoals_Status
    CHECK (Status IN (1, 2, 3));
END
GO

-- 6. Add CHECK constraints on app.PiggyBankTransactions (avoiding SQL UNKNOWN per F17)
IF NOT EXISTS (
    SELECT 1
    FROM sys.check_constraints
    WHERE name = N'CK_PiggyBankTransactions_Amount'
      AND parent_object_id = OBJECT_ID(N'app.PiggyBankTransactions')
)
BEGIN
    ALTER TABLE app.PiggyBankTransactions
    WITH CHECK ADD CONSTRAINT CK_PiggyBankTransactions_Amount
    CHECK (Amount > 0);
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.check_constraints
    WHERE name = N'CK_PiggyBankTransactions_Type'
      AND parent_object_id = OBJECT_ID(N'app.PiggyBankTransactions')
)
BEGIN
    ALTER TABLE app.PiggyBankTransactions
    WITH CHECK ADD CONSTRAINT CK_PiggyBankTransactions_Type
    CHECK (Type IN (1, 2, 3));
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.check_constraints
    WHERE name = N'CK_PiggyBankTransactions_Adjustment'
      AND parent_object_id = OBJECT_ID(N'app.PiggyBankTransactions')
)
BEGIN
    ALTER TABLE app.PiggyBankTransactions
    WITH CHECK ADD CONSTRAINT CK_PiggyBankTransactions_Adjustment CHECK (
        CASE
            WHEN Type = 3 THEN
                CASE
                    WHEN AdjustmentDirection IN (1, 2)
                         AND Note IS NOT NULL
                         AND DATALENGTH(TRIM((NCHAR(9)+NCHAR(10)+NCHAR(11)+NCHAR(12)+NCHAR(13)+NCHAR(32)+NCHAR(133)+NCHAR(160)+NCHAR(5760)+NCHAR(8192)+NCHAR(8193)+NCHAR(8194)+NCHAR(8195)+NCHAR(8196)+NCHAR(8197)+NCHAR(8198)+NCHAR(8199)+NCHAR(8200)+NCHAR(8201)+NCHAR(8202)+NCHAR(8232)+NCHAR(8233)+NCHAR(8239)+NCHAR(8287)+NCHAR(12288)) COLLATE Latin1_General_100_BIN2 FROM [Note] COLLATE Latin1_General_100_BIN2)) > 0 THEN 1
                    ELSE 0
                END
            ELSE
                CASE
                    WHEN AdjustmentDirection IS NULL THEN 1
                    ELSE 0
                END
        END = 1
    );
END
GO
