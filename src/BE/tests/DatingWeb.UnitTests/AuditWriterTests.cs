using DatingWeb.Infrastructure.Common;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DatingWeb.UnitTests;

public class AuditWriterTests
{
    [Fact]
    public void Stage_AddsAuditLogToContextWithoutSaving()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(Stage_AddsAuditLogToContextWithoutSaving));
        var fakeClock = new FakeTimeProvider();
        fakeClock.SetUtcNow(new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero));
        var writer = new AuditWriter(dbContext, fakeClock);

        var actorId = Guid.NewGuid();
        var entityId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var correlationId = Guid.NewGuid();

        writer.Stage(
            actorId,
            "Couple.Disconnect",
            "Couple",
            entityId,
            "{\"status\":\"Active\"}",
            "{\"status\":\"Disconnected\"}",
            eventId,
            correlationId,
            "/api/couples/current/disconnect",
            "POST",
            "127.0.0.1",
            "TestAgent/1.0");

        // Verify staged in Local/ChangeTracker, but not yet persisted to DB (Count in DB before save is 0)
        Assert.Single(dbContext.AuditLogs.Local);
        var staged = dbContext.AuditLogs.Local.First();

        Assert.Equal(actorId, staged.ActorUserId);
        Assert.Equal("Couple.Disconnect", staged.Action);
        Assert.Equal("Couple", staged.EntityName);
        Assert.Equal(entityId, staged.EntityId);
        Assert.Equal(eventId, staged.EventId);
        Assert.Equal(correlationId, staged.CorrelationId);
        Assert.Equal("/api/couples/current/disconnect", staged.RequestPath);
        Assert.Equal("POST", staged.HttpMethod);
        Assert.Equal("127.0.0.1", staged.IpAddress);
        Assert.Equal("TestAgent/1.0", staged.UserAgent);
        Assert.Equal(fakeClock.GetUtcNow().UtcDateTime, staged.CreatedAt);
    }

    [Fact]
    public void Stage_RedactsSensitiveData()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(Stage_RedactsSensitiveData));
        var fakeClock = new FakeTimeProvider();
        var writer = new AuditWriter(dbContext, fakeClock);

        var secretJson = "{\"username\":\"tommy\",\"password\":\"secret123\",\"token\":\"jwt.raw.token\",\"nested\":{\"otp\":\"123456\"}}";

        writer.Stage(
            Guid.NewGuid(),
            "User.Register",
            "User",
            Guid.NewGuid(),
            null,
            secretJson);

        var staged = dbContext.AuditLogs.Local.First();
        Assert.NotNull(staged.NewValueJson);

        Assert.DoesNotContain("secret123", staged.NewValueJson);
        Assert.DoesNotContain("jwt.raw.token", staged.NewValueJson);
        Assert.DoesNotContain("123456", staged.NewValueJson);
        Assert.Contains("[REDACTED]", staged.NewValueJson);
        Assert.Contains("tommy", staged.NewValueJson);
    }

    [Fact]
    public void Stage_RedactsCodeAndOtpWithoutRedactingCurrencyCode()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(Stage_RedactsCodeAndOtpWithoutRedactingCurrencyCode));
        var fakeClock = new FakeTimeProvider();
        var writer = new AuditWriter(dbContext, fakeClock);

        // VerifyEmailRequest uses "code" (or "Code"), while financial features use "currencyCode"
        var json = "{\"code\":\"123456\",\"currencyCode\":\"VND\",\"CurrencyCode\":\"USD\",\"errorCode\":\"AUTH_FAILED\"}";

        writer.Stage(
            Guid.NewGuid(),
            "Auth.VerifyEmail",
            "User",
            Guid.NewGuid(),
            null,
            json);

        var staged = dbContext.AuditLogs.Local.First();
        Assert.NotNull(staged.NewValueJson);

        Assert.DoesNotContain("123456", staged.NewValueJson);
        Assert.Contains("\"code\":\"[REDACTED]\"", staged.NewValueJson);
        Assert.Contains("\"currencyCode\":\"VND\"", staged.NewValueJson);
        Assert.Contains("\"CurrencyCode\":\"USD\"", staged.NewValueJson);
        Assert.Contains("\"errorCode\":\"AUTH_FAILED\"", staged.NewValueJson);
    }

    [Fact]
    public void Stage_RedactsNestedArraysAndObjects()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(Stage_RedactsNestedArraysAndObjects));
        var fakeClock = new FakeTimeProvider();
        var writer = new AuditWriter(dbContext, fakeClock);

        var json = "{\"items\":[{\"Code\":\"888777\",\"currencyCode\":\"EUR\"},{\"refreshToken\":\"rt_secret_token\"}]}";

        writer.Stage(
            Guid.NewGuid(),
            "Test.Batch",
            "Batch",
            Guid.NewGuid(),
            null,
            json);

        var staged = dbContext.AuditLogs.Local.First();
        Assert.NotNull(staged.NewValueJson);

        Assert.DoesNotContain("888777", staged.NewValueJson);
        Assert.DoesNotContain("rt_secret_token", staged.NewValueJson);
        Assert.Contains("\"currencyCode\":\"EUR\"", staged.NewValueJson);
    }

    [Fact]
    public void SanitizeJson_UnparseableData_DoesNotLeakRawData()
    {
        var rawSensitive = "raw-password=superSecret123&code=999";
        var result = AuditWriter.SanitizeJson(rawSensitive);

        Assert.Equal("[UNPARSEABLE_DATA_REDACTED]", result);
        Assert.DoesNotContain("superSecret123", result);
    }
}
