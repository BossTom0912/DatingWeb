using System.Globalization;
using DatingWeb.Application.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DatingWeb.Infrastructure.Persistence;

public sealed class DatabaseReadinessProbe : IDatabaseReadinessProbe
{
    private readonly IServiceScopeFactory _scopeFactory;

    public DatabaseReadinessProbe(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task<bool> ProbeAsync(int timeoutSeconds, CancellationToken cancellationToken = default)
    {
        timeoutSeconds = Math.Clamp(timeoutSeconds, 1, 30);

        await using var scope = _scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();

        if (!dbContext.Database.IsRelational())
        {
            return await dbContext.Database.CanConnectAsync(cancellationToken);
        }

        var rawConnectionString = dbContext.Database.GetConnectionString();
        if (string.IsNullOrWhiteSpace(rawConnectionString))
        {
            return false;
        }

        var sqlBuilder = new SqlConnectionStringBuilder(rawConnectionString)
        {
            ConnectRetryCount = 0
        };

        if (sqlBuilder.ConnectTimeout <= 0 || sqlBuilder.ConnectTimeout > timeoutSeconds)
        {
            sqlBuilder.ConnectTimeout = timeoutSeconds;
        }

        await using var connection = new SqlConnection(sqlBuilder.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1;";
        command.CommandTimeout = timeoutSeconds;

        var scalar = await command.ExecuteScalarAsync(cancellationToken);
        return scalar is not null && Convert.ToInt32(scalar, CultureInfo.InvariantCulture) == 1;
    }
}
