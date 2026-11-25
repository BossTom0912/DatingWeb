using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DatingWeb.UnitTests;

public static class TestDbContextFactory
{
    public static DatingWebDbContext Create(string dbName)
    {
        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;

        return new DatingWebDbContext(options);
    }
}
