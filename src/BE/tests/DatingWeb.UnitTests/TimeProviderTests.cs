using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DatingWeb.UnitTests;

public class TimeProviderTests
{
    [Fact]
    public void FakeTimeProvider_ControlsClockBoundary_WithoutThreadSleep()
    {
        var startTime = new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(startTime);

        Assert.Equal(startTime, timeProvider.GetUtcNow());

        // Advance by 72 hours (partner deadline boundary)
        timeProvider.Advance(TimeSpan.FromHours(72));
        Assert.Equal(startTime.AddHours(72), timeProvider.GetUtcNow());

        // Advance by another 4 days (reaching 7-day expiry boundary)
        timeProvider.Advance(TimeSpan.FromDays(4));
        Assert.Equal(startTime.AddDays(7), timeProvider.GetUtcNow());
    }
}
