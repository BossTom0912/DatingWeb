using DatingWeb.Domain.Entities;
using DatingWeb.Infrastructure.Persistence;

namespace DatingWeb.IntegrationTests.Fixtures;

public static class TestUserHelper
{
    public static async Task<User> CreateAndSaveUserAsync(DatingWebDbContext dbContext, string? prefix = null)
    {
        var unique = Guid.NewGuid().ToString("N")[..8];
        var p = prefix ?? "test";
        var email = $"{p}_{unique}@example.com";
        var user = User.Create(
            email,
            email.ToUpperInvariant(),
            $"{p}_{unique}",
            $"{p}_{unique}".ToUpperInvariant(),
            "hashed_pwd",
            DateTime.UtcNow);

        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync();
        return user;
    }
}
