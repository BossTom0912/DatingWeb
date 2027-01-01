using DatingWeb.Infrastructure.Persistence;
using Xunit;

namespace DatingWeb.UnitTests;

public class SqlMigrationRunnerTests
{
    [Theory]
    [InlineData("DatingWeb_Test_Run1")]
    [InlineData("DatingWeb_Test_20261124_abc")]
    [InlineData("DatingWebTest_Integration")]
    public void ValidateTargetDatabaseName_AllowlistedName_Passes(string validName)
    {
        // Should not throw
        SqlMigrationRunner.ValidateTargetDatabaseName(validName);
    }

    [Theory]
    [InlineData("DatingWebDb")]
    [InlineData("datingwebdb")]
    [InlineData("ProductionDatabase")]
    [InlineData("UserDb")]
    [InlineData("Random_Test_Db")]
    public void ValidateTargetDatabaseName_NonAllowlistedOrProduction_ThrowsInvalidOperationException(string invalidName)
    {
        Assert.Throws<InvalidOperationException>(() =>
            SqlMigrationRunner.ValidateTargetDatabaseName(invalidName));
    }

    [Fact]
    public void SanitizeAndSplitBatches_StripsUseAndCreateDatabase()
    {
        var rawScript = @"
IF DB_ID(N'DatingWebDb') IS NULL
    CREATE DATABASE DatingWebDb;
GO

USE DatingWebDb;
GO

SET ANSI_NULLS ON;
GO

CREATE TABLE app.Sample (Id INT);
GO
";

        var batches = SqlMigrationRunner.SanitizeAndSplitBatches(rawScript, "DatingWeb_Test_Run1");

        Assert.Equal(2, batches.Count);
        Assert.DoesNotContain(batches, b => b.Contains("CREATE DATABASE DatingWebDb", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(batches, b => b.Contains("USE DatingWebDb", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("SET ANSI_NULLS ON;", batches[0]);
        Assert.Contains("CREATE TABLE app.Sample (Id INT);", batches[1]);
    }

    [Fact]
    public void PreflightScripts_MissingDirectory_ThrowsDirectoryNotFoundException()
    {
        var nonExistentPath = Path.Combine(Path.GetTempPath(), $"scripts_dir_{Guid.NewGuid():N}");
        Assert.Throws<DirectoryNotFoundException>(() =>
            SqlMigrationRunner.PreflightScripts(nonExistentPath, isFreshInit: true));
    }

    [Fact]
    public void PreflightScripts_FreshInit_MissingBaseline_ThrowsFileNotFoundException()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"scripts_dir_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var ex = Assert.Throws<FileNotFoundException>(() =>
                SqlMigrationRunner.PreflightScripts(tempDir, isFreshInit: true));
            Assert.Contains("DB_DATINGWEB_V1.sql", ex.Message);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void PreflightScripts_MissingMandatoryPatch_ThrowsFileNotFoundException()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"scripts_dir_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // Create baseline but omit mandatory patches
            File.WriteAllText(Path.Combine(tempDir, "DB_DATINGWEB_V1.sql"), "-- baseline");

            var ex = Assert.Throws<FileNotFoundException>(() =>
                SqlMigrationRunner.PreflightScripts(tempDir, isFreshInit: true));
            Assert.Contains("2026-07-13-add-pending-registrations.sql", ex.Message);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void PreflightScripts_AllMandatoryFilesPresent_Passes()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"scripts_dir_{Guid.NewGuid():N}");
        var migrationsDir = Path.Combine(tempDir, "migrations");
        Directory.CreateDirectory(migrationsDir);

        try
        {
            File.WriteAllText(Path.Combine(tempDir, "DB_DATINGWEB_V1.sql"), "-- baseline");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-13-add-pending-registrations.sql"), "-- patch1");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-15-add-couple-disconnection-requests.sql"), "-- patch2");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-01-g01-core-idempotency-audit-settings.sql"), "-- patch3");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-02-g02-couple-lifecycle.sql"), "-- patch4");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-03-g03-files-memory.sql"), "-- patch5");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-04-g04-food-roulette.sql"), "-- patch6");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-05-g05-date-planner.sql"), "-- patch7");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-06-g06-piggy-bank.sql"), "-- patch8");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-29-07-g09-hero-sync-and-dateplan-locations.sql"), "-- patch9");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-29-08-g10-piggy-dateplan-sync.sql"), "-- patch10");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-12-05-09-security-stamp-invitation-message-dateplan-cancelled.sql"), "-- patch11");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-12-06-10-phase3-manager-admin-ops.sql"), "-- patch12");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-12-07-11-password-reset-tokens.sql"), "-- patch13");
            File.WriteAllText(Path.Combine(migrationsDir, "2027-01-01-12-refresh-token-hash-index-and-report-guard.sql"), "-- patch14");

            // Should pass without throwing
            SqlMigrationRunner.PreflightScripts(tempDir, isFreshInit: true);
            SqlMigrationRunner.PreflightScripts(tempDir, isFreshInit: false);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void PreflightScripts_MissingG03Patch_ThrowsFileNotFoundException()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"scripts_dir_{Guid.NewGuid():N}");
        var migrationsDir = Path.Combine(tempDir, "migrations");
        Directory.CreateDirectory(migrationsDir);

        try
        {
            File.WriteAllText(Path.Combine(tempDir, "DB_DATINGWEB_V1.sql"), "-- baseline");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-13-add-pending-registrations.sql"), "-- patch1");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-15-add-couple-disconnection-requests.sql"), "-- patch2");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-01-g01-core-idempotency-audit-settings.sql"), "-- patch3");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-02-g02-couple-lifecycle.sql"), "-- patch4");

            var ex = Assert.Throws<FileNotFoundException>(() =>
                SqlMigrationRunner.PreflightScripts(tempDir, isFreshInit: false));
            Assert.Contains("2026-11-20-03-g03-files-memory.sql", ex.Message);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void PreflightScripts_MissingG04Patch_ThrowsFileNotFoundException()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"scripts_dir_{Guid.NewGuid():N}");
        var migrationsDir = Path.Combine(tempDir, "migrations");
        Directory.CreateDirectory(migrationsDir);

        try
        {
            File.WriteAllText(Path.Combine(tempDir, "DB_DATINGWEB_V1.sql"), "-- baseline");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-13-add-pending-registrations.sql"), "-- patch1");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-15-add-couple-disconnection-requests.sql"), "-- patch2");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-01-g01-core-idempotency-audit-settings.sql"), "-- patch3");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-02-g02-couple-lifecycle.sql"), "-- patch4");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-03-g03-files-memory.sql"), "-- patch5");

            var ex = Assert.Throws<FileNotFoundException>(() =>
                SqlMigrationRunner.PreflightScripts(tempDir, isFreshInit: false));
            Assert.Contains("2026-11-20-04-g04-food-roulette.sql", ex.Message);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void PreflightScripts_MissingG05Patch_ThrowsFileNotFoundException()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"scripts_dir_{Guid.NewGuid():N}");
        var migrationsDir = Path.Combine(tempDir, "migrations");
        Directory.CreateDirectory(migrationsDir);

        try
        {
            File.WriteAllText(Path.Combine(tempDir, "DB_DATINGWEB_V1.sql"), "-- baseline");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-13-add-pending-registrations.sql"), "-- patch1");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-15-add-couple-disconnection-requests.sql"), "-- patch2");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-01-g01-core-idempotency-audit-settings.sql"), "-- patch3");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-02-g02-couple-lifecycle.sql"), "-- patch4");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-03-g03-files-memory.sql"), "-- patch5");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-04-g04-food-roulette.sql"), "-- patch6");

            var ex = Assert.Throws<FileNotFoundException>(() =>
                SqlMigrationRunner.PreflightScripts(tempDir, isFreshInit: false));
            Assert.Contains("2026-11-20-05-g05-date-planner.sql", ex.Message);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void PreflightScripts_MissingG06Patch_ThrowsFileNotFoundException()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"scripts_dir_{Guid.NewGuid():N}");
        var migrationsDir = Path.Combine(tempDir, "migrations");
        Directory.CreateDirectory(migrationsDir);

        try
        {
            File.WriteAllText(Path.Combine(tempDir, "DB_DATINGWEB_V1.sql"), "-- baseline");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-13-add-pending-registrations.sql"), "-- patch1");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-15-add-couple-disconnection-requests.sql"), "-- patch2");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-01-g01-core-idempotency-audit-settings.sql"), "-- patch3");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-02-g02-couple-lifecycle.sql"), "-- patch4");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-03-g03-files-memory.sql"), "-- patch5");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-04-g04-food-roulette.sql"), "-- patch6");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-05-g05-date-planner.sql"), "-- patch7");

            var ex = Assert.Throws<FileNotFoundException>(() =>
                SqlMigrationRunner.PreflightScripts(tempDir, isFreshInit: false));
            Assert.Contains("2026-11-20-06-g06-piggy-bank.sql", ex.Message);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void PreflightScripts_MissingG10Patch_ThrowsFileNotFoundException()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"scripts_dir_{Guid.NewGuid():N}");
        var migrationsDir = Path.Combine(tempDir, "migrations");
        Directory.CreateDirectory(migrationsDir);

        try
        {
            File.WriteAllText(Path.Combine(tempDir, "DB_DATINGWEB_V1.sql"), "-- baseline");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-13-add-pending-registrations.sql"), "-- patch1");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-15-add-couple-disconnection-requests.sql"), "-- patch2");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-01-g01-core-idempotency-audit-settings.sql"), "-- patch3");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-02-g02-couple-lifecycle.sql"), "-- patch4");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-03-g03-files-memory.sql"), "-- patch5");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-04-g04-food-roulette.sql"), "-- patch6");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-05-g05-date-planner.sql"), "-- patch7");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-06-g06-piggy-bank.sql"), "-- patch8");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-29-07-g09-hero-sync-and-dateplan-locations.sql"), "-- patch9");

            var ex = Assert.Throws<FileNotFoundException>(() =>
                SqlMigrationRunner.PreflightScripts(tempDir, isFreshInit: false));
            Assert.Contains("2026-11-29-08-g10-piggy-dateplan-sync.sql", ex.Message);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void PreflightScripts_MissingPatch09_ThrowsFileNotFoundException()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"scripts_dir_{Guid.NewGuid():N}");
        var migrationsDir = Path.Combine(tempDir, "migrations");
        Directory.CreateDirectory(migrationsDir);

        try
        {
            File.WriteAllText(Path.Combine(tempDir, "DB_DATINGWEB_V1.sql"), "-- baseline");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-13-add-pending-registrations.sql"), "-- patch1");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-15-add-couple-disconnection-requests.sql"), "-- patch2");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-01-g01-core-idempotency-audit-settings.sql"), "-- patch3");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-02-g02-couple-lifecycle.sql"), "-- patch4");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-03-g03-files-memory.sql"), "-- patch5");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-04-g04-food-roulette.sql"), "-- patch6");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-05-g05-date-planner.sql"), "-- patch7");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-06-g06-piggy-bank.sql"), "-- patch8");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-29-07-g09-hero-sync-and-dateplan-locations.sql"), "-- patch9");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-29-08-g10-piggy-dateplan-sync.sql"), "-- patch10");

            var ex = Assert.Throws<FileNotFoundException>(() =>
                SqlMigrationRunner.PreflightScripts(tempDir, isFreshInit: false));
            Assert.Contains("2026-12-05-09-security-stamp-invitation-message-dateplan-cancelled.sql", ex.Message);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void PreflightScripts_MissingPatch10_ThrowsFileNotFoundException()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"scripts_dir_{Guid.NewGuid():N}");
        var migrationsDir = Path.Combine(tempDir, "migrations");
        Directory.CreateDirectory(migrationsDir);

        try
        {
            File.WriteAllText(Path.Combine(tempDir, "DB_DATINGWEB_V1.sql"), "-- baseline");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-13-add-pending-registrations.sql"), "-- patch1");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-15-add-couple-disconnection-requests.sql"), "-- patch2");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-01-g01-core-idempotency-audit-settings.sql"), "-- patch3");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-02-g02-couple-lifecycle.sql"), "-- patch4");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-03-g03-files-memory.sql"), "-- patch5");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-04-g04-food-roulette.sql"), "-- patch6");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-05-g05-date-planner.sql"), "-- patch7");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-06-g06-piggy-bank.sql"), "-- patch8");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-29-07-g09-hero-sync-and-dateplan-locations.sql"), "-- patch9");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-29-08-g10-piggy-dateplan-sync.sql"), "-- patch10");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-12-05-09-security-stamp-invitation-message-dateplan-cancelled.sql"), "-- patch11");

            var ex = Assert.Throws<FileNotFoundException>(() =>
                SqlMigrationRunner.PreflightScripts(tempDir, isFreshInit: false));
            Assert.Contains("2026-12-06-10-phase3-manager-admin-ops.sql", ex.Message);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void PreflightScripts_MissingPatch11_ThrowsFileNotFoundException()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"scripts_dir_{Guid.NewGuid():N}");
        var migrationsDir = Path.Combine(tempDir, "migrations");
        Directory.CreateDirectory(migrationsDir);

        try
        {
            File.WriteAllText(Path.Combine(tempDir, "DB_DATINGWEB_V1.sql"), "-- baseline");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-13-add-pending-registrations.sql"), "-- patch1");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-15-add-couple-disconnection-requests.sql"), "-- patch2");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-01-g01-core-idempotency-audit-settings.sql"), "-- patch3");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-02-g02-couple-lifecycle.sql"), "-- patch4");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-03-g03-files-memory.sql"), "-- patch5");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-04-g04-food-roulette.sql"), "-- patch6");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-05-g05-date-planner.sql"), "-- patch7");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-06-g06-piggy-bank.sql"), "-- patch8");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-29-07-g09-hero-sync-and-dateplan-locations.sql"), "-- patch9");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-29-08-g10-piggy-dateplan-sync.sql"), "-- patch10");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-12-05-09-security-stamp-invitation-message-dateplan-cancelled.sql"), "-- patch11");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-12-06-10-phase3-manager-admin-ops.sql"), "-- patch12");

            var ex = Assert.Throws<FileNotFoundException>(() =>
                SqlMigrationRunner.PreflightScripts(tempDir, isFreshInit: false));
            Assert.Contains("2026-12-07-11-password-reset-tokens.sql", ex.Message);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void PreflightScripts_MissingPatch12_ThrowsFileNotFoundException()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"scripts_dir_{Guid.NewGuid():N}");
        var migrationsDir = Path.Combine(tempDir, "migrations");
        Directory.CreateDirectory(migrationsDir);

        try
        {
            File.WriteAllText(Path.Combine(tempDir, "DB_DATINGWEB_V1.sql"), "-- baseline");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-13-add-pending-registrations.sql"), "-- patch1");
            File.WriteAllText(Path.Combine(tempDir, "2026-07-15-add-couple-disconnection-requests.sql"), "-- patch2");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-01-g01-core-idempotency-audit-settings.sql"), "-- patch3");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-02-g02-couple-lifecycle.sql"), "-- patch4");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-03-g03-files-memory.sql"), "-- patch5");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-04-g04-food-roulette.sql"), "-- patch6");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-05-g05-date-planner.sql"), "-- patch7");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-06-g06-piggy-bank.sql"), "-- patch8");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-29-07-g09-hero-sync-and-dateplan-locations.sql"), "-- patch9");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-29-08-g10-piggy-dateplan-sync.sql"), "-- patch10");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-12-05-09-security-stamp-invitation-message-dateplan-cancelled.sql"), "-- patch11");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-12-06-10-phase3-manager-admin-ops.sql"), "-- patch12");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-12-07-11-password-reset-tokens.sql"), "-- patch13");

            var ex = Assert.Throws<FileNotFoundException>(() =>
                SqlMigrationRunner.PreflightScripts(tempDir, isFreshInit: false));
            Assert.Contains("2027-01-01-12-refresh-token-hash-index-and-report-guard.sql", ex.Message);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }
}
