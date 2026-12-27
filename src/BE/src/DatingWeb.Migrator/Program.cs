using DatingWeb.Infrastructure.Persistence;
using DatingWeb.Migrator;
using Microsoft.Data.SqlClient;

return await RunAsync(args);

static async Task<int> RunAsync(string[] args)
{
    var parseResult = MigratorCliParser.Parse(args);
    if (!parseResult.IsSuccess || parseResult.Options is null)
    {
        await Console.Error.WriteLineAsync($"Error: {parseResult.ErrorMessage}");
        await Console.Error.WriteLineAsync(MigratorCliParser.UsageText);
        return MigratorExitCodes.Error;
    }

    var options = parseResult.Options;
    if (options.ShowHelp)
    {
        await Console.Out.WriteLineAsync(MigratorCliParser.UsageText);
        return MigratorExitCodes.Success;
    }

    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, eventArgs) =>
    {
        eventArgs.Cancel = true;
        cts.Cancel();
    };

    var service = new ProductionSqlMigrationService(message => Console.WriteLine(message));

    try
    {
        if (options.Mode == MigratorMode.Check)
        {
            var result = await service.CheckAsync(options.ConnectionString, options.ScriptsPath, cts.Token);

            Console.WriteLine($"Mode: check");
            Console.WriteLine($"Database: {result.DatabaseName} (exists: {result.DatabaseExists})");
            Console.WriteLine($"SchemaVersions table exists: {result.SchemaVersionsTableExists}");

            if (result.LegacySchemaWithoutVersionTable)
            {
                Console.WriteLine("Warning: Existing app.Users table detected without app.SchemaVersions. Baseline script was excluded from pending list.");
            }

            Console.WriteLine($"Applied scripts ({result.AppliedScripts.Count}):");
            foreach (var script in result.AppliedScripts)
            {
                Console.WriteLine($"  [APPLIED] {script}");
            }

            Console.WriteLine($"Pending scripts ({result.PendingScripts.Count}):");
            foreach (var script in result.PendingScripts)
            {
                Console.WriteLine($"  [PENDING] {script}");
            }

            if (options.FailOnPending && result.HasPendingMigrations)
            {
                Console.WriteLine($"Exiting with code {MigratorExitCodes.PendingMigrations} because pending migrations remain (--fail-on-pending).");
                return MigratorExitCodes.PendingMigrations;
            }

            return MigratorExitCodes.Success;
        }

        Console.WriteLine("Mode: apply");
        Console.WriteLine($"Scripts path: {options.ScriptsPath}");

        var applyResult = await service.ApplyAsync(
            options.ConnectionString,
            options.ScriptsPath,
            options.CreateDatabaseIfMissing,
            cts.Token);

        Console.WriteLine($"Database: {applyResult.DatabaseName} (created: {applyResult.DatabaseCreated})");
        Console.WriteLine($"Already applied: {applyResult.AlreadyAppliedScripts.Count}");
        Console.WriteLine($"Newly applied: {applyResult.NewlyAppliedScripts.Count}");
        return MigratorExitCodes.Success;
    }
    catch (OperationCanceledException)
    {
        await Console.Error.WriteLineAsync("Migration cancelled.");
        return MigratorExitCodes.Error;
    }
    catch (SqlException ex)
    {
        var safeMessage = ProductionSqlMigrationService.RedactSecrets(ex.Message, options.ConnectionString);
        await Console.Error.WriteLineAsync($"SQL Error #{ex.Number} (line {ex.LineNumber}): {safeMessage}");
        return MigratorExitCodes.Error;
    }
    catch (Exception ex)
    {
        var safeMessage = ProductionSqlMigrationService.RedactSecrets(ex.Message, options.ConnectionString);
        await Console.Error.WriteLineAsync($"Migration failed: {safeMessage}");
        return MigratorExitCodes.Error;
    }
}
