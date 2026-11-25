namespace DatingWeb.Application.Common;

public interface ISqlMigrationRunner
{
    Task InitializeFreshDatabaseAsync(
        string masterConnectionString, 
        string targetDatabaseName, 
        string scriptsRootPath, 
        CancellationToken cancellationToken = default);

    Task ApplyMigrationsAsync(
        string targetConnectionString, 
        string scriptsRootPath, 
        CancellationToken cancellationToken = default);

    Task DropDatabaseAsync(
        string masterConnectionString, 
        string targetDatabaseName, 
        CancellationToken cancellationToken = default);
}
