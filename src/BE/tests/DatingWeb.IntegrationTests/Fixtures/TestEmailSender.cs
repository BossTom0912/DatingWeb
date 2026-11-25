using System.Collections.Concurrent;
using DatingWeb.Application.Auth;

namespace DatingWeb.IntegrationTests.Fixtures;

public sealed class TestEmailSender : IEmailSender
{
    private readonly ConcurrentDictionary<string, List<string>> _sentCodesByEmail = new(StringComparer.OrdinalIgnoreCase);

    public Task SendEmailVerificationCodeAsync(
        string recipientEmail,
        string displayName,
        string code,
        DateTime expiresAt,
        CancellationToken cancellationToken)
    {
        _sentCodesByEmail.AddOrUpdate(
            recipientEmail,
            _ => new List<string> { code },
            (_, list) =>
            {
                lock (list)
                {
                    list.Add(code);
                }
                return list;
            });

        return Task.CompletedTask;
    }

    public string? GetLastVerificationCode(string email)
    {
        if (_sentCodesByEmail.TryGetValue(email, out var list))
        {
            lock (list)
            {
                return list.LastOrDefault();
            }
        }

        return null;
    }
}
