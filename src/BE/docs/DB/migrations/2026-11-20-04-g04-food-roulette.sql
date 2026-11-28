/*
  Migration 04 - G04 Food Roulette Snapshot & Couple Food Name Uniqueness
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

-- 1. Add SelectedFoodItemNameSnapshot NVARCHAR(150) NULL to app.FoodRouletteSpins
IF COL_LENGTH(N'app.FoodRouletteSpins', N'SelectedFoodItemNameSnapshot') IS NULL
BEGIN
    ALTER TABLE app.FoodRouletteSpins ADD SelectedFoodItemNameSnapshot NVARCHAR(150) NULL;
END
GO

-- 2. Backfill snapshot from app.FoodItems.Name for existing rows
UPDATE s
SET s.SelectedFoodItemNameSnapshot = f.Name
FROM app.FoodRouletteSpins s
INNER JOIN app.FoodItems f ON s.SelectedFoodItemId = f.Id
WHERE s.SelectedFoodItemNameSnapshot IS NULL;
GO

-- 3. Preflight verify no spin row remains without snapshot before NOT NULL alter
IF EXISTS (
    SELECT 1
    FROM app.FoodRouletteSpins
    WHERE SelectedFoodItemNameSnapshot IS NULL
)
BEGIN
    THROW 51003, 'Preflight migration check failed: FoodRouletteSpins contains rows without a matching FoodItem for SelectedFoodItemNameSnapshot backfill. Manual cleanup required.', 1;
END
GO

-- 4. Alter SelectedFoodItemNameSnapshot to NVARCHAR(150) NOT NULL
IF EXISTS (
    SELECT 1
    FROM sys.columns
    WHERE object_id = OBJECT_ID(N'app.FoodRouletteSpins')
      AND name = N'SelectedFoodItemNameSnapshot'
      AND is_nullable = 1
)
BEGIN
    ALTER TABLE app.FoodRouletteSpins ALTER COLUMN SelectedFoodItemNameSnapshot NVARCHAR(150) NOT NULL;
END
GO

-- 5. Preflight duplicate/blank non-deleted food names per couple (case-insensitive, matching .NET string.Trim())
--    before any data normalization or unique constraint changes.
--    BIN2 collation guarantees SQL TRIM removes the exact 25 .NET char.IsWhiteSpace code points without collation-weight omissions.
DECLARE @wsChars NVARCHAR(25) =
    NCHAR(9) + NCHAR(10) + NCHAR(11) + NCHAR(12) + NCHAR(13) + NCHAR(32) +
    NCHAR(133) + NCHAR(160) + NCHAR(5760) +
    NCHAR(8192) + NCHAR(8193) + NCHAR(8194) + NCHAR(8195) + NCHAR(8196) + NCHAR(8197) +
    NCHAR(8198) + NCHAR(8199) + NCHAR(8200) + NCHAR(8201) + NCHAR(8202) +
    NCHAR(8232) + NCHAR(8233) + NCHAR(8239) + NCHAR(8287) + NCHAR(12288);

IF EXISTS (
    SELECT 1
    FROM app.FoodItems
    WHERE IsDeleted = 0
    GROUP BY CoupleId, LOWER(TRIM(@wsChars COLLATE Latin1_General_100_BIN2 FROM [Name] COLLATE Latin1_General_100_BIN2) COLLATE DATABASE_DEFAULT)
    HAVING COUNT(*) > 1
)
BEGIN
    THROW 51004, 'Preflight migration check failed: Duplicate non-deleted food item names exist within a couple. Manual cleanup required.', 1;
END

IF EXISTS (
    SELECT 1
    FROM app.FoodItems
    WHERE IsDeleted = 0
      AND DATALENGTH(TRIM(@wsChars COLLATE Latin1_General_100_BIN2 FROM [Name] COLLATE Latin1_General_100_BIN2)) = 0
)
BEGIN
    THROW 51005, 'Preflight migration check failed: Blank non-deleted food item names exist. Manual cleanup required.', 1;
END

-- 6. Normalize legacy non-deleted food item names after preflight passes (preserves historical spin snapshots)
UPDATE app.FoodItems
SET Name = TRIM(@wsChars COLLATE Latin1_General_100_BIN2 FROM [Name] COLLATE Latin1_General_100_BIN2) COLLATE DATABASE_DEFAULT
WHERE IsDeleted = 0
  AND DATALENGTH([Name]) <> DATALENGTH(TRIM(@wsChars COLLATE Latin1_General_100_BIN2 FROM [Name] COLLATE Latin1_General_100_BIN2));
GO

-- 7. Ensure persisted NormalizedName column matches the .NET-equivalent BIN2 TRIM expression (upgrades stale L2 column definitions too)
DECLARE @expectedNormDef NVARCHAR(MAX) =
    N'(CONVERT([nvarchar](150),lower((Trim(((((((((((((((((((((((((nchar((9))+nchar((10)))+nchar((11)))+nchar((12)))+nchar((13)))+nchar((32)))+nchar((133)))+nchar((160)))+nchar((5760)))+nchar((8192)))+nchar((8193)))+nchar((8194)))+nchar((8195)))+nchar((8196)))+nchar((8197)))+nchar((8198)))+nchar((8199)))+nchar((8200)))+nchar((8201)))+nchar((8202)))+nchar((8232)))+nchar((8233)))+nchar((8239)))+nchar((8287)))+nchar((12288))) collate Latin1_General_100_BIN2 FROM ([Name]) collate Latin1_General_100_BIN2)) collate DATABASE_DEFAULT)))';

IF COL_LENGTH(N'app.FoodItems', N'NormalizedName') IS NULL
   OR NOT EXISTS (
       SELECT 1
       FROM sys.computed_columns
       WHERE object_id = OBJECT_ID(N'app.FoodItems')
         AND name = N'NormalizedName'
         AND is_persisted = 1
         AND definition = @expectedNormDef
   )
BEGIN
    IF EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'UX_FoodItems_Couple_Name'
          AND object_id = OBJECT_ID(N'app.FoodItems')
    )
    BEGIN
        DROP INDEX UX_FoodItems_Couple_Name ON app.FoodItems;
    END

    IF COL_LENGTH(N'app.FoodItems', N'NormalizedName') IS NOT NULL
    BEGIN
        ALTER TABLE app.FoodItems DROP COLUMN NormalizedName;
    END

    ALTER TABLE app.FoodItems
    ADD NormalizedName AS CONVERT(NVARCHAR(150), LOWER(TRIM((NCHAR(9)+NCHAR(10)+NCHAR(11)+NCHAR(12)+NCHAR(13)+NCHAR(32)+NCHAR(133)+NCHAR(160)+NCHAR(5760)+NCHAR(8192)+NCHAR(8193)+NCHAR(8194)+NCHAR(8195)+NCHAR(8196)+NCHAR(8197)+NCHAR(8198)+NCHAR(8199)+NCHAR(8200)+NCHAR(8201)+NCHAR(8202)+NCHAR(8232)+NCHAR(8233)+NCHAR(8239)+NCHAR(8287)+NCHAR(12288)) COLLATE Latin1_General_100_BIN2 FROM [Name] COLLATE Latin1_General_100_BIN2) COLLATE DATABASE_DEFAULT)) PERSISTED;
END
GO

-- 8. Ensure filtered unique index UX_FoodItems_Couple_Name uniquely covers (CoupleId, NormalizedName) WHERE IsDeleted = 0
IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes i
    WHERE i.name = N'UX_FoodItems_Couple_Name'
      AND i.object_id = OBJECT_ID(N'app.FoodItems')
      AND i.is_unique = 1
      AND i.filter_definition = N'([IsDeleted]=(0))'
      AND (
          SELECT COUNT(*)
          FROM sys.index_columns ic
          INNER JOIN sys.columns c ON ic.object_id = c.object_id AND ic.column_id = c.column_id
          WHERE ic.object_id = i.object_id
            AND ic.index_id = i.index_id
            AND ic.is_included_column = 0
            AND (
                (ic.key_ordinal = 1 AND c.name = N'CoupleId')
                OR (ic.key_ordinal = 2 AND c.name = N'NormalizedName')
            )
      ) = 2
      AND (
          SELECT COUNT(*)
          FROM sys.index_columns ic
          WHERE ic.object_id = i.object_id
            AND ic.index_id = i.index_id
      ) = 2
)
BEGIN
    IF EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'UX_FoodItems_Couple_Name'
          AND object_id = OBJECT_ID(N'app.FoodItems')
    )
    BEGIN
        DROP INDEX UX_FoodItems_Couple_Name ON app.FoodItems;
    END

    CREATE UNIQUE INDEX UX_FoodItems_Couple_Name
    ON app.FoodItems(CoupleId, NormalizedName)
    WHERE IsDeleted = 0;
END
GO
