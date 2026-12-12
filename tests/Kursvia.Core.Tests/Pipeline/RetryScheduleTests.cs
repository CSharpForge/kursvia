using Kursvia.Core.Pipeline;

namespace Kursvia.Core.Tests.Pipeline;

/// <summary>PIP-003: retry after 1, 5, 15, 60 minutes, then hourly.</summary>
public class RetryScheduleTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 5)]
    [InlineData(3, 15)]
    [InlineData(4, 60)]
    [InlineData(5, 60)]
    [InlineData(50, 60)]
    public void The_wait_grows_then_stays_hourly(int attempt, int minutes)
    {
        Assert.Equal(TimeSpan.FromMinutes(minutes), RetrySchedule.DelayAfter(attempt));
    }

    [Fact]
    public void Attempts_start_at_one()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RetrySchedule.DelayAfter(0));
    }
}
