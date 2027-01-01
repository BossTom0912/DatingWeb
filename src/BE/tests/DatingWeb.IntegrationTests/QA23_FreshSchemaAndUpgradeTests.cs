using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.Data.SqlClient;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA23_FreshSchemaAndUpgradeTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;
    private readonly string _scriptsPath;

    public QA23_FreshSchemaAndUpgradeTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
        _scriptsPath = SqlServerDatabaseFixture.FindScriptsRootPath();
    }

    [Fact]
    public async Task QA23_FreshSchema_InitializesAllTablesAndTracksVersions()
    {
        _fixture.AssertAvailable();

        var masterConn = _fixture.MasterConnectionString;
        var targetDb = $"DatingWeb_Test_Fresh_{Guid.NewGuid():N}";
        var runner = new SqlMigrationRunner();

        try
        {
            await runner.InitializeFreshDatabaseAsync(masterConn, targetDb, _scriptsPath);

            var builder = new SqlConnectionStringBuilder(masterConn) { InitialCatalog = targetDb };
            await using var conn = new SqlConnection(builder.ConnectionString);
            await conn.OpenAsync();

            // 1. Verify tables exist
            var expectedTables = new[]
            {
                "Users", "UserProfiles", "Couples", "CoupleMembers",
                "CoupleHeroSyncRequests",
                "CoupleDisconnectionRequests", "CoupleInvitations",
                "DatePlans", "DatePlanLocations",
                "AuditLogs", "Notifications", "NotificationSettings",
                "IdempotencyRecords", "PasswordResetTokens", "SchemaVersions"
            };

            foreach (var table in expectedTables)
            {
                var checkSql = "SELECT COUNT(1) FROM sys.tables t JOIN sys.schemas s ON t.schema_id = s.schema_id WHERE s.name = 'app' AND t.name = @tableName";
                await using var cmd = new SqlCommand(checkSql, conn);
                cmd.Parameters.AddWithValue("@tableName", table);
                var count = (int)(await cmd.ExecuteScalarAsync())!;
                Assert.True(count == 1, $"Table app.{table} should exist in fresh schema.");
            }

            // 2. Verify new columns in app.AuditLogs
            var checkAuditCol = "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID(N'app.AuditLogs') AND name IN ('EventId', 'CorrelationId', 'RequestPath', 'HttpMethod', 'UserAgent')";
            await using var auditCmd = new SqlCommand(checkAuditCol, conn);
            var auditCols = (int)(await auditCmd.ExecuteScalarAsync())!;
            Assert.Equal(5, auditCols);

            // 3. Verify new columns in app.NotificationSettings
            var checkNotiSetCol = "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID(N'app.NotificationSettings') AND name IN ('EnableCoupleInvitations', 'EnableCoupleDisconnection')";
            await using var notiSetCmd = new SqlCommand(checkNotiSetCol, conn);
            var notiSetCols = (int)(await notiSetCmd.ExecuteScalarAsync())!;
            Assert.Equal(2, notiSetCols);

            // 4. Verify filtered index UX_Notifications_Event_Recipient
            var checkIdx = "SELECT COUNT(1) FROM sys.indexes WHERE name = N'UX_Notifications_Event_Recipient' AND object_id = OBJECT_ID(N'app.Notifications')";
            await using var idxCmd = new SqlCommand(checkIdx, conn);
            var idxCount = (int)(await idxCmd.ExecuteScalarAsync())!;
            Assert.Equal(1, idxCount);

            // 5. Verify G03 extensions: app.Files columns, nullable LocationName, CK_Memories_Coordinates, UX_MemoryImages_FileId
            var checkFilesCols = "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID(N'app.Files') AND name IN ('Purpose', 'Sha256Hash', 'OriginCoupleId', 'BoundCoupleId', 'BoundEntityId', 'DeletedAt')";
            await using var filesCmd = new SqlCommand(checkFilesCols, conn);
            Assert.Equal(6, (int)(await filesCmd.ExecuteScalarAsync())!);

            var checkLocationNullable = "SELECT is_nullable FROM sys.columns WHERE object_id = OBJECT_ID(N'app.Memories') AND name = N'LocationName'";
            await using var locCmd = new SqlCommand(checkLocationNullable, conn);
            Assert.True((bool)(await locCmd.ExecuteScalarAsync())!);

            var checkCoordConstraint = "SELECT COUNT(1) FROM sys.check_constraints WHERE name = N'CK_Memories_Coordinates' AND parent_object_id = OBJECT_ID(N'app.Memories')";
            await using var coordCmd = new SqlCommand(checkCoordConstraint, conn);
            Assert.Equal(1, (int)(await coordCmd.ExecuteScalarAsync())!);

            var checkMemImgIdx = "SELECT COUNT(1) FROM sys.indexes WHERE name = N'UX_MemoryImages_FileId' AND object_id = OBJECT_ID(N'app.MemoryImages')";
            await using var memIdxCmd = new SqlCommand(checkMemImgIdx, conn);
            Assert.Equal(1, (int)(await memIdxCmd.ExecuteScalarAsync())!);

            // 6. Verify G04 extensions: SelectedFoodItemNameSnapshot (NVARCHAR(150) NOT NULL) & UX_FoodItems_Couple_Name
            var checkSnapshotCol = "SELECT is_nullable, max_length FROM sys.columns WHERE object_id = OBJECT_ID(N'app.FoodRouletteSpins') AND name = N'SelectedFoodItemNameSnapshot'";
            await using var snapCmd = new SqlCommand(checkSnapshotCol, conn);
            await using (var snapReader = await snapCmd.ExecuteReaderAsync())
            {
                Assert.True(await snapReader.ReadAsync());
                Assert.False(snapReader.GetBoolean(0)); // NOT NULL
                Assert.Equal((short)300, snapReader.GetInt16(1)); // NVARCHAR(150) = 300 bytes
            }

            var checkFoodIdx = "SELECT COUNT(1) FROM sys.indexes WHERE name = N'UX_FoodItems_Couple_Name' AND object_id = OBJECT_ID(N'app.FoodItems')";
            await using var foodIdxCmd = new SqlCommand(checkFoodIdx, conn);
            Assert.Equal(1, (int)(await foodIdxCmd.ExecuteScalarAsync())!);

            // 7. Verify G05 extensions: DatePlans budget columns, CK_DatePlans_Budget, UX_DatePlans_CoverFileId,
            //    CK_DatePlanActivities_TimeRange, DatePlanDiaryNotes soft-delete columns & filtered index
            var checkDatePlanCols = "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID(N'app.DatePlans') AND name IN ('BudgetAmount', 'CurrencyCode')";
            await using var dpColsCmd = new SqlCommand(checkDatePlanCols, conn);
            Assert.Equal(2, (int)(await dpColsCmd.ExecuteScalarAsync())!);

            var checkDiaryCols = "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID(N'app.DatePlanDiaryNotes') AND name IN ('DeletedAt', 'IsDeleted')";
            await using var diaryColsCmd = new SqlCommand(checkDiaryCols, conn);
            Assert.Equal(2, (int)(await diaryColsCmd.ExecuteScalarAsync())!);

            var checkBudgetConstraint = "SELECT COUNT(1) FROM sys.check_constraints WHERE name = N'CK_DatePlans_Budget' AND parent_object_id = OBJECT_ID(N'app.DatePlans')";
            await using var budgetConCmd = new SqlCommand(checkBudgetConstraint, conn);
            Assert.Equal(1, (int)(await budgetConCmd.ExecuteScalarAsync())!);

            var checkCoverIdx = "SELECT COUNT(1) FROM sys.indexes WHERE name = N'UX_DatePlans_CoverFileId' AND object_id = OBJECT_ID(N'app.DatePlans')";
            await using var coverIdxCmd = new SqlCommand(checkCoverIdx, conn);
            Assert.Equal(1, (int)(await coverIdxCmd.ExecuteScalarAsync())!);

            var checkActTimeConstraint = "SELECT COUNT(1) FROM sys.check_constraints WHERE name = N'CK_DatePlanActivities_TimeRange' AND parent_object_id = OBJECT_ID(N'app.DatePlanActivities')";
            await using var actTimeConCmd = new SqlCommand(checkActTimeConstraint, conn);
            Assert.Equal(1, (int)(await actTimeConCmd.ExecuteScalarAsync())!);

            var checkDiaryActiveIdx = "SELECT COUNT(1) FROM sys.indexes WHERE name = N'IX_DatePlanDiaryNotes_DatePlan_Active' AND object_id = OBJECT_ID(N'app.DatePlanDiaryNotes')";
            await using var diaryIdxCmd = new SqlCommand(checkDiaryActiveIdx, conn);
            Assert.Equal(1, (int)(await diaryIdxCmd.ExecuteScalarAsync())!);

            // 8. Verify G06 extensions: AdjustmentDirection column & all Piggy Bank CHECK constraints
            var checkAdjDirCol = "SELECT is_nullable FROM sys.columns WHERE object_id = OBJECT_ID(N'app.PiggyBankTransactions') AND name = N'AdjustmentDirection'";
            await using var adjDirCmd = new SqlCommand(checkAdjDirCol, conn);
            Assert.True((bool)(await adjDirCmd.ExecuteScalarAsync())!);

            var checkPiggyGoalConstraints = "SELECT COUNT(1) FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'app.PiggyBankGoals') AND name IN ('CK_PiggyBankGoals_TargetAmount', 'CK_PiggyBankGoals_CurrentAmount', 'CK_PiggyBankGoals_CurrencyCode', 'CK_PiggyBankGoals_Status')";
            await using var piggyGoalConCmd = new SqlCommand(checkPiggyGoalConstraints, conn);
            Assert.Equal(4, (int)(await piggyGoalConCmd.ExecuteScalarAsync())!);

            var checkPiggyTxConstraints = "SELECT COUNT(1) FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'app.PiggyBankTransactions') AND name IN ('CK_PiggyBankTransactions_Amount', 'CK_PiggyBankTransactions_Type', 'CK_PiggyBankTransactions_Adjustment')";
            await using var piggyTxConCmd = new SqlCommand(checkPiggyTxConstraints, conn);
            Assert.Equal(3, (int)(await piggyTxConCmd.ExecuteScalarAsync())!);

            // 9. Verify G10 extensions: PiggyBankGoals.DatePlanId, Name NVARCHAR(200), UX_PiggyBankGoals_DatePlanId, FK_PiggyBankGoals_DatePlans
            var checkDatePlanIdCol = "SELECT is_nullable FROM sys.columns WHERE object_id = OBJECT_ID(N'app.PiggyBankGoals') AND name = N'DatePlanId'";
            await using var dpIdCmd = new SqlCommand(checkDatePlanIdCol, conn);
            Assert.True((bool)(await dpIdCmd.ExecuteScalarAsync())!);

            var checkPiggyNameLen = "SELECT max_length FROM sys.columns WHERE object_id = OBJECT_ID(N'app.PiggyBankGoals') AND name = N'Name'";
            await using var nameLenCmd = new SqlCommand(checkPiggyNameLen, conn);
            Assert.Equal((short)400, (short)(await nameLenCmd.ExecuteScalarAsync())!);

            var checkPiggyDpIdx = "SELECT COUNT(1) FROM sys.indexes WHERE name = N'UX_PiggyBankGoals_DatePlanId' AND object_id = OBJECT_ID(N'app.PiggyBankGoals')";
            await using var piggyDpIdxCmd = new SqlCommand(checkPiggyDpIdx, conn);
            Assert.Equal(1, (int)(await piggyDpIdxCmd.ExecuteScalarAsync())!);

            var checkPiggyDpFk = "SELECT COUNT(1) FROM sys.foreign_keys WHERE name = N'FK_PiggyBankGoals_DatePlans' AND parent_object_id = OBJECT_ID(N'app.PiggyBankGoals')";
            await using var piggyDpFkCmd = new SqlCommand(checkPiggyDpFk, conn);
            Assert.Equal(1, (int)(await piggyDpFkCmd.ExecuteScalarAsync())!);

            // 10. Verify Migration 09 columns and defaults
            var checkUsersStamp = "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID(N'app.Users') AND name = N'SecurityStamp'";
            await using var stampCmd = new SqlCommand(checkUsersStamp, conn);
            Assert.Equal(1, (int)(await stampCmd.ExecuteScalarAsync())!);

            var checkInvMsg = "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID(N'app.CoupleInvitations') AND name = N'Message' AND max_length = 400";
            await using var invMsgCmd = new SqlCommand(checkInvMsg, conn);
            Assert.Equal(1, (int)(await invMsgCmd.ExecuteScalarAsync())!);

            var checkPlanCancelledAt = "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID(N'app.DatePlans') AND name = N'CancelledAt'";
            await using var cancelledCmd = new SqlCommand(checkPlanCancelledAt, conn);
            Assert.Equal(1, (int)(await cancelledCmd.ExecuteScalarAsync())!);

            // 10b. Verify Migration 10 Phase 3 columns, constraints, indexes, and seeds
            var checkDiaryStatus = "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID(N'app.DatePlanDiaryNotes') AND name IN ('Status', 'ModeratedByUserId', 'ModeratedAt', 'ModerationReason')";
            await using var diaryModCmd = new SqlCommand(checkDiaryStatus, conn);
            Assert.Equal(4, (int)(await diaryModCmd.ExecuteScalarAsync())!);

            var checkReportPhase3 = "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID(N'app.Reports') AND name IN ('ResolutionNote', 'ResolvedByUserId', 'ResolvedAt', 'RowVersion')";
            await using var reportP3Cmd = new SqlCommand(checkReportPhase3, conn);
            Assert.Equal(4, (int)(await reportP3Cmd.ExecuteScalarAsync())!);

            var checkTicketPhase3 = "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID(N'app.SupportTickets') AND name IN ('ResolvedAt', 'ClosedAt', 'ClosedByUserId', 'LastRepliedAt', 'RowVersion')";
            await using var ticketP3Cmd = new SqlCommand(checkTicketPhase3, conn);
            Assert.Equal(5, (int)(await ticketP3Cmd.ExecuteScalarAsync())!);

            var checkFoodSeeds = "SELECT COUNT(1) FROM app.FoodCategories";
            await using var foodSeedCmd = new SqlCommand(checkFoodSeeds, conn);
            Assert.True((int)(await foodSeedCmd.ExecuteScalarAsync())! >= 8);

            var checkMilestoneSeeds = "SELECT COUNT(1) FROM app.MilestoneTemplates";
            await using var msSeedCmd = new SqlCommand(checkMilestoneSeeds, conn);
            Assert.True((int)(await msSeedCmd.ExecuteScalarAsync())! >= 6);

            // 10c. Verify Migration 11 PasswordResetTokens columns, FK, indexes, and RefreshTokens.RevokedReason
            var checkPwdResetCols = "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID(N'app.PasswordResetTokens') AND name IN ('Id', 'UserId', 'NormalizedEmail', 'CodeHash', 'ExpiresAt', 'LastCodeSentAt', 'FailedAttemptCount', 'UsedAt', 'CreatedAt')";
            await using var pwdColsCmd = new SqlCommand(checkPwdResetCols, conn);
            Assert.Equal(9, (int)(await pwdColsCmd.ExecuteScalarAsync())!);

            var checkPwdResetFk = "SELECT COUNT(1) FROM sys.foreign_keys WHERE name = N'FK_PasswordResetTokens_Users' AND parent_object_id = OBJECT_ID(N'app.PasswordResetTokens')";
            await using var pwdFkCmd = new SqlCommand(checkPwdResetFk, conn);
            Assert.Equal(1, (int)(await pwdFkCmd.ExecuteScalarAsync())!);

            var checkPwdResetIdx = "SELECT COUNT(1) FROM sys.indexes WHERE object_id = OBJECT_ID(N'app.PasswordResetTokens') AND name IN (N'IX_PasswordResetTokens_NormalizedEmail_UsedAt_ExpiresAt', N'IX_PasswordResetTokens_UserId_UsedAt')";
            await using var pwdIdxCmd = new SqlCommand(checkPwdResetIdx, conn);
            Assert.Equal(2, (int)(await pwdIdxCmd.ExecuteScalarAsync())!);

            var checkRevokedReasonCol = "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID(N'app.RefreshTokens') AND name = N'RevokedReason'";
            await using var revokedReasonCmd = new SqlCommand(checkRevokedReasonCol, conn);
            Assert.Equal(1, (int)(await revokedReasonCmd.ExecuteScalarAsync())!);

            // 10d. Verify Migration 12 indexes: UX_RefreshTokens_TokenHash & UX_Reports_OpenTargetPerReporter
            var checkRefreshTokenHashIdx = "SELECT COUNT(1) FROM sys.indexes WHERE name = N'UX_RefreshTokens_TokenHash' AND is_unique = 1 AND object_id = OBJECT_ID(N'app.RefreshTokens')";
            await using var rtHashIdxCmd = new SqlCommand(checkRefreshTokenHashIdx, conn);
            Assert.Equal(1, (int)(await rtHashIdxCmd.ExecuteScalarAsync())!);

            var checkReportsOpenIdx = "SELECT is_unique, filter_definition FROM sys.indexes WHERE name = N'UX_Reports_OpenTargetPerReporter' AND object_id = OBJECT_ID(N'app.Reports')";
            await using var repIdxCmd = new SqlCommand(checkReportsOpenIdx, conn);
            await using (var repReader = await repIdxCmd.ExecuteReaderAsync())
            {
                Assert.True(await repReader.ReadAsync());
                Assert.True(repReader.GetBoolean(0));
                var filter = repReader.GetString(1);
                Assert.Contains("1", filter, StringComparison.Ordinal);
                Assert.Contains("2", filter, StringComparison.Ordinal);
            }

            // 11. Verify schema versions tracked
            var checkVersions = "SELECT COUNT(1) FROM app.SchemaVersions";
            await using var verCmd = new SqlCommand(checkVersions, conn);
            var versionCount = (int)(await verCmd.ExecuteScalarAsync())!;
            Assert.Equal(15, versionCount);
        }
        finally
        {
            await runner.DropDatabaseAsync(masterConn, targetDb);
        }
    }

    [Fact]
    public async Task QA23_UpgradeFromV1_PreservesLegacyDataAndAppliesAllPatches()
    {
        _fixture.AssertAvailable();

        var masterConn = _fixture.MasterConnectionString;
        var targetDb = $"DatingWeb_Test_Upgrade_{Guid.NewGuid():N}";
        var runner = new SqlMigrationRunner();

        try
        {
            // 1. Setup isolated database with V1 schema only (without G01 patch)
            await using (var master = new SqlConnection(masterConn))
            {
                await master.OpenAsync();
                await using var createCmd = new SqlCommand($"CREATE DATABASE [{targetDb}];", master);
                await createCmd.ExecuteNonQueryAsync();
            }

            var builder = new SqlConnectionStringBuilder(masterConn) { InitialCatalog = targetDb };
            var targetConnStr = builder.ConnectionString;

            // Apply baseline V1 + pre-patches (simulate existing V1 production DB)
            var v1Scripts = new[]
            {
                ("DB_DATINGWEB_V1.sql", Path.Combine(_scriptsPath, "DB_DATINGWEB_V1.sql")),
                ("2026-07-13-add-pending-registrations.sql", Path.Combine(_scriptsPath, "2026-07-13-add-pending-registrations.sql")),
                ("2026-07-15-add-couple-disconnection-requests.sql", Path.Combine(_scriptsPath, "2026-07-15-add-couple-disconnection-requests.sql"))
            };

            await using (var v1Conn = new SqlConnection(targetConnStr))
            {
                await v1Conn.OpenAsync();

                // Ensure schema tracking table
                var initVersionSql = @"
                    IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'app') EXEC('CREATE SCHEMA app');
                    IF OBJECT_ID(N'app.SchemaVersions', N'U') IS NULL
                    BEGIN
                        CREATE TABLE app.SchemaVersions (
                            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SchemaVersions PRIMARY KEY,
                            ScriptName NVARCHAR(255) NOT NULL CONSTRAINT UQ_SchemaVersions_ScriptName UNIQUE,
                            AppliedAt DATETIME2 NOT NULL CONSTRAINT DF_SchemaVersions_AppliedAt DEFAULT SYSUTCDATETIME()
                        );
                    END;";
                await using var initCmd = new SqlCommand(initVersionSql, v1Conn);
                await initCmd.ExecuteNonQueryAsync();

                foreach (var (scriptName, path) in v1Scripts)
                {
                    var content = await File.ReadAllTextAsync(path);
                    var batches = SqlMigrationRunner.SanitizeAndSplitBatches(content, targetDb);
                    foreach (var batch in batches)
                    {
                        await using var cmd = new SqlCommand(batch, v1Conn);
                        await cmd.ExecuteNonQueryAsync();
                    }

                    var recordSql = "INSERT INTO app.SchemaVersions (ScriptName) VALUES (@name);";
                    await using var recordCmd = new SqlCommand(recordSql, v1Conn);
                    recordCmd.Parameters.AddWithValue("@name", scriptName);
                    await recordCmd.ExecuteNonQueryAsync();
                }

                // 2. Seed legacy V1 data
                var legacyUserId = Guid.NewGuid();
                var legacyCoupleId = Guid.NewGuid();

                var seedSql = @"
                    INSERT INTO app.Users (Id, Email, NormalizedEmail, UserName, NormalizedUserName, PasswordHash, Status, CreatedAt, UpdatedAt)
                    VALUES (@userId, 'legacy_v1@example.com', 'LEGACY_V1@EXAMPLE.COM', 'legacy_user', 'LEGACY_USER', 'hash_v1', 1, SYSUTCDATETIME(), SYSUTCDATETIME());

                    INSERT INTO app.Couples (Id, RelationshipStartDate, Status, CreatedAt)
                    VALUES (@coupleId, '2025-01-01', 1, SYSUTCDATETIME());

                    INSERT INTO app.CoupleMembers (Id, CoupleId, UserId, MemberRole, Status, JoinedAt)
                    VALUES (NEWID(), @coupleId, @userId, 1, 1, SYSUTCDATETIME());

                    INSERT INTO app.AuditLogs (Id, ActorUserId, Action, EntityName, CreatedAt)
                    VALUES (NEWID(), @userId, 'User.Login', 'User', SYSUTCDATETIME());

                    INSERT INTO app.Notifications (Id, UserId, Type, Title, Message, CreatedAt)
                    VALUES (NEWID(), @userId, 1, 'Welcome', 'Welcome to Aura V1', SYSUTCDATETIME());

                    INSERT INTO app.NotificationSettings (UserId, EnableAnniversaryReminder, EnableDatePlanReminder, EnablePiggyBankReminder, UpdatedAt)
                    VALUES (@userId, 1, 1, 1, SYSUTCDATETIME());

                    DECLARE @legacyFileId UNIQUEIDENTIFIER = NEWID();
                    DECLARE @legacyMemoryId UNIQUEIDENTIFIER = NEWID();

                    INSERT INTO app.Files (Id, OwnerUserId, OriginalFileName, StoredFileName, ContentType, FileSizeBytes, StorageProvider, StoragePath, CreatedAt)
                    VALUES (@legacyFileId, @userId, 'v1.jpg', 'v1_stored.jpg', 'image/jpeg', 1234, 'Local', 'memory-images/v1_stored.jpg', SYSUTCDATETIME());

                    INSERT INTO app.Memories (Id, CoupleId, Title, LocationName, Latitude, Longitude, MemoryDate, Type, CreatedByUserId, CreatedAt)
                    VALUES (@legacyMemoryId, @coupleId, 'Legacy V1 Memory', 'Old Cafe', NULL, NULL, '2025-05-01', 1, @userId, SYSUTCDATETIME());

                    INSERT INTO app.MemoryImages (Id, MemoryId, FileId, SortOrder, CreatedAt)
                    VALUES (NEWID(), @legacyMemoryId, @legacyFileId, 0, SYSUTCDATETIME());

                    DECLARE @legacyCategoryId UNIQUEIDENTIFIER = NEWID();
                    DECLARE @legacyFoodId UNIQUEIDENTIFIER = NEWID();

                    INSERT INTO app.FoodCategories (Id, Code, Name, IsActive)
                    VALUES (@legacyCategoryId, 'VIET', 'Vietnamese', 1);

                    INSERT INTO app.FoodItems (Id, CoupleId, Name, Color, CategoryId, CreatedByUserId, IsActive, CreatedAt, IsDeleted)
                    VALUES (@legacyFoodId, @coupleId, 'Legacy Pho Bo', '#FFAA00', @legacyCategoryId, @userId, 1, SYSUTCDATETIME(), 0);

                    INSERT INTO app.FoodRouletteSpins (Id, CoupleId, SelectedFoodItemId, SpunByUserId, ResultAt, Note)
                    VALUES (NEWID(), @coupleId, @legacyFoodId, @userId, SYSUTCDATETIME(), 'Legacy spin');

                    DECLARE @legacyCoverFileId UNIQUEIDENTIFIER = NEWID();
                    DECLARE @legacyDatePlanId UNIQUEIDENTIFIER = NEWID();

                    INSERT INTO app.Files (Id, OwnerUserId, OriginalFileName, StoredFileName, ContentType, FileSizeBytes, StorageProvider, StoragePath, CreatedAt)
                    VALUES (@legacyCoverFileId, @userId, 'v1_cover.jpg', 'v1_cover_stored.jpg', 'image/jpeg', 2345, 'Local', 'date-plan-covers/v1_cover_stored.jpg', SYSUTCDATETIME());

                    INSERT INTO app.DatePlans (Id, CoupleId, Title, PlannedAt, CoverFileId, Status, ProgressPercent, CreatedByUserId, CreatedAt)
                    VALUES (@legacyDatePlanId, @coupleId, 'Legacy V1 Date Plan', '2025-06-01T12:00:00', @legacyCoverFileId, 3, 100, @userId, SYSUTCDATETIME());

                    INSERT INTO app.DatePlanActivities (Id, DatePlanId, StartTime, EndTime, Title, SortOrder)
                    VALUES (NEWID(), @legacyDatePlanId, '18:00:00', '20:00:00', 'Legacy Dinner', 1);

                    INSERT INTO app.DatePlanChecklistItems (Id, DatePlanId, Text, IsCompleted, CompletedAt, SortOrder)
                    VALUES (NEWID(), @legacyDatePlanId, 'Legacy Reserve', 1, SYSUTCDATETIME(), 1);

                    INSERT INTO app.DatePlanDiaryNotes (Id, DatePlanId, UserId, Mood, Content, Visibility, WrittenAt)
                    VALUES (NEWID(), @legacyDatePlanId, @userId, 'Happy', 'Legacy diary note', 1, SYSUTCDATETIME());

                    DECLARE @legacyGoalId UNIQUEIDENTIFIER = NEWID();
                    INSERT INTO app.PiggyBankGoals (Id, CoupleId, Name, TargetAmount, CurrentAmount, CurrencyCode, Status, CreatedByUserId, CreatedAt)
                    VALUES (@legacyGoalId, @coupleId, 'Legacy V1 Goal', 500.00, 150.00, 'VND', 1, @userId, SYSUTCDATETIME());

                    INSERT INTO app.PiggyBankTransactions (Id, GoalId, UserId, Amount, Type, Note, TransactionDate, CreatedAt)
                    VALUES
                        (NEWID(), @legacyGoalId, @userId, 200.00, 1, 'Legacy deposit', SYSUTCDATETIME(), SYSUTCDATETIME()),
                        (NEWID(), @legacyGoalId, @userId, 50.00, 2, 'Legacy withdrawal', SYSUTCDATETIME(), SYSUTCDATETIME());";

                await using var seedCmd = new SqlCommand(seedSql, v1Conn);
                seedCmd.Parameters.AddWithValue("@userId", legacyUserId);
                seedCmd.Parameters.AddWithValue("@coupleId", legacyCoupleId);
                await seedCmd.ExecuteNonQueryAsync();
            }

            // 3. Perform upgrade to G01 via ApplyMigrationsAsync
            await runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath);

            // 4. Assertions: Legacy data preserved + G01 extensions added correctly
            await using (var verifyConn = new SqlConnection(targetConnStr))
            {
                await verifyConn.OpenAsync();

                // Legacy user preserved
                var userCheck = "SELECT COUNT(1) FROM app.Users WHERE Email = 'legacy_v1@example.com'";
                await using var uCmd = new SqlCommand(userCheck, verifyConn);
                Assert.Equal(1, (int)(await uCmd.ExecuteScalarAsync())!);

                // Legacy couple preserved
                var coupleCheck = "SELECT Status FROM app.Couples WHERE RelationshipStartDate = '2025-01-01'";
                await using var cCmd = new SqlCommand(coupleCheck, verifyConn);
                var status = (byte)(await cCmd.ExecuteScalarAsync())!;
                Assert.Equal(1, status);

                // Legacy audit log has EventId NULL
                var auditCheck = "SELECT COUNT(1) FROM app.AuditLogs WHERE Action = 'User.Login' AND EventId IS NULL";
                await using var aCmd = new SqlCommand(auditCheck, verifyConn);
                Assert.Equal(1, (int)(await aCmd.ExecuteScalarAsync())!);

                // Legacy notification has EventId NULL
                var notiCheck = "SELECT COUNT(1) FROM app.Notifications WHERE Title = 'Welcome' AND EventId IS NULL";
                await using var nCmd = new SqlCommand(notiCheck, verifyConn);
                Assert.Equal(1, (int)(await nCmd.ExecuteScalarAsync())!);

                // Legacy notification settings upgraded with default 1 for new columns
                var setCheck = "SELECT EnableCoupleInvitations, EnableCoupleDisconnection FROM app.NotificationSettings WHERE UserId = (SELECT Id FROM app.Users WHERE Email = 'legacy_v1@example.com')";
                await using var sCmd = new SqlCommand(setCheck, verifyConn);
                await using var reader = await sCmd.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync());
                Assert.True(reader.GetBoolean(0)); // EnableCoupleInvitations == 1
                Assert.True(reader.GetBoolean(1)); // EnableCoupleDisconnection == 1
                await reader.CloseAsync();

                // Legacy memory preserved, LocationName is nullable, and legacy file backfilled to Purpose=2 with provenance
                var memCheck = "SELECT Title FROM app.Memories WHERE Title = 'Legacy V1 Memory'";
                await using var mCmd = new SqlCommand(memCheck, verifyConn);
                Assert.Equal("Legacy V1 Memory", (string)(await mCmd.ExecuteScalarAsync())!);

                var fileCheck = "SELECT Purpose, BoundCoupleId, BoundEntityId FROM app.Files WHERE OriginalFileName = 'v1.jpg'";
                await using var fCmd = new SqlCommand(fileCheck, verifyConn);
                await using var fReader = await fCmd.ExecuteReaderAsync();
                Assert.True(await fReader.ReadAsync());
                Assert.Equal((byte)2, fReader.GetByte(0));
                Assert.False(fReader.IsDBNull(1));
                Assert.False(fReader.IsDBNull(2));
                await fReader.CloseAsync();

                // IdempotencyRecords table created and can be queried
                var idemCheck = "SELECT COUNT(1) FROM sys.tables t JOIN sys.schemas s ON t.schema_id = s.schema_id WHERE s.name = 'app' AND t.name = 'IdempotencyRecords'";
                await using var idCmd = new SqlCommand(idemCheck, verifyConn);
                Assert.Equal(1, (int)(await idCmd.ExecuteScalarAsync())!);

                // Versions list contains all 4 scripts
                var versionsCheck = "SELECT ScriptName FROM app.SchemaVersions ORDER BY Id";
                await using var vCmd = new SqlCommand(versionsCheck, verifyConn);
                await using var vReader = await vCmd.ExecuteReaderAsync();
                var versions = new List<string>();
                while (await vReader.ReadAsync())
                {
                    versions.Add(vReader.GetString(0));
                }
                await vReader.CloseAsync();

                Assert.Equal(15, versions.Count);
                Assert.Equal("DB_DATINGWEB_V1.sql", versions[0]);
                Assert.Equal("2026-07-13-add-pending-registrations.sql", versions[1]);
                Assert.Equal("2026-07-15-add-couple-disconnection-requests.sql", versions[2]);
                Assert.Equal("migrations/2026-11-20-01-g01-core-idempotency-audit-settings.sql", versions[3]);
                Assert.Equal("migrations/2026-11-20-02-g02-couple-lifecycle.sql", versions[4]);
                Assert.Equal("migrations/2026-11-20-03-g03-files-memory.sql", versions[5]);
                Assert.Equal("migrations/2026-11-20-04-g04-food-roulette.sql", versions[6]);
                Assert.Equal("migrations/2026-11-20-05-g05-date-planner.sql", versions[7]);
                Assert.Equal("migrations/2026-11-20-06-g06-piggy-bank.sql", versions[8]);
                Assert.Equal("migrations/2026-11-29-07-g09-hero-sync-and-dateplan-locations.sql", versions[9]);
                Assert.Equal("migrations/2026-11-29-08-g10-piggy-dateplan-sync.sql", versions[10]);
                Assert.Equal("migrations/2026-12-05-09-security-stamp-invitation-message-dateplan-cancelled.sql", versions[11]);
                Assert.Equal("migrations/2026-12-06-10-phase3-manager-admin-ops.sql", versions[12]);
                Assert.Equal("migrations/2026-12-07-11-password-reset-tokens.sql", versions[13]);
                Assert.Equal("migrations/2027-01-01-12-refresh-token-hash-index-and-report-guard.sql", versions[14]);

                var pwdResetTableCheck = "SELECT COUNT(1) FROM sys.tables t JOIN sys.schemas s ON t.schema_id = s.schema_id WHERE s.name = 'app' AND t.name = 'PasswordResetTokens'";
                await using var prCmd = new SqlCommand(pwdResetTableCheck, verifyConn);
                Assert.Equal(1, (int)(await prCmd.ExecuteScalarAsync())!);

                // Verify legacy V1 spin snapshot was backfilled from FoodItems.Name and UX_FoodItems_Couple_Name exists
                var spinCheck = "SELECT SelectedFoodItemNameSnapshot FROM app.FoodRouletteSpins WHERE Note = 'Legacy spin'";
                await using var spinCmd = new SqlCommand(spinCheck, verifyConn);
                Assert.Equal("Legacy Pho Bo", (string)(await spinCmd.ExecuteScalarAsync())!);

                var foodIdxCheck = "SELECT COUNT(1) FROM sys.indexes WHERE name = N'UX_FoodItems_Couple_Name' AND object_id = OBJECT_ID(N'app.FoodItems')";
                await using var fiCmd = new SqlCommand(foodIdxCheck, verifyConn);
                Assert.Equal(1, (int)(await fiCmd.ExecuteScalarAsync())!);

                // Verify legacy V1 DatePlan & DiaryNote preserved with NULL budget and IsDeleted=0, and cover file backfilled to Purpose=3
                var dpCheck = "SELECT BudgetAmount, CurrencyCode FROM app.DatePlans WHERE Title = 'Legacy V1 Date Plan'";
                await using var dpCmd = new SqlCommand(dpCheck, verifyConn);
                await using (var dpReader = await dpCmd.ExecuteReaderAsync())
                {
                    Assert.True(await dpReader.ReadAsync());
                    Assert.True(dpReader.IsDBNull(0));
                    Assert.True(dpReader.IsDBNull(1));
                }

                var diaryCheck = "SELECT IsDeleted, DeletedAt FROM app.DatePlanDiaryNotes WHERE Content = 'Legacy diary note'";
                await using var dCmd = new SqlCommand(diaryCheck, verifyConn);
                await using (var dReader = await dCmd.ExecuteReaderAsync())
                {
                    Assert.True(await dReader.ReadAsync());
                    Assert.False(dReader.GetBoolean(0));
                    Assert.True(dReader.IsDBNull(1));
                }

                var coverCheck = "SELECT Purpose, BoundCoupleId, BoundEntityId FROM app.Files WHERE OriginalFileName = 'v1_cover.jpg'";
                await using var covCmd = new SqlCommand(coverCheck, verifyConn);
                await using (var covReader = await covCmd.ExecuteReaderAsync())
                {
                    Assert.True(await covReader.ReadAsync());
                    Assert.Equal((byte)3, covReader.GetByte(0));
                    Assert.False(covReader.IsDBNull(1));
                    Assert.False(covReader.IsDBNull(2));
                }

                // Verify legacy V1 PiggyBank goal & transactions preserved cleanly with AdjustmentDirection = NULL
                var piggyCheck = "SELECT CurrentAmount, CurrencyCode, Status FROM app.PiggyBankGoals WHERE Name = 'Legacy V1 Goal'";
                await using var piggyCmd = new SqlCommand(piggyCheck, verifyConn);
                await using (var piggyReader = await piggyCmd.ExecuteReaderAsync())
                {
                    Assert.True(await piggyReader.ReadAsync());
                    Assert.Equal(150.00m, piggyReader.GetDecimal(0));
                    Assert.Equal("VND", piggyReader.GetString(1));
                    Assert.Equal((byte)1, piggyReader.GetByte(2));
                }

                var piggyTxCheck = "SELECT COUNT(1) FROM app.PiggyBankTransactions WHERE AdjustmentDirection IS NULL AND Note IN ('Legacy deposit', 'Legacy withdrawal')";
                await using var piggyTxCmd = new SqlCommand(piggyTxCheck, verifyConn);
                Assert.Equal(2, (int)(await piggyTxCmd.ExecuteScalarAsync())!);
            }
        }
        finally
        {
            await runner.DropDatabaseAsync(masterConn, targetDb);
        }
    }

    [Fact]
    public async Task QA23_RerunSafety_SqlScriptAndRunnerAreIdempotent()
    {
        _fixture.AssertAvailable();

        var masterConn = _fixture.MasterConnectionString;
        var targetDb = $"DatingWeb_Test_Rerun_{Guid.NewGuid():N}";
        var runner = new SqlMigrationRunner();

        try
        {
            // 1. Initialize fresh DB
            await runner.InitializeFreshDatabaseAsync(masterConn, targetDb, _scriptsPath);

            var builder = new SqlConnectionStringBuilder(masterConn) { InitialCatalog = targetDb };
            var targetConnStr = builder.ConnectionString;

            // 2. Runner rerun: run ApplyMigrationsAsync second time -> must succeed without modifying versions
            await runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath);

            await using (var conn = new SqlConnection(targetConnStr))
            {
                await conn.OpenAsync();

                var checkVersions = "SELECT COUNT(1) FROM app.SchemaVersions";
                await using var verCmd = new SqlCommand(checkVersions, conn);
                var versionCount = (int)(await verCmd.ExecuteScalarAsync())!;
                Assert.Equal(15, versionCount);

                // 3. Direct SQL script rerun: execute raw batches of G01..G06 migration scripts a second time directly
                // Proves the SQL script itself is idempotent (IF NOT EXISTS checks for tables, columns, indexes, FKs)
                var g01ScriptPath = Path.Combine(_scriptsPath, "migrations", "2026-11-20-01-g01-core-idempotency-audit-settings.sql");
                var g01Content = await File.ReadAllTextAsync(g01ScriptPath);
                var batches = SqlMigrationRunner.SanitizeAndSplitBatches(g01Content, targetDb);

                foreach (var batch in batches)
                {
                    await using var rawCmd = new SqlCommand(batch, conn);
                    await rawCmd.ExecuteNonQueryAsync(); // Must not throw object already exists error
                }

                var g02ScriptPath = Path.Combine(_scriptsPath, "migrations", "2026-11-20-02-g02-couple-lifecycle.sql");
                var g02Content = await File.ReadAllTextAsync(g02ScriptPath);
                var g02Batches = SqlMigrationRunner.SanitizeAndSplitBatches(g02Content, targetDb);

                foreach (var batch in g02Batches)
                {
                    await using var rawCmd = new SqlCommand(batch, conn);
                    await rawCmd.ExecuteNonQueryAsync(); // Must not throw object already exists error
                }

                var g03ScriptPath = Path.Combine(_scriptsPath, "migrations", "2026-11-20-03-g03-files-memory.sql");
                var g03Content = await File.ReadAllTextAsync(g03ScriptPath);
                var g03Batches = SqlMigrationRunner.SanitizeAndSplitBatches(g03Content, targetDb);

                foreach (var batch in g03Batches)
                {
                    await using var rawCmd = new SqlCommand(batch, conn);
                    await rawCmd.ExecuteNonQueryAsync(); // Must not throw object already exists error
                }

                var g04ScriptPath = Path.Combine(_scriptsPath, "migrations", "2026-11-20-04-g04-food-roulette.sql");
                var g04Content = await File.ReadAllTextAsync(g04ScriptPath);
                var g04Batches = SqlMigrationRunner.SanitizeAndSplitBatches(g04Content, targetDb);

                foreach (var batch in g04Batches)
                {
                    await using var rawCmd = new SqlCommand(batch, conn);
                    await rawCmd.ExecuteNonQueryAsync(); // Must not throw object already exists error
                }

                var g05ScriptPath = Path.Combine(_scriptsPath, "migrations", "2026-11-20-05-g05-date-planner.sql");
                var g05Content = await File.ReadAllTextAsync(g05ScriptPath);
                var g05Batches = SqlMigrationRunner.SanitizeAndSplitBatches(g05Content, targetDb);

                foreach (var batch in g05Batches)
                {
                    await using var rawCmd = new SqlCommand(batch, conn);
                    await rawCmd.ExecuteNonQueryAsync(); // Must not throw object already exists error
                }

                var g06ScriptPath = Path.Combine(_scriptsPath, "migrations", "2026-11-20-06-g06-piggy-bank.sql");
                var g06Content = await File.ReadAllTextAsync(g06ScriptPath);
                var g06Batches = SqlMigrationRunner.SanitizeAndSplitBatches(g06Content, targetDb);

                foreach (var batch in g06Batches)
                {
                    await using var rawCmd = new SqlCommand(batch, conn);
                    await rawCmd.ExecuteNonQueryAsync(); // Must not throw object already exists error
                }

                var g07ScriptPath = Path.Combine(_scriptsPath, "migrations", "2026-11-29-07-g09-hero-sync-and-dateplan-locations.sql");
                var g07Content = await File.ReadAllTextAsync(g07ScriptPath);
                var g07Batches = SqlMigrationRunner.SanitizeAndSplitBatches(g07Content, targetDb);

                foreach (var batch in g07Batches)
                {
                    await using var rawCmd = new SqlCommand(batch, conn);
                    await rawCmd.ExecuteNonQueryAsync(); // Must not throw object already exists error
                }

                var g08ScriptPath = Path.Combine(_scriptsPath, "migrations", "2026-11-29-08-g10-piggy-dateplan-sync.sql");
                var g08Content = await File.ReadAllTextAsync(g08ScriptPath);
                var g08Batches = SqlMigrationRunner.SanitizeAndSplitBatches(g08Content, targetDb);

                foreach (var batch in g08Batches)
                {
                    await using var rawCmd = new SqlCommand(batch, conn);
                    await rawCmd.ExecuteNonQueryAsync(); // Must not throw object already exists error
                }

                var g09PatchPath = Path.Combine(_scriptsPath, "migrations", "2026-12-05-09-security-stamp-invitation-message-dateplan-cancelled.sql");
                var g09Content = await File.ReadAllTextAsync(g09PatchPath);
                var g09Batches = SqlMigrationRunner.SanitizeAndSplitBatches(g09Content, targetDb);

                foreach (var batch in g09Batches)
                {
                    await using var rawCmd = new SqlCommand(batch, conn);
                    await rawCmd.ExecuteNonQueryAsync(); // Must not throw object already exists error
                }

                var g10PatchPath = Path.Combine(_scriptsPath, "migrations", "2026-12-06-10-phase3-manager-admin-ops.sql");
                var g10Content = await File.ReadAllTextAsync(g10PatchPath);
                var g10Batches = SqlMigrationRunner.SanitizeAndSplitBatches(g10Content, targetDb);

                foreach (var batch in g10Batches)
                {
                    await using var rawCmd = new SqlCommand(batch, conn);
                    await rawCmd.ExecuteNonQueryAsync(); // Must not throw object already exists error
                }

                var g11PatchPath = Path.Combine(_scriptsPath, "migrations", "2026-12-07-11-password-reset-tokens.sql");
                var g11Content = await File.ReadAllTextAsync(g11PatchPath);
                var g11Batches = SqlMigrationRunner.SanitizeAndSplitBatches(g11Content, targetDb);

                foreach (var batch in g11Batches)
                {
                    await using var rawCmd = new SqlCommand(batch, conn);
                    await rawCmd.ExecuteNonQueryAsync(); // Must not throw object already exists error
                }

                var g12PatchPath = Path.Combine(_scriptsPath, "migrations", "2027-01-01-12-refresh-token-hash-index-and-report-guard.sql");
                var g12Content = await File.ReadAllTextAsync(g12PatchPath);
                var g12Batches = SqlMigrationRunner.SanitizeAndSplitBatches(g12Content, targetDb);

                foreach (var batch in g12Batches)
                {
                    await using var rawCmd = new SqlCommand(batch, conn);
                    await rawCmd.ExecuteNonQueryAsync(); // Must not throw object already exists error
                }

                // Verify version count remains exactly 15 after direct script execution
                var checkVersionsAfter = "SELECT COUNT(1) FROM app.SchemaVersions";
                await using var verCmdAfter = new SqlCommand(checkVersionsAfter, conn);
                Assert.Equal(15, (int)(await verCmdAfter.ExecuteScalarAsync())!);
            }
        }
        finally
        {
            await runner.DropDatabaseAsync(masterConn, targetDb);
        }
    }

    [Fact]
    public void QA23_ConfigFailFast_RejectsProductionDatabase()
    {
        Assert.Throws<InvalidOperationException>(() =>
            SqlMigrationRunner.ValidateTargetDatabaseName("DatingWebDb"));

        Assert.Throws<InvalidOperationException>(() =>
            SqlMigrationRunner.ValidateTargetDatabaseName("datingwebdb"));

        Assert.Throws<InvalidOperationException>(() =>
            SqlMigrationRunner.ValidateTargetDatabaseName("UnknownUserDatabase"));
    }

    [Fact]
    public async Task QA23_Script04_DuplicateActiveFoodName_FailsPreflightWithoutDeletingData()
    {
        _fixture.AssertAvailable();

        var masterConn = _fixture.MasterConnectionString;
        var targetDb = $"DatingWeb_Test_FoodPreflight_{Guid.NewGuid():N}";
        var runner = new SqlMigrationRunner();

        try
        {
            await using (var master = new SqlConnection(masterConn))
            {
                await master.OpenAsync();
                await using var createCmd = new SqlCommand($"CREATE DATABASE [{targetDb}];", master);
                await createCmd.ExecuteNonQueryAsync();
            }

            var builder = new SqlConnectionStringBuilder(masterConn) { InitialCatalog = targetDb };
            var targetConnStr = builder.ConnectionString;

            var preScripts = new[]
            {
                ("DB_DATINGWEB_V1.sql", Path.Combine(_scriptsPath, "DB_DATINGWEB_V1.sql")),
                ("2026-07-13-add-pending-registrations.sql", Path.Combine(_scriptsPath, "2026-07-13-add-pending-registrations.sql")),
                ("2026-07-15-add-couple-disconnection-requests.sql", Path.Combine(_scriptsPath, "2026-07-15-add-couple-disconnection-requests.sql")),
                ("migrations/2026-11-20-01-g01-core-idempotency-audit-settings.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-01-g01-core-idempotency-audit-settings.sql")),
                ("migrations/2026-11-20-02-g02-couple-lifecycle.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-02-g02-couple-lifecycle.sql")),
                ("migrations/2026-11-20-03-g03-files-memory.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-03-g03-files-memory.sql"))
            };

            await using (var conn = new SqlConnection(targetConnStr))
            {
                await conn.OpenAsync();
                var initVersionSql = @"
                    IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'app') EXEC('CREATE SCHEMA app');
                    IF OBJECT_ID(N'app.SchemaVersions', N'U') IS NULL
                    BEGIN
                        CREATE TABLE app.SchemaVersions (
                            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SchemaVersions PRIMARY KEY,
                            ScriptName NVARCHAR(255) NOT NULL CONSTRAINT UQ_SchemaVersions_ScriptName UNIQUE,
                            AppliedAt DATETIME2 NOT NULL CONSTRAINT DF_SchemaVersions_AppliedAt DEFAULT SYSUTCDATETIME()
                        );
                    END;";
                await using var initCmd = new SqlCommand(initVersionSql, conn);
                await initCmd.ExecuteNonQueryAsync();

                foreach (var (scriptName, path) in preScripts)
                {
                    var content = await File.ReadAllTextAsync(path);
                    foreach (var batch in SqlMigrationRunner.SanitizeAndSplitBatches(content, targetDb))
                    {
                        await using var cmd = new SqlCommand(batch, conn);
                        await cmd.ExecuteNonQueryAsync();
                    }

                    await using var recCmd = new SqlCommand("INSERT INTO app.SchemaVersions (ScriptName) VALUES (@name);", conn);
                    recCmd.Parameters.AddWithValue("@name", scriptName);
                    await recCmd.ExecuteNonQueryAsync();
                }

                // Seed duplicate non-deleted food names in the same couple (case variant)
                var seedSql = @"
                    DECLARE @u UNIQUEIDENTIFIER = NEWID();
                    DECLARE @c UNIQUEIDENTIFIER = NEWID();
                    INSERT INTO app.Users (Id, Email, NormalizedEmail, UserName, NormalizedUserName, PasswordHash, Status)
                    VALUES (@u, 'dup_food@example.com', 'DUP_FOOD@EXAMPLE.COM', 'dup_food', 'DUP_FOOD', 'hash', 1);
                    INSERT INTO app.Couples (Id, RelationshipStartDate, Status) VALUES (@c, '2025-01-01', 1);
                    INSERT INTO app.CoupleMembers (Id, CoupleId, UserId, MemberRole, Status) VALUES (NEWID(), @c, @u, 1, 1);
                    INSERT INTO app.FoodItems (Id, CoupleId, Name, CreatedByUserId, IsActive, IsDeleted)
                    VALUES (NEWID(), @c, 'Pho Bo', @u, 1, 0), (NEWID(), @c, 'pho bo', @u, 1, 0);";
                await using var seedCmd = new SqlCommand(seedSql, conn);
                await seedCmd.ExecuteNonQueryAsync();
            }

            var ex = await Assert.ThrowsAsync<SqlException>(() =>
                runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath));
            Assert.Equal(51004, ex.Number);

            // Verify preflight did NOT delete duplicate rows and did NOT create UX_FoodItems_Couple_Name
            await using (var verifyConn = new SqlConnection(targetConnStr))
            {
                await verifyConn.OpenAsync();
                await using var countCmd = new SqlCommand("SELECT COUNT(1) FROM app.FoodItems WHERE IsDeleted = 0", verifyConn);
                Assert.Equal(2, (int)(await countCmd.ExecuteScalarAsync())!);

                await using var idxCmd = new SqlCommand("SELECT COUNT(1) FROM sys.indexes WHERE name = N'UX_FoodItems_Couple_Name' AND object_id = OBJECT_ID(N'app.FoodItems')", verifyConn);
                Assert.Equal(0, (int)(await idxCmd.ExecuteScalarAsync())!);
            }
        }
        finally
        {
            await runner.DropDatabaseAsync(masterConn, targetDb);
        }
    }

    [Fact]
    public async Task QA23_Script04_LegacyPaddedDuplicateFoodName_FailsPreflightWithoutMutatingData()
    {
        _fixture.AssertAvailable();

        var masterConn = _fixture.MasterConnectionString;
        var targetDb = $"DatingWeb_Test_FoodPadPreflight_{Guid.NewGuid():N}";
        var runner = new SqlMigrationRunner();

        try
        {
            await using (var master = new SqlConnection(masterConn))
            {
                await master.OpenAsync();
                await using var createCmd = new SqlCommand($"CREATE DATABASE [{targetDb}];", master);
                await createCmd.ExecuteNonQueryAsync();
            }

            var builder = new SqlConnectionStringBuilder(masterConn) { InitialCatalog = targetDb };
            var targetConnStr = builder.ConnectionString;

            var preScripts = new[]
            {
                ("DB_DATINGWEB_V1.sql", Path.Combine(_scriptsPath, "DB_DATINGWEB_V1.sql")),
                ("2026-07-13-add-pending-registrations.sql", Path.Combine(_scriptsPath, "2026-07-13-add-pending-registrations.sql")),
                ("2026-07-15-add-couple-disconnection-requests.sql", Path.Combine(_scriptsPath, "2026-07-15-add-couple-disconnection-requests.sql")),
                ("migrations/2026-11-20-01-g01-core-idempotency-audit-settings.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-01-g01-core-idempotency-audit-settings.sql")),
                ("migrations/2026-11-20-02-g02-couple-lifecycle.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-02-g02-couple-lifecycle.sql")),
                ("migrations/2026-11-20-03-g03-files-memory.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-03-g03-files-memory.sql"))
            };

            await using (var conn = new SqlConnection(targetConnStr))
            {
                await conn.OpenAsync();
                var initVersionSql = @"
                    IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'app') EXEC('CREATE SCHEMA app');
                    IF OBJECT_ID(N'app.SchemaVersions', N'U') IS NULL
                    BEGIN
                        CREATE TABLE app.SchemaVersions (
                            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SchemaVersions PRIMARY KEY,
                            ScriptName NVARCHAR(255) NOT NULL CONSTRAINT UQ_SchemaVersions_ScriptName UNIQUE,
                            AppliedAt DATETIME2 NOT NULL CONSTRAINT DF_SchemaVersions_AppliedAt DEFAULT SYSUTCDATETIME()
                        );
                    END;";
                await using var initCmd = new SqlCommand(initVersionSql, conn);
                await initCmd.ExecuteNonQueryAsync();

                foreach (var (scriptName, path) in preScripts)
                {
                    var content = await File.ReadAllTextAsync(path);
                    foreach (var batch in SqlMigrationRunner.SanitizeAndSplitBatches(content, targetDb))
                    {
                        await using var cmd = new SqlCommand(batch, conn);
                        await cmd.ExecuteNonQueryAsync();
                    }

                    await using var recCmd = new SqlCommand("INSERT INTO app.SchemaVersions (ScriptName) VALUES (@name);", conn);
                    recCmd.Parameters.AddWithValue("@name", scriptName);
                    await recCmd.ExecuteNonQueryAsync();
                }

                // Seed padded active row and inactive variant within same couple before Script 04
                var seedSql = @"
                    DECLARE @u UNIQUEIDENTIFIER = NEWID();
                    DECLARE @c UNIQUEIDENTIFIER = NEWID();
                    INSERT INTO app.Users (Id, Email, NormalizedEmail, UserName, NormalizedUserName, PasswordHash, Status)
                    VALUES (@u, 'paddup_food@example.com', 'PADDUP_FOOD@EXAMPLE.COM', 'paddup_food', 'PADDUP_FOOD', 'hash', 1);
                    INSERT INTO app.Couples (Id, RelationshipStartDate, Status) VALUES (@c, '2025-01-01', 1);
                    INSERT INTO app.CoupleMembers (Id, CoupleId, UserId, MemberRole, Status) VALUES (NEWID(), @c, @u, 1, 1);
                    INSERT INTO app.FoodItems (Id, CoupleId, Name, CreatedByUserId, IsActive, IsDeleted)
                    VALUES (NEWID(), @c, N'  Pho Bo  ', @u, 1, 0), (NEWID(), @c, N'pho bo', @u, 0, 0);";
                await using var seedCmd = new SqlCommand(seedSql, conn);
                await seedCmd.ExecuteNonQueryAsync();
            }

            var ex = await Assert.ThrowsAsync<SqlException>(() =>
                runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath));
            Assert.Equal(51004, ex.Number);

            // Verify rows were NOT deleted, merged, or trimmed, and index/computed column were NOT created
            await using (var verifyConn = new SqlConnection(targetConnStr))
            {
                await verifyConn.OpenAsync();
                await using var namesCmd = new SqlCommand("SELECT Name FROM app.FoodItems WHERE IsDeleted = 0 ORDER BY IsActive DESC", verifyConn);
                var names = new List<string>();
                await using (var reader = await namesCmd.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        names.Add(reader.GetString(0));
                    }
                }
                Assert.Equal(new[] { "  Pho Bo  ", "pho bo" }, names);

                await using var idxCmd = new SqlCommand("SELECT COUNT(1) FROM sys.indexes WHERE name = N'UX_FoodItems_Couple_Name' AND object_id = OBJECT_ID(N'app.FoodItems')", verifyConn);
                Assert.Equal(0, (int)(await idxCmd.ExecuteScalarAsync())!);

                await using var colCmd = new SqlCommand("SELECT CASE WHEN COL_LENGTH(N'app.FoodItems', N'NormalizedName') IS NULL THEN 0 ELSE 1 END", verifyConn);
                Assert.Equal(0, (int)(await colCmd.ExecuteScalarAsync())!);
            }
        }
        finally
        {
            await runner.DropDatabaseAsync(masterConn, targetDb);
        }
    }

    [Fact]
    public async Task QA23_Script04_LegacyUnicodeWhitespaceDuplicatesAndBlank_FailsPreflightWithoutMutatingData()
    {
        _fixture.AssertAvailable();

        var masterConn = _fixture.MasterConnectionString;
        var targetDb = $"DatingWeb_Test_FoodWsPreflight_{Guid.NewGuid():N}";
        var runner = new SqlMigrationRunner();

        try
        {
            await using (var master = new SqlConnection(masterConn))
            {
                await master.OpenAsync();
                await using var createCmd = new SqlCommand($"CREATE DATABASE [{targetDb}];", master);
                await createCmd.ExecuteNonQueryAsync();
            }

            var targetConnStr = new SqlConnectionStringBuilder(masterConn) { InitialCatalog = targetDb }.ConnectionString;

            var preScripts = new[]
            {
                ("DB_DATINGWEB_V1.sql", Path.Combine(_scriptsPath, "DB_DATINGWEB_V1.sql")),
                ("2026-07-13-add-pending-registrations.sql", Path.Combine(_scriptsPath, "2026-07-13-add-pending-registrations.sql")),
                ("2026-07-15-add-couple-disconnection-requests.sql", Path.Combine(_scriptsPath, "2026-07-15-add-couple-disconnection-requests.sql")),
                ("migrations/2026-11-20-01-g01-core-idempotency-audit-settings.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-01-g01-core-idempotency-audit-settings.sql")),
                ("migrations/2026-11-20-02-g02-couple-lifecycle.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-02-g02-couple-lifecycle.sql")),
                ("migrations/2026-11-20-03-g03-files-memory.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-03-g03-files-memory.sql"))
            };

            var tabConflictId = Guid.NewGuid();
            var unicodeConflictId = Guid.NewGuid();
            var plainConflictId = Guid.NewGuid();
            var wsOnlyId = Guid.NewGuid();
            var coupleId = Guid.NewGuid();

            await using (var conn = new SqlConnection(targetConnStr))
            {
                await conn.OpenAsync();
                var initVersionSql = @"
                    IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'app') EXEC('CREATE SCHEMA app');
                    IF OBJECT_ID(N'app.SchemaVersions', N'U') IS NULL
                    BEGIN
                        CREATE TABLE app.SchemaVersions (
                            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SchemaVersions PRIMARY KEY,
                            ScriptName NVARCHAR(255) NOT NULL CONSTRAINT UQ_SchemaVersions_ScriptName UNIQUE,
                            AppliedAt DATETIME2 NOT NULL CONSTRAINT DF_SchemaVersions_AppliedAt DEFAULT SYSUTCDATETIME()
                        );
                    END;";
                await using (var initCmd = new SqlCommand(initVersionSql, conn))
                {
                    await initCmd.ExecuteNonQueryAsync();
                }

                foreach (var (scriptName, path) in preScripts)
                {
                    var content = await File.ReadAllTextAsync(path);
                    foreach (var batch in SqlMigrationRunner.SanitizeAndSplitBatches(content, targetDb))
                    {
                        await using var cmd = new SqlCommand(batch, conn);
                        await cmd.ExecuteNonQueryAsync();
                    }

                    await using var recCmd = new SqlCommand("INSERT INTO app.SchemaVersions (ScriptName) VALUES (@name);", conn);
                    recCmd.Parameters.AddWithValue("@name", scriptName);
                    await recCmd.ExecuteNonQueryAsync();
                }

                var seedSql = @"
                    DECLARE @u UNIQUEIDENTIFIER = NEWID();
                    INSERT INTO app.Users (Id, Email, NormalizedEmail, UserName, NormalizedUserName, PasswordHash, Status)
                    VALUES (@u, 'wsdup@example.com', 'WSDUP@EXAMPLE.COM', 'wsdup', 'WSDUP', 'hash', 1);
                    INSERT INTO app.Couples (Id, RelationshipStartDate, Status) VALUES (@c, '2025-01-01', 1);
                    INSERT INTO app.CoupleMembers (Id, CoupleId, UserId, MemberRole, Status) VALUES (NEWID(), @c, @u, 1, 1);

                    INSERT INTO app.FoodItems (Id, CoupleId, Name, CreatedByUserId, IsActive, IsDeleted)
                    VALUES
                        (@tabId, @c, NCHAR(9) + N'Pho Bo' + NCHAR(9), @u, 1, 0),
                        (@uniId, @c, NCHAR(13) + NCHAR(10) + NCHAR(5760) + NCHAR(8239) + N'PHO BO' + NCHAR(12288), @u, 0, 0),
                        (@plainId, @c, N'pho bo', @u, 1, 0);";
                await using var seedCmd = new SqlCommand(seedSql, conn);
                seedCmd.Parameters.AddWithValue("@c", coupleId);
                seedCmd.Parameters.AddWithValue("@tabId", tabConflictId);
                seedCmd.Parameters.AddWithValue("@uniId", unicodeConflictId);
                seedCmd.Parameters.AddWithValue("@plainId", plainConflictId);
                await seedCmd.ExecuteNonQueryAsync();
            }

            // 1. TAB & Unicode whitespace conflict must fail preflight 51004 without mutating or deleting rows
            var dupEx = await Assert.ThrowsAsync<SqlException>(() =>
                runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath));
            Assert.Equal(51004, dupEx.Number);

            await using (var verifyConn = new SqlConnection(targetConnStr))
            {
                await verifyConn.OpenAsync();
                await using var tabCmd = new SqlCommand("SELECT Name FROM app.FoodItems WHERE Id = @id", verifyConn);
                tabCmd.Parameters.AddWithValue("@id", tabConflictId);
                Assert.Equal("\tPho Bo\t", (string)(await tabCmd.ExecuteScalarAsync())!);

                await using var uniCmd = new SqlCommand("SELECT Name FROM app.FoodItems WHERE Id = @id", verifyConn);
                uniCmd.Parameters.AddWithValue("@id", unicodeConflictId);
                Assert.Equal("\r\n\u1680\u202FPHO BO\u3000", (string)(await uniCmd.ExecuteScalarAsync())!);

                await using var countCmd = new SqlCommand("SELECT COUNT(1) FROM app.FoodItems WHERE CoupleId = @c AND IsDeleted = 0", verifyConn);
                countCmd.Parameters.AddWithValue("@c", coupleId);
                Assert.Equal(3, (int)(await countCmd.ExecuteScalarAsync())!);

                // Remove conflicting duplicates and seed a whitespace-only item (CR/LF + TAB + Unicode whitespace)
                await using var delDupCmd = new SqlCommand("DELETE FROM app.FoodItems WHERE Id IN (@id1, @id2);", verifyConn);
                delDupCmd.Parameters.AddWithValue("@id1", tabConflictId);
                delDupCmd.Parameters.AddWithValue("@id2", unicodeConflictId);
                await delDupCmd.ExecuteNonQueryAsync();

                await using var insertWsCmd = new SqlCommand(
                    @"DECLARE @owner UNIQUEIDENTIFIER = (SELECT TOP 1 CreatedByUserId FROM app.FoodItems WHERE CoupleId = @c);
                      INSERT INTO app.FoodItems (Id, CoupleId, Name, CreatedByUserId, IsActive, IsDeleted)
                      VALUES (@wsId, @c, NCHAR(9)+NCHAR(13)+NCHAR(10)+NCHAR(11)+NCHAR(12)+NCHAR(133)+NCHAR(160)+NCHAR(5760)+NCHAR(8195)+NCHAR(8232)+NCHAR(8233)+NCHAR(8239)+NCHAR(8287)+NCHAR(12288), @owner, 1, 0);",
                    verifyConn);
                insertWsCmd.Parameters.AddWithValue("@c", coupleId);
                insertWsCmd.Parameters.AddWithValue("@wsId", wsOnlyId);
                await insertWsCmd.ExecuteNonQueryAsync();
            }

            // 2. Whitespace-only legacy name must fail preflight 51005 without deleting or mutating rows
            var blankEx = await Assert.ThrowsAsync<SqlException>(() =>
                runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath));
            Assert.Equal(51005, blankEx.Number);

            await using (var verifyBlankConn = new SqlConnection(targetConnStr))
            {
                await verifyBlankConn.OpenAsync();
                await using var wsCheckCmd = new SqlCommand("SELECT DATALENGTH(Name) FROM app.FoodItems WHERE Id = @wsId", verifyBlankConn);
                wsCheckCmd.Parameters.AddWithValue("@wsId", wsOnlyId);
                Assert.Equal(28, (int)(await wsCheckCmd.ExecuteScalarAsync())!); // 14 UTF-16 chars * 2 bytes untouched
            }
        }
        finally
        {
            await runner.DropDatabaseAsync(masterConn, targetDb);
        }
    }

    [Fact]
    public async Task QA23_Script04_UpgradeFromStaleL2Definition_RebuildsNormalizedNameAndRemainsRawIdempotent()
    {
        _fixture.AssertAvailable();

        var masterConn = _fixture.MasterConnectionString;
        var targetDb = $"DatingWeb_Test_FoodL2Upgrade_{Guid.NewGuid():N}";
        var runner = new SqlMigrationRunner();

        try
        {
            await runner.InitializeFreshDatabaseAsync(masterConn, targetDb, _scriptsPath);
            var targetConnStr = new SqlConnectionStringBuilder(masterConn) { InitialCatalog = targetDb }.ConnectionString;

            var g04ScriptPath = Path.Combine(_scriptsPath, "migrations", "2026-11-20-04-g04-food-roulette.sql");
            var g04Batches = SqlMigrationRunner.SanitizeAndSplitBatches(await File.ReadAllTextAsync(g04ScriptPath), targetDb);

            var tabItemId = Guid.NewGuid();
            var plainConflictId = Guid.NewGuid();
            var spinId = Guid.NewGuid();

            await using (var conn = new SqlConnection(targetConnStr))
            {
                await conn.OpenAsync();

                // Simulate DB in L2 state: old NormalizedName definition lower(ltrim(rtrim([Name]))) + L2 UX_FoodItems_Couple_Name
                // where L2 allowed both N"\tPho Bo\t" and N"pho bo" in the same couple.
                var revertToL2Sql = @"
                    DROP INDEX UX_FoodItems_Couple_Name ON app.FoodItems;
                    ALTER TABLE app.FoodItems DROP COLUMN NormalizedName;
                    ALTER TABLE app.FoodItems ADD NormalizedName AS CONVERT(NVARCHAR(150), LOWER(LTRIM(RTRIM(Name)))) PERSISTED;
                    CREATE UNIQUE INDEX UX_FoodItems_Couple_Name ON app.FoodItems(CoupleId, NormalizedName) WHERE IsDeleted = 0;

                    DECLARE @u UNIQUEIDENTIFIER = NEWID();
                    DECLARE @c UNIQUEIDENTIFIER = NEWID();
                    INSERT INTO app.Users (Id, Email, NormalizedEmail, UserName, NormalizedUserName, PasswordHash, Status)
                    VALUES (@u, 'l2stale@example.com', 'L2STALE@EXAMPLE.COM', 'l2stale', 'L2STALE', 'hash', 1);
                    INSERT INTO app.Couples (Id, RelationshipStartDate, Status) VALUES (@c, '2025-01-01', 1);
                    INSERT INTO app.CoupleMembers (Id, CoupleId, UserId, MemberRole, Status) VALUES (NEWID(), @c, @u, 1, 1);

                    INSERT INTO app.FoodItems (Id, CoupleId, Name, CreatedByUserId, IsActive, IsDeleted)
                    VALUES
                        (@tabId, @c, NCHAR(9) + N'Pho Bo' + NCHAR(9), @u, 1, 0),
                        (@plainId, @c, N'pho bo', @u, 1, 0);

                    INSERT INTO app.FoodRouletteSpins (Id, CoupleId, SelectedFoodItemId, SelectedFoodItemNameSnapshot, SpunByUserId, ResultAt)
                    VALUES (@spinId, @c, @tabId, NCHAR(9) + N'Pho Bo' + NCHAR(9), @u, SYSUTCDATETIME());";
                await using (var setupCmd = new SqlCommand(revertToL2Sql, conn))
                {
                    setupCmd.Parameters.AddWithValue("@tabId", tabItemId);
                    setupCmd.Parameters.AddWithValue("@plainId", plainConflictId);
                    setupCmd.Parameters.AddWithValue("@spinId", spinId);
                    await setupCmd.ExecuteNonQueryAsync();
                }

                // 1. Running raw Script 04 against L2 DB with conflicting "\tPho Bo\t" & "pho bo" must fail preflight 51004 without mutating rows or dropping L2 index
                var preflightEx = await Assert.ThrowsAsync<SqlException>(async () =>
                {
                    foreach (var batch in g04Batches)
                    {
                        await using var cmd = new SqlCommand(batch, conn);
                        await cmd.ExecuteNonQueryAsync();
                    }
                });
                Assert.Equal(51004, preflightEx.Number);

                await using (var checkCmd = new SqlCommand("SELECT Name FROM app.FoodItems WHERE Id = @tabId", conn))
                {
                    checkCmd.Parameters.AddWithValue("@tabId", tabItemId);
                    Assert.Equal("\tPho Bo\t", (string)(await checkCmd.ExecuteScalarAsync())!);
                }

                // 2. Clean conflict row, leaving single "\tPho Bo\t" on stale L2 schema, then run raw Script 04 twice
                await using (var delCmd = new SqlCommand("DELETE FROM app.FoodItems WHERE Id = @plainId;", conn))
                {
                    delCmd.Parameters.AddWithValue("@plainId", plainConflictId);
                    await delCmd.ExecuteNonQueryAsync();
                }

                foreach (var run in new[] { 1, 2 })
                {
                    foreach (var batch in g04Batches)
                    {
                        await using var cmd = new SqlCommand(batch, conn);
                        await cmd.ExecuteNonQueryAsync();
                    }
                }

                // 3. Verify legacy "\tPho Bo\t" was trimmed, spin snapshot preserved, and NormalizedName upgraded to BIN2 TRIM persisted definition
                await using (var nameCmd = new SqlCommand("SELECT Name, NormalizedName FROM app.FoodItems WHERE Id = @tabId", conn))
                {
                    nameCmd.Parameters.AddWithValue("@tabId", tabItemId);
                    await using var r = await nameCmd.ExecuteReaderAsync();
                    Assert.True(await r.ReadAsync());
                    Assert.Equal("Pho Bo", r.GetString(0));
                    Assert.Equal("pho bo", r.GetString(1));
                }

                await using (var snapCmd = new SqlCommand("SELECT SelectedFoodItemNameSnapshot FROM app.FoodRouletteSpins WHERE Id = @spinId", conn))
                {
                    snapCmd.Parameters.AddWithValue("@spinId", spinId);
                    Assert.Equal("\tPho Bo\t", (string)(await snapCmd.ExecuteScalarAsync())!);
                }

                await using (var defCmd = new SqlCommand(
                    "SELECT is_persisted, definition FROM sys.computed_columns WHERE object_id = OBJECT_ID(N'app.FoodItems') AND name = N'NormalizedName'", conn))
                {
                    await using var r = await defCmd.ExecuteReaderAsync();
                    Assert.True(await r.ReadAsync());
                    Assert.True(r.GetBoolean(0));
                    var definition = r.GetString(1);
                    Assert.Contains("Latin1_General_100_BIN2", definition, StringComparison.Ordinal);
                    Assert.Contains("nchar((12288))", definition, StringComparison.OrdinalIgnoreCase);
                }

                await using (var idxCmd = new SqlCommand(
                    "SELECT is_unique, filter_definition FROM sys.indexes WHERE object_id = OBJECT_ID(N'app.FoodItems') AND name = N'UX_FoodItems_Couple_Name'", conn))
                {
                    await using var r = await idxCmd.ExecuteReaderAsync();
                    Assert.True(await r.ReadAsync());
                    Assert.True(r.GetBoolean(0));
                    Assert.Equal("([IsDeleted]=(0))", r.GetString(1));
                }
            }
        }
        finally
        {
            await runner.DropDatabaseAsync(masterConn, targetDb);
        }
    }

    [Fact]
    public async Task QA23_Script05_InvalidBudgetTimeRangeOrDuplicateCover_FailsPreflightWithoutMutatingData()
    {
        _fixture.AssertAvailable();

        var masterConn = _fixture.MasterConnectionString;
        var targetDb = $"DatingWeb_Test_DatePreflight_{Guid.NewGuid():N}";
        var runner = new SqlMigrationRunner();

        try
        {
            await using (var master = new SqlConnection(masterConn))
            {
                await master.OpenAsync();
                await using var createCmd = new SqlCommand($"CREATE DATABASE [{targetDb}];", master);
                await createCmd.ExecuteNonQueryAsync();
            }

            var targetConnStr = new SqlConnectionStringBuilder(masterConn) { InitialCatalog = targetDb }.ConnectionString;

            var preScripts = new[]
            {
                ("DB_DATINGWEB_V1.sql", Path.Combine(_scriptsPath, "DB_DATINGWEB_V1.sql")),
                ("2026-07-13-add-pending-registrations.sql", Path.Combine(_scriptsPath, "2026-07-13-add-pending-registrations.sql")),
                ("2026-07-15-add-couple-disconnection-requests.sql", Path.Combine(_scriptsPath, "2026-07-15-add-couple-disconnection-requests.sql")),
                ("migrations/2026-11-20-01-g01-core-idempotency-audit-settings.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-01-g01-core-idempotency-audit-settings.sql")),
                ("migrations/2026-11-20-02-g02-couple-lifecycle.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-02-g02-couple-lifecycle.sql")),
                ("migrations/2026-11-20-03-g03-files-memory.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-03-g03-files-memory.sql")),
                ("migrations/2026-11-20-04-g04-food-roulette.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-04-g04-food-roulette.sql"))
            };

            var userId = Guid.NewGuid();
            var coupleId = Guid.NewGuid();
            var plan1Id = Guid.NewGuid();
            var plan2Id = Guid.NewGuid();
            var coverFileId = Guid.NewGuid();
            var badActId = Guid.NewGuid();

            await using (var conn = new SqlConnection(targetConnStr))
            {
                await conn.OpenAsync();
                var initVersionSql = @"
                    IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'app') EXEC('CREATE SCHEMA app');
                    IF OBJECT_ID(N'app.SchemaVersions', N'U') IS NULL
                    BEGIN
                        CREATE TABLE app.SchemaVersions (
                            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SchemaVersions PRIMARY KEY,
                            ScriptName NVARCHAR(255) NOT NULL CONSTRAINT UQ_SchemaVersions_ScriptName UNIQUE,
                            AppliedAt DATETIME2 NOT NULL CONSTRAINT DF_SchemaVersions_AppliedAt DEFAULT SYSUTCDATETIME()
                        );
                    END;";
                await using (var initCmd = new SqlCommand(initVersionSql, conn))
                {
                    await initCmd.ExecuteNonQueryAsync();
                }

                foreach (var (scriptName, path) in preScripts)
                {
                    var content = await File.ReadAllTextAsync(path);
                    foreach (var batch in SqlMigrationRunner.SanitizeAndSplitBatches(content, targetDb))
                    {
                        await using var cmd = new SqlCommand(batch, conn);
                        await cmd.ExecuteNonQueryAsync();
                    }

                    await using var recCmd = new SqlCommand("INSERT INTO app.SchemaVersions (ScriptName) VALUES (@name);", conn);
                    recCmd.Parameters.AddWithValue("@name", scriptName);
                    await recCmd.ExecuteNonQueryAsync();
                }

                // Seed pre-existing BudgetAmount column in a separate command batch before referencing it in INSERT
                await using (var alterCmd = new SqlCommand(
                    "ALTER TABLE app.DatePlans ADD BudgetAmount DECIMAL(18,2) NULL, CurrencyCode NVARCHAR(3) NULL;",
                    conn))
                {
                    await alterCmd.ExecuteNonQueryAsync();
                }

                // Seed invalid unpaired budget + duplicate CoverFileId + invalid activity time range
                var seedSql = @"
                    INSERT INTO app.Users (Id, Email, NormalizedEmail, UserName, NormalizedUserName, PasswordHash, Status)
                    VALUES (@u, 'dp_pre@example.com', 'DP_PRE@EXAMPLE.COM', 'dp_pre', 'DP_PRE', 'hash', 1);
                    INSERT INTO app.Couples (Id, RelationshipStartDate, Status) VALUES (@c, '2025-01-01', 1);
                    INSERT INTO app.CoupleMembers (Id, CoupleId, UserId, MemberRole, Status) VALUES (NEWID(), @c, @u, 1, 1);

                    INSERT INTO app.Files (Id, OwnerUserId, OriginalFileName, StoredFileName, ContentType, FileSizeBytes, StorageProvider, StoragePath, Purpose)
                    VALUES (@cov, @u, 'cov.jpg', 'cov.jpg', 'image/jpeg', 123, 'Local', 'date-plan-covers/cov.jpg', 3);

                    INSERT INTO app.DatePlans (Id, CoupleId, Title, PlannedAt, BudgetAmount, CurrencyCode, CoverFileId, CreatedByUserId)
                    VALUES
                        (@p1, @c, 'Unpaired Budget Plan', SYSUTCDATETIME(), 100.00, NULL, @cov, @u),
                        (@p2, @c, 'Duplicate Cover Plan', SYSUTCDATETIME(), 200.00, N'VND', @cov, @u);

                    INSERT INTO app.DatePlanActivities (Id, DatePlanId, StartTime, EndTime, Title)
                    VALUES (@act, @p1, '22:00:00', '01:00:00', 'Overnight Activity');";
                await using var seedCmd = new SqlCommand(seedSql, conn);
                seedCmd.Parameters.AddWithValue("@u", userId);
                seedCmd.Parameters.AddWithValue("@c", coupleId);
                seedCmd.Parameters.AddWithValue("@cov", coverFileId);
                seedCmd.Parameters.AddWithValue("@p1", plan1Id);
                seedCmd.Parameters.AddWithValue("@p2", plan2Id);
                seedCmd.Parameters.AddWithValue("@act", badActId);
                await seedCmd.ExecuteNonQueryAsync();
            }

            // 1. Fails preflight 51006 on unpaired budget without deleting/mutating rows
            var exBudget = await Assert.ThrowsAsync<SqlException>(() => runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath));
            Assert.Equal(51006, exBudget.Number);

            await using (var verifyConn = new SqlConnection(targetConnStr))
            {
                await verifyConn.OpenAsync();
                await using var cntCmd = new SqlCommand("SELECT COUNT(1) FROM app.DatePlans", verifyConn);
                Assert.Equal(2, (int)(await cntCmd.ExecuteScalarAsync())!);

                // Fix unpaired budget, keep duplicate CoverFileId -> fails 51007 without deleting rows
                await using var fixBudgetCmd = new SqlCommand(
                    "UPDATE app.DatePlans SET CurrencyCode = N'VND' WHERE Id = @p1;", verifyConn);
                fixBudgetCmd.Parameters.AddWithValue("@p1", plan1Id);
                await fixBudgetCmd.ExecuteNonQueryAsync();
            }

            var exCover = await Assert.ThrowsAsync<SqlException>(() => runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath));
            Assert.Equal(51007, exCover.Number);

            await using (var verifyConn2 = new SqlConnection(targetConnStr))
            {
                await verifyConn2.OpenAsync();
                await using var cntCmd2 = new SqlCommand("SELECT COUNT(1) FROM app.DatePlans", verifyConn2);
                Assert.Equal(2, (int)(await cntCmd2.ExecuteScalarAsync())!);

                // Fix duplicate CoverFileId, keep overnight EndTime < StartTime -> fails 51008 without deleting activity
                await using var fixCoverCmd = new SqlCommand(
                    "UPDATE app.DatePlans SET CoverFileId = NULL WHERE Id = @p2;", verifyConn2);
                fixCoverCmd.Parameters.AddWithValue("@p2", plan2Id);
                await fixCoverCmd.ExecuteNonQueryAsync();
            }

            var exTime = await Assert.ThrowsAsync<SqlException>(() => runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath));
            Assert.Equal(51008, exTime.Number);

            await using (var verifyConn3 = new SqlConnection(targetConnStr))
            {
                await verifyConn3.OpenAsync();
                await using var actCntCmd = new SqlCommand("SELECT COUNT(1) FROM app.DatePlanActivities WHERE Id = @act", verifyConn3);
                actCntCmd.Parameters.AddWithValue("@act", badActId);
                Assert.Equal(1, (int)(await actCntCmd.ExecuteScalarAsync())!);

                // Fix activity time range -> migration completes cleanly
                await using var fixActCmd = new SqlCommand(
                    "UPDATE app.DatePlanActivities SET EndTime = '23:30:00' WHERE Id = @act;", verifyConn3);
                fixActCmd.Parameters.AddWithValue("@act", badActId);
                await fixActCmd.ExecuteNonQueryAsync();
            }

            await runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath);

            await using (var finalConn = new SqlConnection(targetConnStr))
            {
                await finalConn.OpenAsync();
                await using var verCmd = new SqlCommand("SELECT COUNT(1) FROM app.SchemaVersions", finalConn);
                Assert.Equal(15, (int)(await verCmd.ExecuteScalarAsync())!);
            }
        }
        finally
        {
            await runner.DropDatabaseAsync(masterConn, targetDb);
        }
    }

    [Fact]
    public async Task QA23_Script06_PreflightFailures_ReportDiscrepancyWithoutMutatingLegacyData()
    {
        _fixture.AssertAvailable();

        var masterConn = _fixture.MasterConnectionString;
        var targetDb = $"DatingWeb_Test_PiggyPreflight_{Guid.NewGuid():N}";
        var runner = new SqlMigrationRunner();

        try
        {
            await using (var master = new SqlConnection(masterConn))
            {
                await master.OpenAsync();
                await using var createCmd = new SqlCommand($"CREATE DATABASE [{targetDb}];", master);
                await createCmd.ExecuteNonQueryAsync();
            }

            var targetConnStr = new SqlConnectionStringBuilder(masterConn) { InitialCatalog = targetDb }.ConnectionString;

            var preScripts = new[]
            {
                ("DB_DATINGWEB_V1.sql", Path.Combine(_scriptsPath, "DB_DATINGWEB_V1.sql")),
                ("2026-07-13-add-pending-registrations.sql", Path.Combine(_scriptsPath, "2026-07-13-add-pending-registrations.sql")),
                ("2026-07-15-add-couple-disconnection-requests.sql", Path.Combine(_scriptsPath, "2026-07-15-add-couple-disconnection-requests.sql")),
                ("migrations/2026-11-20-01-g01-core-idempotency-audit-settings.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-01-g01-core-idempotency-audit-settings.sql")),
                ("migrations/2026-11-20-02-g02-couple-lifecycle.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-02-g02-couple-lifecycle.sql")),
                ("migrations/2026-11-20-03-g03-files-memory.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-03-g03-files-memory.sql")),
                ("migrations/2026-11-20-04-g04-food-roulette.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-04-g04-food-roulette.sql")),
                ("migrations/2026-11-20-05-g05-date-planner.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-05-g05-date-planner.sql"))
            };

            var userId = Guid.NewGuid();
            var coupleId = Guid.NewGuid();
            var goalId = Guid.NewGuid();
            var txContribId = Guid.NewGuid();
            var txAdjId = Guid.NewGuid();

            await using (var conn = new SqlConnection(targetConnStr))
            {
                await conn.OpenAsync();
                var initVersionSql = @"
                    IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'app') EXEC('CREATE SCHEMA app');
                    IF OBJECT_ID(N'app.SchemaVersions', N'U') IS NULL
                    BEGIN
                        CREATE TABLE app.SchemaVersions (
                            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SchemaVersions PRIMARY KEY,
                            ScriptName NVARCHAR(255) NOT NULL CONSTRAINT UQ_SchemaVersions_ScriptName UNIQUE,
                            AppliedAt DATETIME2 NOT NULL CONSTRAINT DF_SchemaVersions_AppliedAt DEFAULT SYSUTCDATETIME()
                        );
                    END;";
                await using (var initCmd = new SqlCommand(initVersionSql, conn))
                {
                    await initCmd.ExecuteNonQueryAsync();
                }

                foreach (var (scriptName, path) in preScripts)
                {
                    var content = await File.ReadAllTextAsync(path);
                    foreach (var batch in SqlMigrationRunner.SanitizeAndSplitBatches(content, targetDb))
                    {
                        await using var cmd = new SqlCommand(batch, conn);
                        await cmd.ExecuteNonQueryAsync();
                    }

                    await using var recCmd = new SqlCommand("INSERT INTO app.SchemaVersions (ScriptName) VALUES (@name);", conn);
                    recCmd.Parameters.AddWithValue("@name", scriptName);
                    await recCmd.ExecuteNonQueryAsync();
                }

                // Seed legacy goal with negative CurrentAmount, invalid CurrencyCode, negative Tx amount, legacy Adjustment without direction
                var seedSql = @"
                    INSERT INTO app.Users (Id, Email, NormalizedEmail, UserName, NormalizedUserName, PasswordHash, Status)
                    VALUES (@u, 'piggy_pre@example.com', 'PIGGY_PRE@EXAMPLE.COM', 'piggy_pre', 'PIGGY_PRE', 'hash', 1);
                    INSERT INTO app.Couples (Id, RelationshipStartDate, Status) VALUES (@c, '2025-01-01', 1);
                    INSERT INTO app.CoupleMembers (Id, CoupleId, UserId, MemberRole, Status) VALUES (NEWID(), @c, @u, 1, 1);

                    INSERT INTO app.PiggyBankGoals (Id, CoupleId, Name, TargetAmount, CurrentAmount, CurrencyCode, Status, CreatedByUserId)
                    VALUES (@g, @c, 'Broken Legacy Goal', 1000.00, -50.00, 'vnd', 1, @u);

                    INSERT INTO app.PiggyBankTransactions (Id, GoalId, UserId, Amount, Type, Note)
                    VALUES
                        (@tx1, @g, @u, -10.00, 1, 'Negative legacy tx'),
                        (@tx2, @g, @u, 100.00, 3, 'Legacy adjustment without direction');";
                await using var seedCmd = new SqlCommand(seedSql, conn);
                seedCmd.Parameters.AddWithValue("@u", userId);
                seedCmd.Parameters.AddWithValue("@c", coupleId);
                seedCmd.Parameters.AddWithValue("@g", goalId);
                seedCmd.Parameters.AddWithValue("@tx1", txContribId);
                seedCmd.Parameters.AddWithValue("@tx2", txAdjId);
                await seedCmd.ExecuteNonQueryAsync();
            }

            // 1. Fails preflight 51009 on invalid Goal without auto-fixing CurrentAmount or CurrencyCode
            var exGoal = await Assert.ThrowsAsync<SqlException>(() => runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath));
            Assert.Equal(51009, exGoal.Number);

            await using (var conn1 = new SqlConnection(targetConnStr))
            {
                await conn1.OpenAsync();
                await using var checkGoalCmd = new SqlCommand("SELECT CurrentAmount, CurrencyCode FROM app.PiggyBankGoals WHERE Id = @g", conn1);
                checkGoalCmd.Parameters.AddWithValue("@g", goalId);
                await using (var r = await checkGoalCmd.ExecuteReaderAsync())
                {
                    Assert.True(await r.ReadAsync());
                    Assert.Equal(-50.00m, r.GetDecimal(0));
                    Assert.Equal("vnd", r.GetString(1));
                }

                // Fix goal bounds/currency, intentionally leave CurrentAmount = 500.00 (drifted from ledger!)
                await using var fixGoalCmd = new SqlCommand(
                    "UPDATE app.PiggyBankGoals SET CurrentAmount = 500.00, CurrencyCode = 'VND' WHERE Id = @g;", conn1);
                fixGoalCmd.Parameters.AddWithValue("@g", goalId);
                await fixGoalCmd.ExecuteNonQueryAsync();
            }

            // 2. Fails preflight 51010 on non-positive Transaction Amount without mutating data
            var exAmount = await Assert.ThrowsAsync<SqlException>(() => runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath));
            Assert.Equal(51010, exAmount.Number);

            await using (var conn2 = new SqlConnection(targetConnStr))
            {
                await conn2.OpenAsync();
                await using var checkTxCmd = new SqlCommand("SELECT Amount FROM app.PiggyBankTransactions WHERE Id = @tx1", conn2);
                checkTxCmd.Parameters.AddWithValue("@tx1", txContribId);
                Assert.Equal(-10.00m, (decimal)(await checkTxCmd.ExecuteScalarAsync())!);

                await using var fixAmtCmd = new SqlCommand(
                    "UPDATE app.PiggyBankTransactions SET Amount = 200.00 WHERE Id = @tx1;", conn2);
                fixAmtCmd.Parameters.AddWithValue("@tx1", txContribId);
                await fixAmtCmd.ExecuteNonQueryAsync();
            }

            // 3. Fails preflight 51011 on legacy Adjustment without AdjustmentDirection (never auto-guesses!)
            var exAdj = await Assert.ThrowsAsync<SqlException>(() => runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath));
            Assert.Equal(51011, exAdj.Number);

            await using (var conn3 = new SqlConnection(targetConnStr))
            {
                await conn3.OpenAsync();
                await using var checkAdjCmd = new SqlCommand("SELECT AdjustmentDirection FROM app.PiggyBankTransactions WHERE Id = @tx2", conn3);
                checkAdjCmd.Parameters.AddWithValue("@tx2", txAdjId);
                Assert.True(await checkAdjCmd.ExecuteScalarAsync() is DBNull);

                // Manually review and assign AdjustmentDirection = 1 (+100.00), so ledger sum = 200 + 100 = 300.00 vs Goal.CurrentAmount = 500.00
                await using var fixAdjCmd = new SqlCommand(
                    "UPDATE app.PiggyBankTransactions SET AdjustmentDirection = 1 WHERE Id = @tx2;", conn3);
                fixAdjCmd.Parameters.AddWithValue("@tx2", txAdjId);
                await fixAdjCmd.ExecuteNonQueryAsync();
            }

            // 4. Fails preflight 51012 on ledger reconciliation drift (500.00 != 300.00) WITHOUT auto-correcting CurrentAmount!
            var exReconcile = await Assert.ThrowsAsync<SqlException>(() => runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath));
            Assert.Equal(51012, exReconcile.Number);

            await using (var conn4 = new SqlConnection(targetConnStr))
            {
                await conn4.OpenAsync();
                await using var checkDriftCmd = new SqlCommand("SELECT CurrentAmount FROM app.PiggyBankGoals WHERE Id = @g", conn4);
                checkDriftCmd.Parameters.AddWithValue("@g", goalId);
                Assert.Equal(500.00m, (decimal)(await checkDriftCmd.ExecuteScalarAsync())!); // Untouched!

                // Manual review resolves drift to reconciled sum 300.00
                await using var fixBalCmd = new SqlCommand(
                    "UPDATE app.PiggyBankGoals SET CurrentAmount = 300.00 WHERE Id = @g;", conn4);
                fixBalCmd.Parameters.AddWithValue("@g", goalId);
                await fixBalCmd.ExecuteNonQueryAsync();
            }

            // 5. Re-running migration after manual review now succeeds cleanly!
            await runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath);

            await using (var finalConn = new SqlConnection(targetConnStr))
            {
                await finalConn.OpenAsync();
                await using var verCmd = new SqlCommand("SELECT COUNT(1) FROM app.SchemaVersions", finalConn);
                Assert.Equal(15, (int)(await verCmd.ExecuteScalarAsync())!);
            }
        }
        finally
        {
            await runner.DropDatabaseAsync(masterConn, targetDb);
        }
    }

    [Fact]
    public async Task QA23_Migration12_UpgradeFromM11WithDuplicateOpenReportsAndTokenHashes_DeduplicatesAndCreatesUniqueIndexes()
    {
        _fixture.AssertAvailable();

        var masterConn = _fixture.MasterConnectionString;
        var targetDb = $"DatingWeb_Test_M12Dedup_{Guid.NewGuid():N}";
        var runner = new SqlMigrationRunner();

        try
        {
            await using (var master = new SqlConnection(masterConn))
            {
                await master.OpenAsync();
                await using var createCmd = new SqlCommand($"CREATE DATABASE [{targetDb}];", master);
                await createCmd.ExecuteNonQueryAsync();
            }

            var targetConnStr = new SqlConnectionStringBuilder(masterConn) { InitialCatalog = targetDb }.ConnectionString;

            var preM12Scripts = new[]
            {
                ("DB_DATINGWEB_V1.sql", Path.Combine(_scriptsPath, "DB_DATINGWEB_V1.sql")),
                ("2026-07-13-add-pending-registrations.sql", Path.Combine(_scriptsPath, "2026-07-13-add-pending-registrations.sql")),
                ("2026-07-15-add-couple-disconnection-requests.sql", Path.Combine(_scriptsPath, "2026-07-15-add-couple-disconnection-requests.sql")),
                ("migrations/2026-11-20-01-g01-core-idempotency-audit-settings.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-01-g01-core-idempotency-audit-settings.sql")),
                ("migrations/2026-11-20-02-g02-couple-lifecycle.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-02-g02-couple-lifecycle.sql")),
                ("migrations/2026-11-20-03-g03-files-memory.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-03-g03-files-memory.sql")),
                ("migrations/2026-11-20-04-g04-food-roulette.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-04-g04-food-roulette.sql")),
                ("migrations/2026-11-20-05-g05-date-planner.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-05-g05-date-planner.sql")),
                ("migrations/2026-11-20-06-g06-piggy-bank.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-20-06-g06-piggy-bank.sql")),
                ("migrations/2026-11-29-07-g09-hero-sync-and-dateplan-locations.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-29-07-g09-hero-sync-and-dateplan-locations.sql")),
                ("migrations/2026-11-29-08-g10-piggy-dateplan-sync.sql", Path.Combine(_scriptsPath, "migrations", "2026-11-29-08-g10-piggy-dateplan-sync.sql")),
                ("migrations/2026-12-05-09-security-stamp-invitation-message-dateplan-cancelled.sql", Path.Combine(_scriptsPath, "migrations", "2026-12-05-09-security-stamp-invitation-message-dateplan-cancelled.sql")),
                ("migrations/2026-12-06-10-phase3-manager-admin-ops.sql", Path.Combine(_scriptsPath, "migrations", "2026-12-06-10-phase3-manager-admin-ops.sql")),
                ("migrations/2026-12-07-11-password-reset-tokens.sql", Path.Combine(_scriptsPath, "migrations", "2026-12-07-11-password-reset-tokens.sql"))
            };

            var reporterId = Guid.NewGuid();
            var targetId = Guid.NewGuid();
            var pendingReportId = Guid.NewGuid();
            var reviewingReportId = Guid.NewGuid();
            var duplicateTokenHash = "dup_sha256_hash_value_001";

            await using (var conn = new SqlConnection(targetConnStr))
            {
                await conn.OpenAsync();
                var initVersionSql = @"
                    IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'app') EXEC('CREATE SCHEMA app');
                    IF OBJECT_ID(N'app.SchemaVersions', N'U') IS NULL
                    BEGIN
                        CREATE TABLE app.SchemaVersions (
                            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SchemaVersions PRIMARY KEY,
                            ScriptName NVARCHAR(255) NOT NULL CONSTRAINT UQ_SchemaVersions_ScriptName UNIQUE,
                            AppliedAt DATETIME2 NOT NULL CONSTRAINT DF_SchemaVersions_AppliedAt DEFAULT SYSUTCDATETIME()
                        );
                    END;";
                await using (var initCmd = new SqlCommand(initVersionSql, conn))
                {
                    await initCmd.ExecuteNonQueryAsync();
                }

                foreach (var (scriptName, path) in preM12Scripts)
                {
                    var content = await File.ReadAllTextAsync(path);
                    foreach (var batch in SqlMigrationRunner.SanitizeAndSplitBatches(content, targetDb))
                    {
                        await using var cmd = new SqlCommand(batch, conn);
                        await cmd.ExecuteNonQueryAsync();
                    }

                    await using var recCmd = new SqlCommand("INSERT INTO app.SchemaVersions (ScriptName) VALUES (@name);", conn);
                    recCmd.Parameters.AddWithValue("@name", scriptName);
                    await recCmd.ExecuteNonQueryAsync();
                }

                var seedSql = @"
                    INSERT INTO app.Users (Id, Email, NormalizedEmail, UserName, NormalizedUserName, PasswordHash, Status)
                    VALUES (@u, 'm12_dup@example.com', 'M12_DUP@EXAMPLE.COM', 'm12_dup', 'M12_DUP', 'hash', 1);

                    INSERT INTO app.Reports (Id, ReporterUserId, TargetType, TargetId, ReasonCode, Status, CreatedAt)
                    VALUES
                        (@rPending, @u, 3, @target, N'SPAM', 1, '2026-12-01T10:00:00'),
                        (@rReviewing, @u, 3, @target, N'SPAM', 2, '2026-12-02T10:00:00');

                    INSERT INTO app.RefreshTokens (Id, UserId, TokenHash, ExpiresAt, RevokedAt, CreatedAt)
                    VALUES
                        (NEWID(), @u, @hash, '2027-02-01T00:00:00', NULL, '2026-12-02T10:00:00'),
                        (NEWID(), @u, @hash, '2027-02-01T00:00:00', '2026-12-01T12:00:00', '2026-12-01T10:00:00');";
                await using var seedCmd = new SqlCommand(seedSql, conn);
                seedCmd.Parameters.AddWithValue("@u", reporterId);
                seedCmd.Parameters.AddWithValue("@target", targetId);
                seedCmd.Parameters.AddWithValue("@rPending", pendingReportId);
                seedCmd.Parameters.AddWithValue("@rReviewing", reviewingReportId);
                seedCmd.Parameters.AddWithValue("@hash", duplicateTokenHash);
                await seedCmd.ExecuteNonQueryAsync();
            }

            // Apply Migration 12
            await runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath);

            await using (var verifyConn = new SqlConnection(targetConnStr))
            {
                await verifyConn.OpenAsync();

                await using var openCmd = new SqlCommand(
                    "SELECT COUNT(1) FROM app.Reports WHERE ReporterUserId = @u AND TargetType = 3 AND TargetId = @target AND Status IN (1, 2)",
                    verifyConn);
                openCmd.Parameters.AddWithValue("@u", reporterId);
                openCmd.Parameters.AddWithValue("@target", targetId);
                Assert.Equal(1, (int)(await openCmd.ExecuteScalarAsync())!);

                await using var keptCmd = new SqlCommand("SELECT Status FROM app.Reports WHERE Id = @id", verifyConn);
                keptCmd.Parameters.AddWithValue("@id", reviewingReportId);
                Assert.Equal((byte)2, (byte)(await keptCmd.ExecuteScalarAsync())!);

                await using var closedCmd = new SqlCommand("SELECT Status, ResolutionNote, ResolvedAt FROM app.Reports WHERE Id = @id", verifyConn);
                closedCmd.Parameters.AddWithValue("@id", pendingReportId);
                await using (var r = await closedCmd.ExecuteReaderAsync())
                {
                    Assert.True(await r.ReadAsync());
                    Assert.Equal((byte)4, r.GetByte(0));
                    Assert.False(r.IsDBNull(1));
                    Assert.False(string.IsNullOrWhiteSpace(r.GetString(1)));
                    Assert.False(r.IsDBNull(2));
                }

                await using var tokenCmd = new SqlCommand("SELECT COUNT(1) FROM app.RefreshTokens WHERE TokenHash = @hash", verifyConn);
                tokenCmd.Parameters.AddWithValue("@hash", duplicateTokenHash);
                Assert.Equal(1, (int)(await tokenCmd.ExecuteScalarAsync())!);

                await using var idxRepCmd = new SqlCommand("SELECT COUNT(1) FROM sys.indexes WHERE name = N'UX_Reports_OpenTargetPerReporter' AND object_id = OBJECT_ID(N'app.Reports')", verifyConn);
                Assert.Equal(1, (int)(await idxRepCmd.ExecuteScalarAsync())!);

                await using var idxRtCmd = new SqlCommand("SELECT COUNT(1) FROM sys.indexes WHERE name = N'UX_RefreshTokens_TokenHash' AND object_id = OBJECT_ID(N'app.RefreshTokens')", verifyConn);
                Assert.Equal(1, (int)(await idxRtCmd.ExecuteScalarAsync())!);
            }
        }
        finally
        {
            await runner.DropDatabaseAsync(masterConn, targetDb);
        }
    }
}
